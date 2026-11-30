// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;

namespace BRGInstancedRenderer
{
    // pure spatial partitioning of instances into chunks, shared by registerers.
    // no GameObject/link state - operates only on InstanceData + per-prototype extents.
    [BurstCompile]
    internal static class BRGChunkBuilder
    {
        public struct ChunkRange
        {
            public int start;
            public int count;
            public float3 boundsMin;
            public float3 boundsMax;
        }

        public struct Layout : IDisposable
        {
            public NativeArray<InstanceData> instances;
            public NativeList<ChunkRange> ranges;
            NativeArray<InstanceData> _sorted;

            internal void TakeSorted(NativeArray<InstanceData> sorted)
            {
                _sorted = sorted;
                instances = sorted;
            }

            public void Dispose()
            {
                if (_sorted.IsCreated) _sorted.Dispose();
                if (ranges.IsCreated) ranges.Dispose();
                this = default;
            }
        }

        public static Layout Build(NativeArray<InstanceData> instances, NativeArray<float> protoExtents,
            int maxPerChunk, ChunkMode mode, float chunkSize)
        {
            var layout = new Layout
            {
                instances = instances,
                ranges = new NativeList<ChunkRange>(16, Allocator.TempJob),
            };
            if (!instances.IsCreated || instances.Length == 0) return layout;
            if (maxPerChunk < 1) maxPerChunk = 1;

            try
            {
                switch (mode)
                {
                    case ChunkMode.StaticSingleChunk:
                    case ChunkMode.DynamicGlobalChunk:
                        EmitRanges(layout.ranges, 0, instances.Length, maxPerChunk);
                        break;

                    case ChunkMode.Static:
                        SortByCell(ref layout, maxPerChunk, chunkSize);
                        break;
                }

                ComputeRangeBounds(ref layout.instances, ref protoExtents, ref layout.ranges);
            }
            catch
            {
                layout.Dispose();
                throw;
            }
            return layout;
        }

        static void SortByCell(ref Layout layout, int maxPerChunk, float chunkSize)
        {
            var src = layout.instances;
            int n = src.Length;

            var cellIds = default(NativeArray<int>);
            var cellCounts = default(NativeArray<int>);
            var cellMap = default(NativeHashMap<int2, int>);
            try
            {
                cellIds = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                cellCounts = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                // capacity n so Add can never realloc inside burst
                cellMap = new NativeHashMap<int2, int>(n, Allocator.TempJob);

                int numCells = AssignCells(ref src, chunkSize, ref cellMap, ref cellIds, ref cellCounts);

                // cellCounts holds run lengths going in and scatter cursors coming out
                int start = 0;
                for (int c = 0; c < numCells; c++)
                {
                    int runCount = cellCounts[c];
                    EmitRanges(layout.ranges, start, runCount, maxPerChunk);
                    cellCounts[c] = start;
                    start += runCount;
                }

                var sorted = new NativeArray<InstanceData>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                layout.TakeSorted(sorted);
                ScatterByCell(ref src, ref cellIds, ref cellCounts, ref sorted);
            }
            finally
            {
                if (cellIds.IsCreated) cellIds.Dispose();
                if (cellCounts.IsCreated) cellCounts.Dispose();
                if (cellMap.IsCreated) cellMap.Dispose();
            }
        }

        static void EmitRanges(NativeList<ChunkRange> ranges, int start, int runCount, int maxPerChunk)
        {
            int offset = 0;
            while (offset < runCount)
            {
                int count = math.min(runCount - offset, maxPerChunk);
                ranges.Add(new ChunkRange { start = start + offset, count = count });
                offset += count;
            }
        }

        // ids are handed out in first-appearance order, which is the chunk write order
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static int AssignCells(ref NativeArray<InstanceData> instances, float chunkSize,
            ref NativeHashMap<int2, int> cellMap, ref NativeArray<int> cellIds, ref NativeArray<int> cellCounts)
        {
            int nextId = 0;
            for (int i = 0; i < instances.Length; i++)
            {
                var pos = instances[i].position;
                var cell = new int2(
                    (int)math.floor(pos.x / chunkSize),
                    (int)math.floor(pos.z / chunkSize));
                if (!cellMap.TryGetValue(cell, out int id))
                {
                    id = nextId++;
                    cellMap.Add(cell, id);
                }
                cellIds[i] = id;
                cellCounts[id]++;
            }
            return nextId;
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static void ScatterByCell(ref NativeArray<InstanceData> src, ref NativeArray<int> cellIds,
            ref NativeArray<int> cursors, ref NativeArray<InstanceData> dst)
        {
            for (int i = 0; i < src.Length; i++)
            {
                int cell = cellIds[i];
                int write = cursors[cell];
                cursors[cell] = write + 1;
                dst[write] = src[i];
            }
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static void ComputeRangeBounds(ref NativeArray<InstanceData> instances,
            ref NativeArray<float> protoExtents, ref NativeList<ChunkRange> ranges)
        {
            for (int r = 0; r < ranges.Length; r++)
            {
                var range = ranges[r];
                float minX = float.PositiveInfinity, minY = float.PositiveInfinity, minZ = float.PositiveInfinity;
                float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity, maxZ = float.NegativeInfinity;

                int end = range.start + range.count;
                for (int i = range.start; i < end; i++)
                {
                    var inst = instances[i];
                    int sig = inst.signatureIndex;
                    float protoExtent = (sig >= 0 && protoExtents.Length > 0 && sig < protoExtents.Length)
                        ? protoExtents[sig] : 1f;
                    float expand = protoExtent * math.cmax(math.abs(inst.scale));

                    float loX = inst.position.x - expand, loY = inst.position.y - expand, loZ = inst.position.z - expand;
                    float hiX = inst.position.x + expand, hiY = inst.position.y + expand, hiZ = inst.position.z + expand;

                    // Mathf.Min/Max form, accumulator first: math.min filters NaN, Vector3.Min propagates it
                    minX = minX < loX ? minX : loX;
                    minY = minY < loY ? minY : loY;
                    minZ = minZ < loZ ? minZ : loZ;
                    maxX = maxX > hiX ? maxX : hiX;
                    maxY = maxY > hiY ? maxY : hiY;
                    maxZ = maxZ > hiZ ? maxZ : hiZ;
                }

                range.boundsMin = new float3(minX, minY, minZ);
                range.boundsMax = new float3(maxX, maxY, maxZ);
                ranges[r] = range;
            }
        }

        // must run after ComputeRangeBounds, which indexes protoExtents by the local index
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static void RemapSignatureIndices(ref NativeArray<InstanceData> instances,
            ref NativeArray<int> localToGlobal)
        {
            int mapLength = localToGlobal.Length;
            for (int i = 0; i < instances.Length; i++)
            {
                var inst = instances[i];
                int local = inst.signatureIndex;
                inst.signatureIndex = (local >= 0 && local < mapLength) ? localToGlobal[local] : -1;
                instances[i] = inst;
            }
        }
    }
}
