// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#ifndef BRG_HZB_INCLUDED
#define BRG_HZB_INCLUDED

// atlas layout follows Unity's OcclusionCullingCommon.hlsl from SRP Core Runtime/GPUDriven
//
// camera-relative world space for all projections, VP matrix has translation removed
// depth pyramid is a single flat 2D texture, l-shaped atlas layout
// occlusion test uses GatherRed to sample 2x2 depth footprint at the chosen mip
// all targets use reversed-Z and UV-starts-at-top

// resources

Texture2D<float> _HZBTexture;
SamplerState sampler_HZBTexture;

// atlas layout
float4   _OccluderDepthPyramidSize;    // (atlasWidth, atlasHeight, 1/atlasWidth, 1/atlasHeight)
float2   _DepthSizeInOccluderPixels;   // depth dims / 8, exact (top mip size is the ceil)
int      _HZBMipCount;

// per-mip bounds in the atlas: int4(offsetX, offsetY, sizeX, sizeY)
#define HZB_MAX_MIPS 8
int4     _OccluderMipBounds[HZB_MAX_MIPS];

// per-view data, one entry per subview (eye)
#define HZB_MAX_SUBVIEWS 2
float4x4 _ViewProjMatrix[HZB_MAX_SUBVIEWS];       // gpuProjMatrix * viewMatrixNoTranslation (camera-relative)
float4   _FacingDirWorldSpace[HZB_MAX_SUBVIEWS];   // invViewMatrix column 2 normalized (toward viewer)
float4   _RadialDirWorldSpace[HZB_MAX_SUBVIEWS];   // (X + Y) axes of camera frame, normalized (diagonal)
float    _HZBPixelExpansion;           // static pixel expansion in HZB texels, 0 when testing this frame's depth
float    _HZBTranslationScale;        // |cameraDelta| * focalLengthPixels, 0 when testing this frame's depth or no delta
int      _HZBTightness;               // 0 loose, 1 tight, 2 aggressive
int      _HZBSubviewCount;            // 1 mono, 2 single-pass stereo
int      _HZBSubviewLayoutHeight;     // per-subview mip layout height, subviews stack vertically in the atlas
int      _HZBShadowSegments;          // shadow capsule walk cap

// camera position for HZB projection, pass 0 uses previous frame's position
float4   _HZBCameraPosition[HZB_MAX_SUBVIEWS];


// depth comparison helpers (reversed-Z: near=1, far=0)

float HZBFarthestDepth(float4 depths)
{
    return min(min(depths.x, depths.y), min(depths.z, depths.w));
}

bool HZBIsVisibleAfterOcclusion(float occluderDepth, float queryClosestDepth)
{
    return queryClosestDepth >= occluderDepth;
}


// NDC projection helpers (camera-relative world space)

float3 HZBComputeNDCWithZ(float3 positionRWS, float4x4 viewProj)
{
    float4 cs = mul(viewProj, float4(positionRWS, 1.0));

    // undo Y flip
    cs.y = -cs.y;

    cs.xyz *= rcp(cs.w);
    cs.xy = cs.xy * 0.5 + 0.5;
    return cs.xyz;
}

float2 HZBComputeNDC(float3 positionRWS, float4x4 viewProj)
{
    return HZBComputeNDCWithZ(positionRWS, viewProj).xy;
}

// mip selection: 2^mip >= 2*radiusInPixels so the 2x2 gather covers the footprint; frexp out must be float (DXC bug on vulkan)
int ComputeHZBMipLevel(float radiusInPixels)
{
    float mipExp = 0;
    frexp(radiusInPixels, mipExp);
    return max((int)mipExp + 1, 0);
}

#define HZB_TIGHTNESS_LOOSE      0
#define HZB_TIGHTNESS_TIGHT      1
#define HZB_TIGHTNESS_AGGRESSIVE 2

#define HZB_MAX_TAPS 2

// chunk rect test: max mip steps below the one-gather mip, and the tap grid's total gather budget
#define HZB_CHUNK_MAX_BIAS   4
#define HZB_CHUNK_TAP_BUDGET 16

int HZBMipBias()
{
    return _HZBTightness != HZB_TIGHTNESS_LOOSE ? 1 : 0;
}

// applied bias, not the config value: a footprint that already picks mip 0 gathers once in every mode
int HZBTapsForApplied(int appliedBias)
{
    return (_HZBTightness == HZB_TIGHTNESS_TIGHT && appliedBias > 0) ? HZB_MAX_TAPS : 1;
}

// taps x taps gather grid, unit-spaced in mip texels. the taps share a sub-texel phase so their 2x2
// footprints abut, covering a half-width of taps/2 around coordInMip
bool HZBBlockVisible(float2 coordInMip, int4 mipBounds, int taps, float queryClosestDepth)
{
    float2 mipOrigin = float2(mipBounds.xy);
    float2 coordMax = float2(mipBounds.zw) - 1.0;
    float2 firstTap = coordInMip - (taps - 1) * 0.5;

    // per-tile min is a partial reduce of the union min, so the first visible tile ends the test
    bool visible = false;

    [unroll]
    for (int ty = 0; ty < HZB_MAX_TAPS && !visible; ty++)
    {
        if (ty >= taps) break;

        [unroll]
        for (int tx = 0; tx < HZB_MAX_TAPS && !visible; tx++)
        {
            if (tx >= taps) break;

            // clamp to keep GatherRed footprint within mip's atlas region
            float2 tap = firstTap + float2(tx, ty);
            float2 gatherUv = (mipOrigin + clamp(tap, 0.5, coordMax)) * _OccluderDepthPyramidSize.zw;
            float4 gatherDepths = _HZBTexture.GatherRed(sampler_HZBTexture, gatherUv);
            visible = HZBIsVisibleAfterOcclusion(HZBFarthestDepth(gatherDepths), queryClosestDepth);
        }
    }
    return visible;
}

// chunk variant of HZBBlockVisible: per-axis tap counts cover the exact projected rect
bool HZBRectVisible(float2 coordInMip, int4 mipBounds, int2 taps, float queryClosestDepth)
{
    float2 mipOrigin = float2(mipBounds.xy);
    float2 coordMax = float2(mipBounds.zw) - 1.0;
    float2 firstTap = coordInMip - float2(taps - 1) * 0.5;

    bool visible = false;

    [loop]
    for (int ty = 0; ty < taps.y && !visible; ty++)
    {
        [loop]
        for (int tx = 0; tx < taps.x && !visible; tx++)
        {
            float2 tap = firstTap + float2(tx, ty);
            float2 gatherUv = (mipOrigin + clamp(tap, 0.5, coordMax)) * _OccluderDepthPyramidSize.zw;
            float4 gatherDepths = _HZBTexture.GatherRed(sampler_HZBTexture, gatherUv);
            visible = HZBIsVisibleAfterOcclusion(HZBFarthestDepth(gatherDepths), queryClosestDepth);
        }
    }
    return visible;
}


float HZBRadialProbeRadius(float2 deltaInPixels)
{
    // the probe is a normalized camera-space XY diagonal
    return 1.4142136 * max(abs(deltaInPixels.x), abs(deltaInPixels.y));
}

float HZBRadiusScale(float3 centerRWS, float depth, float frontExtent, float4x4 viewProj)
{
    if (viewProj[3][3] != 0.0) return 1.0;
    // bound the perspective divide by the nearest depth of the bound
    return length(centerRWS) / max(depth - frontExtent, 1e-6);
}

// instance-level HZB occlusion test for a bounding sphere

// frontExtent is the bound's reach toward the viewer, which is what the depth query needs. the
// radial probe keeps worldRadius: it feeds a mip index, and a yaw-varying radius there would step
// the mip frame to frame on a turning camera
bool IsHZBVisibleSV(float3 worldCenter, float worldRadius, float frontExtent, int sv)
{
    // camera-relative world space - uses _HZBCameraPosition so Pass 0 projects
    // with the previous frame's camera position to match the previous HZB
    float4x4 viewProj = _ViewProjMatrix[sv];
    float3 facingDir = _FacingDirWorldSpace[sv].xyz;
    float3 centerPosRWS = worldCenter - _HZBCameraPosition[sv].xyz;

    float3 radialVec = worldRadius * _RadialDirWorldSpace[sv].xyz;
    float3 facingVec = frontExtent * facingDir;

    float2 centerPosNDC = HZBComputeNDC(centerPosRWS, viewProj);

    bool visible = true;

    // skip if center projects off-screen
    bool offscreen = any(centerPosNDC < 0.0) || any(centerPosNDC > 1.0);
    if (!offscreen)
    {
        float2 radialPosNDC = HZBComputeNDC(centerPosRWS + radialVec, viewProj);
        float3 frontCenterPosRWS = centerPosRWS + facingVec;

        float queryClosestDepth = HZBComputeNDCWithZ(frontCenterPosRWS, viewProj).z;
        bool isBehindCamera = dot(frontCenterPosRWS, facingDir) >= 0.0;

        float2 centerCoordInTopMip = centerPosNDC * _DepthSizeInOccluderPixels;
        float radiusInPixels = HZBRadialProbeRadius((radialPosNDC - centerPosNDC) * _DepthSizeInOccluderPixels);

        float depth = abs(dot(centerPosRWS, facingDir));

        radiusInPixels *= HZBRadiusScale(centerPosRWS, depth, frontExtent, viewProj);

        // expand rect by pixel expansion factor for camera motion compensation
        float translationPixels = depth > 0.01 ? _HZBTranslationScale / depth : 0.0;
        radiusInPixels += _HZBPixelExpansion + translationPixels;

        int mipUnbiased = ComputeHZBMipLevel(radiusInPixels);
        int mipLevel = max(mipUnbiased - HZBMipBias(), 0);

        if (mipLevel < _HZBMipCount && !isBehindCamera)
        {
            float2 centerCoordInChosenMip = ldexp(centerCoordInTopMip, -mipLevel);
            int4 mipBounds = _OccluderMipBounds[mipLevel];
            mipBounds.y += sv * _HZBSubviewLayoutHeight;

            visible = HZBBlockVisible(centerCoordInChosenMip, mipBounds,
                HZBTapsForApplied(mipUnbiased - mipLevel), queryClosestDepth);
        }
    }

    return visible;
}

// one cull feeds both eye draws, so keep anything visible in either subview
bool IsHZBVisible(InstanceWorldData d)
{
    bool visible = false;
    for (int sv = 0; sv < _HZBSubviewCount; sv++)
    {
        if (IsHZBVisibleSV(d.worldCenter, d.worldRadius,
                           BoundSupport(d, _FacingDirWorldSpace[sv].xyz), sv))
        {
            visible = true;
            break;
        }
    }
    return visible;
}


// chunk-level HZB test using projected AABB corners
// projects all 8 corners for tight screen rect + closest depth

bool IsChunkHZBVisibleSV(float3 aabbMin, float3 aabbMax, int sv)
{
    float4x4 viewProj = _ViewProjMatrix[sv];
    float3 camPos = _HZBCameraPosition[sv].xyz;
    float3 aabbCenter = (aabbMin + aabbMax) * 0.5;
    float3 centerRWS = aabbCenter - camPos;

    // project all 8 AABB corners
    float2 screenMin = 2.0;
    float2 screenMax = -1.0;
    float closestDepth = 0.0; // reversed-Z: 0 = far, 1 = near
    bool anyBehind = false;

    [unroll]
    for (uint i = 0; i < 8; i++)
    {
        float3 corner = float3(
            (i & 1) ? aabbMax.x : aabbMin.x,
            (i & 2) ? aabbMax.y : aabbMin.y,
            (i & 4) ? aabbMax.z : aabbMin.z);

        float3 cornerRWS = corner - camPos;
        float4 cs = mul(viewProj, float4(cornerRWS, 1.0));

        if (cs.w <= 0.0)
        {
            anyBehind = true;
            continue;
        }

        cs.y = -cs.y;
        float3 ndc = cs.xyz * rcp(cs.w);
        float2 uv = ndc.xy * 0.5 + 0.5;

        screenMin = min(screenMin, uv);
        screenMax = max(screenMax, uv);
        closestDepth = max(closestDepth, ndc.z); // reversed-Z: max = closest
    }

    bool visible = true;

    // skip when any corner is behind camera (AABB straddles near plane) or the AABB projects off-screen
    bool offscreen = any(screenMax < 0.0) || any(screenMin > 1.0);
    if (!anyBehind && !offscreen)
    {
        // clamp screen rect to viewport
        screenMin = saturate(screenMin);
        screenMax = saturate(screenMax);

        // per-axis rect size in top-mip pixels, expanded for temporal mismatch
        float centerDepth = abs(dot(centerRWS, _FacingDirWorldSpace[sv].xyz));
        float chunkTranslationPixels = centerDepth > 0.01 ? _HZBTranslationScale / centerDepth : 0.0;
        float2 extents = (screenMax - screenMin) * _DepthSizeInOccluderPixels
            + (_HZBPixelExpansion + chunkTranslationPixels) * 2.0; // diameter, not radius

        // coarsest mip covers the long axis with one gather; step finer while the exact per-axis
        // tap grid fits the budget, so flat chunks spend taps along the long axis instead of
        // gathering sky above them
        int mipUnbiased = ComputeHZBMipLevel(max(extents.x, extents.y) * 0.5);
        int bias = 0;
        if (_HZBTightness != HZB_TIGHTNESS_LOOSE)
        {
            [loop]
            for (int b = HZB_CHUNK_MAX_BIAS; b >= 1; b--)
            {
                int2 t = (int2)ceil(ldexp(extents, b - mipUnbiased));
                if (t.x * t.y <= HZB_CHUNK_TAP_BUDGET) { bias = b; break; }
            }
        }
        int mipLevel = max(mipUnbiased - bias, 0);

        if (mipLevel < _HZBMipCount)
        {
            int2 taps = max((int2)ceil(ldexp(extents, -mipLevel)), 1);
            float2 centerNDC = (screenMin + screenMax) * 0.5;
            float2 centerCoordInTopMip = centerNDC * _DepthSizeInOccluderPixels;
            float2 centerCoordInChosenMip = ldexp(centerCoordInTopMip, -mipLevel);
            int4 mipBounds = _OccluderMipBounds[mipLevel];
            mipBounds.y += sv * _HZBSubviewLayoutHeight;

            visible = HZBRectVisible(centerCoordInChosenMip, mipBounds, taps, closestDepth);
        }
    }

    return visible;
}

bool IsChunkHZBVisible(float3 aabbMin, float3 aabbMax)
{
    bool visible = false;
    for (int sv = 0; sv < _HZBSubviewCount; sv++)
    {
        if (IsChunkHZBVisibleSV(aabbMin, aabbMax, sv))
        {
            visible = true;
            break;
        }
    }
    return visible;
}

// shadow caster occlusion test for a capsule (caster sphere swept along the light direction)
// walks the capsule as up to 8 sub-capsules so long shadows land on fine mips and compare
// against their own segment depth; cull requires every segment occluded, every early-out
// keeps the caster

bool IsShadowCapsuleHZBVisibleSV(float3 p0, float3 p1, float radius, int sv)
{
    float4x4 viewProj = _ViewProjMatrix[sv];
    float3 facingDir = _FacingDirWorldSpace[sv].xyz;
    float3 camPos = _HZBCameraPosition[sv].xyz;
    float3 rws0 = p0 - camPos;
    float3 rws1 = p1 - camPos;

    // capsule closest depth comes from the front points; behind-camera is untestable
    float3 front0 = rws0 + radius * facingDir;
    float3 front1 = rws1 + radius * facingDir;
    bool visible = true;
    bool behindCamera = dot(front0, facingDir) >= 0.0 || dot(front1, facingDir) >= 0.0;
    if (!behindCamera)
    {
        // clip space is affine in world position - project the endpoints once, lerp per segment
        float4 cs0 = mul(viewProj, float4(rws0, 1.0));
        float4 cs1 = mul(viewProj, float4(rws1, 1.0));
        bool wBehind = cs0.w <= 0.0 || cs1.w <= 0.0;
        if (!wBehind)
        {
            cs0.y = -cs0.y;
            cs1.y = -cs1.y;

            float4 csF0 = mul(viewProj, float4(front0, 1.0));
            float4 csF1 = mul(viewProj, float4(front1, 1.0));
            float3 radial = radius * _RadialDirWorldSpace[sv].xyz;
            float4 csR0 = mul(viewProj, float4(rws0 + radial, 1.0));
            float4 csR1 = mul(viewProj, float4(rws1 + radial, 1.0));
            csR0.y = -csR0.y;
            csR1.y = -csR1.y;

            float2 uv0 = cs0.xy * rcp(cs0.w) * 0.5 + 0.5;
            float2 uv1 = cs1.xy * rcp(cs1.w) * 0.5 + 0.5;
            float2 c0 = uv0 * _DepthSizeInOccluderPixels;
            float2 c1 = uv1 * _DepthSizeInOccluderPixels;
            float rPix0 = HZBRadialProbeRadius((csR0.xy * rcp(csR0.w) * 0.5 + 0.5 - uv0) * _DepthSizeInOccluderPixels);
            float rPix1 = HZBRadialProbeRadius((csR1.xy * rcp(csR1.w) * 0.5 + 0.5 - uv1) * _DepthSizeInOccluderPixels);

            // view depths for temporal expansion, linear along the axis
            float d0 = abs(dot(rws0, facingDir));
            float d1 = abs(dot(rws1, facingDir));

            rPix0 *= HZBRadiusScale(rws0, d0, radius, viewProj);
            rPix1 *= HZBRadiusScale(rws1, d1, radius, viewProj);

            float expandFull = _HZBPixelExpansion + _HZBTranslationScale / max(min(d0, d1), 0.01);

            // off-screen shadows are handled by the receiver plane tests
            float2 rectMin = min(c0 - rPix0, c1 - rPix1) - expandFull;
            float2 rectMax = max(c0 + rPix0, c1 + rPix1) + expandFull;
            bool offscreen = any(rectMax < 0.0) || any(rectMin > _DepthSizeInOccluderPixels);
            if (!offscreen)
            {
                // segment count sized to the endpoint footprint so each segment lands on a fine mip
                float maxExtent = max(rectMax.x - rectMin.x, rectMax.y - rectMin.y);
                float targetExtent = max(2.0 * max(rPix0, rPix1) + 2.0 * expandFull, 8.0);
                int segCount = clamp((int)ceil(maxExtent / targetExtent), 1, max(_HZBShadowSegments, 1));

                float2 cA = c0;
                float rPixA = rPix0;
                float dA = d0;
                float qA = csF0.z * rcp(csF0.w);
                float qEnd = csF1.z * rcp(csF1.w);

                // occluded unless a segment survives
                visible = false;

                [loop]
                for (int s = 0; s < segCount; s++)
                {
                    // perspective-correct step: equal world steps project unequally as the capsule recedes
                    float u = (s + 1) / (float)segCount;
                    float t = u * cs0.w / (u * cs0.w + (1.0 - u) * cs1.w);
                    float4 csB = lerp(cs0, cs1, t);
                    float4 csRB = lerp(csR0, csR1, t);
                    float4 csFB = lerp(csF0, csF1, t);

                    float2 uvB = csB.xy * rcp(csB.w) * 0.5 + 0.5;
                    float2 cB = uvB * _DepthSizeInOccluderPixels;
                    float rPixB = HZBRadialProbeRadius((csRB.xy * rcp(csRB.w) * 0.5 + 0.5 - uvB) * _DepthSizeInOccluderPixels);
                    float dB = lerp(d0, d1, t);
                    rPixB *= HZBRadiusScale(lerp(rws0, rws1, t), dB, radius, viewProj);
                    float qB = (s == segCount - 1) ? qEnd : csFB.z * rcp(csFB.w);

                    // segment rect = union of its two endpoint circles
                    float expand = _HZBPixelExpansion + _HZBTranslationScale / max(min(dA, dB), 0.01);
                    float2 sMin = min(cA - rPixA, cB - rPixB) - expand;
                    float2 sMax = max(cA + rPixA, cB + rPixB) + expand;
                    // offscreen segment casts no visible shadow, skip without blocking the cull
                    if (any(sMax < 0.0) || any(sMin > _DepthSizeInOccluderPixels))
                    {
                        cA = cB;
                        rPixA = rPixB;
                        dA = dB;
                        qA = qB;
                        continue;
                    }
                    sMin = max(sMin, 0.0);
                    sMax = min(sMax, _DepthSizeInOccluderPixels);

                    float ext = max(sMax.x - sMin.x, sMax.y - sMin.y);
                    int mipUnbiased = ComputeHZBMipLevel(ext * 0.5);
                    int mip = max(mipUnbiased - HZBMipBias(), 0);
                    if (mip >= _HZBMipCount)
                    {
                        visible = true;
                        break;
                    }

                    float2 coordInMip = ldexp((sMin + sMax) * 0.5, -mip);
                    int4 mipBounds = _OccluderMipBounds[mip];
                    mipBounds.y += sv * _HZBSubviewLayoutHeight;
                    if (HZBBlockVisible(coordInMip, mipBounds,
                        HZBTapsForApplied(mipUnbiased - mip), max(qA, qB)))
                    {
                        visible = true;
                        break;
                    }

                    cA = cB;
                    rPixA = rPixB;
                    dA = dB;
                    qA = qB;
                }
            }
        }
    }
    return visible;
}

bool IsShadowCapsuleHZBVisible(float3 p0, float3 p1, float radius)
{
    bool visible = false;
    for (int sv = 0; sv < _HZBSubviewCount; sv++)
    {
        if (IsShadowCapsuleHZBVisibleSV(p0, p1, radius, sv))
        {
            visible = true;
            break;
        }
    }
    return visible;
}

#endif // BRG_HZB_INCLUDED
