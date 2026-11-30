// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    public partial class BRGRenderer
    {
        internal enum ChunkCullStatus : byte { Unknown, Passed, Failed, NotTested, Skipped }

        internal struct ChunkCullInfo
        {
            public int chunkId;
            public ChunkCullStatus cpu, gpu, overall;
            internal int generation;
        }

        internal sealed class ChunkCullViewInfo
        {
            public ViewID cameraId, lightId;
            public bool isShadow;
            public int splitIndex;
            public bool pending, hasError;
            public double capturedTime;
            internal double requestedTime;
            internal bool active = true;
            internal ChunkCullInfo[] published, work;
            internal uint[] gpuIds;
            internal int gpuCount, readbacksRemaining, cpuCount;
            internal readonly Action<AsyncGPUReadbackRequest> onCount, onIds;

            internal ChunkCullViewInfo()
            {
                onCount = OnCount;
                onIds = OnIds;
            }

            private void OnCount(AsyncGPUReadbackRequest request)
            {
                if (!active) return;
                if (request.hasError)
                    hasError = true;
                else
                {
                    var data = request.GetData<uint>();
                    uint count = data.Length >= 4 ? VisibleChunkCount(data) : uint.MaxValue;
                    if (count > (uint)cpuCount)
                        hasError = true;
                    else
                        gpuCount = (int)count;
                }
                CompleteReadback();
            }

            private void OnIds(AsyncGPUReadbackRequest request)
            {
                if (!active) return;
                if (request.hasError)
                    hasError = true;
                else
                {
                    var data = request.GetData<uint>();
                    if (data.Length < cpuCount)
                        hasError = true;
                    else
                        NativeArray<uint>.Copy(data, gpuIds, cpuCount);
                }
                CompleteReadback();
            }

            private void CompleteReadback()
            {
                if (--readbacksRemaining != 0) return;

                if (!hasError)
                {
                    for (int i = 0; i < work.Length; i++)
                    {
                        if (work[i].cpu != ChunkCullStatus.Passed) continue;
                        work[i].gpu = ChunkCullStatus.Failed;
                        work[i].overall = ChunkCullStatus.Failed;
                    }
                    for (int i = 0; i < gpuCount; i++)
                    {
                        int id = (int)(isShadow ? gpuIds[i] & 0x00ffffffu : gpuIds[i]);
                        if ((uint)id >= (uint)work.Length || work[id].cpu != ChunkCullStatus.Passed)
                        {
                            hasError = true;
                            break;
                        }
                        work[id].gpu = ChunkCullStatus.Passed;
                        work[id].overall = ChunkCullStatus.Passed;
                    }
                }

                if (hasError)
                {
                    for (int i = 0; i < work.Length; i++)
                    {
                        if (work[i].cpu != ChunkCullStatus.Passed) continue;
                        work[i].gpu = ChunkCullStatus.Unknown;
                        work[i].overall = ChunkCullStatus.Unknown;
                    }
                }
                Publish();
            }

            internal void Publish()
            {
                (published, work) = (work, published);
                capturedTime = requestedTime;
                pending = false;
            }

            internal void Cancel()
            {
                active = false;
                pending = false;
                published = work = null;
                gpuIds = null;
            }
        }

        // [3] holds the visible chunk count once the chunk dispatch tiles in 2D
        private static uint VisibleChunkCount(NativeArray<uint> dispatchArgs) =>
            dispatchArgs[1] > 1 ? dispatchArgs[3] : dispatchArgs[0];

        private bool _showChunkCullInfo;
        private List<ChunkCullViewInfo> _chunkCullViews;

        internal bool ShowChunkCullInfo
        {
            get => _showChunkCullInfo;
            set
            {
                if (_showChunkCullInfo == value) return;
                _showChunkCullInfo = value;
                if (!value) ClearChunkCullInfo();
            }
        }

        internal IReadOnlyList<ChunkCullViewInfo> ChunkCullViews => _chunkCullViews;

        internal void GetChunkCullInfo(ChunkCullViewInfo view, List<ChunkCullInfo> results)
        {
            results.Clear();
            if (!_showChunkCullInfo || !_chunkSystemInitialized) return;

            var rows = view != null && view.active ? view.published : null;
            for (int a = 0; a < _allocatedCount; a++)
            {
                int id = _activeChunks[a];
                var row = new ChunkCullInfo { chunkId = id };
                if (rows != null && id < rows.Length && rows[id].generation == _chunkGeneration[id])
                {
                    row = rows[id];
                    row.chunkId = id;
                }
                results.Add(row);
            }
            results.Sort((a, b) => a.chunkId.CompareTo(b.chunkId));
        }

        private void ClearChunkCullInfo()
        {
            if (_chunkCullViews == null) return;
            foreach (var view in _chunkCullViews)
                view.Cancel();
            _chunkCullViews = null;
        }

        private void CaptureCameraChunkCullInfo(CommandBuffer cmd, CullingBufferSet viewSet,
            ViewID cameraId, int splitIndex, int cpuCount, bool gpuTested)
        {
            CaptureChunkCullInfo(cmd, viewSet, viewSet.CpuVisibleChunkIds.Reinterpret<uint>(),
                cpuCount, cameraId, default, false, splitIndex, gpuTested);
        }

        private void CaptureShadowChunkCullInfo(CommandBuffer cmd, ShadowViewContext ctx, bool gpuTested)
        {
            CaptureChunkCullInfo(cmd, ctx.viewSet, ctx.sweepList, ctx.sweepListCount[0],
                ctx.ownerCameraId, ctx.lightId, true, 0, gpuTested);
        }

        private void CaptureChunkCullInfo(CommandBuffer cmd, CullingBufferSet viewSet,
            NativeArray<uint> cpuIds, int cpuCount, ViewID cameraId, ViewID lightId,
            bool isShadow, int splitIndex, bool gpuTested)
        {
            _chunkCullViews ??= new List<ChunkCullViewInfo>();
            ChunkCullViewInfo view = null;
            double now = EditorApplication.timeSinceStartup;
            for (int i = _chunkCullViews.Count - 1; i >= 0; i--)
            {
                var candidate = _chunkCullViews[i];
                if (now - candidate.requestedTime > 10)
                {
                    candidate.Cancel();
                    _chunkCullViews.RemoveAt(i);
                }
                else if (candidate.cameraId.Equals(cameraId) && candidate.lightId.Equals(lightId)
                    && candidate.isShadow == isShadow && candidate.splitIndex == splitIndex)
                    view = candidate;
            }

            if (view == null)
            {
                view = new ChunkCullViewInfo
                {
                    cameraId = cameraId, lightId = lightId, isShadow = isShadow, splitIndex = splitIndex
                };
                _chunkCullViews.Add(view);
            }
            else if (view.pending || now - view.requestedTime < 0.25)
                return;

            view.requestedTime = now;
            view.hasError = false;
            view.cpuCount = cpuCount;
            if (view.work == null || view.work.Length != _chunkHighWaterMark)
                view.work = new ChunkCullInfo[_chunkHighWaterMark];
            else
                Array.Clear(view.work, 0, view.work.Length);

            for (int a = 0; a < _allocatedCount; a++)
            {
                int id = _activeChunks[a];
                view.work[id] = new ChunkCullInfo
                {
                    chunkId = id, generation = _chunkGeneration[id],
                    cpu = ChunkCullStatus.Failed, gpu = ChunkCullStatus.NotTested,
                    overall = ChunkCullStatus.Failed
                };
            }
            for (int i = 0; i < cpuCount; i++)
            {
                int id = (int)(isShadow ? cpuIds[i] & 0x00ffffffu : cpuIds[i]);
                if ((uint)id >= (uint)view.work.Length || view.work[id].cpu == ChunkCullStatus.Unknown)
                    continue;
                view.work[id].cpu = ChunkCullStatus.Passed;
                view.work[id].gpu = gpuTested ? ChunkCullStatus.Unknown : ChunkCullStatus.Skipped;
                view.work[id].overall = gpuTested ? ChunkCullStatus.Unknown : ChunkCullStatus.Passed;
            }

            if (cpuCount == 0 || !gpuTested)
            {
                view.Publish();
                return;
            }
            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                view.hasError = true;
                view.Publish();
                return;
            }

            if (view.gpuIds == null || view.gpuIds.Length < cpuCount)
                view.gpuIds = new uint[cpuCount];
            view.gpuCount = 0;
            view.readbacksRemaining = 2;
            view.pending = true;
            // both requests must capture the same dispatch before its buffers are reused
            cmd.RequestAsyncReadback(viewSet.VisibleChunkCountBuffer, view.onCount);
            cmd.RequestAsyncReadback(viewSet.VisibleChunksBuffer, cpuCount * sizeof(uint), 0, view.onIds);
        }
    }
}
#endif
