// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
#if DEBUG
using Unity.Profiling;
#endif

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>
    /// GPU culling, occlusion, BRG OnPerformCulling callback, and draw command emission.
    /// </summary>
    public partial class BRGRenderer
    {
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private struct ChunkCullJob : IJobParallelFor
        {
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> activeChunks;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<bool> chunkEnabled;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<ChunkData> chunks;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<uint> chunkLayerMask;

            [WriteOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<bool> cullResults; // parallel to activeChunks: true = visible

            // frustum culling
            public float4 plane0, plane1, plane2, plane3, plane4, plane5;

            // distance culling
            public float3 cameraPosition;

            // layer mask culling
            public uint cullingLayerMask;

            // Umbra occlusion
            [NativeDisableUnsafePtrRestriction]
            public IntPtr occlusionBuffer;

            public void Execute(int i)
            {
                int chunkId = activeChunks[i];

                if (!chunkEnabled[chunkId] || chunks[chunkId].poolCount == 0
                    || (chunkLayerMask[chunkId] & cullingLayerMask) == 0)
                {
                    cullResults[i] = false;
                    return;
                }

                var chunk = chunks[chunkId];
                var bounds = chunk.bounds;
                float3 center = bounds.center;
                float3 extents = bounds.extents;
                float3 aabbMin = center - extents;
                float3 aabbMax = center + extents;

                // lower bound on instance distance
                float3 closest = math.clamp(cameraPosition, aabbMin, aabbMax);
                float3 delta = closest - cameraPosition;
                float distanceSq = math.dot(delta, delta);
                if ((chunk.cullDistanceSq > 0 && distanceSq > chunk.cullDistanceSq)
                    || distanceSq > chunk.instanceCullDistanceSq)
                {
                    cullResults[i] = false;
                    return;
                }

                // frustum cull (6-plane AABB test)
                if (!AABBInFrustum(aabbMin, aabbMax))
                {
                    cullResults[i] = false;
                    return;
                }

                // Umbra occlusion test (optional)
                if (occlusionBuffer != IntPtr.Zero)
                {
                    cullResults[i] = BRGOcclusionBridge.OcclusionTestAABB(occlusionBuffer, bounds);
                    return;
                }

                cullResults[i] = true;
            }

            private bool AABBInFrustum(float3 aabbMin, float3 aabbMax)
            {
                if (!PlaneTest(plane0, aabbMin, aabbMax)) return false;
                if (!PlaneTest(plane1, aabbMin, aabbMax)) return false;
                if (!PlaneTest(plane2, aabbMin, aabbMax)) return false;
                if (!PlaneTest(plane3, aabbMin, aabbMax)) return false;
                if (!PlaneTest(plane4, aabbMin, aabbMax)) return false;
                if (!PlaneTest(plane5, aabbMin, aabbMax)) return false;
                return true;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static bool PlaneTest(float4 plane, float3 aabbMin, float3 aabbMax)
            {
                // p-vertex: corner most in direction of plane normal
                float3 p;
                p.x = plane.x >= 0 ? aabbMax.x : aabbMin.x;
                p.y = plane.y >= 0 ? aabbMax.y : aabbMin.y;
                p.z = plane.z >= 0 ? aabbMax.z : aabbMin.z;
                return math.dot(plane.xyz, p) + plane.w >= 0;
            }
        }

        // chains after ChunkCullJob: builds compacted visible chunk list from cull results
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private struct CompactVisibleChunksJob : IJob
        {
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<bool> cullResults;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> activeChunks;

            public int activeChunkCount;

            [WriteOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> visibleChunkIds;

            [WriteOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> visibleCount; // length-1 output

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> protoBreakdown;
            public int breakdownStride;

            [NativeDisableContainerSafetyRestriction]
            public NativeArray<ulong> protoMask; // per-proto presence in visible chunks

            public void Execute()
            {
                for (int w = 0; w < protoMask.Length; w++)
                    protoMask[w] = 0;

                int count = 0;
                for (int a = 0; a < activeChunkCount; a++)
                {
                    if (!cullResults[a])
                        continue;
                    int chunkId = activeChunks[a];
                    visibleChunkIds[count++] = chunkId;

                    int row = chunkId * breakdownStride;
                    for (int p = 0; p < breakdownStride; p++)
                    {
                        if (protoBreakdown[row + p] > 0)
                            protoMask[p >> 6] |= 1ul << (p & 63);
                    }
                }
                visibleCount[0] = count;
            }
        }

        // chunk masks must cover every instance's possible cascades
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private struct ShadowProtoSweepJob : IJob
        {
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> shadowChunks;
            public int shadowChunkCount;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<ChunkData> chunks;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<uint> chunkLayerMask;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> protoBreakdown;
            public int breakdownStride;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<float> prototypeShadowDistances;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<float4> planes;      // 6 per split
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> planeCounts;
            public int splitCount;

            // directional: chunk cascade limit + receiver-sphere refinement (tests 1+2 of
            // ComputeCascadeVisibilityMask; test 3 only prunes extra cascades after a hit)
            public bool applyCascadeLimit;
            public bool useReceiverSpheres;
            public float3x3 worldToLightRotation;
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<float4> spheres;     // xyz = light-space center, w = radius

            // spot/point: receiver frustum tightening (AABBInReceiverFrustum port)
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<float4> receiverPlanes;
            public int receiverPlaneCount;

            // spot/point: exact sphere-vs-AABB range bound, plane tests alone pass fat boxes
            public float3 lightPosition;
            public float lightRangeSq; // 0 = disabled

            // improper shadow frustum cull, per-chunk padding
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<float4> cameraFrustumPlanes;
            public int cameraFrustumPlaneCount; // 0 = disabled

            public float sceneShadowDistanceSq; // 0 = pipeline reported none

            public float3 cameraPosition;
            public uint cullingLayerMask;

            [NativeDisableContainerSafetyRestriction]
            public NativeArray<uint> protoCascadeMask;

            // passing chunks packed as chunkId | cascadeMask << 24, gpu-consumable
            [NativeDisableContainerSafetyRestriction]
            public NativeArray<uint> passingList;
            [NativeDisableContainerSafetyRestriction]
            public NativeArray<int> passingCount;

            public void Execute()
            {
                for (int p = 0; p < protoCascadeMask.Length; p++)
                    protoCascadeMask[p] = 0;

                int passCount = 0;
                for (int i = 0; i < shadowChunkCount; i++)
                {
                    int chunkId = shadowChunks[i];
                    var chunk = chunks[chunkId];
                    if (chunk.poolCount == 0 || (chunkLayerMask[chunkId] & cullingLayerMask) == 0)
                        continue;

                    var bounds = chunk.bounds;
                    float3 center = bounds.center;
                    float3 extents = bounds.extents;
                    float3 aabbMin = center - extents;
                    float3 aabbMax = center + extents;

                    float3 cameraDelta = math.clamp(cameraPosition, aabbMin, aabbMax) - cameraPosition;
                    float distanceSq = math.dot(cameraDelta, cameraDelta);
                    if (distanceSq > chunk.instanceCullDistanceSq)
                        continue;

                    // shadow distance cull (closest point on AABB to camera). mixed chunks take the
                    // loosest limit, and a zero scene distance means no limit at all
                    float shadowDistSq = chunk.shadowDistanceSq;
                    if (chunk.anyProtoUsesSceneShadowDistance)
                        shadowDistSq = sceneShadowDistanceSq > 0f ? math.max(shadowDistSq, sceneShadowDistanceSq) : 0f;
                    if (shadowDistSq > 0 && distanceSq > shadowDistSq)
                        continue;

                    // light range cull (closest point on AABB to light)
                    if (lightRangeSq > 0f)
                    {
                        float3 closest = math.clamp(lightPosition, aabbMin, aabbMax);
                        float3 delta = closest - lightPosition;
                        if (math.dot(delta, delta) > lightRangeSq)
                            continue;
                    }

                    // lossy: a chunk outside the padded camera frustum stops casting into view.
                    // 6 plane tests, so it runs ahead of the split loop's up to splitCount * 6
                    if (cameraFrustumPlaneCount > 0 && chunk.useImproperShadowFrustumCulling
                        && !AabbInsidePlanes(cameraFrustumPlanes, 0, cameraFrustumPlaneCount,
                                             aabbMin, aabbMax, chunk.improperShadowFrustumPadding))
                        continue;

                    int splitLimit = applyCascadeLimit
                        ? math.min(splitCount, (int)chunk.maxShadowCascade) : splitCount;
                    uint splitMask = 0;
                    for (int s = 0; s < splitLimit; s++)
                    {
                        if (SplitContains(s, aabbMin, aabbMax))
                            splitMask |= 1u << s;
                    }
                    if (splitMask == 0)
                        continue;

                    if (useReceiverSpheres)
                    {
                        splitMask &= RefineCascadeMask(splitMask, center, extents);
                        if (splitMask == 0)
                            continue;
                    }

                    if (receiverPlaneCount > 0 && !InReceiverFrustum(aabbMin, aabbMax))
                        continue;

                    passingList[passCount++] = (uint)chunkId | splitMask << 24;

                    int row = chunkId * breakdownStride;
                    for (int p = 0; p < breakdownStride; p++)
                    {
                        if (protoBreakdown[row + p] == 0)
                            continue;

                        // chunk distance uses the loosest prototype limit
                        if (p < prototypeShadowDistances.Length)
                        {
                            float d = prototypeShadowDistances[p];
                            float protoDistanceSq = d == kUseSceneShadowDistance
                                ? sceneShadowDistanceSq : (d > 0f ? d * d : 0f);
                            if (protoDistanceSq > 0f && distanceSq > protoDistanceSq)
                                continue;
                        }

                        protoCascadeMask[p] |= splitMask;
                    }
                }
                passingCount[0] = passCount;
            }

            // p-vertex aabb vs plane slab test; false if the box is fully outside any plane
            private static bool AabbInsidePlanes(in NativeArray<float4> planeArr, int start, int count,
                float3 aabbMin, float3 aabbMax, float padding)
            {
                for (int p = 0; p < count; p++)
                {
                    float4 plane = planeArr[start + p];
                    float3 pv;
                    pv.x = plane.x >= 0 ? aabbMax.x : aabbMin.x;
                    pv.y = plane.y >= 0 ? aabbMax.y : aabbMin.y;
                    pv.z = plane.z >= 0 ? aabbMax.z : aabbMin.z;
                    if (math.dot(plane.xyz, pv) + plane.w + padding < 0) return false;
                }
                return true;
            }

            private bool SplitContains(int s, float3 aabbMin, float3 aabbMax)
                => AabbInsidePlanes(planes, s * 6, planeCounts[s], aabbMin, aabbMax, 0f);

            private bool InReceiverFrustum(float3 aabbMin, float3 aabbMax)
                => AabbInsidePlanes(receiverPlanes, 0, receiverPlaneCount, aabbMin, aabbMax, 0f);

            // swept light-space AABB vs receiver sphere, per cascade. tighter than the gpu's chunk
            // sphere test but still conservative wrt instances: chunk bounds are expanded by instance
            // bounding radii, so every instance sphere the gpu tests lives inside the box, and the
            // shadow sweep along +z (light direction) is unbounded while the gpu's is shadow-length
            // limited. the returned bits feed FindMinCascade/maxCascade caps on the gpu, so per-bit
            // conservativeness vs instance truth is load-bearing
            private uint RefineCascadeMask(uint splitMask, float3 center, float3 extents)
            {
                float3 centerLS = math.mul(worldToLightRotation, center);
                float3 extentsLS = math.abs(worldToLightRotation.c0) * extents.x
                                 + math.abs(worldToLightRotation.c1) * extents.y
                                 + math.abs(worldToLightRotation.c2) * extents.z;

                uint refined = 0;
                for (int c = 0; c < splitCount; c++)
                {
                    if ((splitMask & (1u << c)) == 0)
                        continue;

                    float4 recvSph = spheres[c];
                    float3 d = recvSph.xyz - centerLS;

                    // xy: closest point on the box footprint to the sphere center
                    float2 dxy = math.max(math.abs(d.xy) - extentsLS.xy, 0f);
                    float xyDistSq = math.dot(dxy, dxy);
                    float rSq = recvSph.w * recvSph.w;
                    if (xyDistSq > rSq)
                        continue;

                    // z: the sphere must not sit entirely upstream of the swept box
                    float boxMinZ = centerLS.z - extentsLS.z;
                    float zReach = math.sqrt(math.max(rSq - xyDistSq, 0f));
                    if (boxMinZ > recvSph.z + zReach)
                        continue;

                    refined |= 1u << c;
                }
                return refined;
            }
        }

        // filtered camera draw command emission, chained after CompactVisibleChunksJob.
        // writes directly into the BatchCullingOutput arrays; fenced by the split handle
        // Complete in ExecuteDeferredCulling before the output is consumed
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private unsafe struct EmitCameraDrawCommandsJob : IJob
        {
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<BatchDrawCommandIndirect> commandTemplate;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<BatchDrawRange> rangeTemplate;
            public int rangeCount;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> cmdProto;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<ulong> protoMask;
            public int protoMaskStride;

            public ulong cullingLayerMask;
            public GraphicsBufferHandle visHandle;
            public GraphicsBufferHandle argsHandle;

            [NativeDisableUnsafePtrRestriction]
            public BatchCullingOutputDrawCommands* output;

            [WriteOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> emitStats; // [0]=emitted, [1]=before proto filter

            public void Execute()
            {
                var outCmds = output->indirectDrawCommands;
                var outRanges = output->drawRanges;
                int cmdIdx = 0;
                int emittedRangeCount = 0;
                int preFilterCount = 0;

                for (int r = 0; r < rangeCount; r++)
                {
                    var range = rangeTemplate[r];

                    if ((cullingLayerMask & (1UL << range.filterSettings.layer)) == 0)
                        continue;

                    int srcBegin = (int)range.drawCommandsBegin;
                    int srcEnd = srcBegin + (int)range.drawCommandsCount;
                    int rangeBeginEmitted = cmdIdx;

                    for (int i = srcBegin; i < srcEnd; i++)
                    {
                        preFilterCount++;

                        // skip protos with no chunks in the cpu-visible list
                        int proto = cmdProto[i];
                        if ((uint)proto < (uint)protoMaskStride
                            && (protoMask[proto >> 6] & 1ul << (proto & 63)) == 0)
                            continue;

                        outCmds[cmdIdx] = commandTemplate[i];
                        outCmds[cmdIdx].visibleInstancesBufferHandle = visHandle;
                        outCmds[cmdIdx].indirectArgsBufferHandle = argsHandle;
                        cmdIdx++;
                    }

                    int emitted = cmdIdx - rangeBeginEmitted;
                    if (emitted > 0)
                    {
                        outRanges[emittedRangeCount] = range;
                        outRanges[emittedRangeCount].drawCommandsBegin = (uint)rangeBeginEmitted;
                        outRanges[emittedRangeCount].drawCommandsCount = (uint)emitted;
                        emittedRangeCount++;
                    }
                }

                output->drawCommandCount = 0;
                output->indirectDrawCommandCount = cmdIdx;
                output->visibleInstanceCount = 0;
                output->drawRangeCount = math.max(1, emittedRangeCount);

                emitStats[0] = cmdIdx;
                emitStats[1] = preFilterCount;

                if (emittedRangeCount == 0)
                {
                    outRanges[0] = new BatchDrawRange
                    {
                        drawCommandsType = BatchDrawCommandType.Indirect,
                        drawCommandsBegin = 0,
                        drawCommandsCount = 0,
                        filterSettings = new BatchFilterSettings
                        {
                            renderingLayerMask = 0xffffffff,
                            layer = 0,
                            motionMode = MotionVectorGenerationMode.Camera,
                            shadowCastingMode = ShadowCastingMode.Off,
                            receiveShadows = true,
                            staticShadowCaster = false,
                            allDepthSorted = false
                        }
                    };
                }
            }
        }

        // filtered shadow draw command emission with per-view cascade limits. writes directly
        // into the BatchCullingOutput arrays; fenced by the context's acquire Complete and the
        // SystemUpdate fences before shared inputs are rewritten
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private unsafe struct EmitShadowDrawCommandsJob : IJob
        {
            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<BatchDrawCommandIndirect> commandTemplate;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<ShadowCommandFilterInfo> filterInfo;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<BatchDrawRange> rangeTemplate;
            public int rangeCount; // 0 = single-range fallback over all commands
            public int cmdCount;

            [ReadOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<uint> protoCascadeMask;
            public int protoMaskCount; // 0 disables the proto filter

            public int cascadeCount;
            public bool applyProtoCascadeLimit;
            public ulong cullingLayerMask;
            public GraphicsBufferHandle visHandle;
            public GraphicsBufferHandle argsHandle;

            [NativeDisableUnsafePtrRestriction]
            public BatchCullingOutputDrawCommands* output;

            [WriteOnly, NativeDisableContainerSafetyRestriction]
            public NativeArray<int> emitStats; // [0]=emitted, [1]=before proto filter

            public void Execute()
            {
                var outCmds = output->indirectDrawCommands;
                var outRanges = output->drawRanges;
                int cmdIdx = 0;
                int preFilterCount = 0;

                if (rangeCount > 0)
                {
                    // ranges iterated for layer mask early-out and cascade filtering
                    int emittedRangeCount = 0;
                    for (int r = 0; r < rangeCount; r++)
                    {
                        var range = rangeTemplate[r];

                        if ((cullingLayerMask & (1UL << range.filterSettings.layer)) == 0)
                            continue;

                        int rangeBeginEmitted = cmdIdx;
                        int srcBegin = (int)range.drawCommandsBegin;
                        int srcEnd = srcBegin + (int)range.drawCommandsCount;

                        for (int i = srcBegin; i < srcEnd; i++)
                        {
                            var filter = filterInfo[i];

                            // skip commands for cascades beyond this view's or prototype's limit
                            int cascadeLimit = applyProtoCascadeLimit
                                ? math.min(cascadeCount, filter.protoMaxCascades) : cascadeCount;
                            if (filter.cascadeIndex >= cascadeLimit)
                                continue;

                            preFilterCount++;

                            if ((uint)filter.protoIndex < (uint)protoMaskCount
                                && (protoCascadeMask[filter.protoIndex] & (1u << filter.cascadeIndex)) == 0)
                                continue;

                            outCmds[cmdIdx] = commandTemplate[i];
                            outCmds[cmdIdx].splitVisibilityMask = (ushort)(1 << filter.cascadeIndex);
                            outCmds[cmdIdx].visibleInstancesBufferHandle = visHandle;
                            outCmds[cmdIdx].indirectArgsBufferHandle = argsHandle;
                            cmdIdx++;
                        }

                        int emitted = cmdIdx - rangeBeginEmitted;
                        if (emitted > 0)
                        {
                            outRanges[emittedRangeCount] = range;
                            outRanges[emittedRangeCount].drawCommandsBegin = (uint)rangeBeginEmitted;
                            outRanges[emittedRangeCount].drawCommandsCount = (uint)emitted;
                            emittedRangeCount++;
                        }
                    }

                    output->drawCommandCount = 0;
                    output->indirectDrawCommandCount = cmdIdx;
                    output->drawRangeCount = math.max(1, emittedRangeCount);
                    output->visibleInstanceCount = 0;

                    if (emittedRangeCount == 0)
                        outRanges[0] = FallbackRange(0);
                }
                else
                {
                    // fallback: single range (no layer sorting), iterate all template commands
                    for (int i = 0; i < cmdCount; i++)
                    {
                        var filter = filterInfo[i];

                        int cascadeLimit = applyProtoCascadeLimit
                            ? math.min(cascadeCount, filter.protoMaxCascades) : cascadeCount;
                        if (filter.cascadeIndex >= cascadeLimit)
                            continue;

                        preFilterCount++;

                        if ((uint)filter.protoIndex < (uint)protoMaskCount
                            && (protoCascadeMask[filter.protoIndex] & (1u << filter.cascadeIndex)) == 0)
                            continue;

                        outCmds[cmdIdx] = commandTemplate[i];
                        outCmds[cmdIdx].splitVisibilityMask = (ushort)(1 << filter.cascadeIndex);
                        outCmds[cmdIdx].visibleInstancesBufferHandle = visHandle;
                        outCmds[cmdIdx].indirectArgsBufferHandle = argsHandle;
                        cmdIdx++;
                    }

                    output->drawCommandCount = 0;
                    output->indirectDrawCommandCount = cmdIdx;
                    output->drawRangeCount = 1;
                    output->visibleInstanceCount = 0;
                    outRanges[0] = FallbackRange((uint)cmdIdx);
                }

                emitStats[0] = cmdIdx;
                emitStats[1] = preFilterCount;
            }

            private static BatchDrawRange FallbackRange(uint count) => new BatchDrawRange
            {
                drawCommandsType = BatchDrawCommandType.Indirect,
                drawCommandsBegin = 0,
                drawCommandsCount = count,
                filterSettings = new BatchFilterSettings
                {
                    renderingLayerMask = 0xffffffff,
                    layer = 0,
                    motionMode = MotionVectorGenerationMode.Camera,
                    shadowCastingMode = ShadowCastingMode.On,
                    receiveShadows = false,
                    staticShadowCaster = false,
                    allDepthSorted = false
                }
            };
        }

        #region Per-View Culling Buffers

        /// <summary>
        /// Per-view output buffer set for camera or shadow rendering.
        /// Each OnPerformCulling call acquires one from the pool.
        /// </summary>
        internal sealed class CullingBufferSet : System.IDisposable
        {
            public GraphicsBuffer DrawBucketBuffer;
            public GraphicsBuffer VisibilityBuffer;
            public GraphicsBuffer IndirectArgsBuffer;
            public GraphicsBuffer VisibleChunksBuffer;
            public GraphicsBuffer VisibleChunkCountBuffer;
            public GraphicsBuffer RetestRejectedInstances;
            public GraphicsBuffer RetestDrawnInstances;
            public GraphicsBuffer RetestRejectedChunks;
            public NativeArray<int> CpuVisibleChunkIds; // survives until cmd executes
            public int generation;  // matches _bufferPoolGeneration when valid
#if UNITY_EDITOR
            public ShadowReplayCapture shadowCapture;
#endif

            public void Dispose()
            {
                DrawBucketBuffer?.Dispose();
                VisibilityBuffer?.Dispose();
                IndirectArgsBuffer?.Dispose();
                VisibleChunksBuffer?.Dispose();
                VisibleChunkCountBuffer?.Dispose();
                RetestRejectedInstances?.Dispose();
                RetestDrawnInstances?.Dispose();
                RetestRejectedChunks?.Dispose();
                CpuVisibleChunkIds.DisposeIfCreated();
#if UNITY_EDITOR
                shadowCapture?.Dispose();
                shadowCapture = null;
#endif
            }
        }

        /// <summary>
        /// Per-view animated crossfade state. Each camera needs its own fade buffer
        /// so LOD transitions are correct for that view's distance.
        /// </summary>
        private sealed class ViewFadeState : System.IDisposable
        {
            public GraphicsBuffer FadeStateBuffer;
            public uint lastSeenFrame;
            public uint lastFadeUpdateFrame;
            public bool snapRequested;  // set true to snap on next cull, auto-clears
#if UNITY_EDITOR
            public bool isPersistent;  // never evicted or pooled (scene view only)
#endif


#if UNITY_EDITOR
            public float DeltaTime => _calculatedDT;
            private float _calculatedDT;
            private double lastTime;
            public void CalculateDeltaTime()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                _calculatedDT = (float)(now - lastTime);
                lastTime = now;
            }
#else
            public float DeltaTime => Time.unscaledDeltaTime;
#endif

            public void Dispose()
            {
                FadeStateBuffer?.Dispose();
            }
        }

        // per-view buffer pools

        // camera view pool: each OnPerformCulling(Camera) grabs one set, index resets each frame
        private readonly List<CullingBufferSet> _cameraBufferPool = new();
        private int _cameraPoolNextIndex;
        private int _lastCameraPoolActive;

        // shadow view pool: each OnPerformCulling(Light) grabs one set
        private readonly List<CullingBufferSet> _shadowBufferPool = new();
        private int _shadowPoolNextIndex;
        private int _lastShadowPoolActive;
        private int _peakCameraPoolIndex;
        private int _peakShadowPoolIndex;

        // pool acquisition is single-threaded: OnPerformCulling callbacks are sequential

        // replaces Time.frameCount, incremented in OnBeginContextRendering
        private uint _renderCycleCounter = 1;
        internal uint RenderCycleCounter => _renderCycleCounter;

        // bump after modifying bucket/args templates - triggers per-view buffer re-seed via SetData
        private int _bufferPoolGeneration;

        // per-camera animated crossfade state, keyed by BatchCullingContext.viewID
        private readonly Dictionary<ViewID, ViewFadeState> _viewFadeStates = new();
        private readonly List<ViewID> _viewFadeStateKeys = new();  // mirror of _viewFadeStates keys
        private int _trackedTotalFadeStates;  // running total of fade state buffer elements across all views
        private readonly List<ViewID> _staleViewKeys = new();
        private const int kViewFadeEvictFrames = 3;

        private const int kMaxCascades = 6;

        private int _shadowSplitCapacity = 4;
        private bool _pendingShadowSplitWiden;

        // re-creates the set if buffer generation doesn't match (sizes changed)
        private CullingBufferSet AcquireBufferSet(List<CullingBufferSet> pool, ref int nextIndex,
            int bucketCount, int visCount, int drawCmdCount,
            string prefix,
            NativeArray<DrawBucket> bucketTemplate, NativeArray<uint> argsTemplate)
        {
            CullingBufferSet set;
            if (nextIndex < pool.Count)
            {
                set = pool[nextIndex];
                if (set.generation != _bufferPoolGeneration)
                    UpdateBufferSet(set, bucketCount, visCount, drawCmdCount, prefix,
                        bucketTemplate, argsTemplate);
            }
            else
            {
                set = new CullingBufferSet();
                UpdateBufferSet(set, bucketCount, visCount, drawCmdCount, prefix,
                    bucketTemplate, argsTemplate);
                pool.Add(set);
            }
            nextIndex++;
            return set;
        }

        private CullingBufferSet AcquireCameraBufferSet()
        {
            var set = AcquireBufferSet(_cameraBufferPool, ref _cameraPoolNextIndex,
                _bucketCount, _maxVisibleInstances, _drawCommandCount,
                "Camera", _buckets, _cameraIndirectArgsTemplate);
            _peakCameraPoolIndex = math.max(_peakCameraPoolIndex, _cameraPoolNextIndex);
            return set;
        }

        private CullingBufferSet AcquireShadowBufferSet()
        {
            var set = AcquireBufferSet(_shadowBufferPool, ref _shadowPoolNextIndex,
                _shadowBucketCount, _shadowMaxVisibleInstances, _shadowDrawCommandCount,
                "Shadow", _shadowBuckets, _shadowIndirectArgsTemplate);
            _peakShadowPoolIndex = math.max(_peakShadowPoolIndex, _shadowPoolNextIndex);
            return set;
        }

        // recreates buffers whose size doesn't match, seeds static template data
        private void UpdateBufferSet(CullingBufferSet set, int bucketCount, int visCount,
            int drawCmdCount, string prefix,
            NativeArray<DrawBucket> bucketTemplate, NativeArray<uint> argsTemplate)
        {
            bucketCount = math.max(1, bucketCount);
            visCount = math.max(1, visCount);
            int argsCount = math.max(1, drawCmdCount) * 5;
            int chunkCount = math.max(1, _maxChunks);
            int bucketStride = UnsafeUtility.SizeOf<DrawBucket>();

            if (set.DrawBucketBuffer == null || set.DrawBucketBuffer.count != bucketCount)
            {
                set.DrawBucketBuffer?.Dispose();
                set.DrawBucketBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured, bucketCount, bucketStride);
#if DEBUG
                set.DrawBucketBuffer.name = $"BRGIR_{prefix}Buckets";
#endif
            }

            if (set.VisibilityBuffer == null || set.VisibilityBuffer.count < visCount)
            {
                set.VisibilityBuffer?.Dispose();
                set.VisibilityBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Raw, visCount, sizeof(uint));
#if DEBUG
                set.VisibilityBuffer.name = $"BRGIR_{prefix}Visibility";
#endif
            }

            if (set.IndirectArgsBuffer == null || set.IndirectArgsBuffer.count != argsCount)
            {
                set.IndirectArgsBuffer?.Dispose();
                var indirectArgsFlags = GraphicsBuffer.Target.IndirectArguments |
                    (UseRawIndirectArgs ? GraphicsBuffer.Target.Raw : GraphicsBuffer.Target.Structured);
                set.IndirectArgsBuffer = new GraphicsBuffer(indirectArgsFlags, argsCount, sizeof(uint));
#if DEBUG
                set.IndirectArgsBuffer.name = $"BRGIR_{prefix}IndirectArgs";
#endif
            }

            // seed static template data (bufferOffset, maxSlots, indexCount, etc.)
            // only runs on batch rebuild / buffer resize, not per-frame
            if (bucketTemplate.IsCreated)
                set.DrawBucketBuffer.SetData(bucketTemplate, 0, 0, bucketCount);
            if (argsTemplate.IsCreated)
                set.IndirectArgsBuffer.SetData(argsTemplate, 0, 0, argsCount);

            if (set.VisibleChunksBuffer == null || set.VisibleChunksBuffer.count < chunkCount)
            {
                set.VisibleChunksBuffer?.Dispose();
                set.VisibleChunksBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured, chunkCount, sizeof(uint));
#if DEBUG
                set.VisibleChunksBuffer.name = $"BRGIR_{prefix}VisibleChunks";
#endif
                set.CpuVisibleChunkIds.DisposeIfCreated();
                set.CpuVisibleChunkIds = new NativeArray<int>(chunkCount, Allocator.Persistent);
            }

            if (set.VisibleChunkCountBuffer == null)
            {
                var chunkCountFlags = GraphicsBuffer.Target.IndirectArguments |
                    (UseRawIndirectArgs ? GraphicsBuffer.Target.Raw : GraphicsBuffer.Target.Structured);
                set.VisibleChunkCountBuffer = new GraphicsBuffer(chunkCountFlags, 4, sizeof(uint));
#if DEBUG
                set.VisibleChunkCountBuffer.name = $"BRGIR_{prefix}VisibleChunkCount";
#endif
                set.VisibleChunkCountBuffer.SetData(kCounterResetData);
            }

            set.generation = _bufferPoolGeneration;
        }

        // called from OnBeginCameraRendering (main thread, before any culling for this camera)
        private ViewFadeState CreateViewFadeState(ViewID viewID)
        {
            var state = new ViewFadeState();
            int fadeStateCount = math.max(1, _poolCapacity * kPoolSize);
            state.FadeStateBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured,
                fadeStateCount,
                sizeof(int) * 2  // fadeState: lodPacked (int), fadeProgress (float)
            );
            state.FadeStateBuffer.name = $"BRGIR_FadeState_View{viewID}";
            GPUInitFadeStateTyped(state.FadeStateBuffer, 0, fadeStateCount);
            state.lastSeenFrame = _renderCycleCounter;
            state.lastFadeUpdateFrame = 0;
            state.snapRequested = true;

            _viewFadeStates[viewID] = state;
            _viewFadeStateKeys.Add(viewID);
            _trackedTotalFadeStates += fadeStateCount;
            return state;
        }

        // reset fade states for a slot range across all views to prevent stale data in new occupants
        private void ResetFadeStatesForSlots(int baseOffset, int count)
        {
            if (count <= 0 || _viewFadeStates.Count == 0) return;
            StageFadeResetRange(baseOffset, count);
        }

        /// <summary>
        /// Snap all crossfade animations to target LODs, for all cameras. Call after teleportation or scene load.
        /// </summary>
        public void SnapAllCrossfadeStates()
        {
            foreach (var kvp in _viewFadeStates)
                kvp.Value.snapRequested = true;
        }

        /// <summary>
        /// Snap crossfade for a single view. Returns false if the view hasn't been seen yet.
        /// </summary>
        public bool SnapCrossfadeState(Camera camera) => SnapCrossfadeState(BRGHelpers.GetViewID(camera));

        public bool SnapCrossfadeState(ViewID viewID)
        {
            if (_viewFadeStates.TryGetValue(viewID, out var state))
            {
                state.snapRequested = true;
                return true;
            }
            return false;
        }

        // mark all existing views for snap (new views snap by default in CreateViewFadeState)
        public void RequestSnapAllViews()
        {
            foreach (var kvp in _viewFadeStates)
                kvp.Value.snapRequested = true;
        }

        #endregion

        #region Culling Fields

        // kernel indices
        private int _finalizeDrawArgsKernel = -1;
        private int _resetCullingStateKernel = -1;
        private int _finalizeVisibleChunkArgsKernel = -1;
        private int _finalizeShadowDrawArgsKernel = -1;
        private int _updateFadeStatesPerInstanceKernel = -1;
        private int _updateFadeStatesPerPrototypeKernel = -1;
        private int _cullChunksKernel = -1;
        private int _cullInstancesKernel = -1;
        private int _cullChunksShadowFromListKernel = -1;
        private int _cullInstancesShadowKernel = -1;
        private LocalKeyword _hzbEnabledKeyword;
        private LocalKeyword _rawIndirectArgsKeyword;
        private int _copyBufferRegionKernel = -1;
        private int _initFadeStateTypedKernel = -1;
        private int _copyChunkRegionKernel = -1;
        private int _copyFadeStateRegionKernel = -1;
        private int _scatterWriteChunksKernel = -1;
        private int _settleMotionVectorsKernel = -1;
        private int _computeMatricesBatchedKernel = -1;
        private int _scatterUploadInstancesKernel = -1;
        private int _scatterUploadIntsKernel = -1;
        private int _scatterClearInstancesKernel = -1;
        private int _scatterInitFadeStatesKernel = -1;
        private int _scatterWriteSHKernel = -1;
        private int _trsPatchInstancesKernel = -1;
        private int _copyInstanceBufferKernel = -1;
        private int _copyRotScaleBufferKernel = -1;
        private int _scatterWriteColorsKernel = -1;
        private int _scatterWriteSigOverridesKernel = -1;
        private int _scatterWriteSignaturesKernel = -1;
        private int _shiftAllInstancesKernel = -1;
        private int _shiftAllChunksKernel = -1;

        private bool _gpuCullingReady;

        // granular buffer binding dirty flags
        [Flags]
        private enum BufferBindingFlags
        {
            None = 0,
            ChunkBuffer = 1 << 0,
            PoolRefs = 1 << 1,
            Instances = 1 << 2,
            Signatures = 1 << 3,
            BucketMapping = 1 << 4,
            DrawBuckets = 1 << 5,
            ArgsToBucket = 1 << 6,
            ProtoCrossfade = 1 << 7,
            All = 0xFFFF
        }
        private BufferBindingFlags _dirtyBufferBindings = BufferBindingFlags.All;

        private CommandBuffer _cullingCmd;

        // cached shader property IDs
        private static readonly int _ID_AnimatedPoolCount = Shader.PropertyToID("_AnimatedPoolCount");
        private static readonly int _ID_AnimatedPools = Shader.PropertyToID("_AnimatedPools");
        private static readonly int _ID_ArgsToBucket = Shader.PropertyToID("_ArgsToBucket");
        private static readonly int _ID_BucketCount = Shader.PropertyToID("_BucketCount");
        private static readonly int _ID_CameraPosition = Shader.PropertyToID("_CameraPosition");
        private static readonly int _ID_CascadeCount = Shader.PropertyToID("_CascadeCount");
        private static readonly int _ID_CascadePlaneCounts = Shader.PropertyToID("_CascadePlaneCounts");
        private static readonly int _ID_CascadePlanes = Shader.PropertyToID("_CascadePlanes");
        private static readonly int _ID_CascadeSpheres = Shader.PropertyToID("_CascadeSpheres");
        private static readonly int _ID_DeltaTime = Shader.PropertyToID("_DeltaTime");
        private static readonly int _ID_DrawBuckets = Shader.PropertyToID("_DrawBuckets");
        private static readonly int _ID_DrawCommandCount = Shader.PropertyToID("_DrawCommandCount");
        private static readonly int _ID_FadeStates = Shader.PropertyToID("_FadeStates");
        private static readonly int _ID_FrustumPlanes = Shader.PropertyToID("_FrustumPlanes");
        private static readonly int _ID_ImproperShadowFrustumCull = Shader.PropertyToID("_ImproperShadowFrustumCull");
        private static readonly int _ID_SceneShadowDistanceSq = Shader.PropertyToID("_SceneShadowDistanceSq");
        private static readonly int _ID_IndirectArgs = Shader.PropertyToID("_IndirectArgs");
        private static readonly int _ID_InitialVisibleCount = Shader.PropertyToID("_InitialVisibleCount");
        private static readonly int _ID_InstanceMultiplierShift = Shader.PropertyToID("_InstanceMultiplierShift");
        private static readonly int _ID_Instances = Shader.PropertyToID("_Instances");
        private static readonly int _ID_CullMatrices = Shader.PropertyToID("_CullMatrices");
        private static readonly int _ID_ScreenRatioScale = Shader.PropertyToID("_ScreenRatioScale");
        private static readonly int _ID_CpuVisibleChunkIds = Shader.PropertyToID("_CpuVisibleChunkIds");
        private static readonly int _ID_CpuVisibleChunkCount = Shader.PropertyToID("_CpuVisibleChunkCount");
        private static readonly int _ID_PoolRefs = Shader.PropertyToID("_PoolRefs");
        private static readonly int _ID_Signatures = Shader.PropertyToID("_Signatures");

        private static readonly int _ID_IsOrthographic = Shader.PropertyToID("_IsOrthographic");
        private static readonly int _ID_ShadowArgsToBucket = Shader.PropertyToID("_ShadowArgsToBucket");
        private static readonly int _ID_ShadowDrawBuckets = Shader.PropertyToID("_ShadowDrawBuckets");
        private static readonly int _ID_ShadowDrawCommandCount = Shader.PropertyToID("_ShadowDrawCommandCount");
        private static readonly int _ID_ShadowIndirectArgs = Shader.PropertyToID("_ShadowIndirectArgs");
        private static readonly int _ID_ShadowVisibilityBuffer = Shader.PropertyToID("_ShadowVisibilityBuffer");
        private static readonly int _ID_SkipIntermediateLODs = Shader.PropertyToID("_SkipIntermediateLODs");
        private static readonly int _ID_SnapFadeStates = Shader.PropertyToID("_SnapFadeStates");
        private static readonly int _ID_AnimatedCrossfadeMode = Shader.PropertyToID("_AnimatedCrossfadeMode");
        private static readonly int _ID_ProtoCrossfadeStates = Shader.PropertyToID("_ProtoCrossfadeStates");
        private static readonly int _ID_Chunks = Shader.PropertyToID("_Chunks");
        private static readonly int _ID_VisibilityBuffer = Shader.PropertyToID("_VisibilityBuffer");
        private static readonly int _ID_VisibleChunkCount = Shader.PropertyToID("_VisibleChunkCount");
        private static readonly int _ID_VisibleChunks = Shader.PropertyToID("_VisibleChunks");
        private static readonly int _ID_VisibleShadowChunkCount = Shader.PropertyToID("_VisibleShadowChunkCount");
        private static readonly int _ID_VisibleShadowChunks = Shader.PropertyToID("_VisibleShadowChunks");
        private static readonly int _ID_CounterBuffer = Shader.PropertyToID("_CounterBuffer");
        private static readonly int _ID_ChunkDispatchArgs = Shader.PropertyToID("_ChunkDispatchArgs");
        // light-space cascade culling (ReceiverSphereCuller port)
        private static readonly int _ID_WorldToLightRotation = Shader.PropertyToID("_WorldToLightRotation");
        private static readonly int _ID_CascadeBlendFactors = Shader.PropertyToID("_CascadeBlendFactors");
        private static readonly int _ID_ApplyCascadeLimits = Shader.PropertyToID("_ApplyCascadeLimits");
        private static readonly int _ID_LightPositionRange = Shader.PropertyToID("_LightPositionRange");
        private static readonly int _ID_LightFacingPlanes = Shader.PropertyToID("_LightFacingPlanes");
        private static readonly int _ID_LightFacingPlaneCount = Shader.PropertyToID("_LightFacingPlaneCount");
        private static readonly int _ID_HasReceiverSpheres = Shader.PropertyToID("_HasReceiverSpheres");
        // perspective receiver cull planes (spot/point shadow tightening)
        private static readonly int _ID_ReceiverCullPlanes = Shader.PropertyToID("_ReceiverCullPlanes");
        private static readonly int _ID_ReceiverCullPlaneCount = Shader.PropertyToID("_ReceiverCullPlaneCount");

        /// <summary>scene shadow distance from the most recent camera. it is per view, so with several
        /// cameras this is only the last one's value - readouts only, never culling.</summary>
        internal float LastSceneShadowDistance
            => _currentCullingContext != null && _currentCullingContext.sceneShadowDistanceSq > 0f
                ? math.sqrt(_currentCullingContext.sceneShadowDistanceSq) : 0f;

        // per-split chunk visibility arrays, pooled and sized to _maxChunks
        private struct ChunkVisibilitySlot
        {
            public NativeArray<bool> cullResults;    // parallel to activeChunks: true = visible
            public NativeArray<int> visibleCount;    // length-1, written by CompactVisibleChunksJob
            public NativeArray<ulong> protoMask;     // sized on demand to the proto breakdown stride
            public NativeArray<int> emitStats;       // [0]=emitted, [1]=before proto filter

            public void Allocate(int maxChunks)
            {
                cullResults = new NativeArray<bool>(maxChunks, Allocator.Persistent);
                visibleCount = new NativeArray<int>(1, Allocator.Persistent);
                emitStats = new NativeArray<int>(2, Allocator.Persistent);
            }

            public void Dispose()
            {
                cullResults.DisposeIfCreated();
                visibleCount.DisposeIfCreated();
                protoMask.DisposeIfCreated();
                emitStats.DisposeIfCreated();
            }
        }

        private readonly Stack<ChunkVisibilitySlot> _visibilitySlotPool = new();
        private readonly Stack<CameraCullingContext> _deferredCameraPool = new();
        private int _visibilitySlotCapacity; // current maxChunks each slot is sized to

        private ChunkVisibilitySlot AcquireVisibilitySlot()
        {
            if (_visibilitySlotPool.Count > 0)
            {
                // a slot in flight during a resize kept the old capacity
                var pooled = _visibilitySlotPool.Pop();
                if (!pooled.cullResults.IsCreated || pooled.cullResults.Length < _visibilitySlotCapacity)
                {
                    pooled.cullResults.DisposeIfCreated();
                    pooled.cullResults = new NativeArray<bool>(_visibilitySlotCapacity, Allocator.Persistent);
                }
                return pooled;
            }
            var slot = new ChunkVisibilitySlot();
            slot.Allocate(_visibilitySlotCapacity);
            return slot;
        }

        private void ReleaseVisibilitySlot(ChunkVisibilitySlot slot)
        {
            _visibilitySlotPool.Push(slot);
        }

        private void DrainVisibilitySlotPool()
        {
            while (_visibilitySlotPool.Count > 0)
                _visibilitySlotPool.Pop().Dispose();
        }

        private void ReleaseSplitVisibilitySlots()
        {
            if (_currentCullingContext == null || _currentCullingContext.splits == null) return;
            for (int s = 0; s < _currentCullingContext.splits.Count; s++)
            {
                if (_currentCullingContext.splits[s].chunkCullJobScheduled)
                    _currentCullingContext.splits[s].chunkCullJobHandle.Complete();
                ReleaseVisibilitySlot(_currentCullingContext.splits[s].visibilitySlot);
            }
        }

        // waits without releasing slots or contexts; callers still own them
        private void CompleteInFlightChunkCullJobs()
        {
            if (_currentCullingContext?.splits != null)
            {
                var cur = _currentCullingContext.splits;
                for (int s = 0; s < cur.Count; s++)
                    if (cur[s].chunkCullJobScheduled)
                        cur[s].chunkCullJobHandle.Complete();
            }

            foreach (var kvp in _deferredContexts)
            {
                var splits = kvp.Value.splits;
                if (splits == null) continue;
                for (int s = 0; s < splits.Count; s++)
                    if (splits[s].chunkCullJobScheduled)
                        splits[s].chunkCullJobHandle.Complete();
            }
        }

        private void DrainOrphanedDeferredContexts(bool clearRequests = false)
        {
            DrainNativeRetestContexts();
            if (clearRequests)
            {
                _deferredCullingCameras.Clear();
                _deferredUseHZB.Clear();
            }
            if (_deferredContexts.Count == 0) return;
            foreach (var kvp in _deferredContexts)
                ReleaseDeferredContext(kvp.Key, kvp.Value);
            _deferredContexts.Clear();
        }

        private void ReleaseDeferredContext(ViewID cameraId, CameraCullingContext ctx)
        {
            ctx.version++;
            _nativeRetestContexts.Remove(cameraId);
            ctx.nativeRetest = false;
            ReleaseShadowViews(ctx);
            if (ctx.splits != null)
            {
                for (int s = 0; s < ctx.splits.Count; s++)
                {
                    if (ctx.splits[s].chunkCullJobScheduled)
                        ctx.splits[s].chunkCullJobHandle.Complete();
                    ReleaseVisibilitySlot(ctx.splits[s].visibilitySlot);
                }
                ctx.splits.Clear();
            }
            _deferredCameraPool.Push(ctx);
        }

        // shadow active chunk list - rebuilt only when dirty
        private NativeArray<int> _shadowActiveChunks;   // compacted list of enabled active chunk IDs
        private int _shadowActiveCount;
        private bool _shadowChunksDirty = true;
        private bool _shadowChunksRebuiltThisFrame; // forces shadow reset dispatch even when count=0

        private JobHandle _shadowSweepHandle;
        private NativeArray<int> _shadowEmitStats; // emit paths without a view context
#if UNITY_EDITOR
        private static readonly ProfilerMarker s_MarkerShadowEmitFence = new ProfilerMarker("BRGIR.ShadowEmitFence");
        private static readonly ProfilerMarker s_MarkerShadowSweepWait = new ProfilerMarker("BRGIR.ShadowSweepWait");
        private static readonly ProfilerMarker s_MarkerCameraEmitFence = new ProfilerMarker("BRGIR.CameraEmitFence");
        private static readonly ProfilerMarker s_MarkerCameraCulling = new ProfilerMarker("BRGIR.CameraCulling");
        private static readonly ProfilerMarker s_MarkerShadowCulling = new ProfilerMarker("BRGIR.ShadowCulling");
        private static readonly ProfilerMarker s_MarkerPickingCulling = new ProfilerMarker("BRGIR.PickingCulling");
        private static readonly ProfilerMarker s_MarkerDeferredCullRecord = new ProfilerMarker("BRGIR.DeferredCullRecord");
        private static readonly ProfilerMarker s_MarkerRebuildShadowChunks = new ProfilerMarker("BRGIR.RebuildShadowChunks");
#endif

        // camera HZB path: compacted CPU-visible chunk IDs uploaded before CullChunks dispatch
        private GraphicsBuffer _cpuVisibleChunkIdsBuffer;

        private void RebuildShadowActiveChunks()
        {
#if UNITY_EDITOR
            using var _rs = s_MarkerRebuildShadowChunks.Auto();
#endif
            int count = 0;
            for (int a = 0; a < _allocatedCount; a++)
            {
                int chunkId = _activeChunks[a];
                if (_chunkEnabled[chunkId] && _chunks[chunkId].maxShadowCascade > 0)
                    _shadowActiveChunks[count++] = chunkId;
            }
            _shadowActiveCount = count;
            _shadowChunksDirty = false;
            _shadowChunksRebuiltThisFrame = true;
        }

        private bool ScheduleShadowProtoSweep(in BatchCullingContext cullingContext, bool isOrtho, ShadowViewContext ctx)
        {
            if (!_shadowActiveChunks.IsCreated || !_chunkProtoBreakdown.IsCreated || _protoBreakdownStride == 0)
                return false;

            // clamp to the gpu's split capacity so the packed masks match _CascadeCount
            int splitCount = math.min(math.min(cullingContext.cullingSplits.Length, kMaxCascades), _shadowSplitCapacity);
            if (splitCount == 0)
                return false;

            for (int c = 0; c < splitCount; c++)
            {
                var split = cullingContext.cullingSplits[c];
                int planeCount = math.min(split.cullingPlaneCount, 6);
                ctx.sweepPlaneCounts[c] = planeCount;
                for (int p = 0; p < planeCount; p++)
                {
                    var plane = cullingContext.cullingPlanes[split.cullingPlaneOffset + p];
                    ctx.sweepPlanes[c * 6 + p] = new float4(plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
                }
            }

            // one snapshot feeds both the sweep below and the gpu instance test, so neither can
            // drift onto another camera's frustum at record time
            ctx.sceneShadowDistanceSq = _currentCullingContext.sceneShadowDistanceSq;

            if (_anyImproperShadowFrustumCulling)
            {
                for (int i = 0; i < 6; i++)
                {
                    var plane = _currentCullingContext.frustumPlanes[i];
                    ctx.cameraFrustumPlanes[i] = plane;
                    ctx.sweepCameraPlanes[i] = new float4(plane.x, plane.y, plane.z, plane.w);
                }
                ctx.cameraFrustumPlaneCount = 6;
            }

            // spot/point: exact range bound, closest-point-on-AABB vs the light sphere
            float3 lightPosition = default;
            float lightRangeSq = 0f;
            if (!isOrtho && TryGetPerspectiveLightRange(cullingContext, out var rangePos, out var rangeVal))
            {
                lightPosition = rangePos;
                lightRangeSq = rangeVal * rangeVal;
            }

            // spot/point: receiver frustum planes, same extraction ExtractShadowView captures
            int receiverPlaneCount = 0;
            if (!isOrtho)
            {
                receiverPlaneCount = ExtractPerspectiveReceiverPlanes(cullingContext);
                for (int i = 0; i < receiverPlaneCount; i++)
                {
                    var p = _receiverCullPlanes[i];
                    ctx.sweepReceiverPlanes[i] = new float4(p.x, p.y, p.z, p.w);
                }
            }

            // directional: receiver-sphere refinement, needs multiple splits with valid spheres
            bool useReceiverSpheres = false;
            float3x3 worldToLightRotation = float3x3.identity;
            if (isOrtho)
            {
                bool allSpheresValid = splitCount > 1;
                for (int c = 0; c < splitCount && allSpheresValid; c++)
                {
                    if (!(cullingContext.cullingSplits[c].sphereRadius > 0f))
                        allSpheresValid = false;
                }

                if (allSpheresValid)
                {
                    float4x4 ltw = (float4x4)cullingContext.localToWorldMatrix;
                    var lightToWorldRotation = new float3x3(ltw.c0.xyz, ltw.c1.xyz, ltw.c2.xyz);
                    worldToLightRotation = math.transpose(lightToWorldRotation);

                    float3 lightDir = -ltw.c2.xyz;
                    int lfCount = 0;
                    for (int i = 0; i < cullingContext.receiverPlaneCount && lfCount < kMaxLightFacingPlanes; i++)
                    {
                        var plane = cullingContext.cullingPlanes[cullingContext.receiverPlaneOffset + i];
                        if (Vector3.Dot(plane.normal, (Vector3)lightDir) >= 0f)
                            lfCount++;
                    }

                    if (lfCount > 0)
                    {
                        useReceiverSpheres = true;
                        for (int c = 0; c < splitCount; c++)
                        {
                            var split = cullingContext.cullingSplits[c];
                            float3 centerLS = math.mul(worldToLightRotation, (float3)split.sphereCenter);
                            ctx.sweepSpheres[c] = new float4(centerLS, split.sphereRadius);
                        }
#if UNITY_EDITOR
                        _debugSweepSphereCount = splitCount;
                        for (int c = 0; c < splitCount; c++)
                        {
                            var split = cullingContext.cullingSplits[c];
                            _debugSweepSpheres[c] = new Vector4(
                                split.sphereCenter.x, split.sphereCenter.y, split.sphereCenter.z, split.sphereRadius);
                        }
#endif
                    }
                }
            }

            // group settings can change while the sweep runs
            int distanceCount = math.min(_prototypeMaxShadowDistance.Length, _protoBreakdownStride);
            NativeArray<float>.Copy(_prototypeMaxShadowDistance, ctx.prototypeShadowDistances, distanceCount);

            ctx.sweepHandle = new ShadowProtoSweepJob
            {
                shadowChunks = _shadowActiveChunks,
                shadowChunkCount = _shadowActiveCount,
                chunks = _chunks,
                chunkLayerMask = _chunkLayerMask,
                protoBreakdown = _chunkProtoBreakdown,
                breakdownStride = _protoBreakdownStride,
                prototypeShadowDistances = ctx.prototypeShadowDistances.GetSubArray(0, distanceCount),
                planes = ctx.sweepPlanes,
                planeCounts = ctx.sweepPlaneCounts,
                splitCount = splitCount,
                applyCascadeLimit = isOrtho,
                useReceiverSpheres = useReceiverSpheres,
                worldToLightRotation = worldToLightRotation,
                spheres = ctx.sweepSpheres,
                receiverPlanes = ctx.sweepReceiverPlanes,
                receiverPlaneCount = receiverPlaneCount,
                lightPosition = lightPosition,
                lightRangeSq = lightRangeSq,
                cameraFrustumPlanes = ctx.sweepCameraPlanes,
                cameraFrustumPlaneCount = ctx.cameraFrustumPlaneCount,
                sceneShadowDistanceSq = ctx.sceneShadowDistanceSq,
                cameraPosition = cullingContext.lodParameters.cameraPosition,
                cullingLayerMask = (uint)cullingContext.cullingLayerMask,
                protoCascadeMask = ctx.protoCascadeMask,
                passingList = ctx.sweepList,
                passingCount = ctx.sweepListCount,
            }.Schedule();
            // kick workers so the sweep overlaps the remaining callback work
            JobHandle.ScheduleBatchedJobs();
            // fold into the global chain so the SystemUpdate/rebuild/shutdown fences cover it
            _shadowSweepHandle = JobHandle.CombineDependencies(_shadowSweepHandle, ctx.sweepHandle);

            ctx.protoMaskStride = _protoBreakdownStride;
            ctx.sweepScheduled = true;
            return true;
        }

#if UNITY_EDITOR
        // gizmo capture for debugDrawReceiverSpheres; call after ctx.sweepHandle completes
        private void CaptureShadowSweepDebug(ShadowViewContext ctx)
        {
            if (!Config.debugDrawReceiverSpheres)
                return;

            _debugSweepChunkCount = math.min(ctx.sweepListCount[0], _debugSweepChunks.Length);
            for (int i = 0; i < _debugSweepChunkCount; i++)
                _debugSweepChunks[i] = _chunks[(int)(ctx.sweepList[i] & 0x00FFFFFF)].bounds;

            // perspective light position + range captured at extract
            _debugSweepLightRange = 0f;
            if (!ctx.isOrthoLight)
            {
                _debugSweepLightPos = ctx.debugSweepLightPos;
                _debugSweepLightRange = ctx.debugSweepLightRange;
            }
        }
#endif

        // per-view occlusion
#if UNITY_EDITOR
        // freeze culling: scene view reuses game camera's culling data
        private bool _frozenCullingValid;
        // persistent scene view buffer sets (not in pool, survive across frames)
        private CullingBufferSet _sceneViewCameraBufferSet;
        private readonly List<CullingBufferSet> _sceneViewShadowBufferSets = new();
        private int _sceneViewShadowCount;
        private bool _shadowReplayStorageActive;
        private uint _shadowCaptureVersion;
        private ViewID _shadowCaptureCameraId;

        internal enum ShadowCaptureState : byte { Invalid, Empty, Filtered, Unfiltered }

        internal sealed class ShadowReplayCapture : IDisposable
        {
            public NativeArray<uint> protoMask;
            public ShadowCaptureState state;
            public uint version;
            public int generation, commandCount, rangeCount, protoCount, splitCapacity, splitCount;
            public ViewID cameraId;
            public BatchPackedCullingViewID viewId;
            public BatchCullingProjectionType projection;
            public BatchCullingFlags flags;
            public ushort excludedSplits;
            public uint layerMask;
            public bool directional;
            public Matrix4x4 localToWorld;
            public Plane[] planes;
            public int planeCount, receiverOffset, receiverCount;
            public readonly CullingSplit[] splits = new CullingSplit[kMaxCascades];
#if DEBUG
            public PerLightShadowStats stats;
#endif

            public void Dispose()
            {
                protoMask.DisposeIfCreated();
                protoMask = default;
                state = ShadowCaptureState.Invalid;
            }

            public bool MatchesView(in BatchCullingContext view)
            {
                return viewId.Equals(view.viewID) && splitCount == view.cullingSplits.Length
                    && projection == view.projectionType && flags == view.cullingFlags
                    && excludedSplits == view.splitExclusionMask && layerMask == view.cullingLayerMask;
            }

            public bool MatchesSplits(in BatchCullingContext view, bool includeReceiver = true)
            {
                if (!localToWorld.Equals(view.localToWorldMatrix)) return false;
                if (includeReceiver)
                {
                    if (planeCount != view.cullingPlanes.Length || receiverOffset != view.receiverPlaneOffset
                        || receiverCount != view.receiverPlaneCount) return false;
                    for (int i = 0; i < planeCount; i++)
                        if (!planes[i].normal.Equals(view.cullingPlanes[i].normal)
                            || planes[i].distance != view.cullingPlanes[i].distance)
                            return false;
                }
                for (int i = 0; i < splitCount; i++)
                {
                    var a = splits[i];
                    var b = view.cullingSplits[i];
                    if (!a.cullingMatrix.Equals(b.cullingMatrix) || !a.sphereCenter.Equals(b.sphereCenter)
                        || a.sphereRadius != b.sphereRadius || a.nearPlane != b.nearPlane
                        || a.cullingPlaneCount != b.cullingPlaneCount
                        || a.cascadeBlendCullingFactor != b.cascadeBlendCullingFactor)
                        return false;
                    for (int p = 0; p < a.cullingPlaneCount; p++)
                    {
                        var planeA = planes[a.cullingPlaneOffset + p];
                        var planeB = view.cullingPlanes[b.cullingPlaneOffset + p];
                        if (!planeA.normal.Equals(planeB.normal) || planeA.distance != planeB.distance)
                            return false;
                    }
                }
                return true;
            }
        }

        private void ReleaseUnusedShadowCaptures()
        {
            if (_shadowReplayStorageActive && !Config.VisualizeCulling)
                ResetShadowCaptures(release: true);
        }

        private void ResetShadowCaptures(bool release = false)
        {
            _shadowSweepHandle.Complete();
            _shadowCaptureVersion++;
            _sceneViewShadowCount = 0;
            if (release) _shadowReplayStorageActive = false;
            foreach (var set in _sceneViewShadowBufferSets)
            {
                if (set?.shadowCapture == null) continue;
                set.shadowCapture.state = ShadowCaptureState.Invalid;
                if (release)
                {
                    set.shadowCapture.Dispose();
                    set.shadowCapture = null;
                }
            }
#if DEBUG
            InvalidateShadowReadbacks();
#endif
        }

        private bool IsShadowCaptureValid(CullingBufferSet set)
        {
            var capture = set?.shadowCapture;
            return capture != null && capture.state != ShadowCaptureState.Invalid
                && capture.version == _shadowCaptureVersion && capture.cameraId.Equals(_shadowCaptureCameraId)
                && capture.generation == _bufferPoolGeneration && capture.commandCount == _shadowDrawCommandCount
                && capture.rangeCount == _shadowDrawRangeCount && capture.protoCount == _protoBreakdownStride
                && capture.splitCapacity == _shadowSplitCapacity
                && (capture.state != ShadowCaptureState.Filtered
                    || (capture.protoMask.IsCreated && capture.protoMask.Length >= capture.protoCount))
                && IsFrozenBufferSetValid(set, _shadowDrawCommandCount);
        }

        private CullingBufferSet FindShadowCapture(in BatchCullingContext view, bool frozenReference)
        {
            CullingBufferSet exact = null;
            CullingBufferSet compatible = null;
            int candidates = 0;
            for (int i = 0; i < _sceneViewShadowCount; i++)
            {
                var set = _sceneViewShadowBufferSets[i];
                if (!IsShadowCaptureValid(set) || !set.shadowCapture.MatchesView(view)) continue;
                compatible = set;
                candidates++;
                if (set.shadowCapture.MatchesSplits(view)) exact = set;
            }
            if (exact != null) return exact;
            // directional cascades follow the camera; ambiguous views require an exact match
            return candidates == 1 && (compatible.shadowCapture.directional || frozenReference
                || compatible.shadowCapture.MatchesSplits(view, includeReceiver: false)) ? compatible : null;
        }

        private void SaveShadowCapture(CullingBufferSet set, in BatchCullingContext view,
            ShadowViewContext ctx, ShadowCaptureState state)
        {
            if (ctx != null) ctx.sweepHandle.Complete();
            _shadowReplayStorageActive = true;
            var capture = set.shadowCapture ??= new ShadowReplayCapture();
            capture.state = ShadowCaptureState.Invalid;
            capture.version = _shadowCaptureVersion;
            capture.cameraId = _shadowCaptureCameraId;
            capture.generation = _bufferPoolGeneration;
            capture.commandCount = _shadowDrawCommandCount;
            capture.rangeCount = _shadowDrawRangeCount;
            capture.protoCount = _protoBreakdownStride;
            capture.splitCapacity = _shadowSplitCapacity;
            capture.splitCount = view.cullingSplits.Length;
            capture.viewId = view.viewID;
            capture.projection = view.projectionType;
            capture.flags = view.cullingFlags;
            capture.excludedSplits = view.splitExclusionMask;
            capture.layerMask = view.cullingLayerMask;
            capture.localToWorld = view.localToWorldMatrix;
            capture.planeCount = view.cullingPlanes.Length;
            capture.receiverOffset = view.receiverPlaneOffset;
            capture.receiverCount = view.receiverPlaneCount;
            if (capture.planes == null || capture.planes.Length < capture.planeCount)
                capture.planes = new Plane[capture.planeCount];
            for (int i = 0; i < capture.planeCount; i++) capture.planes[i] = view.cullingPlanes[i];
#if DEBUG
            var cascadeStats = capture.stats.cascadeInstances;
            if (cascadeStats != null) Array.Clear(cascadeStats, 0, cascadeStats.Length);
            capture.stats = new PerLightShadowStats { cascadeInstances = cascadeStats };
#endif
            if (capture.splitCount > kMaxCascades) return;
            for (int i = 0; i < capture.splitCount; i++) capture.splits[i] = view.cullingSplits[i];
            capture.directional = IsDirectionalShadow(view);
            if (state == ShadowCaptureState.Filtered)
            {
                if (ctx == null || !ctx.sweepScheduled || ctx.protoMaskStride != capture.protoCount) return;
                if (!capture.protoMask.IsCreated || capture.protoMask.Length < capture.protoCount)
                {
                    capture.protoMask.DisposeIfCreated();
                    capture.protoMask = new NativeArray<uint>(capture.protoCount, Allocator.Persistent);
                }
                NativeArray<uint>.Copy(ctx.protoCascadeMask, capture.protoMask, capture.protoCount);
            }
            if (state == ShadowCaptureState.Empty)
                set.IndirectArgsBuffer.SetData(_shadowIndirectArgsTemplate, 0, 0,
                    math.min(_shadowIndirectArgsTemplate.Length, set.IndirectArgsBuffer.count));
            capture.state = state;
        }

        private bool IsFrozenBufferSetValid(CullingBufferSet set, int drawCommandCount) =>
            set != null && set.generation == _bufferPoolGeneration &&
            set.IndirectArgsBuffer != null && set.IndirectArgsBuffer.IsValid() &&
            (long)set.IndirectArgsBuffer.count * set.IndirectArgsBuffer.stride >= (long)drawCommandCount * kIndirectArgsStride &&
            set.VisibilityBuffer != null && set.VisibilityBuffer.IsValid();

        private void ValidateFrozenCullingState()
        {
            if (!_frozenCullingValid) return;

            bool valid = IsFrozenBufferSetValid(_sceneViewCameraBufferSet, _drawCommandCount);
            for (int i = 0; valid && i < _sceneViewShadowCount; i++)
                valid = IsFrozenBufferSetValid(_sceneViewShadowBufferSets[i], _shadowDrawCommandCount);
            if (valid) return;

            _frozenCullingValid = false;
            ResetShadowCaptures();
        }

        private void EnsureSceneViewCameraBufferSet()
        {
            if (_sceneViewCameraBufferSet == null)
                _sceneViewCameraBufferSet = new CullingBufferSet();
            if (_sceneViewCameraBufferSet.generation != _bufferPoolGeneration)
                UpdateBufferSet(_sceneViewCameraBufferSet, _bucketCount, _maxVisibleInstances,
                    _drawCommandCount, "SceneCamera", _buckets, _cameraIndirectArgsTemplate);
        }

        private CullingBufferSet EnsureSceneViewShadowBufferSet(int index)
        {
            while (_sceneViewShadowBufferSets.Count <= index)
                _sceneViewShadowBufferSets.Add(new CullingBufferSet());
            var set = _sceneViewShadowBufferSets[index];
            if (set.generation != _bufferPoolGeneration)
                UpdateBufferSet(set, _shadowBucketCount, _shadowMaxVisibleInstances,
                    _shadowDrawCommandCount, "SceneShadow", _shadowBuckets, _shadowIndirectArgsTemplate);
            return set;
        }
#endif

        // per-camera SRP data, populated in OnBeginCameraRendering, consumed in OnPerformCulling
        // keyed by ViewID from BRGHelpers.GetViewID(camera) (== BRGHelpers.GetViewID(cullingContext.viewID))
        private struct CameraRenderData
        {
            public float lodBias;
            public float sceneShadowDistance;
            public bool excludeFromRendering;
            public BRGHZBBridge.HZBCameraData hzbView0; // per-eye HZB projection data, view1 = view0 when mono
            public BRGHZBBridge.HZBCameraData hzbView1;
            public CameraHZBState hzbState;
            public ViewFadeState viewFadeState;
            public int cameraPoolSnapshot;
            public int shadowPoolSnapshot;
#if UNITY_EDITOR
            public bool isRef, isGame;
#endif
        }
        private readonly Dictionary<ViewID, CameraRenderData> _cameraRenderData = new();
        private bool _currentCameraExcluded;

        private bool _shadowCameraScoped;
        private CameraCullingContext _unscopedCullingContext;
        private ViewID _unscopedLastDeferredCameraId;
        private bool _unscopedCameraExcluded;

        // light-space cascade culling data
        private const int kMaxLightFacingPlanes = 6;
        private float[] _cascadeBlendFactorValues = new float[kMaxCascades];

        // perspective receiver cull planes (light-facing + silhouette, spot/point only)
        private const int kMaxReceiverCullPlanes = 18; // 6 light-facing + 12 silhouette max
        private Vector4[] _receiverCullPlanes = new Vector4[kMaxReceiverCullPlanes];

        // compute shader thread group sizes
        private const int kThreadsInstances = 256;
        private const int kThreadsChunks = 64;
        private const int kThreadsFinalize = 64;
        private const int kThreadsReset = 64;

        /// <summary>
        /// Per-split culling state - one per OnPerformCulling call for a given camera.
        /// Multiple splits occur when DrawRenderersCustomPass triggers additional culling.
        /// </summary>
        private struct DeferredCullContext
        {
            public CullingBufferSet viewSet;
            public ChunkVisibilitySlot visibilitySlot;
            public bool chunkCullJobScheduled;
            public bool emitJobScheduled;
            public JobHandle chunkCullJobHandle;
            public int cpuVisibleChunkCount; // re-read by the native retest phases
        }

        /// <summary>
        /// Per-camera culling state captured in OnPerformCulling and consumed in ExecuteDeferredCulling.
        /// Contains shared camera parameters and a list of per-split contexts.
        /// Also used as frozen state for scene view visualization (editor only).
        /// </summary>
        private class CameraCullingContext
        {
            public uint version;
            public ViewID cameraId;
            public bool preparationRecorded;
            public bool nativePrepared;
            public bool nativeRetest;
            public bool nativeNeedsEarlyVisibility;
            public int nativePhase;
            public int nativeRecordedPhase;
            public bool nativeSequenceValid;
            public int nativeAnimatedCrossfadeMode;

            // camera culling parameters
            public readonly Vector4[] frustumPlanes = new Vector4[6];
            public float sceneShadowDistanceSq;
            public Vector3 cameraPosition;
            public float cameraHalfFOV;
            public bool isOrthographic;
            public float orthoSize;
            // per-subview HZB projection data, mono uses [0]
            public Matrix4x4[] viewProjMatrix = new Matrix4x4[k_MaxHZBSubviews];  // camera-relative VP (view translation removed)
            public Vector4[] facingDir = new Vector4[k_MaxHZBSubviews];            // camera Z axis in world space (toward viewer)
            public Vector4[] radialDir = new Vector4[k_MaxHZBSubviews];            // XY axes of camera frame, normalized
            public Vector4[] hzbCameraPosition = new Vector4[k_MaxHZBSubviews];    // bridge viewOriginWorldSpace (matches VP matrix)
            public CameraHZBState hzbState;
            public bool useHZB;

            // per-dispatch operational state
            public float lodBias;
            public float screenRatioScale;
            public ViewFadeState fadeState;
            public bool shouldDispatchFade;
            public bool shouldSnap;

            // per-split contexts (one per OnPerformCulling call for this camera)
            public List<DeferredCullContext> splits;

            // shadow views queued for this camera's injector pass
            public List<ShadowViewContext> shadowViews;

            

            // editor-only flags
#if UNITY_EDITOR
            public bool isRefCamera;
            public bool isGameCamera;
            public bool debugBypassCulling;
#endif
        }

        // per-light deferred shadow state: sweep job in/outputs plus uniforms captured at
        // callback time for injector-time recording
        private sealed class ShadowViewContext
        {
            public NativeArray<float4> sweepPlanes;
            public NativeArray<int> sweepPlaneCounts;
            public NativeArray<float4> sweepSpheres;
            public NativeArray<float4> sweepReceiverPlanes;
            // camera frustum snapshot shared by the sweep job and the gpu instance test
            public NativeArray<float4> sweepCameraPlanes;
            public readonly Vector4[] cameraFrustumPlanes = new Vector4[6];
            public int cameraFrustumPlaneCount;
            public float sceneShadowDistanceSq;
            public NativeArray<uint> sweepList;
            public NativeArray<int> sweepListCount;
            public NativeArray<uint> protoCascadeMask;
            public NativeArray<float> prototypeShadowDistances;
            public NativeArray<int> emitStats;
            public JobHandle sweepHandle;
            public JobHandle pendingHandle;
            public bool sweepScheduled;
            public int protoMaskStride;

            public readonly Vector4[] cascadePlanes = new Vector4[kMaxCascades * 6];
            public readonly int[] cascadePlaneCounts = new int[8]; // int4[2] on GPU
            public readonly Vector4[] cascadeSpheres = new Vector4[kMaxCascades];
            public readonly Vector4[] cascadeBlendFactors = new Vector4[2];
            public readonly Vector4[] lightFacingPlanes = new Vector4[kMaxLightFacingPlanes];
            public readonly Vector4[] receiverCullPlanes = new Vector4[kMaxReceiverCullPlanes];
            public int cascadeCount;
            public bool isOrthoLight;
            public int lfPlaneCount;
            public bool hasReceiverSpheres;
            public int receiverCullPlaneCount;
            public Vector4 lightPosRange;
            public Matrix4x4 worldToLightRotation;
            public Vector3 cameraPosition;
            public float screenRatioScale;
            public bool isOrthographic;
            public bool hzbTestable;
            public float hzbPixelExpansion;
            public float hzbTranslationScale;
            public CameraHZBState hzbState;
            public bool useProtoFilter;
            public CullingBufferSet viewSet;
            public ViewID lightId;
#if UNITY_EDITOR
            public ViewID ownerCameraId;
            public Vector3 debugSweepLightPos;
            public float debugSweepLightRange;
#endif

            public ShadowViewContext()
            {
                sweepPlanes = new NativeArray<float4>(kMaxCascades * 6, Allocator.Persistent);
                sweepPlaneCounts = new NativeArray<int>(kMaxCascades, Allocator.Persistent);
                sweepSpheres = new NativeArray<float4>(kMaxCascades, Allocator.Persistent);
                sweepReceiverPlanes = new NativeArray<float4>(kMaxReceiverCullPlanes, Allocator.Persistent);
                sweepCameraPlanes = new NativeArray<float4>(6, Allocator.Persistent);
                sweepListCount = new NativeArray<int>(1, Allocator.Persistent);
                emitStats = new NativeArray<int>(2, Allocator.Persistent);
            }

            public void Dispose()
            {
                pendingHandle.Complete();
                sweepPlanes.DisposeIfCreated();
                sweepPlaneCounts.DisposeIfCreated();
                sweepSpheres.DisposeIfCreated();
                sweepReceiverPlanes.DisposeIfCreated();
                sweepCameraPlanes.DisposeIfCreated();
                sweepList.DisposeIfCreated();
                sweepListCount.DisposeIfCreated();
                protoCascadeMask.DisposeIfCreated();
                prototypeShadowDistances.DisposeIfCreated();
                emitStats.DisposeIfCreated();
            }
        }

        private readonly Stack<ShadowViewContext> _shadowViewPool = new();
        private readonly List<ShadowViewContext> _allShadowViewContexts = new();

        private ShadowViewContext AcquireShadowViewContext()
        {
            ShadowViewContext ctx;
            if (_shadowViewPool.Count > 0)
            {
                ctx = _shadowViewPool.Pop();
                // a reused context's prior sweep+emit chain may still be in flight
                ctx.pendingHandle.Complete();
            }
            else
            {
                ctx = new ShadowViewContext();
                _allShadowViewContexts.Add(ctx);
            }

            if (!ctx.sweepList.IsCreated || ctx.sweepList.Length < _shadowActiveChunks.Length)
            {
                ctx.sweepList.DisposeIfCreated();
                ctx.sweepList = new NativeArray<uint>(math.max(1, _shadowActiveChunks.Length), Allocator.Persistent);
            }
            int maskCount = math.max(1, _protoBreakdownStride);
            if (!ctx.protoCascadeMask.IsCreated || ctx.protoCascadeMask.Length < maskCount)
            {
                ctx.protoCascadeMask.DisposeIfCreated();
                ctx.protoCascadeMask = new NativeArray<uint>(maskCount, Allocator.Persistent);
                ctx.prototypeShadowDistances.DisposeIfCreated();
                ctx.prototypeShadowDistances = new NativeArray<float>(maskCount, Allocator.Persistent);
            }

            ctx.sweepHandle = default;
            ctx.pendingHandle = default;
            ctx.sweepScheduled = false;
            ctx.viewSet = null;
            // the sweep can bail before filling these; a pooled context must not bind a prior light's frustum
            ctx.cameraFrustumPlaneCount = 0;
            return ctx;
        }

        private void ReleaseShadowViewContext(ShadowViewContext ctx)
        {
            _shadowViewPool.Push(ctx);
        }

        // returns a camera's queued shadow views to the pool without recording them
        private void ReleaseShadowViews(CameraCullingContext cam)
        {
            if (cam.shadowViews == null) return;
            for (int i = 0; i < cam.shadowViews.Count; i++)
                ReleaseShadowViewContext(cam.shadowViews[i]);
            cam.shadowViews.Clear();
        }

        private void DisposeShadowViewContexts()
        {
            // disposal is terminal: queued views must not drain back into the pool afterwards
            foreach (var kvp in _deferredContexts)
                kvp.Value.shadowViews?.Clear();
            for (int i = 0; i < _allShadowViewContexts.Count; i++)
                _allShadowViewContexts[i].Dispose();
            _allShadowViewContexts.Clear();
            _shadowViewPool.Clear();
        }

        // per-camera deferred culling flags, keyed by camera instance ID
        // set by BRGCullingInjector in beginCameraRendering, consumed in OnPerformCullingCamera
        private readonly HashSet<ViewID> _deferredCullingCameras = new();
        private readonly Dictionary<ViewID, bool> _deferredUseHZB = new();

        /// <summary>
        /// Called by injector to enqueue deferred culling for a specific camera.
        /// Per-camera keying prevents nested Camera.Render() from consuming the outer camera's flag.
        /// </summary>
        internal void EnqueueDeferredCulling(ViewID cameraId, bool useHZB)
        {
            _deferredCullingCameras.Add(cameraId);
            _deferredUseHZB[cameraId] = useHZB;
        }

        // per-camera deferred contexts keyed by camera instance ID
        private readonly Dictionary<ViewID, CameraCullingContext> _deferredContexts = new();
        internal bool HasPendingDeferredCulling => _deferredContexts.Count > 0;

        // active camera - set when storing/retrieving from dict
        private CameraCullingContext _currentCullingContext;
        // last deferred camera ID
        private ViewID _lastDeferredCameraId;

        internal readonly struct DeferredCullingView
        {
            private readonly CameraCullingContext _context;
            private readonly uint _version;
            public ViewID CameraId { get; }

            private DeferredCullingView(ViewID cameraId, CameraCullingContext context)
            {
                CameraId = cameraId;
                _context = context;
                _version = context.version;
            }

            public static DeferredCullingView Capture(BRGRenderer brg, ViewID cameraId) =>
                (brg._deferredContexts.TryGetValue(cameraId, out var context) ||
                    brg._nativeRetestContexts.TryGetValue(cameraId, out context))
                    ? new DeferredCullingView(cameraId, context) : default;

            private bool IsValid => _context != null && _context.version == _version;

            public bool IsPending(BRGRenderer brg) => IsValid &&
                brg._deferredContexts.TryGetValue(CameraId, out var context) && ReferenceEquals(context, _context);

            public bool IsCurrent(BRGRenderer brg) => IsValid && ReferenceEquals(brg._currentCullingContext, _context);

            public bool IsNative => IsValid && _context.nativeRetest;

            public void RecordPreparation()
            {
                if (IsValid) _context.preparationRecorded = true;
            }

            public void SetHZBCameraData(in BRGHZBBridge.HZBCameraData data, int subview = 0)
            {
                if (!IsValid) return;
                _context.viewProjMatrix[subview] = data.viewProjMatrix;
                _context.hzbCameraPosition[subview] = data.viewOriginWorldSpace;
                _context.facingDir[subview] = data.facingDirWorldSpace;
                _context.radialDir[subview] = data.radialDirWorldSpace;
            }

            public void RecordNativeRead()
            {
                if (IsNative && _context.nativeRecordedPhase < 0)
                    _context.nativeNeedsEarlyVisibility = true;
            }

            public void RecordNativePhase(int phase)
            {
                if (!IsNative) return;
                _context.nativeSequenceValid &= phase == _context.nativeRecordedPhase + 1;
                _context.nativeRecordedPhase = phase;
            }

            public bool ActivateNative(BRGRenderer brg, int phase)
            {
                if (!IsNative || !_context.nativePrepared || _context.nativePhase != phase - 1 ||
                    _context.splits[0].viewSet.generation != brg._bufferPoolGeneration) return false;
                brg._currentCullingContext = _context;
                return true;
            }

            public void ExecuteNative(BRGRenderer brg, CommandBuffer cmd, int phase, bool atlasBound)
            {
                if (IsNative) brg.ExecuteNativeRetest(cmd, _context, phase, atlasBound);
            }

            public int SplitCount => IsValid ? _context.splits?.Count ?? 0 : 0;
            public int ShadowViewCount => IsValid ? _context.shadowViews?.Count ?? 0 : 0;
            public RTHandle HZBRTHandle => IsValid && _context.hzbState?.input.valid == true ? _context.hzbState.input.texture : null;
            public RTHandle HZBOutputRTHandle => IsValid ? _context.hzbState?.hzbRTHandle : null;

            public CullingBufferSet GetSplitBuffers(int index) => _context.splits[index].viewSet;
            public CullingBufferSet GetShadowBuffers(int index) => _context.shadowViews[index].viewSet;
        }

        // callback invoked after CacheCameraCullingContext stores a deferred context.
        // URP injector subscribes to enqueue render passes at the right time (during
        // context.Cull, inside RenderSingleCameraInternal) instead of beginCameraRendering
        // (which is vulnerable to nested Camera.Render clearing the pass queue).
        internal static Action<ViewID> OnDeferredCullingCached;

        // installed by the URP/HDRP injector: core cannot reach either pipeline's shadow distance itself
        // (URP asset property, HDRP volume component). returns 0 when unavailable, meaning no limit
        public static Func<Camera, float> SceneShadowDistanceProvider;

        #endregion

        #region GPU Culling
        
        // bind shared read-only buffers to kernels using granular dirty flags
        private void BindSharedBuffers()
        {
            if (cullingShader == null || !_chunkSystemInitialized || _gpuSignatureBuffer == null) return;
            if (_dirtyBufferBindings == BufferBindingFlags.None) return;  // nothing to bind

#if UNITY_EDITOR
            // the editor can reset compute keywords along with the bindings
            if (UseRawIndirectArgs) cullingShader.EnableKeyword(_rawIndirectArgsKeyword);
#endif

            // bind ChunkBuffer
            if ((_dirtyBufferBindings & BufferBindingFlags.ChunkBuffer) != 0 && _chunkBuffer != null)
            {
                if (_cullChunksKernel >= 0)
                    cullingShader.SetBuffer(_cullChunksKernel, _ID_Chunks, _chunkBuffer);
                if (_cullInstancesKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesKernel, _ID_Chunks, _chunkBuffer);
                if (_cullChunksShadowFromListKernel >= 0)
                    cullingShader.SetBuffer(_cullChunksShadowFromListKernel, _ID_Chunks, _chunkBuffer);
                if (_cullInstancesShadowKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_Chunks, _chunkBuffer);
            }

            // bind PoolRefs
            if ((_dirtyBufferBindings & BufferBindingFlags.PoolRefs) != 0 && _poolRefBuffer != null)
            {
                if (_cullInstancesKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesKernel, _ID_PoolRefs, _poolRefBuffer);
                if (_cullInstancesShadowKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_PoolRefs, _poolRefBuffer);
            }

            // bind Instances + InstanceRotScale
            if ((_dirtyBufferBindings & BufferBindingFlags.Instances) != 0 && _instanceBuffer != null)
            {
                if (_cullInstancesKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesKernel, _ID_Instances, _instanceBuffer);
                if (_cullInstancesShadowKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_Instances, _instanceBuffer);
                if (_matrixBuffer != null)
                {
                    if (_cullInstancesKernel >= 0)
                        cullingShader.SetBuffer(_cullInstancesKernel, _ID_CullMatrices, _matrixBuffer);
                    if (_cullInstancesShadowKernel >= 0)
                        cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_CullMatrices, _matrixBuffer);
                }
                if (uploadShader != null)
                {
                    if (_updateFadeStatesPerInstanceKernel >= 0)
                    {
                        uploadShader.SetBuffer(_updateFadeStatesPerInstanceKernel, _ID_Instances, _instanceBuffer);
                        if (_matrixBuffer != null)
                            uploadShader.SetBuffer(_updateFadeStatesPerInstanceKernel, _ID_CullMatrices, _matrixBuffer);
                    }
                    if (_updateFadeStatesPerPrototypeKernel >= 0)
                    {
                        uploadShader.SetBuffer(_updateFadeStatesPerPrototypeKernel, _ID_Instances, _instanceBuffer);
                        if (_matrixBuffer != null)
                            uploadShader.SetBuffer(_updateFadeStatesPerPrototypeKernel, _ID_CullMatrices, _matrixBuffer);
                    }
                }
            }

            // bind Signatures
            if ((_dirtyBufferBindings & BufferBindingFlags.Signatures) != 0 && _gpuSignatureBuffer != null)
            {
                if (_cullInstancesKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesKernel, _ID_Signatures, _gpuSignatureBuffer);
                if (_cullInstancesShadowKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_Signatures, _gpuSignatureBuffer);
                if (uploadShader != null)
                {
                    if (_updateFadeStatesPerInstanceKernel >= 0)
                        uploadShader.SetBuffer(_updateFadeStatesPerInstanceKernel, _ID_Signatures, _gpuSignatureBuffer);
                    if (_updateFadeStatesPerPrototypeKernel >= 0)
                        uploadShader.SetBuffer(_updateFadeStatesPerPrototypeKernel, _ID_Signatures, _gpuSignatureBuffer);
                }
            }

            // bind ArgsToBucket
            if ((_dirtyBufferBindings & BufferBindingFlags.ArgsToBucket) != 0)
            {
                if (_finalizeDrawArgsKernel >= 0 && _argsToBucketBuffer != null)
                    cullingShader.SetBuffer(_finalizeDrawArgsKernel, _ID_ArgsToBucket, _argsToBucketBuffer);
                if (_finalizeShadowDrawArgsKernel >= 0 && _shadowArgsToBucketBuffer != null)
                    cullingShader.SetBuffer(_finalizeShadowDrawArgsKernel, _ID_ShadowArgsToBucket, _shadowArgsToBucketBuffer);
            }

            // bind ProtoCrossfadeStates
            if ((_dirtyBufferBindings & BufferBindingFlags.ProtoCrossfade) != 0 && _protoCrossfadeBuffer != null)
            {
                if (_cullInstancesKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesKernel, _ID_ProtoCrossfadeStates, _protoCrossfadeBuffer);
                if (_cullInstancesShadowKernel >= 0)
                    cullingShader.SetBuffer(_cullInstancesShadowKernel, _ID_ProtoCrossfadeStates, _protoCrossfadeBuffer);
            }

            _dirtyBufferBindings = BufferBindingFlags.None;
        }
        
        // dispatch compute with profiler markers
        private void CmdDispatchCull(CommandBuffer cmd, string name, int kernel, int groupsX)
        {
#if DEBUG
            cmd.BeginSample(name);
#endif
            DispatchSafe(cmd, cullingShader, kernel, groupsX);
#if DEBUG
            cmd.EndSample(name);
#endif
        }

        // indirect dispatch with profiler markers
        private void CmdDispatchCullIndirect(CommandBuffer cmd, string name, int kernel, GraphicsBuffer argsBuffer,
            int maxChunkCount, bool compacted)
        {
#if DEBUG
            cmd.BeginSample(name);
#endif
            if (compacted && maxChunkCount > kDispatchMaxX)
            {
                cmd.SetComputeBufferParam(cullingShader, _finalizeVisibleChunkArgsKernel, _ID_CounterBuffer, argsBuffer);
                cmd.DispatchCompute(cullingShader, _finalizeVisibleChunkArgsKernel, 1, 1, 1);
            }
            cmd.SetComputeBufferParam(cullingShader, kernel, _ID_ChunkDispatchArgs, argsBuffer);
            cmd.DispatchCompute(cullingShader, kernel, argsBuffer, 0);
#if DEBUG
            cmd.EndSample(name);
#endif
        }

        // allocate draw command + draw range output arrays for BRG callback
        private static unsafe void InitDrawCommandOutput(
            BatchCullingOutputDrawCommands* drawCommands, int cmdCount, int rangeCount)
        {
            int alignment = UnsafeUtility.AlignOf<long>();
            drawCommands->indirectDrawCommands = (BatchDrawCommandIndirect*)UnsafeUtility.Malloc(
                cmdCount * UnsafeUtility.SizeOf<BatchDrawCommandIndirect>(),
                UnsafeUtility.AlignOf<BatchDrawCommandIndirect>(),
                Allocator.TempJob);
            drawCommands->drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                rangeCount * UnsafeUtility.SizeOf<BatchDrawRange>(),
                alignment,
                Allocator.TempJob);
            drawCommands->drawCommands = null;
            drawCommands->visibleInstances = null;
            #if UNITY_6000_3_OR_NEWER
            drawCommands->drawCommandPickingEntityIds = null;
            #else
            drawCommands->drawCommandPickingInstanceIDs = null;
            #endif
            drawCommands->instanceSortingPositions = null;
            drawCommands->instanceSortingPositionFloatCount = 0;
        }

        /// <summary>
        /// Deferred path: extract all needed values from BatchCullingContext (ref struct),
        /// schedule Umbra occlusion job, and copy template buffers. Returns job handle to Unity.
        /// Compute dispatches happen later in ExecuteDeferredCulling, which calls .Complete() explicitly.
        /// </summary>
        private JobHandle CacheCameraCullingContext(in BatchCullingContext cullingContext, CullingBufferSet viewSet, ViewID cameraId, in CameraRenderData camData)
        {
            bool isFirstSplit = !_deferredContexts.ContainsKey(cameraId);

            if (isFirstSplit)
            {
                // per-camera setup (first split only)
                _currentCullingContext = _deferredCameraPool.Count > 0 ? _deferredCameraPool.Pop() : new CameraCullingContext();
                _currentCullingContext.version++;
                _currentCullingContext.cameraId = cameraId;
                _currentCullingContext.nativeRetest = false;
                _currentCullingContext.preparationRecorded = false;
                _currentCullingContext.nativePrepared = false;

                // extract frustum planes
                int planeCount = math.min(cullingContext.cullingPlanes.Length, 6);
                var frustumPlanes = _currentCullingContext.frustumPlanes;
                for (int i = 0; i < planeCount; i++)
                {
                    var plane = cullingContext.cullingPlanes[i];
                    frustumPlanes[i] = new Vector4(
                        plane.normal.x, plane.normal.y,
                        plane.normal.z, plane.distance);
                }
                for (int i = planeCount; i < 6; i++)
                    frustumPlanes[i] = Vector4.zero;

                // extract LOD parameters
                var lodParams = cullingContext.lodParameters;
                _currentCullingContext.cameraPosition = lodParams.cameraPosition;
                _currentCullingContext.isOrthographic = lodParams.isOrthographic;
                _currentCullingContext.orthoSize = lodParams.orthoSize;
                float fov = lodParams.fieldOfView;
                _currentCullingContext.cameraHalfFOV = fov > 0f ? math.tan(math.radians(fov * 0.5f)) : 0.5f;
                _currentCullingContext.sceneShadowDistanceSq = camData.sceneShadowDistance * camData.sceneShadowDistance;
                _currentCullingContext.viewProjMatrix[0] = camData.hzbView0.viewProjMatrix;
                _currentCullingContext.facingDir[0] = camData.hzbView0.facingDirWorldSpace;
                _currentCullingContext.radialDir[0] = camData.hzbView0.radialDirWorldSpace;
                _currentCullingContext.hzbCameraPosition[0] = camData.hzbView0.viewOriginWorldSpace;
                _currentCullingContext.viewProjMatrix[1] = camData.hzbView1.viewProjMatrix;
                _currentCullingContext.facingDir[1] = camData.hzbView1.facingDirWorldSpace;
                _currentCullingContext.radialDir[1] = camData.hzbView1.radialDirWorldSpace;
                _currentCullingContext.hzbCameraPosition[1] = camData.hzbView1.viewOriginWorldSpace;
                _currentCullingContext.hzbState = camData.hzbState;
                _currentCullingContext.useHZB = _deferredUseHZB.Remove(cameraId, out var useHZB) && useHZB;

                // freeze culling (editor only)
#if UNITY_EDITOR
                _currentCullingContext.cameraId = cameraId;
                _currentCullingContext.isRefCamera = camData.isRef;
                _currentCullingContext.isGameCamera = camData.isGame;
                _currentCullingContext.debugBypassCulling = Config.debugDisableCPUChunkCulling;
                if (!Config.VisualizeCulling)
                    _frozenCullingValid = false;
#endif

                // precompute screen ratio scale
                _currentCullingContext.lodBias = QualitySettings.lodBias * _lodBias * camData.lodBias;
                if (_currentCullingContext.isOrthographic)
                    _currentCullingContext.screenRatioScale = _currentCullingContext.orthoSize > 0f ? _currentCullingContext.lodBias / (2f * _currentCullingContext.orthoSize) : 0f;
                else
                    _currentCullingContext.screenRatioScale = _currentCullingContext.cameraHalfFOV > 0f ? _currentCullingContext.lodBias / (2f * _currentCullingContext.cameraHalfFOV) : 0f;

                // resolve fade buffer
                _currentCullingContext.fadeState = camData.viewFadeState;

                // evaluate fade state mutations
                _currentCullingContext.shouldDispatchFade = false;
                _currentCullingContext.shouldSnap = false;
                if (_currentCullingContext.fadeState?.FadeStateBuffer != null && _anyPrototypeUsesAnimatedCrossfade)
                {
                    bool isPerProtoMode = Config.animatedCrossfadeMode == AnimatedCrossfadeMode.PerPrototype;
                    int activeKernel = isPerProtoMode
                        ? _updateFadeStatesPerPrototypeKernel
                        : _updateFadeStatesPerInstanceKernel;

                    if (activeKernel >= 0)
                    {
                        var fadeState = camData.viewFadeState;
                        if (_renderCycleCounter != fadeState.lastFadeUpdateFrame)
                        {
                            fadeState.lastFadeUpdateFrame = _renderCycleCounter;
#if UNITY_EDITOR
                            fadeState.CalculateDeltaTime();
#endif
                            _currentCullingContext.shouldSnap = fadeState.snapRequested;
                            if (fadeState.snapRequested) fadeState.snapRequested = false;

                            if (!(isPerProtoMode && !_anyPrototypeBoundary && !_currentCullingContext.shouldSnap))
                                _currentCullingContext.shouldDispatchFade = true;
                        }
                    }
                }

                // init splits list
                if (_currentCullingContext.splits == null)
                    _currentCullingContext.splits = new List<DeferredCullContext>(2);
                else
                    _currentCullingContext.splits.Clear();
            }
            else
            {
                // subsequent split for same camera
                _currentCullingContext = _deferredContexts[cameraId];
            }

            // per-split setup (every call)

            var visSlot = AcquireVisibilitySlot();
            int protoMaskWords = math.max(1, (_protoBreakdownStride + 63) >> 6);
            if (!visSlot.protoMask.IsCreated || visSlot.protoMask.Length < protoMaskWords)
            {
                visSlot.protoMask.DisposeIfCreated();
                visSlot.protoMask = new NativeArray<ulong>(protoMaskWords, Allocator.Persistent);
            }
            var split = new DeferredCullContext { viewSet = viewSet, visibilitySlot = visSlot };

            // schedule CPU chunk cull job - each split has its own visibility arrays
            JobHandle chunkCullJobHandle = default;

            bool debugBypassCulling;
#if UNITY_EDITOR
            debugBypassCulling = _currentCullingContext.debugBypassCulling;
#else
            debugBypassCulling = false;
#endif
            if (!debugBypassCulling)
            {
                IntPtr occBuffer = Config.useBakedOcclusionCulling
                    ? BRGOcclusionBridge.GetOcclusionBuffer(cullingContext)
                    : IntPtr.Zero;
#if DEBUG
                if (Config.enableDebugLogging)
                    Debug.Log($"[BRG] occlusionBuffer: 0x{occBuffer.ToInt64():X}, cc.occlusionBuffer: 0x{BRGOcclusionBridge.GetOcclusionBuffer(cullingContext).ToInt64():X}, useBaked: {Config.useBakedOcclusionCulling}");
#endif

                chunkCullJobHandle = new ChunkCullJob
                {
                    activeChunks = _activeChunks,
                    chunkEnabled = _chunkEnabled,
                    chunks = _chunks,
                    chunkLayerMask = _chunkLayerMask,
                    cullResults = visSlot.cullResults,
                    occlusionBuffer = occBuffer,
                    cameraPosition = _currentCullingContext.cameraPosition,
                    cullingLayerMask = (uint)cullingContext.cullingLayerMask,
                    plane0 = _currentCullingContext.frustumPlanes[0],
                    plane1 = _currentCullingContext.frustumPlanes[1],
                    plane2 = _currentCullingContext.frustumPlanes[2],
                    plane3 = _currentCullingContext.frustumPlanes[3],
                    plane4 = _currentCullingContext.frustumPlanes[4],
                    plane5 = _currentCullingContext.frustumPlanes[5],
                }.Schedule(_allocatedCount, 64);

                chunkCullJobHandle = new CompactVisibleChunksJob
                {
                    cullResults = visSlot.cullResults,
                    activeChunks = _activeChunks,
                    activeChunkCount = _allocatedCount,
                    visibleChunkIds = viewSet.CpuVisibleChunkIds,
                    visibleCount = visSlot.visibleCount,
                    protoBreakdown = _chunkProtoBreakdown,
                    breakdownStride = _chunkProtoBreakdown.IsCreated ? _protoBreakdownStride : 0,
                    protoMask = visSlot.protoMask,
                }.Schedule(chunkCullJobHandle);

                split.chunkCullJobScheduled = true;
                split.chunkCullJobHandle = chunkCullJobHandle;
            }

            _currentCullingContext.splits.Add(split);
            _deferredContexts[cameraId] = _currentCullingContext;
            _lastDeferredCameraId = cameraId;

            if (isFirstSplit)
                OnDeferredCullingCached?.Invoke(cameraId);

            return chunkCullJobHandle;
        }

        /// <summary>
        /// Deferred path: record all GPU culling dispatches on a CommandBuffer from the render pass.
        /// Called from the URP/HDRP injector passes and the sync fallback. Completes chunk cull job explicitly.
        /// </summary>
        internal void ExecuteDeferredCulling(CommandBuffer cmd, ViewID cameraId, bool skipHZBTextureBinding = false)
        {
            if (!_deferredContexts.TryGetValue(cameraId, out var cam)) return;
#if UNITY_EDITOR
            using var _dc = s_MarkerDeferredCullRecord.Auto();
#endif
            _deferredContexts.Remove(cameraId);

            _currentCullingContext = cam;
            if (cam.nativeRetest && (!cam.nativeSequenceValid || cam.nativeRecordedPhase != 2))
            {
                cam.nativeRetest = false;
                cam.useHZB = false;
                _nativeRetestContexts.Remove(cameraId);
                if (!_warnedIncompleteNativeRetest)
                {
                    _warnedIncompleteNativeRetest = true;
                    Debug.LogWarning("[BRGIR] The native retest sequence is incomplete. This camera will render conservatively.");
                }
            }
            ValidateHZBInput(cam.hzbState, cam);

            if (cullingShader == null || !_gpuCullingReady)
            {
                ReleaseShadowViews(_currentCullingContext);
                ReleaseSplitVisibilitySlots();
                AbortNativeRetestPreparation(_currentCullingContext);
                return;
            }

            // rebind shared read-only buffers if dirty
            if (_dirtyBufferBindings != BufferBindingFlags.None)
                BindSharedBuffers();

            var fadeBuffer = _currentCullingContext.fadeState?.FadeStateBuffer;
            if (!_chunkSystemInitialized || _allocatedCount == 0 || _cullChunksKernel < 0 || fadeBuffer == null)
            {
                ReleaseShadowViews(_currentCullingContext);
                ReleaseSplitVisibilitySlots();
                AbortNativeRetestPreparation(_currentCullingContext);
                return;
            }

            bool hzbActive = _currentCullingContext.useHZB && IsGPUOcclusionEnabled;

            // fade state dispatch (once per camera, not per split); recorded before the shadow
            // views so their instance culls read updated _FadeStates
            RecordPendingFadeDispatch(cmd, out bool fadeRecorded);
            if (fadeRecorded) _currentCullingContext.shouldDispatchFade = false;

            if (_currentCullingContext.shadowViews != null && _currentCullingContext.shadowViews.Count > 0)
            {
                var shadowViews = _currentCullingContext.shadowViews;
                for (int i = 0; i < shadowViews.Count; i++)
                {
                    var sctx = shadowViews[i];
                    sctx.sweepHandle.Complete();
#if UNITY_EDITOR
                    CaptureShadowSweepDebug(sctx);
#endif
                    // the atlas may have been recreated between callback and render func
                    if (sctx.hzbTestable && !(sctx.hzbState != null && sctx.hzbState.IsTestable))
                        sctx.hzbTestable = false;

                    if (sctx.useProtoFilter)
                    {
                        bool anyProto = false;
                        for (int p = 0; p < sctx.protoMaskStride && !anyProto; p++)
                            anyProto = sctx.protoCascadeMask[p] != 0;

                        // no instances near this light: the emit produced zero commands, skip the dispatches
                        if (!anyProto)
                        {
#if UNITY_EDITOR
                            if (_showChunkCullInfo)
                                CaptureShadowChunkCullInfo(cmd, sctx, false);
#endif
#if DEBUG && UNITY_EDITOR
                            RecordShadowEmitStats(new ShadowViewKey(sctx.ownerCameraId, sctx.lightId), 0, 0, true);
#endif
                            ReleaseShadowViewContext(sctx);
                            continue;
                        }
                    }
                    RecordShadowUniforms(cmd, sctx);
                    RecordShadowDispatch(cmd, sctx, fadeBuffer);
                    ReleaseShadowViewContext(sctx);
                }
                shadowViews.Clear();
            }

            bool prepareCameraDraws = !cam.nativeRetest || cam.nativeNeedsEarlyVisibility;
            if (prepareCameraDraws)
            {
                // per-camera uniforms (set once)
                cmd.SetComputeVectorArrayParam(cullingShader, _ID_FrustumPlanes, _currentCullingContext.frustumPlanes);
                SetCameraLodUniforms(cmd, _currentCullingContext.cameraPosition, _currentCullingContext.screenRatioScale,
                    _currentCullingContext.isOrthographic, (int)Config.animatedCrossfadeMode);

                // HZB keyword + uniforms
                cmd.DisableKeyword(cullingShader, _retestEnabledKeyword);
                var hzbState = _currentCullingContext.hzbState;
                if (hzbActive && !HZBRetestActive && hzbState != null && hzbState.IsTestable)
                {
                    // rotation needs no expansion: the test projects with the previous frame's
                    // matrices, and occlusion depends on the viewpoint, not where it looks
                    BindHZBTest(cmd, hzbState, Config.hzbPixelExpansion, HZBTranslationScale(hzbState, _currentCullingContext));
                    if (!skipHZBTextureBinding)
                    {
                        cmd.SetComputeTextureParam(cullingShader, _cullChunksKernel, _ID_HZBTexture, hzbState.input.texture?.rt);
                        cmd.SetComputeTextureParam(cullingShader, _cullInstancesKernel, _ID_HZBTexture, hzbState.input.texture?.rt);
                    }
                }
                else
                {
                    cmd.DisableKeyword(cullingShader, _hzbEnabledKeyword);
                }
            }

            bool skipCullChunks = !hzbActive;

            // per-split GPU culling dispatch
            for (int s = 0; s < _currentCullingContext.splits.Count; s++)
            {
                var split = _currentCullingContext.splits[s];
                var viewSet = split.viewSet;
                var visSlot = split.visibilitySlot;
                if (viewSet == null || viewSet.DrawBucketBuffer == null || viewSet.VisibilityBuffer == null)
                {
                    if (split.chunkCullJobScheduled)
                        split.chunkCullJobHandle.Complete();
                    ReleaseVisibilitySlot(visSlot);
                    continue;
                }

                // complete this split's CPU chunk cull job
                if (split.chunkCullJobScheduled)
#if UNITY_EDITOR
                    using (s_MarkerCameraEmitFence.Auto())
#endif
                        split.chunkCullJobHandle.Complete();

#if DEBUG && UNITY_EDITOR
                if (s == 0 && split.emitJobScheduled)
                    RecordCameraEmitStats(cameraId, visSlot.emitStats[0], visSlot.emitStats[1]);
#endif

                // populate visible chunk list if no job was scheduled (bypass/frozen)
                if (!split.chunkCullJobScheduled)
                {
                    for (int a = 0; a < _allocatedCount; a++)
                        viewSet.CpuVisibleChunkIds[a] = _activeChunks[a];
                    visSlot.visibleCount[0] = _allocatedCount;
#if DEBUG
                    StatOcclusionPass = _allocatedCount;
                    StatOcclusionFail = 0;
#endif
                }
#if DEBUG
                else
                {
                    int visCount = visSlot.visibleCount[0];
                    StatOcclusionPass = visCount;
                    StatOcclusionFail = _allocatedCount - visCount;
                }
#endif

                int cpuVisCount = visSlot.visibleCount[0];
#if DEBUG && UNITY_EDITOR
                if (s == 0)
                    RecordCameraChunkCullStats(cameraId, cpuVisCount);
#endif

                // the native retest phases re-dispatch the first split with this count
                if (s == 0)
                {
                    split.cpuVisibleChunkCount = cpuVisCount;
                    _currentCullingContext.splits[0] = split;
                }

                ReleaseVisibilitySlot(visSlot);

                if (!prepareCameraDraws) continue;

                if (skipCullChunks)
                {
                    if (cpuVisCount > 0 && viewSet.VisibleChunksBuffer != null)
                        cmd.SetBufferData(viewSet.VisibleChunksBuffer, viewSet.CpuVisibleChunkIds, 0, 0, cpuVisCount);
                }
                else
                {
                    if (cpuVisCount > 0 && _cpuVisibleChunkIdsBuffer != null)
                        cmd.SetBufferData(_cpuVisibleChunkIdsBuffer, viewSet.CpuVisibleChunkIds, 0, 0, cpuVisCount);
                }

                // reset buckets, args, counters
                DispatchResetCullingState(cmd, viewSet.DrawBucketBuffer, viewSet.IndirectArgsBuffer,
                    viewSet.VisibleChunkCountBuffer,
                    _bucketCount, _drawCommandCount,
                    skipCullChunks ? cpuVisCount : 0);

                // no visible chunks - reset zeroed the args, skip GPU culling
                if (cpuVisCount == 0)
                {
#if UNITY_EDITOR
                    if (_showChunkCullInfo)
                        CaptureCameraChunkCullInfo(cmd, viewSet, cameraId, s, 0, false);
#endif
                    continue;
                }

                // bind per-split output buffers
                cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_DrawBuckets, viewSet.DrawBucketBuffer);
                cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_VisibilityBuffer, viewSet.VisibilityBuffer);
                cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_VisibleChunks, viewSet.VisibleChunksBuffer);
                cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_FadeStates, fadeBuffer);

                if (!skipCullChunks)
                {
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_VisibleChunks, viewSet.VisibleChunksBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_VisibleChunkCount, viewSet.VisibleChunkCountBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_CpuVisibleChunkIds, _cpuVisibleChunkIdsBuffer);
                    cmd.SetComputeIntParam(cullingShader, _ID_CpuVisibleChunkCount, cpuVisCount);

                    CmdDispatchCull(cmd, "BRGIR.CullChunks", _cullChunksKernel,
                        (int)math.ceil(cpuVisCount / (float)kThreadsChunks));
                }

                CmdDispatchCullIndirect(cmd, "BRGIR.CullInstances", _cullInstancesKernel, viewSet.VisibleChunkCountBuffer,
                    cpuVisCount, !skipCullChunks);

                DispatchFinalizeDrawArgs(cmd, viewSet);

#if UNITY_EDITOR
                if (_showChunkCullInfo && !cam.nativeRetest)
                    CaptureCameraChunkCullInfo(cmd, viewSet, cameraId, s, cpuVisCount, !skipCullChunks);
                if (s == 0 && !cam.nativeRetest)
                    RequestCameraReadback(cmd, viewSet, cameraId);
#endif
            }

            cam.nativePrepared = true;

#if UNITY_EDITOR
            if (!cam.nativeRetest && _currentCullingContext.splits != null && _currentCullingContext.splits.Count > 0)
                DispatchDebugSphereCompaction(cmd, _currentCullingContext.splits[0].viewSet);
#endif

            if (!cam.nativeRetest)
                _deferredCameraPool.Push(_currentCullingContext);
        }

        internal bool HZBRetestActive => Config.useHZBRetestPass;

        /// <summary>
        /// Reset bucket instanceCounts, indirect args instanceCounts, and counter buffer
        /// in a single dispatch. Replaces CopyBufferx2 + ResetCounter (3 dispatches -> 1).
        /// </summary>
        private void DispatchResetCullingState(CommandBuffer cmd,
            GraphicsBuffer bucketBuffer, GraphicsBuffer argsBuffer,
            GraphicsBuffer counterBuffer,
            int bucketCount, int drawCommandCount,
            int initialVisibleCount = 0)
        {
            int k = _resetCullingStateKernel;
            cmd.SetComputeBufferParam(cullingShader, k, _ID_DrawBuckets, bucketBuffer);
            cmd.SetComputeBufferParam(cullingShader, k, _ID_IndirectArgs, argsBuffer);
            cmd.SetComputeBufferParam(cullingShader, k, _ID_CounterBuffer, counterBuffer);
            cmd.SetComputeIntParam(cullingShader, _ID_BucketCount, bucketCount);
            cmd.SetComputeIntParam(cullingShader, _ID_DrawCommandCount, drawCommandCount);
            cmd.SetComputeIntParam(cullingShader, _ID_InitialVisibleCount, initialVisibleCount);

            int groups = (int)math.ceil(math.max(bucketCount, drawCommandCount) / (float)kThreadsReset);
            groups = math.max(groups, 1);

            CmdDispatchCull(cmd, "BRGIR.ResetCullingState", k, groups);
        }

        private void DispatchFinalizeDrawArgs(CommandBuffer cmd, CullingBufferSet viewSet)
        {
            cmd.SetComputeBufferParam(cullingShader, _finalizeDrawArgsKernel, _ID_DrawBuckets, viewSet.DrawBucketBuffer);
            cmd.SetComputeBufferParam(cullingShader, _finalizeDrawArgsKernel, _ID_IndirectArgs, viewSet.IndirectArgsBuffer);

            int totalCameraCmds = _drawCommandCount;
            cmd.SetComputeIntParam(cullingShader, _ID_DrawCommandCount, totalCameraCmds);
#if ENABLE_VR_MODULE
            int instanceMultiplierShift = (UnityEngine.XR.XRSettings.enabled && !SystemInfo.supportsMultiview) ? 1 : 0;
            cmd.SetComputeIntParam(cullingShader, _ID_InstanceMultiplierShift, instanceMultiplierShift);
#endif
#if DEBUG
            cmd.BeginSample("BRGIR.FinalizeDrawArgs");
#endif
            DispatchSafe(cmd, cullingShader, _finalizeDrawArgsKernel,
                (int)math.ceil(totalCameraCmds / (float)kThreadsFinalize));
#if DEBUG
            cmd.EndSample("BRGIR.FinalizeDrawArgs");
#endif
        }

        // spot/point light position + range from the split 0 projection far plane. plane tests alone
        // pass large AABBs outside the light sphere (per-plane p-vertex corner false positives), so
        // the sphere-vs-AABB range test is the authoritative distance bound for perspective lights.
        // the far plane row depends on the depth convention (standard r3-r2, reversed-z r2, gl r3+r2):
        // evaluate all candidates, keep the largest positive distance - near planes sit behind the apex
        private static bool TryGetPerspectiveLightRange(in BatchCullingContext cullingContext, out float3 lightPos, out float range)
        {
            lightPos = default;
            range = 0f;
            if (cullingContext.cullingSplits.Length == 0) return false;

            lightPos = ((float4x4)cullingContext.localToWorldMatrix).c3.xyz;

            var m = cullingContext.cullingSplits[0].cullingMatrix;
            var r2 = new float4(m.m20, m.m21, m.m22, m.m23);
            var r3 = new float4(m.m30, m.m31, m.m32, m.m33);
            range = math.max(SignedPlaneDistance(r3 - r2, lightPos),
                    math.max(SignedPlaneDistance(r2, lightPos),
                             SignedPlaneDistance(r3 + r2, lightPos)));
            return range > 0f && math.isfinite(range);
        }

        private static float SignedPlaneDistance(float4 plane, float3 point)
        {
            float len = math.length(plane.xyz);
            return len > 1e-6f ? (math.dot(plane.xyz, point) + plane.w) / len : float.NegativeInfinity;
        }

        // perspective receiver cull planes for spot/point lights (ReceiverPlanes.Create port).
        // fills _receiverCullPlanes and returns the count; shared by ExtractShadowView and the proto sweep
        private int ExtractPerspectiveReceiverPlanes(in BatchCullingContext cullingContext)
        {
            int receiverCullPlaneCount = 0;
            int rcvCount = cullingContext.receiverPlaneCount;
            int rcvOffset = cullingContext.receiverPlaneOffset;

            if (rcvCount > 0)
            {
                float3 lightPos = ((float4x4)cullingContext.localToWorldMatrix).c3.xyz;
                int planeSignBits = 0;

                // pass 1: classify receiver planes by light position (perspective test)
                for (int i = 0; i < rcvCount; i++)
                {
                    var plane = cullingContext.cullingPlanes[rcvOffset + i];
                    float distance = plane.GetDistanceToPoint((Vector3)lightPos);
                    if (distance < 0f)
                    {
                        planeSignBits |= (1 << i);
                    }
                    else if (receiverCullPlaneCount < kMaxReceiverCullPlanes)
                    {
                        _receiverCullPlanes[receiverCullPlaneCount++] = new Vector4(
                            plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
                    }
                }

                // pass 2: silhouette edge planes (only when 6 receiver planes = full frustum)
                // pairs of frustum planes with opposing light-facing signs form silhouette edges
                if (rcvCount == 6)
                {
                    for (int i = 0; i < rcvCount; i++)
                    {
                        for (int j = i + 1; j < rcvCount; j++)
                        {
                            if ((i / 2) == (j / 2)) continue; // same frustum axis pair
                            if ((((planeSignBits >> i) ^ (planeSignBits >> j)) & 1) == 0) continue; // same sign

                            // consistent ordering: non-sign-bit (light-facing) plane first
                            var (idxA, idxB) = (((planeSignBits >> i) & 1) == 0) ? (i, j) : (j, i);
                            var pA = cullingContext.cullingPlanes[rcvOffset + idxA];
                            var pB = cullingContext.cullingPlanes[rcvOffset + idxB];

                            float4 eqA = new float4(pA.normal, pA.distance);
                            float4 eqB = new float4(pB.normal, pB.distance);

                            // Plücker line of plane intersection: m = d1*n2 - d2*n1, t = cross(n1, n2)
                            float3 m = eqA.w * eqB.xyz - eqB.w * eqA.xyz;
                            float3 t = math.cross(eqA.xyz, eqB.xyz);

                            // plane containing line and point (perspective): n = m + cross(t, p), d = -dot(m, p)
                            float3 normal = m + math.cross(t, lightPos);
                            float dist = -math.dot(m, lightPos);

                            float len = math.length(normal);
                            if (len > 1e-6f && receiverCullPlaneCount < kMaxReceiverCullPlanes)
                            {
                                float invLen = 1f / len;
                                _receiverCullPlanes[receiverCullPlaneCount++] = new Vector4(
                                    normal.x * invLen, normal.y * invLen, normal.z * invLen, dist * invLen);
                            }
                        }
                    }
                }
            }
            return receiverCullPlaneCount;
        }

        // captures plane/sphere extraction and every per-light uniform value into ctx at
        // callback time; RecordShadowUniforms/RecordShadowDispatch record them into a cmd later
        private bool ExtractShadowView(BatchCullingContext cullingContext, ShadowViewContext ctx)
        {
#if DEBUG
            using var _sc = s_MarkerShadowCullPrepare.Auto();
#endif
            if (cullingShader == null || !_gpuCullingReady)
                return false;
            if (!_chunkSystemInitialized || _allocatedCount == 0 || _cullChunksShadowFromListKernel < 0)
                return false;
            GraphicsBuffer shadowFadeCheck = _currentCullingContext?.fadeState?.FadeStateBuffer;
            if (shadowFadeCheck == null || !shadowFadeCheck.IsValid())
                return false;
            if (_shadowActiveCount == 0 && !_shadowChunksRebuiltThisFrame)
                return false;

            // ensure shared buffers are bound (shadow culling can fire before camera dispatch on first frame)
            if (_dirtyBufferBindings != BufferBindingFlags.None)
                BindSharedBuffers();

            // shadow contexts always carry splits on unity 6 (spot=1, point<=6, directional=cascades);
            // without splits there is nothing to cull, skip so the caller zeroes the args
            int cascadeCount = cullingContext.cullingSplits.Length;
            if (cascadeCount == 0)
                return false;

            // ortho culling matrix = directional; spot/point are perspective
            var m0 = cullingContext.cullingSplits[0].cullingMatrix;
            bool isOrthoLight = m0[15] == 1f && m0[11] == 0f && m0[7] == 0f && m0[3] == 0f;
            int receiverCullPlaneCount = 0;
            
            int lfPlaneCount = 0;

            // per-split planes + light-space cascade data (directional cascades or spot/point faces)
            if (cascadeCount > _shadowSplitCapacity)
                _pendingShadowSplitWiden = true;
            cascadeCount = math.min(cascadeCount, _shadowSplitCapacity);

            // light transform - worldToLightRotation for light-space capsule test
            // cullingContext.localToWorldMatrix is the light's local-to-world transform
            float4x4 ltw = (float4x4)cullingContext.localToWorldMatrix;
            float3x3 lightToWorldRotation = new float3x3(ltw.c0.xyz, ltw.c1.xyz, ltw.c2.xyz);
            float3x3 worldToLightRotation = math.transpose(lightToWorldRotation);

            for (int c = 0; c < cascadeCount; c++)
            {
                var split = cullingContext.cullingSplits[c];
                ctx.cascadePlaneCounts[c] = math.min(split.cullingPlaneCount, 6);

                for (int p = 0; p < ctx.cascadePlaneCounts[c]; p++)
                {
                    var plane = cullingContext.cullingPlanes[split.cullingPlaneOffset + p];
                    ctx.cascadePlanes[c * 6 + p] = new Vector4(plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
                }

                // transform cascade sphere center to light space (ReceiverSphereCuller.Create port)
                float3 centerWS = (float3)split.sphereCenter;
                float3 centerLS = math.mul(worldToLightRotation, centerWS);
                ctx.cascadeSpheres[c] = new Vector4(centerLS.x, centerLS.y, centerLS.z, split.sphereRadius);
                _cascadeBlendFactorValues[c] = split.cascadeBlendCullingFactor;
            }

            // zero out unused cascade plane counts and spheres
            for (int c = cascadeCount; c < kMaxCascades; c++)
            {
                ctx.cascadePlaneCounts[c] = 0;
                ctx.cascadeSpheres[c] = Vector4.zero;
                _cascadeBlendFactorValues[c] = 0f;
            }

            // extract light-facing receiver planes (ReceiverPlanes.Create port)
            // only valid when multiple splits with valid spheres
            bool allSpheresValid = cascadeCount > 1;
            for (int c = 0; c < cascadeCount && allSpheresValid; c++)
            {
                if (!(cullingContext.cullingSplits[c].sphereRadius > 0f))
                    allSpheresValid = false;
            }

            if (allSpheresValid)
            {
                float3 lightDir = -ltw.c2.xyz; // negative Z axis of light = light direction
                int receiverPlaneCount = cullingContext.receiverPlaneCount;
                int receiverPlaneOffset = cullingContext.receiverPlaneOffset;
                for (int i = 0; i < receiverPlaneCount && lfPlaneCount < kMaxLightFacingPlanes; i++)
                {
                    var plane = cullingContext.cullingPlanes[receiverPlaneOffset + i];
                    if (Vector3.Dot(plane.normal, (Vector3)lightDir) >= 0f)
                    {
                        ctx.lightFacingPlanes[lfPlaneCount] = new Vector4(
                            plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
                        lfPlaneCount++;
                    }
                }
            }
            else if (isOrthoLight)
            {
                // no valid spheres (single cascade): cull casters against receiver planes instead
                float3 lightDir = -ltw.c2.xyz;
                int rcvCount = cullingContext.receiverPlaneCount;
                int rcvOffset = cullingContext.receiverPlaneOffset;
                int planeSignBits = 0;

                // pass 1: keep light-facing receiver planes
                for (int i = 0; i < rcvCount; i++)
                {
                    var plane = cullingContext.cullingPlanes[rcvOffset + i];
                    if (Vector3.Dot(plane.normal, (Vector3)lightDir) < 0f)
                    {
                        planeSignBits |= (1 << i);
                        continue;
                    }

                    var eq = new Vector4(plane.normal.x, plane.normal.y, plane.normal.z, plane.distance);
                    if (receiverCullPlaneCount < kMaxReceiverCullPlanes)
                        ctx.receiverCullPlanes[receiverCullPlaneCount++] = eq;
                    if (lfPlaneCount < kMaxLightFacingPlanes)
                        ctx.lightFacingPlanes[lfPlaneCount++] = eq;
                }

                // pass 2: silhouette edge planes, ortho variant (normal perpendicular to light dir)
                if (rcvCount == 6)
                {
                    for (int i = 0; i < rcvCount; i++)
                    {
                        for (int j = i + 1; j < rcvCount; j++)
                        {
                            if ((i / 2) == (j / 2)) continue; // same frustum axis pair
                            if ((((planeSignBits >> i) ^ (planeSignBits >> j)) & 1) == 0) continue; // same sign

                            var (idxA, idxB) = (((planeSignBits >> i) & 1) == 0) ? (i, j) : (j, i);
                            var pA = cullingContext.cullingPlanes[rcvOffset + idxA];
                            var pB = cullingContext.cullingPlanes[rcvOffset + idxB];

                            float4 eqA = new float4(pA.normal, pA.distance);
                            float4 eqB = new float4(pB.normal, pB.distance);

                            // Plucker line of plane intersection: m = d1*n2 - d2*n1, t = cross(n1, n2)
                            float3 m2 = eqA.w * eqB.xyz - eqB.w * eqA.xyz;
                            float3 t = math.cross(eqA.xyz, eqB.xyz);

                            // plane containing line with normal perpendicular to light dir
                            float3 normal = math.cross(t, lightDir);
                            float dist = -math.dot(m2, lightDir);

                            float len = math.length(normal);
                            if (len > 1e-6f && receiverCullPlaneCount < kMaxReceiverCullPlanes)
                            {
                                float invLen = 1f / len;
                                ctx.receiverCullPlanes[receiverCullPlaneCount++] = new Vector4(
                                    normal.x * invLen, normal.y * invLen, normal.z * invLen, dist * invLen);
                            }
                        }
                    }
                }
            }

            // extract perspective receiver cull planes for spot/point lights (ReceiverPlanes.Create port)
            // these tighten shadow frustum by rejecting casters whose shadows can't reach the camera
            if (!isOrthoLight)
            {
                receiverCullPlaneCount = ExtractPerspectiveReceiverPlanes(cullingContext);
                for (int i = 0; i < receiverCullPlaneCount; i++)
                    ctx.receiverCullPlanes[i] = _receiverCullPlanes[i];
            }

            // shadow LOD parameters from culling context (per-view, not Camera.main)
            var shadowLodParams = cullingContext.lodParameters;
            ctx.cameraPosition = shadowLodParams.cameraPosition;
            float shadowFov = shadowLodParams.fieldOfView;
            float cameraHalfFOV = shadowFov > 0f ? math.tan(math.radians(shadowFov * 0.5f)) : 0.5f;
            ctx.isOrthographic = shadowLodParams.isOrthographic;
            float orthoSize = shadowLodParams.orthoSize;

            float lodBias = _currentCullingContext.lodBias;
            if (ctx.isOrthographic)
                ctx.screenRatioScale = orthoSize > 0f ? lodBias / (2f * orthoSize) : 0f;
            else
                ctx.screenRatioScale = cameraHalfFOV > 0f ? lodBias / (2f * cameraHalfFOV) : 0f;

            // shadow caster occlusion vs the owning camera's prev-frame HZB (directional only)
            var shadowHzbState = (Config.shadowCasterOcclusion && isOrthoLight && IsGPUOcclusionEnabled &&
                _currentCullingContext != null && _currentCullingContext.useHZB)
                ? _currentCullingContext.hzbState : null;
            bool shadowHZBTestable = shadowHzbState != null && shadowHzbState.IsTestable;
#if UNITY_EDITOR
            if (Config.VisualizeCulling)
                shadowHZBTestable = false;
#endif
            ctx.hzbState = shadowHzbState;
            ctx.hzbTestable = shadowHZBTestable;
            ctx.hzbPixelExpansion = shadowHZBTestable ? Config.hzbPixelExpansion : 0f;
            ctx.hzbTranslationScale = shadowHZBTestable ? HZBTranslationScale(shadowHzbState, _currentCullingContext) : 0f;

            // light-space cascade culling uniforms (ReceiverSphereCuller port)
            // Unity Matrix4x4 column-major maps 1:1 to HLSL
            Matrix4x4 wlrMat = Matrix4x4.identity;
            wlrMat.SetColumn(0, new Vector4(worldToLightRotation.c0.x, worldToLightRotation.c0.y, worldToLightRotation.c0.z, 0));
            wlrMat.SetColumn(1, new Vector4(worldToLightRotation.c1.x, worldToLightRotation.c1.y, worldToLightRotation.c1.z, 0));
            wlrMat.SetColumn(2, new Vector4(worldToLightRotation.c2.x, worldToLightRotation.c2.y, worldToLightRotation.c2.z, 0));
            ctx.worldToLightRotation = wlrMat;
            ctx.cascadeBlendFactors[0] = new Vector4(
                _cascadeBlendFactorValues[0], _cascadeBlendFactorValues[1],
                _cascadeBlendFactorValues[2], _cascadeBlendFactorValues[3]);
            ctx.cascadeBlendFactors[1] = new Vector4(
                _cascadeBlendFactorValues[4], _cascadeBlendFactorValues[5], 0f, 0f);

            ctx.lightPosRange = Vector4.zero;
            if (!isOrthoLight && TryGetPerspectiveLightRange(cullingContext, out var rangeLightPos, out var rangeValue))
                ctx.lightPosRange = new Vector4(rangeLightPos.x, rangeLightPos.y, rangeLightPos.z, rangeValue);

            ctx.cascadeCount = cascadeCount;
            ctx.isOrthoLight = isOrthoLight;
            ctx.lfPlaneCount = lfPlaneCount;
            ctx.hasReceiverSpheres = allSpheresValid && lfPlaneCount > 0;
            ctx.receiverCullPlaneCount = receiverCullPlaneCount;

#if UNITY_EDITOR
            // gizmo capture, perspective part: light position + range (max provided-plane distance)
            if (Config.debugDrawReceiverSpheres && !isOrthoLight)
            {
                var gizmoLightPos = (Vector3)ltw.c3.xyz;
                var split0 = cullingContext.cullingSplits[0];
                float maxDist = 0f;
                for (int p = 0; p < split0.cullingPlaneCount; p++)
                    maxDist = math.max(maxDist, cullingContext.cullingPlanes[split0.cullingPlaneOffset + p].GetDistanceToPoint(gizmoLightPos));
                ctx.debugSweepLightPos = gizmoLightPos;
                ctx.debugSweepLightRange = maxDist;
            }
#endif
            return true;
        }

        // records ctx's per-light uniforms; injector time when deferred, callback time on the fallback
        private void RecordShadowUniforms(CommandBuffer cmd, ShadowViewContext ctx)
        {
            cmd.SetComputeIntParam(cullingShader, _ID_CascadeCount, ctx.cascadeCount);
            cmd.SetComputeIntParam(cullingShader, _ID_ApplyCascadeLimits, ctx.isOrthoLight ? 1 : 0);

            if (ctx.hzbTestable)
            {
                BindHZBTest(cmd, ctx.hzbState, ctx.hzbPixelExpansion, ctx.hzbTranslationScale);
                cmd.SetComputeIntParam(cullingShader, _ID_HZBShadowSegments, Config.hzbShadowSegments);
                cmd.SetComputeTextureParam(cullingShader, _cullChunksShadowFromListKernel, _ID_HZBTexture, ctx.hzbState.input.texture?.rt);
                cmd.SetComputeTextureParam(cullingShader, _cullInstancesShadowKernel, _ID_HZBTexture, ctx.hzbState.input.texture?.rt);
            }
            else
            {
                cmd.DisableKeyword(cullingShader, _hzbEnabledKeyword);
            }
            cmd.SetComputeIntParams(cullingShader, _ID_CascadePlaneCounts, ctx.cascadePlaneCounts);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_CascadePlanes, ctx.cascadePlanes);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_CascadeSpheres, ctx.cascadeSpheres);
            cmd.SetComputeMatrixParam(cullingShader, _ID_WorldToLightRotation, ctx.worldToLightRotation);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_CascadeBlendFactors, ctx.cascadeBlendFactors);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_LightFacingPlanes, ctx.lightFacingPlanes);
            cmd.SetComputeIntParam(cullingShader, _ID_LightFacingPlaneCount, ctx.lfPlaneCount);
            cmd.SetComputeIntParam(cullingShader, _ID_HasReceiverSpheres, ctx.hasReceiverSpheres ? 1 : 0);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_ReceiverCullPlanes, ctx.receiverCullPlanes);
            cmd.SetComputeIntParam(cullingShader, _ID_ReceiverCullPlaneCount, ctx.receiverCullPlaneCount);
            cmd.SetComputeVectorParam(cullingShader, _ID_LightPositionRange, ctx.lightPosRange);
            // camera planes are free during shadow dispatches: the camera path rebinds them for its own
            // dispatches, which are always recorded after every shadow view for that camera.
            // set unconditionally so a prior light cannot leave the test enabled with stale planes
            cmd.SetComputeIntParam(cullingShader, _ID_ImproperShadowFrustumCull, ctx.cameraFrustumPlaneCount > 0 ? 1 : 0);
            cmd.SetComputeFloatParam(cullingShader, _ID_SceneShadowDistanceSq, ctx.sceneShadowDistanceSq);
            if (ctx.cameraFrustumPlaneCount > 0)
                cmd.SetComputeVectorArrayParam(cullingShader, _ID_FrustumPlanes, ctx.cameraFrustumPlanes);
            SetCameraLodUniforms(cmd, ctx.cameraPosition, ctx.screenRatioScale, ctx.isOrthographic,
                (int)Config.animatedCrossfadeMode);
        }

        private void SetCameraLodUniforms(CommandBuffer cmd, Vector3 cameraPosition, float screenRatioScale,
            bool isOrthographic, int animatedCrossfadeMode)
        {
            cmd.SetComputeVectorParam(cullingShader, _ID_CameraPosition, cameraPosition);
            cmd.SetComputeFloatParam(cullingShader, _ID_ScreenRatioScale, screenRatioScale);
            cmd.SetComputeIntParam(cullingShader, _ID_IsOrthographic, isOrthographic ? 1 : 0);
            cmd.SetComputeIntParam(cullingShader, _ID_AnimatedCrossfadeMode, animatedCrossfadeMode);
        }

        private void RecordPendingFadeDispatch(CommandBuffer cmd, out bool fadeRecorded)
        {
            fadeRecorded = false;
            if (_currentCullingContext.shouldDispatchFade && uploadShader != null)
            {
                bool isPerProtoMode = Config.animatedCrossfadeMode == AnimatedCrossfadeMode.PerPrototype;
                int activeKernel = isPerProtoMode
                    ? _updateFadeStatesPerPrototypeKernel
                    : _updateFadeStatesPerInstanceKernel;

                if (activeKernel >= 0)
                {
                    cmd.SetComputeVectorParam(uploadShader, _ID_CameraPosition, _currentCullingContext.cameraPosition);
                    cmd.SetComputeFloatParam(uploadShader, _ID_ScreenRatioScale, _currentCullingContext.screenRatioScale);
                    cmd.SetComputeFloatParam(uploadShader, _ID_DeltaTime, _currentCullingContext.fadeState.DeltaTime * EffectiveCrossfadeTimeScale);
                    cmd.SetComputeIntParam(uploadShader, _ID_SkipIntermediateLODs, Config.skipIntermediateLODs ? 1 : 0);
                    cmd.SetComputeIntParam(uploadShader, _ID_AnimatedCrossfadeMode, (int)Config.animatedCrossfadeMode);
                    cmd.SetComputeIntParam(uploadShader, _ID_IsOrthographic, _currentCullingContext.isOrthographic ? 1 : 0);

                    int animatedPoolCount = _animatedCrossfadePools.Length;
                    if (animatedPoolCount > 0 && _animatedPoolsBuffer != null)
                    {
                        cmd.SetComputeIntParam(uploadShader, _ID_AnimatedPoolCount, animatedPoolCount);
                        cmd.SetComputeIntParam(uploadShader, _ID_SnapFadeStates, _currentCullingContext.shouldSnap ? 1 : 0);
                        cmd.SetComputeBufferParam(uploadShader, activeKernel, _ID_FadeStates, _currentCullingContext.fadeState.FadeStateBuffer);
                        cmd.SetComputeBufferParam(uploadShader, activeKernel, _ID_AnimatedPools, _animatedPoolsBuffer);
                        if (isPerProtoMode && _protoCrossfadeBuffer != null)
                            cmd.SetComputeBufferParam(uploadShader, activeKernel, _ID_ProtoCrossfadeStates, _protoCrossfadeBuffer);
                        int animatedSlots = animatedPoolCount * kPoolSize;
                        int fadeGroups = (int)math.ceil(animatedSlots / (float)kThreadsInstances);
                        CmdDispatchUpload(cmd, isPerProtoMode ? "BRGIR.UpdateFadeStatesProto" : "BRGIR.UpdateFadeStatesInst",
                            activeKernel, fadeGroups);
                    }

                    fadeRecorded = true;
                }
            }
        }

        // per-view binds and sweep-dependent culling dispatches; the sweep list is the sole
        // chunk source. requires ctx.sweepHandle completed
        private void RecordShadowDispatch(CommandBuffer cmd, ShadowViewContext ctx, GraphicsBuffer shadowFade)
        {
            var shadowSet = ctx.viewSet;

            // per-view shadow buffer binds
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesShadowKernel, _ID_ShadowDrawBuckets, shadowSet.DrawBucketBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesShadowKernel, _ID_ShadowVisibilityBuffer, shadowSet.VisibilityBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesShadowKernel, _ID_VisibleShadowChunks, shadowSet.VisibleChunksBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesShadowKernel, _ID_FadeStates, shadowFade);
            cmd.SetComputeBufferParam(cullingShader, _finalizeShadowDrawArgsKernel, _ID_ShadowDrawBuckets, shadowSet.DrawBucketBuffer);
            cmd.SetComputeBufferParam(cullingShader, _finalizeShadowDrawArgsKernel, _ID_ShadowIndirectArgs, shadowSet.IndirectArgsBuffer);

            int listCount = ctx.sweepListCount[0];
#if DEBUG && UNITY_EDITOR
            RecordShadowChunkCullStats(new ShadowViewKey(ctx.ownerCameraId, ctx.lightId), listCount);
            if (shadowSet.shadowCapture != null) shadowSet.shadowCapture.stats.cpuChunks = listCount;
#endif

            // hzb caster occlusion is the one gate the cpu cannot run
            if (ctx.hzbTestable && ctx.lfPlaneCount > 0)
            {
                // residual kernel: hzb capsule test over the cpu list, recompacts on gpu
                DispatchResetCullingState(cmd, shadowSet.DrawBucketBuffer, shadowSet.IndirectArgsBuffer,
                    shadowSet.VisibleChunkCountBuffer,
                    _shadowBucketCount, _shadowDrawCommandCount);

                cmd.SetComputeIntParam(cullingShader, _ID_CpuVisibleChunkCount, listCount);
                cmd.SetComputeBufferParam(cullingShader, _cullChunksShadowFromListKernel, _ID_CpuVisibleChunkIds, _cpuVisibleChunkIdsBuffer);
                cmd.SetComputeBufferParam(cullingShader, _cullChunksShadowFromListKernel, _ID_VisibleShadowChunks, shadowSet.VisibleChunksBuffer);
                cmd.SetComputeBufferParam(cullingShader, _cullChunksShadowFromListKernel, _ID_VisibleShadowChunkCount, shadowSet.VisibleChunkCountBuffer);
                if (listCount > 0)
                {
                    cmd.SetBufferData(_cpuVisibleChunkIdsBuffer, ctx.sweepList, 0, 0, listCount);
                    CmdDispatchCull(cmd, "BRGIR.CullChunksShadowFromList", _cullChunksShadowFromListKernel,
                        (int)math.ceil(listCount / (float)kThreadsChunks));
                }
            }
            else
            {
                // cpu list is final: seed the counters, no chunk kernel
                DispatchResetCullingState(cmd, shadowSet.DrawBucketBuffer, shadowSet.IndirectArgsBuffer,
                    shadowSet.VisibleChunkCountBuffer,
                    _shadowBucketCount, _shadowDrawCommandCount, listCount);
                if (listCount > 0)
                    cmd.SetBufferData(shadowSet.VisibleChunksBuffer, ctx.sweepList, 0, 0, listCount);
            }

            CmdDispatchCullIndirect(cmd, "BRGIR.CullInstancesShadow", _cullInstancesShadowKernel, shadowSet.VisibleChunkCountBuffer,
                listCount, ctx.hzbTestable && ctx.lfPlaneCount > 0);

            // finalize shadow draw args
            int totalShadowCmds = _shadowDrawCommandCount;
            cmd.SetComputeIntParam(cullingShader, _ID_ShadowDrawCommandCount, totalShadowCmds);
            CmdDispatchCull(cmd, "BRGIR.FinalizeShadowDrawArgs", _finalizeShadowDrawArgsKernel, (int)math.ceil(totalShadowCmds / (float)kThreadsFinalize));

#if UNITY_EDITOR
            if (_showChunkCullInfo)
                CaptureShadowChunkCullInfo(cmd, ctx, ctx.hzbTestable && ctx.lfPlaneCount > 0);
            RequestShadowReadback(cmd, shadowSet, new ShadowViewKey(ctx.ownerCameraId, ctx.lightId));
#endif
        }

        #endregion

        #region BRG Callback

        private unsafe JobHandle OnPerformCulling(
            BatchRendererGroup rendererGroup,
            BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            IntPtr userContext)
        {
            cullingOutput.customCullingResult[0] = IntPtr.Zero;

            if (!_gpuCullingReady || _batchSlotHWM == 0)
                return default;

#if UNITY_EDITOR
            ValidateFrozenCullingState();
#endif

            if (cullingContext.viewType == BatchCullingViewType.Camera)
            {
                return OnPerformCullingCamera(cullingContext, cullingOutput);
            }
            else if (cullingContext.viewType == BatchCullingViewType.Light)
            {
                return OnPerformCullingShadow(cullingContext, cullingOutput);
            }
#if UNITY_EDITOR
            else if (cullingContext.viewType == BatchCullingViewType.Picking
                  || cullingContext.viewType == BatchCullingViewType.SelectionOutline)
            {
                return OnPerformCullingPicking(cullingContext, cullingOutput);
            }
#endif

            // unknown view type
            return default;
        }

        private void OnCullingComplete(IntPtr customCullingResult)
        {
            // i thought this would be useful, but this fires after rendering in some cases,
            // so we need to manually complete the job in deferred culling.
        }

        private unsafe JobHandle OnPerformCullingCamera(
            BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput)
        {
#if UNITY_EDITOR
            using var _cc = s_MarkerCameraCulling.Auto();
#endif
            if (!_chunkSystemInitialized || _allocatedCount == 0 ||
                !_cameraDrawCommandTemplate.IsCreated || !_cameraIndirectArgsTemplate.IsCreated ||
                _drawCommandCount == 0 || cullingContext.cullingLayerMask == 0)
                return default;

            ViewID viewID = BRGHelpers.GetViewID(cullingContext.viewID);

            bool isDeferred = _deferredCullingCameras.Contains(viewID);

            // look up per-camera SRP data (populated in OnBeginCameraRendering)
            // non-SRP cameras (baked occlusion viz, etc.) won't have an entry - use defaults
            bool hasCamData = _cameraRenderData.TryGetValue(viewID, out var camData);
            if (!hasCamData)
            {
                // ensure a fade state exists for this view
                if (!_viewFadeStates.TryGetValue(viewID, out var fadeState))
                    fadeState = CreateViewFadeState(viewID);
                camData = new CameraRenderData
                {
                    lodBias = 1.0f,
                    viewFadeState = fadeState,
                };
            }

            if (camData.excludeFromRendering)
                return default;

#if UNITY_EDITOR
            // frozen scene view: emit draw commands from persistent scene view buffer set
            if (Config.VisualizeCulling && _frozenCullingValid &&
                !camData.isGame && !camData.isRef && _sceneViewCameraBufferSet != null
                && _sceneViewCameraBufferSet.IndirectArgsBuffer != null
                && _sceneViewCameraBufferSet.IndirectArgsBuffer.IsValid())
            {
                _deferredCullingCameras.Remove(viewID);
                // clear stale isRefCamera so shadow replay path sees correct state
                _currentCullingContext.isRefCamera = false;
                _currentCullingContext.isGameCamera = false;
                if (Config.debugDisableRendering) return default;
                EmitCameraDrawCommands(cullingOutput, _sceneViewCameraBufferSet);
                return default;
            }
#endif

            // acquire a per-view buffer set
            CullingBufferSet viewSet;
            JobHandle dependency = default;

#if UNITY_EDITOR
            if (Config.VisualizeCulling && camData.isRef)
            {
                _frozenCullingValid = true;
                EnsureSceneViewCameraBufferSet();
                viewSet = _sceneViewCameraBufferSet;
                if (!Config.debugDisableCulling || !_shadowCaptureCameraId.Equals(viewID))
                    ResetShadowCaptures();
                _shadowCaptureCameraId = viewID;
            }
            else
#endif
            {
                viewSet = AcquireCameraBufferSet();
            }

#if UNITY_EDITOR
            // a frozen camera skips CacheCameraCullingContext, which is what normally stamps this.
            // the shadow views hanging off it still pick record vs replay from the identity
            if (Config.debugDisableCulling && _currentCullingContext != null)
            {
                _currentCullingContext.cameraId = viewID;
                _currentCullingContext.isRefCamera = camData.isRef;
                _currentCullingContext.isGameCamera = camData.isGame;
            }
#endif

            // compute dispatch
            bool emitScheduled = false;
#if DEBUG
            // frozen culling: skip GPU dispatches, reuse stale data from prior frame
            if (!Config.debugDisableCulling)
#endif
            {
                if (isDeferred)
                {
                    dependency = CacheCameraCullingContext(cullingContext, viewSet, viewID, camData);
                    emitScheduled = TryScheduleCameraEmitJob(cullingContext, cullingOutput, viewSet, ref dependency);
                    // kick workers so the chunk cull chain runs before the injector fence
                    JobHandle.ScheduleBatchedJobs();
                    cullingOutput.customCullingResult[0] = BRGHelpers.ViewIDToIntPtr(viewID);
                }
                else
                {
                    // non-SRP camera: sync fallback
                    dependency = CacheCameraCullingContext(cullingContext, viewSet, viewID, camData);
                    // schedule before ExecuteDeferredCulling so its split Complete fences the emit job
                    emitScheduled = TryScheduleCameraEmitJob(cullingContext, cullingOutput, viewSet, ref dependency);
                    var cmd = CommandBufferPool.Get("BRGIR Camera Compute Dispatches (Sync)");
                    ExecuteDeferredCulling(cmd, viewID); // completes jobs + releases slots internally
                    Graphics.ExecuteCommandBuffer(cmd);
                    CommandBufferPool.Release(cmd);
                    cullingOutput.customCullingResult[0] = BRGHelpers.ViewIDToIntPtr(viewID);
                }
            }

#if DEBUG
            // debugDisableRendering: culling ran but skip draw command emission
            if (Config.debugDisableRendering)
                return dependency;
#endif

            // sync fallback: full-template emission when the filtered emit job wasn't scheduled
            if (!emitScheduled)
            {
                EmitCameraDrawCommands(cullingOutput, viewSet);
#if DEBUG && UNITY_EDITOR
                RecordCameraEmitStats(viewID, _drawCommandCount, _drawCommandCount);
#endif
            }

            return dependency;
        }

#if UNITY_EDITOR
        // handles Picking and SelectionOutline view types: two-tier CPU cull, direct draw commands
        private unsafe JobHandle OnPerformCullingPicking(
            in BatchCullingContext cullingContext, BatchCullingOutput cullingOutput)
        {
            if (_pickingEntries.Count == 0 || _batchSlots == null || _protoBatchSlots == null)
                return default;
#if UNITY_EDITOR
            using var _pk = s_MarkerPickingCulling.Auto();
#endif

            int planeCount = math.min(cullingContext.cullingPlanes.Length, 6);
            var planes = stackalloc Vector4[6];
            for (int i = 0; i < planeCount; i++)
            {
                var p = cullingContext.cullingPlanes[i];
                planes[i] = new Vector4(p.normal.x, p.normal.y, p.normal.z, p.distance);
            }

            float3 cameraPos = cullingContext.lodParameters.cameraPosition;

            // chunk visibility cache: 0=untested, 1=visible, 2=culled
            int hwm = _chunkHighWaterMark;
            var chunkVis = hwm <= 512 ? stackalloc byte[hwm] : new byte[hwm];
            for (int i = 0; i < hwm; i++) chunkVis[i] = 0;

            // max LOD0 submeshes per prototype, sizes the draw command allocation
            int maxLod0Submeshes = 1;
            for (int p = 0; p < _protoBatchSlots.Length; p++)
            {
                var sl = _protoBatchSlots[p];
                if (sl == null) continue;
                int lod0Count = 0;
                for (int s = 0; s < sl.Count; s++)
                    if (_batchSlots[sl[s]].lodLevel == 0) lod0Count++;
                if (lod0Count > maxLod0Submeshes) maxLod0Submeshes = lod0Count;
            }

            int maxDraws = _pickingEntries.Count * maxLod0Submeshes;
            var drawCommands = (BatchCullingOutputDrawCommands*)cullingOutput.drawCommands.GetUnsafePtr();

            drawCommands->drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc(
                maxDraws * UnsafeUtility.SizeOf<BatchDrawCommand>(),
                UnsafeUtility.AlignOf<BatchDrawCommand>(), Allocator.TempJob);
            drawCommands->visibleInstances = (int*)UnsafeUtility.Malloc(
                maxDraws * sizeof(int), sizeof(int), Allocator.TempJob);
            drawCommands->drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(
                UnsafeUtility.SizeOf<BatchDrawRange>(),
                UnsafeUtility.AlignOf<long>(), Allocator.TempJob);
            #if UNITY_6000_3_OR_NEWER
            drawCommands->drawCommandPickingEntityIds = (EntityId*)UnsafeUtility.Malloc(
                maxDraws * UnsafeUtility.SizeOf<EntityId>(),
                UnsafeUtility.AlignOf<EntityId>(), Allocator.TempJob);
            #else
            drawCommands->drawCommandPickingInstanceIDs = (int*)UnsafeUtility.Malloc(
                maxDraws * sizeof(int), sizeof(int), Allocator.TempJob);
            #endif

            int emitted = 0;
            bool hasSlotProto = _slotProtoIndex.IsCreated;
            foreach (var kvp in _pickingEntries)
            {
                int globalSlot = kvp.Key;
                var entry = kvp.Value;

                // -1=empty, <=-2=disabled, both invisible to GPU
                if (!hasSlotProto || globalSlot < 0 || globalSlot >= _slotProtoIndex.Length) continue;
                int protoIdx = _slotProtoIndex[globalSlot];
                if (protoIdx < 0) continue;
                if (_prototypeVacant != null && protoIdx < _prototypeVacant.Length && _prototypeVacant[protoIdx])
                    continue;

                int poolIdx = globalSlot / kPoolSize;
                int chunkId = -1;
                if (_poolToChunk.IsCreated && poolIdx >= 0 && poolIdx < _poolToChunk.Length)
                    chunkId = _poolToChunk[poolIdx];

                // tier 1: chunk poolCount + AABB frustum cull
                if (chunkId >= 0 && chunkId < hwm)
                {
                    if (chunkVis[chunkId] == 0)
                        chunkVis[chunkId] = (_chunks[chunkId].poolCount > 0 && ChunkPassesFrustum(chunkId, planes, planeCount))
                            ? (byte)1 : (byte)2;
                    if (chunkVis[chunkId] == 2) continue;
                }

                // tier 2: per-instance distance + sphere frustum cull
                if (entry.transform != null)
                {
                    float3 pos = entry.transform.position;

                    if (chunkId >= 0 && chunkId < hwm)
                    {
                        float cullDistSq = _chunks[chunkId].instanceCullDistanceSq;
                        if (cullDistSq < float.MaxValue)
                        {
                            float3 toCam = pos - cameraPos;
                            if (math.dot(toCam, toCam) > cullDistSq) continue;
                        }
                    }

                    float radius = (_protoBoundsRadius.IsCreated && protoIdx < _renderSignatures.Count && protoIdx < _protoBoundsRadius.Length)
                        ? _protoBoundsRadius[protoIdx] * math.cmax(math.abs((float3)entry.transform.lossyScale))
                        : 1f;
                    if (!SpherePassesFrustum(pos, radius, planes, planeCount))
                        continue;
                }

                if (protoIdx >= _protoBatchSlots.Length) continue;
                var slots = _protoBatchSlots[protoIdx];
                if (slots == null || slots.Count == 0) continue;

                // emit one draw command per LOD0 submesh
                for (int s = 0; s < slots.Count; s++)
                {
                    var batch = _batchSlots[slots[s]];
                    if (batch.lodLevel != 0) continue;

                    drawCommands->visibleInstances[emitted] = globalSlot;
                    drawCommands->drawCommands[emitted] = new BatchDrawCommand
                    {
                        batchID = batch.batchID,
                        meshID = batch.meshID,
                        materialID = batch.materialID,
                        submeshIndex = (ushort)batch.submeshIndex,
                        visibleOffset = (uint)emitted,
                        visibleCount = 1,
                        splitVisibilityMask = 0x1,
                        flags = BatchDrawCommandFlags.None,
                        sortingPosition = 0
                    };
                    #if UNITY_6000_3_OR_NEWER
                    drawCommands->drawCommandPickingEntityIds[emitted] = entry.entityId;
                    #else
                    drawCommands->drawCommandPickingInstanceIDs[emitted] = entry.entityId;
                    #endif

                    emitted++;
                }
            }

            drawCommands->drawCommandCount = emitted;
            drawCommands->indirectDrawCommandCount = 0;
            drawCommands->visibleInstanceCount = emitted;

            drawCommands->drawRangeCount = 1;
            drawCommands->drawRanges[0] = new BatchDrawRange
            {
                drawCommandsType = BatchDrawCommandType.Direct,
                drawCommandsBegin = 0,
                drawCommandsCount = (uint)emitted,
                filterSettings = new BatchFilterSettings
                {
                    renderingLayerMask = 0xffffffff,
                    layer = 0,
                    motionMode = MotionVectorGenerationMode.Camera,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                    staticShadowCaster = false,
                    allDepthSorted = false
                }
            };

            drawCommands->indirectDrawCommands = null;
            drawCommands->instanceSortingPositions = null;
            drawCommands->instanceSortingPositionFloatCount = 0;

            return default;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private unsafe bool ChunkPassesFrustum(int chunkId, Vector4* planes, int planeCount)
        {
            var bounds = _chunks[chunkId].bounds;
            var center = bounds.center;
            var ext = bounds.extents;

            for (int i = 0; i < planeCount; i++)
            {
                var pl = planes[i];
                float r = ext.x * math.abs(pl.x) + ext.y * math.abs(pl.y) + ext.z * math.abs(pl.z);
                float d = pl.x * center.x + pl.y * center.y + pl.z * center.z + pl.w;
                if (d + r < 0f) return false;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe bool SpherePassesFrustum(float3 center, float radius, Vector4* planes, int planeCount)
        {
            for (int i = 0; i < planeCount; i++)
            {
                var pl = planes[i];
                float d = pl.x * center.x + pl.y * center.y + pl.z * center.z + pl.w;
                if (d + radius < 0f) return false;
            }
            return true;
        }
#endif

        // schedules filtered emission chained on the split's chunk cull job.
        // false = caller emits synchronously via EmitCameraDrawCommands
        private unsafe bool TryScheduleCameraEmitJob(
            in BatchCullingContext cullingContext, BatchCullingOutput cullingOutput,
            CullingBufferSet viewSet, ref JobHandle dependency)
        {
#if DEBUG
            if (Config.debugDisableRendering || Config.debugDisableDrawFiltering)
                return false;
#endif
            if (_currentCullingContext?.splits == null || _currentCullingContext.splits.Count == 0)
                return false;
            if (!_chunkProtoBreakdown.IsCreated || _protoBreakdownStride == 0)
                return false;
            if (!_cameraDrawRangeTemplate.IsCreated || _cameraDrawRangeCount == 0 || !_camCmd2ProtoNative.IsCreated)
                return false;

            int splitIdx = _currentCullingContext.splits.Count - 1;
            var split = _currentCullingContext.splits[splitIdx];
            if (!split.chunkCullJobScheduled)
                return false;

            var drawCommands = (BatchCullingOutputDrawCommands*)cullingOutput.drawCommands.GetUnsafePtr();
            InitDrawCommandOutput(drawCommands, _drawCommandCount, math.max(1, _cameraDrawRangeCount));

            var emitHandle = new EmitCameraDrawCommandsJob
            {
                commandTemplate = _cameraDrawCommandTemplate,
                rangeTemplate = _cameraDrawRangeTemplate,
                rangeCount = _cameraDrawRangeCount,
                cmdProto = _camCmd2ProtoNative,
                protoMask = split.visibilitySlot.protoMask,
                protoMaskStride = _protoBreakdownStride,
                cullingLayerMask = cullingContext.cullingLayerMask,
                visHandle = viewSet.VisibilityBuffer.bufferHandle,
                argsHandle = viewSet.IndirectArgsBuffer.bufferHandle,
                output = drawCommands,
                emitStats = split.visibilitySlot.emitStats,
            }.Schedule(split.chunkCullJobHandle);

            split.chunkCullJobHandle = emitHandle;
            split.emitJobScheduled = true;
            _currentCullingContext.splits[splitIdx] = split;
            dependency = emitHandle;
            return true;
        }

        private unsafe void EmitCameraDrawCommands(BatchCullingOutput cullingOutput, CullingBufferSet viewSet)
        {
            int totalCmdCount = _drawCommandCount;
            var drawCommands = (BatchCullingOutputDrawCommands*)cullingOutput.drawCommands.GetUnsafePtr();
            int totalRangeCount = _cameraDrawRangeTemplate.IsCreated && _cameraDrawRangeCount > 0 ? _cameraDrawRangeCount : 1;
            InitDrawCommandOutput(drawCommands, totalCmdCount, totalRangeCount);

            // memcpy full draw command template
            UnsafeUtility.MemCpy(drawCommands->indirectDrawCommands,
                _cameraDrawCommandTemplate.GetUnsafeReadOnlyPtr(),
                totalCmdCount * UnsafeUtility.SizeOf<BatchDrawCommandIndirect>());

            // patch per-view buffer handles
            var visHandle = viewSet.VisibilityBuffer.bufferHandle;
            var argsHandle = viewSet.IndirectArgsBuffer.bufferHandle;
            var ptr = drawCommands->indirectDrawCommands;
            for (int i = 0; i < totalCmdCount; i++)
            {
                ptr[i].visibleInstancesBufferHandle = visHandle;
                ptr[i].indirectArgsBufferHandle = argsHandle;
            }

            drawCommands->drawCommandCount = 0;
            drawCommands->indirectDrawCommandCount = totalCmdCount;
            drawCommands->visibleInstanceCount = 0;

            // memcpy full draw range template
            if (_cameraDrawRangeTemplate.IsCreated && _cameraDrawRangeCount > 0)
            {
                UnsafeUtility.MemCpy(drawCommands->drawRanges,
                    _cameraDrawRangeTemplate.GetUnsafeReadOnlyPtr(),
                    _cameraDrawRangeCount * UnsafeUtility.SizeOf<BatchDrawRange>());

                drawCommands->drawRangeCount = _cameraDrawRangeCount;
            }
            else
            {
                // fallback: single range covering all commands
                drawCommands->drawRangeCount = 1;
                drawCommands->drawRanges[0] = new BatchDrawRange
                {
                    drawCommandsType = BatchDrawCommandType.Indirect,
                    drawCommandsBegin = 0,
                    drawCommandsCount = (uint)totalCmdCount,
                    filterSettings = new BatchFilterSettings
                    {
                        renderingLayerMask = 0xffffffff,
                        layer = 0,
                        motionMode = MotionVectorGenerationMode.Camera,
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = true,
                        staticShadowCaster = false,
                        allDepthSorted = false
                    }
                };
            }
        }

        /// <summary>Points shadow culling at this camera's culling state until EndShadowCullingCamera.</summary>
        internal void BeginShadowCullingCamera(Camera camera)
        {
            EndShadowCullingCamera();
            _shadowCameraScoped = true;
            _unscopedCullingContext = _currentCullingContext;
            _unscopedLastDeferredCameraId = _lastDeferredCameraId;
            _unscopedCameraExcluded = _currentCameraExcluded;

            ViewID viewID = BRGHelpers.GetViewID(camera);
            _lastDeferredCameraId = viewID;
            _cameraRenderData.TryGetValue(viewID, out var camData);
            _currentCameraExcluded = camData.excludeFromRendering;
            if (_deferredContexts.TryGetValue(viewID, out var context))
                _currentCullingContext = context;
        }

        internal void EndShadowCullingCamera()
        {
            if (!_shadowCameraScoped) return;
            _shadowCameraScoped = false;
            _currentCullingContext = _unscopedCullingContext;
            _lastDeferredCameraId = _unscopedLastDeferredCameraId;
            _currentCameraExcluded = _unscopedCameraExcluded;
            _unscopedCullingContext = null;
        }

        private unsafe JobHandle OnPerformCullingShadow(
            BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput)
        {
#if UNITY_EDITOR
            using var _shc = s_MarkerShadowCulling.Auto();
#endif
            if (_currentCameraExcluded || _currentCullingContext == null || !_chunkSystemInitialized || _allocatedCount == 0 ||
                !_shadowDrawCommandTemplate.IsCreated || !_shadowIndirectArgsTemplate.IsCreated ||
                _shadowDrawCommandCount == 0 || cullingContext.cullingLayerMask == 0)
            {
#if DEBUG && UNITY_EDITOR
                if (_currentCullingContext != null)
                    RecordShadowEmitStats(new ShadowViewKey(_lastDeferredCameraId,
                        BRGHelpers.GetViewID(cullingContext.viewID)), 0, 0, true);
#endif
                return default;
            }

#if UNITY_EDITOR
            bool frozenReference = Config.debugDisableCulling && _currentCullingContext.isRefCamera;
            if (Config.VisualizeCulling && (frozenReference
                || (!_currentCullingContext.isGameCamera && !_currentCullingContext.isRefCamera)))
            {
                ReplayShadowCapture(cullingContext, cullingOutput, frozenReference);
                return default;
            }
#endif

            // the cpu sweep is the sole shadow chunk cull source. debug toggles only widen
            // emission (all draws submitted, culling identical); frozen culling skips both
            bool allowEmissionFilter = true;
#if DEBUG
            if (Config.debugDisableDrawFiltering)
                allowEmissionFilter = false;
#endif

            bool runCulling = true;
#if DEBUG
            // no sweep, no dispatches; stale args reused, emit everything
            if (Config.debugDisableCulling)
                runCulling = false;
#endif
            // deferred when the owning camera has a pending injector pass; scene-view viz and
            // camera-less lights take the sync fallback
            bool deferred = _deferredContexts.TryGetValue(_lastDeferredCameraId, out var camCtx);
#if UNITY_EDITOR
            if (Config.VisualizeCulling)
                deferred = false;
#endif

            ShadowViewContext ctx = null;
            bool extractOk = false;
            if (runCulling && cullingContext.cullingSplits.Length > 0)
            {
                ctx = AcquireShadowViewContext();
                ctx.lightId = BRGHelpers.GetViewID(cullingContext.viewID);
#if UNITY_EDITOR
                // captured here: the deferred path records the dispatch after _currentCullingContext moves on
                ctx.ownerCameraId = _currentCullingContext.cameraId;
#endif
                var m0 = cullingContext.cullingSplits[0].cullingMatrix;
                bool isOrtho = m0[15] == 1f && m0[11] == 0f && m0[7] == 0f && m0[3] == 0f;
                ScheduleShadowProtoSweep(cullingContext, isOrtho, ctx);
                extractOk = ExtractShadowView(cullingContext, ctx);
            }
            bool sweepScheduled = ctx != null && ctx.sweepScheduled;

            // acquire a per-view shadow buffer set
            CullingBufferSet shadowSet;
            bool pooledSet = true;
            int peakBefore = _peakShadowPoolIndex;
#if UNITY_EDITOR
            if (Config.VisualizeCulling && _currentCullingContext.isRefCamera)
            {
                shadowSet = EnsureSceneViewShadowBufferSet(_sceneViewShadowCount++);
                pooledSet = false;
            }
            else
#endif
                shadowSet = AcquireShadowBufferSet();

            bool dispatchReady = sweepScheduled && extractOk
                && shadowSet.DrawBucketBuffer != null && shadowSet.VisibilityBuffer != null;
            if (ctx != null)
            {
                ctx.viewSet = shadowSet;
                ctx.useProtoFilter = sweepScheduled && allowEmissionFilter;
            }

            if (deferred && dispatchReady)
            {
                // queue for the owning camera's injector pass; the emit job depends on the sweep
                if (camCtx.shadowViews == null)
                    camCtx.shadowViews = new List<ShadowViewContext>(4);
                camCtx.shadowViews.Add(ctx);

#if DEBUG
                // debugDisableRendering: dispatches still queued, emission skipped
                if (Config.debugDisableRendering)
                {
                    ctx.pendingHandle = ctx.sweepHandle;
#if UNITY_EDITOR
                    RecordShadowEmitStats(new ShadowViewKey(ctx.ownerCameraId, ctx.lightId), 0, 0, false);
#endif
                    return default;
                }
#endif
                var deferredEmit = BuildShadowEmitJob(cullingContext, cullingOutput, shadowSet, ctx, ctx.useProtoFilter)
                    .Schedule(ctx.sweepHandle);
                ctx.pendingHandle = JobHandle.CombineDependencies(ctx.sweepHandle, deferredEmit);
                // combine, not assign: the fences must cover every in-flight emit
                _shadowSweepHandle = JobHandle.CombineDependencies(_shadowSweepHandle, deferredEmit);
#if DEBUG && UNITY_EDITOR
                // stats overlay reads the counts inline; off-overlay and player paths stay async
                if (_computeRenderedTriangles)
                {
                    deferredEmit.Complete();
                    bool anyProto = !ctx.useProtoFilter;
                    for (int p = 0; p < ctx.protoMaskStride && !anyProto; p++)
                        anyProto = ctx.protoCascadeMask[p] != 0;
                    RecordShadowEmitStats(new ShadowViewKey(ctx.ownerCameraId, ctx.lightId),
                        ctx.emitStats[0], ctx.emitStats[1], !anyProto);
                }
#endif
                return deferredEmit;
            }

            // sync fallback: record, dispatch, and execute inside the callback
            bool useProtoFilter = false;
            bool fadeRecorded = false;
            if (dispatchReady)
            {
                // record uniforms + pending fade while the sweep runs
                _cullingCmd.Clear();
                RecordShadowUniforms(_cullingCmd, ctx);
                RecordPendingFadeDispatch(_cullingCmd, out fadeRecorded);

#if UNITY_EDITOR
                using (s_MarkerShadowSweepWait.Auto())
#endif
                    ctx.sweepHandle.Complete();
#if UNITY_EDITOR
                CaptureShadowSweepDebug(ctx);
#endif
                if (allowEmissionFilter)
                {
                    useProtoFilter = true;

                    bool anyProto = false;
                    for (int p = 0; p < ctx.protoMaskStride && !anyProto; p++)
                        anyProto = ctx.protoCascadeMask[p] != 0;

                    // no instances near this light: drop the recorded commands and emit nothing.
                    // shouldDispatchFade stays set so a later light or the camera path re-records the fade
                    if (!anyProto)
                    {
#if UNITY_EDITOR
                        if (_showChunkCullInfo)
                            CaptureShadowChunkCullInfo(null, ctx, false);
#endif
                        _cullingCmd.Clear();
#if UNITY_EDITOR
                        if (!pooledSet)
                        {
                            SaveShadowCapture(shadowSet, cullingContext, ctx, ShadowCaptureState.Empty);
                        }
#endif
                        if (pooledSet)
                        {
                            // un-acquire the unused set
                            _shadowPoolNextIndex--;
                            _peakShadowPoolIndex = peakBefore;
                        }
                        ReleaseShadowViewContext(ctx);
#if DEBUG && UNITY_EDITOR
                        RecordShadowEmitStats(
                            new ShadowViewKey(_currentCullingContext.cameraId, BRGHelpers.GetViewID(cullingContext.viewID)),
                            0, 0, true);
#endif
                        return default;
                    }
                }
            }
            else if (ctx != null)
            {
                // sweep may still be in flight with nothing to dispatch
                ctx.sweepHandle.Complete();
            }

#if UNITY_EDITOR
            if (!pooledSet)
                SaveShadowCapture(shadowSet, cullingContext, ctx, !dispatchReady ? ShadowCaptureState.Empty
                    : useProtoFilter ? ShadowCaptureState.Filtered : ShadowCaptureState.Unfiltered);
#endif
#if DEBUG
            // frozen culling: skip GPU dispatches, reuse stale data from prior frame
            if (!Config.debugDisableCulling)
#endif
            {
                if (dispatchReady)
                {
                    RecordShadowDispatch(_cullingCmd, ctx, _currentCullingContext.fadeState.FadeStateBuffer);
                    // execute all batched shadow culling dispatches
                    Graphics.ExecuteCommandBuffer(_cullingCmd);
                    // clear only once the recorded fade dispatch actually executed
                    if (fadeRecorded)
                        _currentCullingContext.shouldDispatchFade = false;
                }
                // on skip, zero the pooled args so the unconditional emit doesn't draw a prior render's shadow counts
                else if (shadowSet.IndirectArgsBuffer != null
                    && _shadowIndirectArgsTemplate.IsCreated && _shadowIndirectArgsTemplate.Length > 0)
                    shadowSet.IndirectArgsBuffer.SetData(_shadowIndirectArgsTemplate, 0, 0,
                        math.min(_shadowIndirectArgsTemplate.Length, shadowSet.IndirectArgsBuffer.count));
            }

            if (runCulling && !dispatchReady && allowEmissionFilter)
            {
                if (ctx != null) ReleaseShadowViewContext(ctx);
#if DEBUG && UNITY_EDITOR
                RecordShadowEmitStats(new ShadowViewKey(_currentCullingContext.cameraId,
                    BRGHelpers.GetViewID(cullingContext.viewID)), 0, 0, true);
#endif
                return default;
            }

#if DEBUG
            // debugDisableRendering: culling ran but skip draw command emission
            if (Config.debugDisableRendering)
            {
#if UNITY_EDITOR
                RecordShadowEmitStats(
                    new ShadowViewKey(_currentCullingContext.cameraId, BRGHelpers.GetViewID(cullingContext.viewID)),
                    0, 0, false);
#endif
                if (ctx != null)
                {
                    ctx.pendingHandle = ctx.sweepHandle;
                    ReleaseShadowViewContext(ctx);
                }
                return default;
            }
#endif

            var emitHandle = BuildShadowEmitJob(cullingContext, cullingOutput, shadowSet, ctx, useProtoFilter).Schedule();
            // combine, not assign: a light that skips the sweep must not drop the prior in-flight emit
            _shadowSweepHandle = JobHandle.CombineDependencies(_shadowSweepHandle, emitHandle);
#if DEBUG && UNITY_EDITOR
            // stats overlay reads the counts inline; off-overlay and player paths stay async
            if (_computeRenderedTriangles)
            {
                emitHandle.Complete();
                var overlayStats = ctx != null ? ctx.emitStats : _shadowEmitStats;
                RecordShadowEmitStats(
                    new ShadowViewKey(_currentCullingContext.cameraId, BRGHelpers.GetViewID(cullingContext.viewID)),
                    overlayStats[0], overlayStats[1], false);
            }
#endif
            if (ctx != null)
            {
                ctx.pendingHandle = emitHandle;
                ReleaseShadowViewContext(ctx);
            }
            return emitHandle;
        }

        private static bool IsDirectionalShadow(in BatchCullingContext view)
        {
            if (view.cullingSplits.Length == 0) return true;
            var matrix = view.cullingSplits[0].cullingMatrix;
            return matrix[15] == 1f && matrix[11] == 0f && matrix[7] == 0f && matrix[3] == 0f;
        }

#if UNITY_EDITOR
        private void ReplayShadowCapture(in BatchCullingContext view, BatchCullingOutput output, bool frozenReference)
        {
            var set = _frozenCullingValid ? FindShadowCapture(view, frozenReference) : null;
            var capture = set?.shadowCapture;
            bool fullEmission = Config.debugDisableDrawFiltering || Config.debugDisableCulling;
            int emitted = 0, beforeFilter = 0;
            bool earlyOut = capture == null || (capture.state == ShadowCaptureState.Empty && !fullEmission);
            if (!Config.debugDisableRendering && !earlyOut)
            {
                _shadowSweepHandle.Complete();
                bool filtered = !fullEmission && capture.state == ShadowCaptureState.Filtered;
                BuildShadowEmitJob(view, output, set, null, filtered, capture.protoMask,
                    filtered ? capture.protoCount : 0).Schedule().Complete();
                emitted = _shadowEmitStats[0];
                beforeFilter = _shadowEmitStats[1];
            }
#if DEBUG
            var key = new ShadowViewKey(_lastDeferredCameraId, BRGHelpers.GetViewID(view.viewID));
            if (_computeRenderedTriangles && emitted > 0 && capture != null)
            {
                if (!key.cameraId.Equals(capture.cameraId)) InvalidateShadowReadback(key);
                _perLightShadowStats[key] = capture.stats;
            }
            RecordShadowEmitStats(key, emitted, beforeFilter, earlyOut);
#endif
        }
#endif

        // builds the emit job for one shadow view; caller schedules it (frozen scene view
        // replay completes inline). output arrays are allocated here on the calling thread
        private unsafe EmitShadowDrawCommandsJob BuildShadowEmitJob(
            in BatchCullingContext cullingContext,
            BatchCullingOutput cullingOutput,
            CullingBufferSet shadowSet,
            ShadowViewContext ctx,
            bool useProtoFilter,
            NativeArray<uint> savedMask = default,
            int savedMaskCount = 0)
        {
            int totalCmdCount = _shadowDrawCommandCount;

            // determine cascade count for this light
            int cascadeCount = math.max(1, math.min(cullingContext.cullingSplits.Length, _shadowSplitCapacity));

            // per-proto cascade limits are directional-only; point/spot faces ignore them
            bool applyProtoCascadeLimit = IsDirectionalShadow(cullingContext);

            var drawCommands = (BatchCullingOutputDrawCommands*)cullingOutput.drawCommands.GetUnsafePtr();
            int rangeCount = _shadowDrawRangeTemplate.IsCreated && _shadowDrawRangeCount > 0
                ? _shadowDrawRangeCount : 0;
            InitDrawCommandOutput(drawCommands, totalCmdCount, math.max(1, rangeCount));

            if (!_shadowEmitStats.IsCreated)
                _shadowEmitStats = new NativeArray<int>(2, Allocator.Persistent);

            return new EmitShadowDrawCommandsJob
            {
                commandTemplate = _shadowDrawCommandTemplate,
                filterInfo = _shadowCommandFilterInfo,
                rangeTemplate = _shadowDrawRangeTemplate,
                rangeCount = rangeCount,
                cmdCount = totalCmdCount,
                protoCascadeMask = ctx != null ? ctx.protoCascadeMask : savedMask,
                protoMaskCount = useProtoFilter
                    ? (ctx != null && ctx.protoCascadeMask.IsCreated ? ctx.protoMaskStride : savedMaskCount) : 0,
                cascadeCount = cascadeCount,
                applyProtoCascadeLimit = applyProtoCascadeLimit,
                cullingLayerMask = cullingContext.cullingLayerMask,
                visHandle = shadowSet.VisibilityBuffer.bufferHandle,
                argsHandle = shadowSet.IndirectArgsBuffer.bufferHandle,
                output = drawCommands,
                emitStats = ctx != null ? ctx.emitStats : _shadowEmitStats,
            };
        }

        #endregion

    }
}
