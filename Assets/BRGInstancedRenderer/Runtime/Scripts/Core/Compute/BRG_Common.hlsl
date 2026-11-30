#ifndef BRG_COMMON_INCLUDED
#define BRG_COMMON_INCLUDED

// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#define THREADS_INSTANCES 256    // default group size for instance kernels
#define MAX_LOD_LEVELS 8
#define DISPATCH_MAX_X 65535u    // max work groups in X dimension (D3D11/D3D12/Vulkan/GLES3.1)

// pool configuration - must match kPoolSize in BRGInstancedRenderer.cs
#define _PoolSizeShift 4
#define _PoolSize (1u << _PoolSizeShift)
#define _PoolSizeMask (_PoolSize - 1u)

// must match kSHFloat4sPerInstance in BRGInstancedRenderer.cs
#define _SHFloat4sPerInstance 8u
#define _SHFloat4Shift 3u
#define _SHBytesPerInstance (_SHFloat4sPerInstance * 16u)

// recover linear thread index from 2D dispatch wrapping.
// when groupCount > 65535, C# splits into (65535, ceil(groupCount/65535), 1).
// when groupCount <= 65535, groupId.y == 0 and this is free.
uint GetLinearThreadId(uint3 groupId, uint groupIndex, uint threadsPerGroup)
{
    uint linearGroup = groupId.x + groupId.y * DISPATCH_MAX_X;
    return linearGroup * threadsPerGroup + groupIndex;
}

// recover linear group index for batch kernels (one group = one command).
uint GetLinearGroupId(uint3 groupId)
{
    return groupId.x + groupId.y * DISPATCH_MAX_X;
}


// data structures

struct ChunkInfo
{
    float2 boundsMinXZ;
    float2 boundsMaxXZ;
    float boundsMinY;
    float boundsMaxY;
    uint poolRefStart;    // index into _PoolRefs buffer
    uint poolCount;       // number of pools this chunk uses
    float cullDistanceSq;   // per-chunk camera cull distance squared
    float instanceCullDistanceSq;
};

struct InstanceInput
{
    uint sigDensityPacked;         // [0:15] signatureIndex (0xFFFF = invalid), [16:31] densityHash as uint16
};

// TRS, only needed during upload/matrix compute - culling derives its bounds from the O2W matrix
struct InstanceRotationScale
{
    float4 rotation;
    float3 scale;
    float3 position;
};

// staging struct matches CPU GPUStagedInstanceData layout (44B)
struct StagedInstance
{
    float3 position;
    float4 rotation;
    float3 scale;
    uint sigDensityPacked;
};

int   InstSignatureIndex(InstanceInput inst) { uint idx = inst.sigDensityPacked & 0xFFFF; return (idx == 0xFFFFu) ? -1 : (int)idx; }
float InstDensityHash(InstanceInput inst)    { return (float)(inst.sigDensityPacked >> 16) / 65535.0; }
uint  PackSigDensity(int sigIdx, float densityHash)
{
    uint sigBits = (sigIdx < 0) ? 0xFFFFu : ((uint)sigIdx & 0xFFFFu);
    uint denBits = (uint)(densityHash * 65535.0 + 0.5) & 0xFFFFu;
    return sigBits | (denBits << 16);
}

struct SignatureInfo
{
    // full float (16B)
    float3 boundsCenter;
    float shadowDistanceSq;       // 0 = no limit

    // half-float pairs for LOD thresholds/fade, UNORM16 pairs for offsets (36B)
    uint lodScreenSizes01;        // lod0 | lod1 (half)
    uint lodScreenSizes23;        // lod2 | lod3 (half)
    uint lodScreenSizes45;        // lod4 | lod5 (half)
    uint lodScreenSizes67;        // lod6 | lod7 (half)
    uint lodFadeWidths01;         // fw0 | fw1 (half)
    uint lodFadeWidths23;         // fw2 | fw3 (half)
    uint lodFadeWidths45;         // fw4 | fw5 (half)
    uint lodFadeWidths67;         // fw6 | fw7 (half)
    uint densMinFrac_fadeDur;     // densityMinFraction | fadeDuration/10

    // half pairs (20B)
    uint boundsRadiusLodSize;     // boundsRadius | lodReferenceSize
    uint densParam1_densParam2;   // densityParam1 | densityParam2
    uint fadeWidth_pad;           // densityFadeWidth | groupDensity
    uint boundsExtentsXY;         // mesh-space half-extent x | y (half)
    uint boundsExtentZ_cylRadius; // mesh-space half-extent z | vertex-fitted xz radius (half)

    // per-proto bucket start offsets (16B)
    uint cameraBucketOffset;
    uint shadowBucketOffset;
    uint flipBucketOffset_bucketMask; // flip offset [0:7] | lods without a fade bucket [8:15]
    uint shadowFlipBucketOffset;

    // bit-packed flags (8B)
    // flags0 bit layout (32 bits):
    //   [0:2]   lodCount - 1              (3 bits, 1-8 -> 0-7)
    //   [3]     crossfadeEnabled          (1 bit)
    //   [4]     useAnimatedCrossfade      (1 bit)
    //   [5:6]   densityMode              (2 bits, 0-2)
    //   [7]     unused
    //   [8:15]  lodShadowMask            (8 bits)
    //   [16:23] percentageFadeMask       (8 bits)
    //   [24:26] minShadowLOD             (3 bits, 0-7)
    //   [27:28] maxShadowCascade - 1     (2 bits, 1-4 -> 0-3)
    //   [29:31] maxShadowCrossfadeCascade (3 bits, 0-4)
    uint flags0;
    
    // flags1 bit layout (32 bits):
    //   [0:2]   shadowCrossfadeCascades   (3 bits, 0-6)
    //   [3:6]   shadowLodStride - 1       (4 bits, 1-16 -> 0-15)
    //   [7]     improperShadowFrustumCull (1 bit)
    //   [8:23]  improperShadowFrustumPadding (half)
    //   [24]    useSceneShadowDistance     (1 bit)
    //   [25:31] reserved
    uint flags1;
    float lossyShadowOcclusionCullingBoundsSizeMultiplier; // 0 = off
};

// SignatureInfo field accessors - unpack from compressed storage

// UNORM16 unpack
float UnpackUNORM16Lo(uint packedValue) { return (float)(packedValue & 0xFFFF) / 65535.0; }
float UnpackUNORM16Hi(uint packedValue) { return (float)(packedValue >> 16) / 65535.0; }

// half-float unpack
float UnpackHalfLo(uint packedValue) { return f16tof32(packedValue); }
float UnpackHalfHi(uint packedValue) { return f16tof32(packedValue >> 16); }

float SigBoundsRadius(SignatureInfo s) { return UnpackHalfLo(s.boundsRadiusLodSize); }
float3 SigBoundsExtents(SignatureInfo s)
{
    return float3(UnpackHalfLo(s.boundsExtentsXY), UnpackHalfHi(s.boundsExtentsXY),
                  UnpackHalfLo(s.boundsExtentZ_cylRadius));
}
float SigLodReferenceSize(SignatureInfo s) { return UnpackHalfHi(s.boundsRadiusLodSize); }
float SigDistanceDensityMinFraction(SignatureInfo s) { return UnpackUNORM16Lo(s.densMinFrac_fadeDur); }
float SigFadeDuration(SignatureInfo s) { return UnpackUNORM16Hi(s.densMinFrac_fadeDur) * 10.0; }
float SigDistanceDensityParam1(SignatureInfo s) { return UnpackHalfLo(s.densParam1_densParam2); }
float SigDistanceDensityParam2(SignatureInfo s) { return UnpackHalfHi(s.densParam1_densParam2); }
float SigDistanceDensityFadeWidth(SignatureInfo s) { return UnpackHalfLo(s.fadeWidth_pad); }
float SigGroupDensity(SignatureInfo s)     { return UnpackHalfHi(s.fadeWidth_pad); }

float4 SigLodScreenSizes0(SignatureInfo s)
{
    return float4(UnpackHalfLo(s.lodScreenSizes01), UnpackHalfHi(s.lodScreenSizes01),
                  UnpackHalfLo(s.lodScreenSizes23), UnpackHalfHi(s.lodScreenSizes23));
}
float4 SigLodScreenSizes1(SignatureInfo s)
{
    return float4(UnpackHalfLo(s.lodScreenSizes45), UnpackHalfHi(s.lodScreenSizes45),
                  UnpackHalfLo(s.lodScreenSizes67), UnpackHalfHi(s.lodScreenSizes67));
}
float4 SigLodFadeWidths0(SignatureInfo s)
{
    return float4(UnpackHalfLo(s.lodFadeWidths01), UnpackHalfHi(s.lodFadeWidths01),
                  UnpackHalfLo(s.lodFadeWidths23), UnpackHalfHi(s.lodFadeWidths23));
}
float4 SigLodFadeWidths1(SignatureInfo s)
{
    return float4(UnpackHalfLo(s.lodFadeWidths45), UnpackHalfHi(s.lodFadeWidths45),
                  UnpackHalfLo(s.lodFadeWidths67), UnpackHalfHi(s.lodFadeWidths67));
}

// packed flag accessors
uint  SigCameraBucketOffset(SignatureInfo s)      { return s.cameraBucketOffset; }
uint  SigShadowBucketOffset(SignatureInfo s)      { return s.shadowBucketOffset; }
uint  SigFlipBucketOffset(SignatureInfo s)        { return s.flipBucketOffset_bucketMask & 0xFF; }
uint  SigCameraBucketMask(SignatureInfo s)        { return s.flipBucketOffset_bucketMask >> 8; }
uint  SigShadowFlipBucketOffset(SignatureInfo s)  { return s.shadowFlipBucketOffset; }
int   SigLodCount(SignatureInfo s)                { return (int)(s.flags0 & 0x7) + 1; }
int   SigCrossfadeEnabled(SignatureInfo s)        { return (int)((s.flags0 >> 3) & 0x1); }
int   SigUseAnimatedCrossfade(SignatureInfo s)    { return (int)((s.flags0 >> 4) & 0x1); }
int   SigDistanceDensityMode(SignatureInfo s)     { return (int)((s.flags0 >> 5) & 0x3); }
uint  SigLodShadowMask(SignatureInfo s)           { return (s.flags0 >> 8) & 0xFF; }
uint  SigPercentageFadeMask(SignatureInfo s)      { return (s.flags0 >> 16) & 0xFF; }
int   SigMinShadowLOD(SignatureInfo s)            { return (int)((s.flags0 >> 24) & 0x7); }
int   SigMaxShadowCascade(SignatureInfo s)        { return (int)((s.flags0 >> 27) & 0x3) + 1; }
int   SigMaxShadowCrossfadeCascade(SignatureInfo s) { return (int)((s.flags0 >> 29) & 0x7); }
int   SigShadowCrossfadeCascades(SignatureInfo s) { return (int)(s.flags1 & 0x7); }
uint  SigShadowLodStride(SignatureInfo s)         { return ((s.flags1 >> 3) & 0xF) + 1; }
int   SigImproperShadowFrustumCull(SignatureInfo s)    { return (int)((s.flags1 >> 7) & 0x1); }
float SigImproperShadowFrustumPadding(SignatureInfo s) { return f16tof32((s.flags1 >> 8) & 0xFFFF); }
int   SigUseSceneShadowDistance(SignatureInfo s)       { return (int)((s.flags1 >> 24) & 0x1); }

struct DrawBucket
{
    uint bufferOffset;
    uint instanceCount;
    uint maxSlots;      // overflow guard: max instances this bucket can hold
};

// fade state for animated crossfade (8 bytes packed)
// lodPacked: low 16 bits = currentLOD + 2 (unsigned), high 16 bits = targetLOD + 2 (unsigned)
// offset by +2 so that -2..-1 map to 0..1, avoiding sign issues in bit packing
struct FadeState
{
    int lodPacked;       // packed currentLOD | targetLOD
    float fadeProgress;  // 0.0 -> 1.0
};

struct ProtoCrossfadeState { float cycleProgress; int isBoundary; };

FadeState PackFadeState(int currentLOD, int targetLOD, float fadeProgress)
{
    FadeState s;
    s.lodPacked = ((currentLOD + 2) & 0xFFFF) | (((targetLOD + 2) & 0xFFFF) << 16);
    s.fadeProgress = fadeProgress;
    return s;
}

int GetCurrentLOD(FadeState s) { return (s.lodPacked & 0xFFFF) - 2; }
int GetTargetLOD(FadeState s)  { return (s.lodPacked >> 16) - 2; }



// shared camera uniforms
float3 _CameraPosition;
int _IsOrthographic;
float _ScreenRatioScale; // lodBias / (2 * tan(fov / 2)) in perspective, lodBias / (2 * orthoSize) in ortho


// helper functions - core math

// helper functions - instance data

// pre-computed world-space data for an instance
struct InstanceWorldData
{
    float3 worldCenter;
    float worldRadius;
    float worldSize;
    float distSq;

    // O2W columns and mesh-space half-extents, for the directional bound tests
    float3 c0, c1, c2;
    float3 extents;
};

ByteAddressBuffer _CullMatrices;

// O2W float3x4 in the packing ComputeMatrixForInstance writes, O2W region is first so slot stride is 48B
void LoadInstanceO2W(uint globalIdx, out float3 c0, out float3 c1, out float3 c2, out float3 t)
{
    uint base = globalIdx * 48;
    float4 m0 = asfloat(_CullMatrices.Load4(base));
    float4 m1 = asfloat(_CullMatrices.Load4(base + 16));
    float4 m2 = asfloat(_CullMatrices.Load4(base + 32));
    c0 = m0.xyz;
    c1 = float3(m0.w, m1.xy);
    c2 = float3(m1.zw, m2.x);
    t  = m2.yzw;
}

// columns carry scale, so |column| is that axis' scale and the determinant sign is the flip
InstanceWorldData CalcInstanceWorldDataFromMatrix(uint globalIdx, SignatureInfo sig, out bool isFlipped)
{
    float3 c0, c1, c2, t;
    LoadInstanceO2W(globalIdx, c0, c1, c2, t);

    InstanceWorldData data;
    float maxScale = sqrt(max(max(dot(c0, c0), dot(c1, c1)), dot(c2, c2)));
    data.worldRadius = SigBoundsRadius(sig) * maxScale;
    data.worldSize = SigLodReferenceSize(sig) * maxScale;

    float3 bc = sig.boundsCenter;
    data.worldCenter = c0 * bc.x + c1 * bc.y + c2 * bc.z + t;

    float3 toCamera = data.worldCenter - _CameraPosition;
    data.distSq = dot(toCamera, toCamera);

    data.c0 = c0;
    data.c1 = c1;
    data.c2 = c2;
    data.extents = SigBoundsExtents(sig);

    isFlipped = dot(c0, cross(c1, c2)) < 0.0;
    return data;
}

// max extent of the bound along n, measured from worldCenter. the columns already carry scale, so
// the mesh-space half-extents need no normalisation - exact under non-uniform scale and flips.
// worldRadius is vertex-fitted, so it no longer bounds the box corners. without the min this would cull
// less than the sphere test it replaced
float BoundSupport(InstanceWorldData d, float3 n)
{
    float3 a = float3(dot(n, d.c0), dot(n, d.c1), dot(n, d.c2));
    return min(dot(d.extents, abs(a)), d.worldRadius);
}

InstanceWorldData CalcInstanceWorldDataFromMatrix(uint globalIdx, SignatureInfo sig)
{
    bool unusedFlip;
    return CalcInstanceWorldDataFromMatrix(globalIdx, sig, unusedFlip);
}

// calculate screen ratio with LOD bias applied
float CalcScreenRatio(float worldSize, float distSq)
{
    float ratio = 1e6;
    if (_IsOrthographic)
        ratio = (_ScreenRatioScale > 0.0) ? worldSize * _ScreenRatioScale : 1e6;
    else if (distSq <= 0.0)
        ratio = 1e6;  // at zero distance, guarantee LOD 0
    else
        ratio = worldSize * rsqrt(distSq) * _ScreenRatioScale;
    return ratio;
}

// dynamic density helpers

// for TRSPatchInstances - recomputes densityHash after position change
// must stay in sync with BRGBurstHelpers.StableDensityHash()
float StableDensityHash(float3 position)
{
    int3 ip = (int3)(position * 1024.0);
    uint h = (uint)ip.x * 0x45d9f3bu ^ (uint)ip.y * 0x8e3779b9u ^ (uint)ip.z * 0x9e3769b1u;
    h ^= h >> 16;
    h *= 0x45d9f3bu;
    h ^= h >> 16;
    return (float)(h & 0xFFFFu) / 65535.0;
}

// compute density threshold for a given screen ratio
// mode 1 (screen size): full density above param1, ramps to minFraction at param2 (cull threshold)
//   param2 = last LOD screen size (where the prototype gets culled by LOD/minScreenSize)
// mode 2 (distance):   full density below param1 (startDist), ramps to minFraction over range
//   param2 = 1/(endDist - startDist), pre-computed on CPU
float ComputeDistanceDensity(int mode, float screenRatio, float distSq,
                               float param1, float param2, float minFraction)
{
    float t = 0.0;  // t = 0 keeps full density
    if (mode == 1) // screen size
    {
        // param2 is the LOD/screen cull threshold; ramp ends there so density transition fits the visible range
        // above param1 the saturate lands on 0 by itself
        float range = max(param1 - param2, 1e-5);
        t = saturate((param1 - screenRatio) / range);
    }
    else if (distSq > param1 * param1) // distance, squared early-out inside start radius
    {
        // param2 = 1/(endDist - startDist)
        t = saturate((sqrt(distSq) - param1) * param2);
    }
    return lerp(1.0, minFraction, t);
}

// helper functions - LOD selection

// simple LOD selection - used by fade state tracking and shadow culling
int SelectLOD(float screenRatio, float4 lodScreenSizes0, float4 lodScreenSizes1, int lodCount)
{
    lodCount = clamp(lodCount, 1, MAX_LOD_LEVELS);

    float thresholds[8];
    thresholds[0] = lodScreenSizes0.x;
    thresholds[1] = lodScreenSizes0.y;
    thresholds[2] = lodScreenSizes0.z;
    thresholds[3] = lodScreenSizes0.w;
    thresholds[4] = lodScreenSizes1.x;
    thresholds[5] = lodScreenSizes1.y;
    thresholds[6] = lodScreenSizes1.z;
    thresholds[7] = lodScreenSizes1.w;

    int lastLod = max(0, lodCount - 1);
    float cullThreshold = (lastLod < 8) ? thresholds[lastLod] : 0.0;

    int result = lastLod;
    if (screenRatio < cullThreshold)
        result = -1;
    else
    {
        for (int lod = 0; lod < lodCount - 1 && lod < 8; lod++)
        {
            if (screenRatio >= thresholds[lod])
            {
                result = lod;
                break;
            }
        }
    }
    return result;
}

#endif // BRG_COMMON_INCLUDED
