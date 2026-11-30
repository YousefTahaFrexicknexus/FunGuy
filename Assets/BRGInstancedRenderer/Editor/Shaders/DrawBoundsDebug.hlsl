#ifndef BRG_DEBUG_SPHERE_INCLUDED
#define BRG_DEBUG_SPHERE_INCLUDED

struct BRGInstanceInput { uint sigDensityPacked; };
struct BRGSignatureInfo {
    float3 boundsCenter; float shadowDistanceSq;
    uint lodScreenSizes01, lodScreenSizes23, lodScreenSizes45, lodScreenSizes67;
    uint lodFadeWidths01, lodFadeWidths23, lodFadeWidths45, lodFadeWidths67;
    uint densMinFrac_fadeDur;
    uint boundsRadiusLodSize, densParam1_densParam2, fadeWidth_pad;
    uint boundsExtentsXY, boundsExtentZ_cylRadius;
    uint cameraBucketOffset, shadowBucketOffset, flipBucketOffset_bucketMask, shadowFlipBucketOffset;
    uint flags0, flags1;
    float lossyShadowOcclusionCullingBoundsSizeMultiplier;
};

StructuredBuffer<uint> _DebugSphereList;
StructuredBuffer<BRGInstanceInput> _Instances;
StructuredBuffer<BRGSignatureInfo> _Signatures;
ByteAddressBuffer _DebugMatrices;

// 0 draws the sphere from a unit icosphere, 1 draws the oriented box from a unit cube
float _DebugBoundsShape;

void BRGDebugSphere_float(float3 PositionOS, float instID, out float3 PositionWS, out float LOD)
{

    uint entry      = _DebugSphereList[instID];
    LOD             = (float)(entry >> 24);
    uint globalIdx  = entry & 0x00FFFFFF;

    uint  sigIdx   = _Instances[globalIdx].sigDensityPacked & 0xFFFF;
    BRGSignatureInfo sig = _Signatures[sigIdx];

    // O2W float3x4, packed (c0.xyz, c1.x)(c1.yz, c2.xy)(c2.z, t.xyz) - matches BRG_Common.hlsl
    uint base = globalIdx * 48;
    float4 m0 = asfloat(_DebugMatrices.Load4(base));
    float4 m1 = asfloat(_DebugMatrices.Load4(base + 16));
    float4 m2 = asfloat(_DebugMatrices.Load4(base + 32));
    float3 c0 = m0.xyz;
    float3 c1 = float3(m0.w, m1.xy);
    float3 c2 = float3(m1.zw, m2.x);

    float3 bc      = sig.boundsCenter;
    float3 center  = c0 * bc.x + c1 * bc.y + c2 * bc.z + m2.yzw;

    float3 offset;
    if (_DebugBoundsShape > 0.5)
    {
        // unit cube spans [-1,1], so the extents scale it directly and the columns orient it
        float3 e = float3(f16tof32(sig.boundsExtentsXY & 0xFFFF),
                          f16tof32(sig.boundsExtentsXY >> 16),
                          f16tof32(sig.boundsExtentZ_cylRadius & 0xFFFF));
        float3 p = PositionOS * e;
        offset = c0 * p.x + c1 * p.y + c2 * p.z;
    }
    else
    {
        float maxScale = sqrt(max(max(dot(c0, c0), dot(c1, c1)), dot(c2, c2)));
        offset = normalize(PositionOS) * (f16tof32(sig.boundsRadiusLodSize & 0xFFFF) * maxScale);
    }

    // RenderMeshIndirect draws with identity object->world, so world coords can go
    // straight into the object-space Position port
    PositionWS = center + offset;
}

void GetLODColor_float(float LOD, out float3 Color)
{
    const float3 colors[8] =
    {
        float3(0.0, 1.0, 0.0),  // 0 green
        float3(0.0, 1.0, 1.0),  // 1 cyan
        float3(0.0, 0.0, 1.0),  // 2 blue
        float3(0.5, 0.0, 1.0),  // 3 purple
        float3(1.0, 1.0, 0.0),  // 4 yellow
        float3(1.0, 0.5, 0.0),  // 5 orange
        float3(1.0, 0.0, 0.0),  // 6 red
        float3(0.0, 0.0, 0.0),  // 7 black
    };
    Color = colors[(uint)clamp(LOD, 0.0, 7.0)];
}
#endif