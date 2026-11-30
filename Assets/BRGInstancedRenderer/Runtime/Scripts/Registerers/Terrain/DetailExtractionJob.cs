// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace BRGInstancedRenderer
{
    internal struct DetailRandom
    {
        private uint x, y, z, w;

        public DetailRandom(uint seed)
        {
            x = seed;
            y = unchecked(1812433253u * x + 1u);
            z = unchecked(1812433253u * y + 1u);
            w = unchecked(1812433253u * z + 1u);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float NextFloat()
        {
            uint t = x ^ (x << 11);
            x = y;
            y = z;
            z = w;
            w = w ^ (w >> 19) ^ t ^ (t >> 8);
            return (w & 0x7fffffu) * math.asfloat(0x34000001u);
        }
    }

    // heightmap sampling context
    internal readonly struct HeightmapContext
    {
        public readonly NativeArray<ushort> heightmap;
        public readonly int resolution, regionX, regionZ, regionW, regionH;
        public readonly float terrainSizeY;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public HeightmapContext(NativeArray<ushort> heightmap, int resolution,
            int regionX, int regionZ, int regionW, int regionH, float terrainSizeY)
        {
            this.heightmap = heightmap;
            this.resolution = resolution;
            this.regionX = regionX;
            this.regionZ = regionZ;
            this.regionW = regionW;
            this.regionH = regionH;
            this.terrainSizeY = terrainSizeY;
        }
    }

    // per-patch extraction constants
    internal readonly struct CellContext
    {
        public readonly HeightmapContext hm;
        public readonly float3 terrainPosition;
        public readonly float terrainSizeX;
        public readonly float terrainSizeZ;
        public readonly float cellSizeX;
        public readonly float cellSizeZ;
        public readonly float normalScaleX;
        public readonly float normalScaleZ;

        public readonly int detailResolution;
        public readonly int detailResPerPatch;
        public readonly bool legacyDistribution;

        // holes
        public readonly NativeBitArray holes;
        public readonly int holeRegionX, holeRegionZ;
        public readonly int holeRegionW, holeRegionH;
        public readonly int holesResolution;
        public readonly bool hasHoles;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public CellContext(
            in HeightmapContext hm,
            float3 terrainPosition, float3 terrainSize,
            float cellSizeX, float cellSizeZ,
            int detailResolution, int detailResPerPatch, bool legacyDistribution,
            NativeBitArray holes,
            int holeRegionX, int holeRegionZ,
            int holeRegionW, int holeRegionH,
            int holesResolution, bool hasHoles)
        {
            this.hm = hm;
            this.terrainPosition = terrainPosition;
            this.terrainSizeX = terrainSize.x;
            this.terrainSizeZ = terrainSize.z;
            this.cellSizeX = cellSizeX;
            this.cellSizeZ = cellSizeZ;
            this.normalScaleX = terrainSize.x / (hm.resolution - 1);
            this.normalScaleZ = terrainSize.z / (hm.resolution - 1);
            this.detailResolution = detailResolution;
            this.detailResPerPatch = detailResPerPatch;
            this.legacyDistribution = legacyDistribution;
            this.holes = holes;
            this.holeRegionX = holeRegionX;
            this.holeRegionZ = holeRegionZ;
            this.holeRegionW = holeRegionW;
            this.holeRegionH = holeRegionH;
            this.holesResolution = holesResolution;
            this.hasHoles = hasHoles;
        }
    }

    // shared helpers for detail extraction
    [BurstCompile(FloatMode = FloatMode.Strict)]
    public static class DetailExtractionHelpers
    {
        // returns world-space height relative to terrain origin at normalized coords [0,1]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float SampleHeight(in HeightmapContext ctx, float normX, float normZ)
            => SampleHeightTriangle(in ctx, normX, normZ, ctx.terrainSizeY / 32766f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float3 ComputeNormal(in HeightmapContext ctx, float normX, float normZ,
            float normalScaleX, float normalScaleZ)
        {
            float hx = normX * (ctx.resolution - 1);
            float hz = normZ * (ctx.resolution - 1);
            int ix = (int)hx;
            int iz = (int)hz;
            float fx = hx - ix;
            float fz = hz - iz;
            float heightScale = ctx.terrainSizeY / 32766f;
            float3 n00 = SampleSobelNormal(in ctx, ix, iz, heightScale, normalScaleX, normalScaleZ);
            float3 n10 = SampleSobelNormal(in ctx, ix + 1, iz, heightScale, normalScaleX, normalScaleZ);
            float3 n01 = SampleSobelNormal(in ctx, ix, iz + 1, heightScale, normalScaleX, normalScaleZ);
            float3 n11 = SampleSobelNormal(in ctx, ix + 1, iz + 1, heightScale, normalScaleX, normalScaleZ);
            float3 normal = (n00 * (1f - fx) + n10 * fx) * (1f - fz)
                          + (n01 * (1f - fx) + n11 * fx) * fz;
            float lengthSq = normal.x * normal.x + normal.y * normal.y + normal.z * normal.z;
            return normal * (1f / math.sqrt(lengthSq));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float SampleHeightNormalized(in HeightmapContext ctx, float normX, float normZ)
            => SampleHeightTriangle(in ctx, normX, normZ, 1f / 32766f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float SampleHeightTriangle(in HeightmapContext ctx, float normX, float normZ, float heightScale)
        {
            float hx = normX * (ctx.resolution - 1);
            float hz = normZ * (ctx.resolution - 1);

            int ix = (int)hx;
            int iz = (int)hz;
            float fx = hx - ix;
            float fz = hz - iz;

            float h00 = ReadHeight(in ctx, ix, iz) * heightScale;
            float h11 = ReadHeight(in ctx, ix + 1, iz + 1) * heightScale;
            if (fx > fz)
            {
                float h10 = ReadHeight(in ctx, ix + 1, iz) * heightScale;
                return (h11 - h10) * fz + ((h10 - h00) * fx + h00);
            }
            float h01 = ReadHeight(in ctx, ix, iz + 1) * heightScale;
            return ((h11 - h01) * fx + h00) + (h01 - h00) * fz;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReadHeight(in HeightmapContext ctx, int x, int z)
        {
            x = math.clamp(x, 0, ctx.resolution - 1);
            z = math.clamp(z, 0, ctx.resolution - 1);
            x = math.clamp(x - ctx.regionX, 0, ctx.regionW - 1);
            z = math.clamp(z - ctx.regionZ, 0, ctx.regionH - 1);
            return ctx.heightmap[z * ctx.regionW + x];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float SampleSobelHeight(in HeightmapContext ctx, int x, int z, float heightScale)
        {
            if ((uint)x < (uint)ctx.resolution && (uint)z < (uint)ctx.resolution)
                return ReadHeight(in ctx, x, z) * heightScale;

            int insideX = x < 0 ? 1 : x >= ctx.resolution ? ctx.resolution - 2 : x;
            int insideZ = z < 0 ? 1 : z >= ctx.resolution ? ctx.resolution - 2 : z;
            float edge = ReadHeight(in ctx, x, z);
            return (edge + edge - ReadHeight(in ctx, insideX, insideZ)) * heightScale;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float3 SampleSobelNormal(in HeightmapContext ctx, int x, int z, float heightScale,
            float spacingX, float spacingZ)
        {
            float h00 = SampleSobelHeight(in ctx, x - 1, z - 1, heightScale);
            float h10 = SampleSobelHeight(in ctx, x, z - 1, heightScale);
            float h20 = SampleSobelHeight(in ctx, x + 1, z - 1, heightScale);
            float h01 = SampleSobelHeight(in ctx, x - 1, z, heightScale);
            float h21 = SampleSobelHeight(in ctx, x + 1, z, heightScale);
            float h02 = SampleSobelHeight(in ctx, x - 1, z + 1, heightScale);
            float h12 = SampleSobelHeight(in ctx, x, z + 1, heightScale);
            float h22 = SampleSobelHeight(in ctx, x + 1, z + 1, heightScale);
            float gx = -h00 - (h01 + h01) - h02 + h20 + (h21 + h21) + h22;
            float gz = -h00 - (h10 + h10) - h20 + h02 + (h12 + h12) + h22;
            float nx = -(gx / spacingX);
            float nz = -(gz / spacingZ);
            float invLength = 1f / math.sqrt((nx * nx + 64f) + nz * nz);
            return new float3(nx * invLength, 8f * invLength, nz * invLength);
        }

        // burst-compatible equivalent of Quaternion.FromToRotation
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static quaternion FromToRotation(float3 from, float3 to)
        {
            float d = (from.y * to.y + from.x * to.x) + from.z * to.z;
            if (d > 1.0 - (double)0.000001f) return quaternion.identity;
            float3x3 matrix;
            if (d < -1.0 + (double)0.000001f)
            {
                float3 left = new float3(0f, from.z, -from.y);
                if ((left.y * left.y + left.x * left.x) + left.z * left.z < 0.000001f)
                    left = new float3(-from.z, 0f, from.x);
                left *= 1f / math.sqrt((left.y * left.y + left.x * left.x) + left.z * left.z);
                float3 up = math.cross(left, from);
                matrix = new float3x3(
                    -from * from.x + up * up.x - left * left.x,
                    -from * from.y + up * up.y - left * left.y,
                    -from * from.z + up * up.z - left * left.z);
            }
            else
            {
                float3 c = math.cross(from, to);
                float h = (1f - d) / ((c.y * c.y + c.x * c.x) + c.z * c.z);
                float hx = c.x * h;
                float hz = c.z * h;
                float xy = c.y * hx;
                float xz = c.z * hx;
                float yz = c.y * hz;
                matrix = new float3x3(
                    new float3(c.x * hx + d, c.z + xy, xz - c.y),
                    new float3(xy - c.z, (c.y * h) * c.y + d, c.x + yz),
                    new float3(c.y + xz, yz - c.x, c.z * hz + d));
            }

            float trace = (matrix.c1.y + matrix.c0.x) + matrix.c2.z;
            float4 q;
            if (trace > 0f)
            {
                float root = math.sqrt(trace + 1f);
                float factor = 0.5f / root;
                q = new float4((matrix.c1.z - matrix.c2.y) * factor,
                    (matrix.c2.x - matrix.c0.z) * factor,
                    (matrix.c0.y - matrix.c1.x) * factor, root * 0.5f);
            }
            else
            {
                int i = matrix.c1.y > matrix.c0.x ? 1 : 0;
                if (matrix.c2.z > matrix[i][i]) i = 2;
                int j = (i + 1) % 3;
                int k = (j + 1) % 3;
                float root = math.sqrt(((matrix[i][i] - matrix[j][j]) - matrix[k][k]) + 1f);
                float factor = 0.5f / root;
                q = default;
                q[i] = root * 0.5f;
                q.w = (matrix[j][k] - matrix[k][j]) * factor;
                q[j] = (matrix[i][j] + matrix[j][i]) * factor;
                q[k] = (matrix[i][k] + matrix[k][i]) * factor;
            }
            float length = math.sqrt(((q.x * q.x + q.y * q.y) + q.z * q.z) + q.w * q.w);
            return new quaternion(q / length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint Hash(uint x)
        {
            x ^= x >> 16;
            x *= 0x7feb352d;
            x ^= x >> 15;
            x *= 0x846ca68b;
            x ^= x >> 16;
            return x;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float Hash01(uint seed)
        {
            return (Hash(seed) & 0x00ffffff) / 16777216f;
        }

        private static readonly byte[] s_DensityDither =
        {
            1, 49, 13, 61, 4, 52, 16, 64,
            33, 17, 45, 29, 36, 20, 48, 32,
            9, 57, 5, 53, 12, 60, 8, 56,
            41, 25, 37, 21, 44, 28, 40, 24,
            3, 51, 15, 63, 2, 50, 14, 62,
            35, 19, 47, 31, 34, 18, 46, 30,
            11, 59, 7, 55, 10, 58, 6, 54,
            43, 27, 39, 23, 42, 26, 38, 22,
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ComputeInstanceCount(int rawCount, float density, int localX, int localZ)
        {
            float threshold = (s_DensityDither[(localX & 7) * 8 + (localZ & 7)] - 0.5f) * (1f / 64f);
            return (int)(rawCount * density + threshold);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float RoundCoverage(float value)
            => math.round(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ComputeCoverageCount(ref DetailRandom random, float density,
            float cellSizeX, float cellSizeZ, int localX, int localZ)
        {
            if (density <= 0f) return 0;
            float jitterX = (random.NextFloat() - 0.5f) * math.min(density, 1f) / cellSizeX;
            float jitterZ = (random.NextFloat() - 0.5f) * math.min(density, 1f) / cellSizeZ;
            float stepX = 1f / math.abs((density - math.clamp(jitterX, -0.5f, 0.5f)) + 0.000001f);
            float stepZ = 1f / math.abs((density - math.clamp(jitterZ, -0.5f, 0.5f)) + 0.000001f);
            int countX = (int)(RoundCoverage((localX + 1) * cellSizeX / stepX)
                - RoundCoverage(localX * cellSizeX / stepX));
            int countZ = (int)(RoundCoverage((localZ + 1) * cellSizeZ / stepZ)
                - RoundCoverage(localZ * cellSizeZ / stepZ));
            return countX * countZ;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint ComputeCellSeed(int globalX, int globalZ, int detailResolution,
            int samplesPerPatch, int seed)
        {
            int patchX = globalX / samplesPerPatch;
            int patchZ = globalZ / samplesPerPatch;
            int localX = globalX - patchX * samplesPerPatch;
            int localZ = globalZ - patchZ * samplesPerPatch;
            int patchIndex = patchX * (detailResolution / samplesPerPatch) + patchZ;
            return unchecked((uint)(seed + 1013 * patchIndex + localZ * samplesPerPatch + localX));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static quaternion ComputeAlignedRotation(float yaw, float3 terrainNormal, float alignToGround)
        {
            math.sincos(yaw * 0.5f, out float sine, out float cosine);
            if (alignToGround == 0f)
                return new quaternion(0f, sine, 0f, cosine);

            float length = math.sqrt((terrainNormal.x * terrainNormal.x + terrainNormal.y * terrainNormal.y)
                                    + terrainNormal.z * terrainNormal.z);
            float normalCosine = terrainNormal.y / length;
            float3 normal;
            if (length < 0.00001f || normalCosine > 0.99999f)
                normal = terrainNormal * alignToGround + math.up() * (1f - alignToGround);
            else
            {
                float axisLength = math.sqrt(terrainNormal.z * terrainNormal.z + terrainNormal.x * terrainNormal.x);
                float axisX = terrainNormal.z / axisLength;
                float axisZ = -terrainNormal.x / axisLength;
                float angle = math.acos(normalCosine) * alignToGround;
                math.sincos(angle, out float tiltSine, out float tiltCosine);
                float magnitude = (1f - alignToGround) + length * alignToGround;
                normal = new float3(-axisZ * tiltSine, tiltCosine, axisX * tiltSine) * magnitude;
            }
            float4 tilt = FromToRotation(math.up(), normal).value;
            return new quaternion(cosine * tilt.x - sine * tilt.z,
                cosine * tilt.y + sine * tilt.w,
                cosine * tilt.z + sine * tilt.x,
                cosine * tilt.w - sine * tilt.y);
        }

        // r2 sequence
        public const float R2_ALPHA_X = 0.754877627f;
        public const float R2_ALPHA_Z = 0.569840252f;
        public const float R2_X0 = 0.009755135f;
        public const float R2_Y0 = 0.6396805f;

        // base R2 cell-relative position (rx, rz in [0, 1))
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ComputeR2CellPosition(
            int globalX, int globalZ, int iLocal,
            int detailResolution, int detailResPerPatch,
            int effectiveSeed,
            out float rx, out float rz)
            => ComputeR2CellPosition(globalX, globalZ, iLocal,
                detailResolution, detailResPerPatch, effectiveSeed, 0, out rx, out rz);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ComputeR2CellPosition(
            int globalX, int globalZ, int iLocal,
            int detailResolution, int detailResPerPatch,
            int effectiveSeed, int rowOffset,
            out float rx, out float rz)
        {
            int rpp = detailResPerPatch;
            int patchX = globalX / rpp;
            int patchY = globalZ / rpp;
            int localCellX = globalX - patchX * rpp;
            int localCellZ = globalZ - patchY * rpp;
            int patchCount = detailResolution / rpp;
            int linearPatch = patchX * patchCount + patchY;
            uint cellSeed = unchecked((uint)(effectiveSeed + linearPatch * 1013 + localCellZ * rpp + localCellX));
            int n = (int)(cellSeed % 4095u) + 255 * (localCellZ + rowOffset) + iLocal + 2;

            rx = math.frac(0.5f + n * R2_ALPHA_X);
            rz = math.frac(0.5f + n * R2_ALPHA_Z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool HoleRectangle(in CellContext ctx, float minX, float minZ, float maxX, float maxZ)
        {
            int startX = math.clamp((int)math.floor(math.saturate(minX) * ctx.holesResolution)
                - ctx.holeRegionX, 0, ctx.holeRegionW);
            int startZ = math.clamp((int)math.floor(math.saturate(minZ) * ctx.holesResolution)
                - ctx.holeRegionZ, 0, ctx.holeRegionH);
            int endX = math.clamp((int)math.ceil(math.saturate(maxX) * ctx.holesResolution)
                - ctx.holeRegionX, 0, ctx.holeRegionW);
            int endZ = math.clamp((int)math.ceil(math.saturate(maxZ) * ctx.holesResolution)
                - ctx.holeRegionZ, 0, ctx.holeRegionH);
            int width = endX - startX;
            if (width <= 0) return false;
            for (int z = startZ; z < endZ; z++)
                if (!ctx.holes.TestAll(z * ctx.holeRegionW + startX, width)) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool OverlapsHole(in CellContext ctx, float x, float z, float radiusX, float radiusZ)
        {
            if (HoleRectangle(in ctx, x - radiusX, z - radiusZ, x + radiusX, z + radiusZ)) return true;

            // native all-hole tiles include contact at internal upper boundaries
            int resolution = ctx.holesResolution;
            float maxX = math.min(x + radiusX, 1f) * resolution;
            float maxZ = math.min(z + radiusZ, 1f) * resolution;
            int endX = (int)maxX;
            int endZ = (int)maxZ;
            bool boundaryX = endX > 0 && endX < resolution && (endX & 15) == 0 && maxX == endX;
            bool boundaryZ = endZ > 0 && endZ < resolution && (endZ & 15) == 0 && maxZ == endZ;
            if (!boundaryX && !boundaryZ) return false;

            float diameter = math.max(radiusX, radiusZ) * 2f;
            int lod = math.max(0, (int)math.ceil(math.log2(diameter / (16f / resolution))));
            int rootMask = (1 << math.min(lod, 30)) - 1;
            int tileX = endX >> 4;
            int tileZ = endZ >> 4;
            boundaryX &= (tileX & rootMask) != 0;
            boundaryZ &= (tileZ & rootMask) != 0;
            if (!boundaryX && !boundaryZ) return false;

            int startTileX = (int)math.floor(math.max(x - radiusX, 0f) * resolution) >> 4;
            int startTileZ = (int)math.floor(math.max(z - radiusZ, 0f) * resolution) >> 4;
            int endTileX = (int)math.ceil(maxX / 16f);
            int endTileZ = (int)math.ceil(maxZ / 16f);
            if (boundaryX)
                for (int j = startTileZ; j < endTileZ + (boundaryZ ? 1 : 0); j++)
                    if (IsAllHoleTile(in ctx, tileX, j)) return true;
            if (boundaryZ)
                for (int i = startTileX; i < endTileX; i++)
                    if (IsAllHoleTile(in ctx, i, tileZ)) return true;
            return false;
        }

        private static bool IsAllHoleTile(in CellContext ctx, int tileX, int tileZ)
        {
            int startX = tileX * 16 - ctx.holeRegionX;
            int startZ = tileZ * 16 - ctx.holeRegionZ;
            if (startX < 0 || startZ < 0 || startX > ctx.holeRegionW - 16 || startZ > ctx.holeRegionH - 16)
                return false;
            for (int z = startZ; z < startZ + 16; z++)
                if (!ctx.holes.TestNone(z * ctx.holeRegionW + startX, 16)) return false;
            return true;
        }

        internal static bool PatchHasHoles(in CellContext ctx, in DetailLayerConfig config, int patchX, int patchZ)
        {
            if (!ctx.hasHoles) return false;
            int patchCount = ctx.detailResolution / ctx.detailResPerPatch;
            float radiusX = config.holeRadius / ctx.terrainSizeX * config.maxWidth;
            float radiusZ = config.holeRadius / ctx.terrainSizeZ * config.maxWidth;
            float minX = patchX / (float)patchCount - radiusX;
            float minZ = patchZ / (float)patchCount - radiusZ;
            float sizeX = 1f / patchCount + 2f * radiusX;
            float sizeZ = 1f / patchCount + 2f * radiusZ;
            float baseTileSize = 16f / ctx.holesResolution;
            int lod = math.max(0, (int)math.ceil(math.log2(math.max(sizeX, sizeZ) / baseTileSize)));
            float tileSize = (1 << math.min(lod, 30)) * baseTileSize;
            return HoleRectangle(in ctx, math.floor(minX / tileSize) * tileSize,
                math.floor(minZ / tileSize) * tileSize,
                math.ceil((minX + sizeX) / tileSize) * tileSize,
                math.ceil((minZ + sizeZ) / tileSize) * tileSize);
        }

        // shared per-instance body; returns false if skipped
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool EmitInstance(
            in CellContext ctx,
            int globalX, int globalZ,
            int iLocal,
            int instancesPerCell,
            in DetailLayerConfig config,
            ref DetailRandom random,
            bool checkHoles,
            bool writeInstance,
            ref NativeList<InstanceData> instances,
            ref float3 boundsMin, ref float3 boundsMax, ref bool hasBounds)
        {
            float rx = random.NextFloat();
            float rz = random.NextFloat();
            if (!ctx.legacyDistribution)
            {
                if (config.useInstancing)
                {
                    ComputeR2CellPosition(globalX, globalZ, iLocal,
                        ctx.detailResolution, ctx.detailResPerPatch,
                        config.effectiveSeed, config.rowOffset, out float baseX, out float baseZ);
                    float rootCount = math.sqrt(instancesPerCell);
                    rx = math.frac(baseX - ((rx - 0.5f) / rootCount) * config.positionJitter);
                    rz = math.frac(baseZ - ((rz - 0.5f) / rootCount) * config.positionJitter);
                }
                else
                {
                    uint seed = ComputeCellSeed(globalX, globalZ, ctx.detailResolution,
                        ctx.detailResPerPatch, config.effectiveSeed);
                    int n = (int)(seed % 1000u) + 255 * config.rowOffset + iLocal + 2;
                    float baseX = math.frac(0.5f + n * R2_ALPHA_X);
                    float baseZ = math.frac(0.5f + n * R2_ALPHA_Z);
                    rx = baseX + (rx - baseX) * config.positionJitter;
                    rz = baseZ + (rz - baseZ) * config.positionJitter;
                }
            }

            int rpp = ctx.detailResPerPatch;
            int patchX = globalX / rpp;
            int patchZ = globalZ / rpp;
            int patchCount = ctx.detailResolution / rpp;
            float cellX = ((globalX - patchX * rpp) / (float)rpp + patchX) / patchCount;
            float cellZ = ((globalZ - patchZ * rpp) / (float)rpp + patchZ) / patchCount;
            float normX = rx * (1f / ctx.detailResolution) + cellX;
            float normZ = rz * (1f / ctx.detailResolution) + cellZ;
            if (config.useInstancing)
            {
                normX = math.frac(normX);
                normZ = math.frac(normZ);
            }
            bool billboard = !config.useInstancing && config.renderMode == 0;
            float yaw = billboard ? 0f : (random.NextFloat() * math.PI) * 2f;
            float localX = normX * ctx.terrainSizeX;
            float localZ = normZ * ctx.terrainSizeZ;
            float noiseVal = PerlinPort.PerlinNoise(
                localX * config.noiseSpread, localZ * config.noiseSpread);
            float scaleXZ = (1f - noiseVal) * config.minWidth + noiseVal * config.maxWidth;
            if (checkHoles && OverlapsHole(in ctx, normX, normZ,
                    math.max(config.holeRadius / ctx.terrainSizeX * scaleXZ, 0.000001f),
                    math.max(config.holeRadius / ctx.terrainSizeZ * scaleXZ, 0.000001f)))
                return false;

            if (!writeInstance) return true;

            float worldX = ctx.terrainPosition.x + localX;
            float worldZ = ctx.terrainPosition.z + localZ;
            float worldY = SampleHeight(in ctx.hm, normX, normZ) + ctx.terrainPosition.y;
            float scaleY = (1f - noiseVal) * config.minHeight + noiseVal * config.maxHeight;

            float3 worldPos = new float3(worldX, worldY, worldZ);

            // rotation with optional terrain alignment
            float3 terrainNormal = default;
            float alignToGround = billboard ? 0f : config.alignToGround;
            if (alignToGround != 0f)
                terrainNormal = ComputeNormal(in ctx.hm, normX, normZ, ctx.normalScaleX, ctx.normalScaleZ);
            quaternion rotation = ComputeAlignedRotation(yaw, terrainNormal, alignToGround);

            instances.Add(new InstanceData
            {
                position = worldPos,
                rotation = rotation,
                scale = new float3(scaleXZ, scaleY, scaleXZ),
                signatureIndex = config.globalProtoIndex,
            });

            // track bounds
            if (!hasBounds)
            {
                boundsMin = worldPos;
                boundsMax = worldPos;
                hasBounds = true;
            }
            else
            {
                boundsMin = math.min(boundsMin, worldPos);
                boundsMax = math.max(boundsMax, worldPos);
            }

            return true;
        }

        internal static void ExtractPatch(in CellContext ctx, int patchX, int patchZ,
            int startX, int startZ, int endX, int endZ, bool coverage,
            NativeArray<byte> detailLayers, NativeArray<DetailLayerConfig> layerConfigs,
            NativeArray<byte> patchLayerOrder, int orderStart, int orderEnd,
            ref NativeList<InstanceData> instances, ref float3 boundsMin, ref float3 boundsMax, ref bool hasBounds)
        {
            int rpp = ctx.detailResPerPatch;
            int patchStartX = patchX * rpp;
            int patchStartZ = patchZ * rpp;
            int layerStride = ctx.detailResolution * ctx.detailResolution;
            int instancedRows = 0;
            int3 combinedLayers = 0;
            int3 combinedVertices = 0;

            for (int entry = orderStart; entry < orderEnd; entry++)
            {
                int layer = patchLayerOrder[entry];
                var config = layerConfigs[layer];
                if (!config.nativeEligible && !config.useLod0Placement) continue;

                bool instanced = config.useInstancing;
                bool combined = !instanced && config.nativeEligible;
                int mode = config.renderMode;
                if (!instanced && (uint)mode > 2u) continue;
                int ordinal = entry - orderStart;
                config.effectiveSeed = config.noiseSeed != 0 ? config.noiseSeed : ordinal * rpp * rpp;
                config.rowOffset = instanced ? instancedRows : combinedLayers[mode];
                if (instanced)
                {
                    if (config.nativeEligible && !ctx.legacyDistribution) instancedRows += rpp;
                    if (config.globalProtoIndex < 0 || config.effectiveDensity <= 0f) continue;
                }

                bool checkHoles = PatchHasHoles(in ctx, in config, patchX, patchZ);
                bool truncated = false;
                int cellStartX = instanced ? math.max(startX, patchStartX) : patchStartX;
                int cellStartZ = instanced ? math.max(startZ, patchStartZ) : patchStartZ;
                int cellEndX = instanced ? math.min(endX, patchStartX + rpp) : patchStartX + rpp;
                int cellEndZ = instanced ? math.min(endZ, patchStartZ + rpp) : patchStartZ + rpp;
                int layerBase = layer * layerStride;

                // combined layers share a vertex budget, including instances outside the requested region
                for (int z = cellStartZ; z < cellEndZ && !truncated; z++)
                    for (int x = cellStartX; x < cellEndX && !truncated; x++)
                    {
                        int rawCount = detailLayers[layerBase + z * ctx.detailResolution + x];
                        if (rawCount == 0) continue;
                        if (combined && combinedVertices[mode] + config.vertexCount > 65536)
                        {
                            truncated = true;
                            break;
                        }

                        var random = new DetailRandom(ComputeCellSeed(x, z, ctx.detailResolution, rpp, config.effectiveSeed));
                        int localX = x - patchStartX;
                        int localZ = z - patchStartZ;
                        int count = coverage
                            ? ComputeCoverageCount(ref random, config.coverageDensity, ctx.cellSizeX, ctx.cellSizeZ, localX, localZ)
                            : ComputeInstanceCount(rawCount, config.effectiveDensity, localX, localZ);
                        if (combined && !checkHoles)
                            count = math.min(count, (65536 - combinedVertices[mode]) / config.vertexCount);

                        float ratio = rawCount / 255f;
                        float acceptance = ratio * ratio;
                        bool writeInstance = config.globalProtoIndex >= 0
                            && x >= startX && x < endX && z >= startZ && z < endZ;
                        for (int i = 0; i < count; i++)
                        {
                            if (coverage && random.NextFloat() > acceptance) continue;
                            if (!EmitInstance(in ctx, x, z, i, count, in config, ref random, checkHoles, writeInstance,
                                    ref instances, ref boundsMin, ref boundsMax, ref hasBounds))
                                continue;
                            if (combined)
                            {
                                combinedVertices[mode] += config.vertexCount;
                                if (checkHoles && combinedVertices[mode] + config.vertexCount > 65536)
                                {
                                    truncated = true;
                                    break;
                                }
                            }
                        }
                    }

                if (combined && !truncated && !ctx.legacyDistribution)
                    combinedLayers[mode]++;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteBounds(NativeArray<float> boundsMinMax, float3 boundsMin, float3 boundsMax, bool hasBounds)
        {
            if (hasBounds)
            {
                boundsMinMax[0] = boundsMin.x;
                boundsMinMax[1] = boundsMin.y;
                boundsMinMax[2] = boundsMin.z;
                boundsMinMax[3] = boundsMax.x;
                boundsMinMax[4] = boundsMax.y;
                boundsMinMax[5] = boundsMax.z;
            }
            else
            {
                for (int j = 0; j < 6; j++)
                    boundsMinMax[j] = 0;
            }
        }

        // builds the target chunk bit array for streaming: sets bit for each chunk within load distance of any camera
        [BurstCompile]
        internal static void BuildTargetChunkBits(
            ref NativeBitArray targetBits,
            ref NativeList<int2> targetList,
            in NativeArray<float3> cameraPositions,
            int camCount,
            int chunksPerAxis,
            float detailDistance,
            float terrainPosX, float terrainPosZ,
            float detailChunkSize, float detailChunkSizeZ,
            float patchWorldSize, float patchWorldSizeZ,
            int patchesPerDetailChunk, int patchCount)
        {
            int totalChunks = chunksPerAxis * chunksPerAxis;
            targetBits.SetBits(0, false, totalChunks);
            targetList.Clear();

            float loadDistanceSq = detailDistance * detailDistance;

            for (int c = 0; c < camCount; c++)
            {
                float3 camPos = cameraPositions[c];
                int minCX = math.max(0, (int)math.ceil((camPos.x - detailDistance - terrainPosX) / detailChunkSize) - 1);
                int maxCX = math.min(chunksPerAxis - 1, (int)math.ceil((camPos.x + detailDistance - terrainPosX) / detailChunkSize));
                int minCY = math.max(0, (int)math.ceil((camPos.z - detailDistance - terrainPosZ) / detailChunkSizeZ) - 1);
                int maxCY = math.min(chunksPerAxis - 1, (int)math.ceil((camPos.z + detailDistance - terrainPosZ) / detailChunkSizeZ));

                for (int cy = minCY; cy <= maxCY; cy++)
                {
                    int rowBase = cy * chunksPerAxis;
                    for (int cx = minCX; cx <= maxCX; cx++)
                    {
                        if (targetBits.IsSet(rowBase + cx)) continue;

                        // inline ChunkEdgeDistanceSq
                        int startX = cx * patchesPerDetailChunk;
                        int startZ = cy * patchesPerDetailChunk;
                        int endX = math.min(startX + patchesPerDetailChunk, patchCount);
                        int endZ = math.min(startZ + patchesPerDetailChunk, patchCount);
                        float minX = terrainPosX + startX * patchWorldSize;
                        float minZ = terrainPosZ + startZ * patchWorldSizeZ;
                        float maxX = terrainPosX + endX * patchWorldSize;
                        float maxZ = terrainPosZ + endZ * patchWorldSizeZ;
                        float dx = math.clamp(camPos.x, minX, maxX) - camPos.x;
                        float dz = math.clamp(camPos.z, minZ, maxZ) - camPos.z;

                        if (dx * dx + dz * dz <= loadDistanceSq)
                        {
                            targetBits.Set(rowBase + cx, true);
                            targetList.Add(new int2(cx, cy));
                        }
                    }
                }
            }
        }
    }

    // per-layer config for the extraction job, packed into a NativeArray
    internal struct DetailLayerConfig
    {
        public int globalProtoIndex;
        public int terrainLayerIndex;
        public float effectiveDensity;
        public float coverageDensity;
        public float holeRadius;
        public bool useInstancing;
        public bool nativeEligible;
        public bool useLod0Placement;
        public int renderMode;
        public int vertexCount;
        public float minWidth, maxWidth;
        public float minHeight, maxHeight;
        public float alignToGround;
        public float noiseSpread;
        public int noiseSeed;
        public int effectiveSeed;
        public int rowOffset;
        public float positionJitter;
    }

    // instanceCount mode: rawCount = literal instance count
    [BurstCompile(OptimizeFor = OptimizeFor.Performance, FloatMode = FloatMode.Strict)]
    internal struct DetailExtractionJobInstanceCount : IJob
    {
        // terrain heightmap
        [ReadOnly] public NativeArray<ushort> heightmap;
        public int heightmapRegionX, heightmapRegionZ;
        public int heightmapRegionW, heightmapRegionH;
        public int heightmapResolution;

        // detail layers (all terrain layers, full resolution)
        [ReadOnly] public NativeArray<byte> detailLayers;
        public int layerCount;

        // holes
        [ReadOnly] public NativeBitArray holes;
        public int holeRegionX, holeRegionZ;
        public int holeRegionW, holeRegionH;
        public int holesResolution;
        public bool hasHoles;

        // per-layer prototype configuration
        [ReadOnly] public NativeArray<DetailLayerConfig> layerConfigs;
        [ReadOnly] public NativeArray<byte> patchLayerOrder;
        [ReadOnly] public NativeArray<int> patchOrderStarts;

        // terrain parameters
        public float3 terrainPosition;
        public float3 terrainSize;
        public int detailResolution;
        public int detailResPerPatch;
        public bool legacyDistribution;
        public int cellsPerAxis;
        public int patchStartX, patchStartZ;
        public float cellSizeX, cellSizeZ;

        // output
        public NativeList<InstanceData> instances;

        // bounds output: [0]=minX, [1]=minY, [2]=minZ, [3]=maxX, [4]=maxY, [5]=maxZ
        public NativeArray<float> boundsMinMax;

        public void Execute()
        {
            var hm = new HeightmapContext(heightmap, heightmapResolution,
                heightmapRegionX, heightmapRegionZ, heightmapRegionW, heightmapRegionH, terrainSize.y);
            var ctx = new CellContext(in hm, terrainPosition, terrainSize,
                cellSizeX, cellSizeZ, detailResolution, detailResPerPatch, legacyDistribution, holes,
                holeRegionX, holeRegionZ, holeRegionW, holeRegionH,
                holesResolution, hasHoles);

            int patchCount = detailResolution / detailResPerPatch;
            int startX = math.max(0, patchStartX);
            int startZ = math.max(0, patchStartZ);
            int endX = math.min(patchStartX + cellsPerAxis, detailResolution);
            int endZ = math.min(patchStartZ + cellsPerAxis, detailResolution);
            float3 boundsMin = new float3(float.MaxValue);
            float3 boundsMax = new float3(float.MinValue);
            bool hasBounds = false;

            for (int patchZ = startZ / detailResPerPatch; patchZ * detailResPerPatch < endZ; patchZ++)
                for (int patchX = startX / detailResPerPatch; patchX * detailResPerPatch < endX; patchX++)
                {
                    int patch = patchZ * patchCount + patchX;
                    DetailExtractionHelpers.ExtractPatch(in ctx, patchX, patchZ, startX, startZ, endX, endZ, false,
                        detailLayers, layerConfigs, patchLayerOrder, patchOrderStarts[patch], patchOrderStarts[patch + 1],
                        ref instances, ref boundsMin, ref boundsMax, ref hasBounds);
                }

            DetailExtractionHelpers.WriteBounds(boundsMinMax, boundsMin, boundsMax, hasBounds);
        }
    }

    // coverage mode: rawCount represents coverage, converted to instances
    [BurstCompile(OptimizeFor = OptimizeFor.Performance, FloatMode = FloatMode.Strict)]
    internal struct DetailExtractionJobCoverage : IJob
    {
        // terrain heightmap
        [ReadOnly] public NativeArray<ushort> heightmap;
        public int heightmapRegionX, heightmapRegionZ;
        public int heightmapRegionW, heightmapRegionH;
        public int heightmapResolution;

        // detail layers (all terrain layers, full resolution)
        [ReadOnly] public NativeArray<byte> detailLayers;
        public int layerCount;

        // holes
        [ReadOnly] public NativeBitArray holes;
        public int holeRegionX, holeRegionZ;
        public int holeRegionW, holeRegionH;
        public int holesResolution;
        public bool hasHoles;

        // per-layer prototype configuration
        [ReadOnly] public NativeArray<DetailLayerConfig> layerConfigs;
        [ReadOnly] public NativeArray<byte> patchLayerOrder;
        [ReadOnly] public NativeArray<int> patchOrderStarts;

        // terrain parameters
        public float3 terrainPosition;
        public float3 terrainSize;
        public int detailResolution;
        public int detailResPerPatch;
        public bool legacyDistribution;
        public int cellsPerAxis;
        public int patchStartX, patchStartZ;
        public float cellSizeX, cellSizeZ;

        // output
        public NativeList<InstanceData> instances;
        public NativeArray<float> boundsMinMax;

        public void Execute()
        {
            var hm = new HeightmapContext(heightmap, heightmapResolution,
                heightmapRegionX, heightmapRegionZ, heightmapRegionW, heightmapRegionH, terrainSize.y);
            var ctx = new CellContext(in hm, terrainPosition, terrainSize,
                cellSizeX, cellSizeZ, detailResolution, detailResPerPatch, legacyDistribution, holes,
                holeRegionX, holeRegionZ, holeRegionW, holeRegionH,
                holesResolution, hasHoles);

            int patchCount = detailResolution / detailResPerPatch;
            int startX = math.max(0, patchStartX);
            int startZ = math.max(0, patchStartZ);
            int endX = math.min(patchStartX + cellsPerAxis, detailResolution);
            int endZ = math.min(patchStartZ + cellsPerAxis, detailResolution);
            float3 boundsMin = new float3(float.MaxValue);
            float3 boundsMax = new float3(float.MinValue);
            bool hasBounds = false;

            for (int patchZ = startZ / detailResPerPatch; patchZ * detailResPerPatch < endZ; patchZ++)
                for (int patchX = startX / detailResPerPatch; patchX * detailResPerPatch < endX; patchX++)
                {
                    int patch = patchZ * patchCount + patchX;
                    DetailExtractionHelpers.ExtractPatch(in ctx, patchX, patchZ, startX, startZ, endX, endZ, true,
                        detailLayers, layerConfigs, patchLayerOrder, patchOrderStarts[patch], patchOrderStarts[patch + 1],
                        ref instances, ref boundsMin, ref boundsMax, ref hasBounds);
                }

            DetailExtractionHelpers.WriteBounds(boundsMinMax, boundsMin, boundsMax, hasBounds);
        }
    }
}
