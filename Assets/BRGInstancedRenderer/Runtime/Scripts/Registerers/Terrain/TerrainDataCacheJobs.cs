// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace BRGInstancedRenderer
{
    // burst conversions from Unity's managed TerrainData arrays into the cached native buffers,
    // replacing the per-cell managed loops. inputs are pinned in place, no intermediate copy.
    internal static unsafe class TerrainDataCacheHelpers
    {
        const int kBatch = 16384;

        public static void ConvertHeightmap(float[,] src, NativeArray<ushort> dst, int count)
        {
            fixed (float* p = &src[0, 0])
                new HeightsToUShortJob { src = p, dst = dst }.Schedule(count, kBatch).Complete();
        }

        public static void ConvertDetailLayer(int[,] src, NativeArray<byte> dst, int dstOffset, int count)
        {
            fixed (int* p = &src[0, 0])
                new DetailLayerToByteJob { src = p, dst = dst, dstOffset = dstOffset }.Schedule(count, kBatch).Complete();
        }

        // writes whole words, so dst needs no pre-clear
        public static void ConvertHoles(bool[,] src, NativeBitArray dst, int count)
        {
            fixed (bool* p = &src[0, 0])
                new HolesToBitsJob { src = p, dst = dst, count = count }.Run();
        }

        public static void ConvertLegacyHeightmap(NativeArray<ushort> data)
            => new LegacyHeightmapJob { data = data }.Schedule(data.Length, kBatch).Complete();

        public static void ClearLayerBlock(NativeArray<byte> dst, int offset, int count)
            => UnsafeUtility.MemClear((byte*)NativeArrayUnsafeUtility.GetUnsafePtr(dst) + offset, count);
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    internal unsafe struct HeightsToUShortJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public float* src;
        [WriteOnly] public NativeArray<ushort> dst;
        public void Execute(int i) => dst[i] = (ushort)(src[i] * 32766f + 0.5f);
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    internal unsafe struct DetailLayerToByteJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public int* src;
        [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<byte> dst;
        public int dstOffset;
        public void Execute(int i) => dst[dstOffset + i] = (byte)src[i];
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    internal unsafe struct HolesToBitsJob : IJob
    {
        [NativeDisableUnsafePtrRestriction] public bool* src;
        public NativeBitArray dst;
        public int count;

        // per-word: a per-bit Set() re-reads and rewrites the same ulong up to 64 times
        public void Execute()
        {
            int i = 0;
            for (; i + 64 <= count; i += 64)
            {
                ulong w = 0;
                for (int b = 0; b < 64; b++) w |= (src[i + b] ? 1ul : 0ul) << b;
                dst.SetBits(i, w, 64);
            }
            if (i < count)
            {
                int tail = count - i;
                ulong w = 0;
                for (int b = 0; b < tail; b++) w |= (src[i + b] ? 1ul : 0ul) << b;
                dst.SetBits(i, w, tail);
            }
        }
    }

    [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
    internal struct LegacyHeightmapJob : IJobParallelFor
    {
        public NativeArray<ushort> data;
        public void Execute(int i)
            => data[i] = (ushort)(data[i] * (32766f / 65535f) + 0.5f);
    }

}
