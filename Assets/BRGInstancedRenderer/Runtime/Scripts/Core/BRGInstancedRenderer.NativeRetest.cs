// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using Unity.Mathematics;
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
        private int _resetRetestStateKernel = -1;
        private int _peakNativeRetestInvocations;
        private bool _warnedIncompleteNativeRetest;
        private LocalKeyword _retestEnabledKeyword;
        private enum NativeRetestStatus { Requested, Completed }
        private readonly Dictionary<ViewID, NativeRetestStatus> _nativeRetestStates = new();
        private readonly Dictionary<ViewID, CameraCullingContext> _nativeRetestContexts = new();
        private static readonly int _ID_RetestPhase = Shader.PropertyToID("_RetestPhase");
        private static readonly int _ID_RetestRejectedInstances = Shader.PropertyToID("_RetestRejectedInstances");
        private static readonly int _ID_RetestDrawnInstances = Shader.PropertyToID("_RetestDrawnInstances");
        private static readonly int _ID_RetestRejectedChunks = Shader.PropertyToID("_RetestRejectedChunks");
        private static readonly int _ID_RetestInstanceWordCount = Shader.PropertyToID("_RetestInstanceWordCount");
        private static readonly int _ID_RetestChunkWordCount = Shader.PropertyToID("_RetestChunkWordCount");

        internal void RequestNativeRetest(ViewID cameraId) =>
            _nativeRetestStates[cameraId] = NativeRetestStatus.Requested;

        internal bool HasNativeRetest(ViewID cameraId) =>
            DeferredCullingView.Capture(this, cameraId).IsNative;

        internal bool WantsNativeRetest(ViewID cameraId) => _nativeRetestStates.ContainsKey(cameraId);

        internal bool HasCompletedNativeRetest(ViewID cameraId) =>
            _nativeRetestStates.TryGetValue(cameraId, out var status) && status == NativeRetestStatus.Completed;
        internal void DisableCameraHZB(ViewID cameraId)
        {
            _deferredContexts.TryGetValue(cameraId, out var context);
            _nativeRetestStates.Remove(cameraId);
            if (_nativeRetestContexts.Remove(cameraId, out var native) && !ReferenceEquals(native, context))
            {
                native.useHZB = false;
                RetireNativeContext(cameraId, native, keepCompletedHZB: false);
            }
            if (context == null) return;
            context.useHZB = false;
            context.nativeRetest = false;
            context.hzbState?.Invalidate();
        }

        internal bool TryArmNativeRetest(ViewID cameraId, bool needsEarlyVisibility)
        {
            if (!_deferredContexts.TryGetValue(cameraId, out var context)) return false;
            if (!IsGPUOcclusionEnabled || !HZBRetestActive || !_gpuCullingReady ||
                _resetRetestStateKernel < 0 ||
                !context.preparationRecorded || !context.useHZB || context.splits == null || context.splits.Count != 1 || context.hzbState == null ||
                context.fadeState?.FadeStateBuffer == null)
                return false;
#if UNITY_EDITOR
            if (Config.debugDisableCulling) return false;
#endif
            if (context.nativeRetest) return true;
            var buffers = context.splits[0].viewSet;
            if (buffers == null || buffers.generation != _bufferPoolGeneration) return false;
            int instanceWords = math.max(1, (_poolCapacity * kPoolSize + 31) / 32);
            int chunkWords = math.max(1, (_chunkBuffer.count + 31) / 32);
            EnsureRetestBuffer(ref buffers.RetestRejectedInstances, instanceWords, "BRGIR_RetestRejected");
            EnsureRetestBuffer(ref buffers.RetestDrawnInstances, instanceWords, "BRGIR_RetestDrawn");
            EnsureRetestBuffer(ref buffers.RetestRejectedChunks, chunkWords, "BRGIR_RetestChunks");
            _nativeRetestStates[cameraId] = NativeRetestStatus.Requested;
            context.nativeRetest = true;
            context.nativeNeedsEarlyVisibility = needsEarlyVisibility;
            context.nativePhase = -1;
            context.nativeRecordedPhase = -1;
            context.nativeSequenceValid = true;
            context.nativeAnimatedCrossfadeMode = (int)Config.animatedCrossfadeMode;
            if (_nativeRetestContexts.TryGetValue(cameraId, out var previous) && !ReferenceEquals(previous, context))
                RetireNativeContext(cameraId, previous);
            _nativeRetestContexts[cameraId] = context;
            _peakNativeRetestInvocations = math.max(_peakNativeRetestInvocations, _nativeRetestContexts.Count);
            return true;
        }

        private static void EnsureRetestBuffer(ref GraphicsBuffer buffer, int count, string name)
        {
            if (buffer != null && buffer.count >= count) return;
            buffer?.Dispose();
            buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, sizeof(uint)) { name = name };
        }

        private void AbortNativeRetestPreparation(CameraCullingContext context)
        {
            if (_nativeRetestContexts.Remove(context.cameraId, out var previous) && !ReferenceEquals(previous, context))
                RetireNativeContext(context.cameraId, previous);
            context.version++;
            context.nativeRetest = false;
            context.nativePrepared = false;
            _deferredCameraPool.Push(context);
        }

        private void ReleaseNativeRetest(ViewID cameraId)
        {
            _nativeRetestStates.Remove(cameraId);
            if (_nativeRetestContexts.Remove(cameraId, out var context))
                RetireNativeContext(cameraId, context);
        }

        private static void InvalidateNativeRetestContext(CameraCullingContext context, bool completed = false)
        {
            context.version++;
            context.nativeRetest = false;
            context.nativePrepared = false;
            if (completed) return;
            context.hzbState?.Invalidate();
        }

        // never pools a context that is still the camera's pending one
        private void RetireNativeContext(ViewID cameraId, CameraCullingContext context, bool keepCompletedHZB = true)
        {
            InvalidateNativeRetestContext(context, keepCompletedHZB && context.nativePhase == 2 && !context.nativeRetest);
            if (!_deferredContexts.TryGetValue(cameraId, out var pending) || !ReferenceEquals(pending, context))
                _deferredCameraPool.Push(context);
        }

        private void DrainNativeRetestContexts()
        {
            foreach (var pair in _nativeRetestContexts)
                RetireNativeContext(pair.Key, pair.Value);
            _nativeRetestContexts.Clear();
            _nativeRetestStates.Clear();
        }

        private void BindNativeRetestBuffers(CommandBuffer cmd, CullingBufferSet buffers, int kernel)
        {
            cmd.SetComputeBufferParam(cullingShader, kernel, _ID_RetestRejectedInstances, buffers.RetestRejectedInstances);
            cmd.SetComputeBufferParam(cullingShader, kernel, _ID_RetestDrawnInstances, buffers.RetestDrawnInstances);
            cmd.SetComputeBufferParam(cullingShader, kernel, _ID_RetestRejectedChunks, buffers.RetestRejectedChunks);
        }

        private void BindNativeCameraInputs(CommandBuffer cmd, CameraCullingContext context, CullingBufferSet buffers)
        {
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_FrustumPlanes, context.frustumPlanes);
            SetCameraLodUniforms(cmd, context.cameraPosition, context.screenRatioScale, context.isOrthographic,
                context.nativeAnimatedCrossfadeMode);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_Chunks, _chunkBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_PoolRefs, _poolRefBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_Instances, _instanceBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_CullMatrices, _matrixBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_Signatures, _gpuSignatureBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_FadeStates, context.fadeState.FadeStateBuffer);
            if (_protoCrossfadeBuffer != null)
                cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_ProtoCrossfadeStates, _protoCrossfadeBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_DrawBuckets, buffers.DrawBucketBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_VisibilityBuffer, buffers.VisibilityBuffer);
            cmd.SetComputeBufferParam(cullingShader, _cullInstancesKernel, _ID_VisibleChunks, buffers.VisibleChunksBuffer);
            cmd.SetComputeBufferParam(cullingShader, _finalizeDrawArgsKernel, _ID_ArgsToBucket, _argsToBucketBuffer);
            if (UseRawIndirectArgs) cmd.EnableKeyword(cullingShader, _rawIndirectArgsKeyword);
            else cmd.DisableKeyword(cullingShader, _rawIndirectArgsKeyword);
        }

        private void ExecuteNativeRetest(CommandBuffer cmd, CameraCullingContext context, int phase, bool atlasBound)
        {
            if (!context.nativeRetest || context.nativePhase != phase - 1 || !_gpuCullingReady) return;
            var split = context.splits[0];
            var buffers = split.viewSet;
            if (buffers.generation != _bufferPoolGeneration) return;
            _currentCullingContext = context;
            BindNativeCameraInputs(cmd, context, buffers);
            cmd.EnableKeyword(cullingShader, _retestEnabledKeyword);
            cmd.SetComputeIntParam(cullingShader, _ID_RetestPhase, phase + 1);
            BindNativeRetestBuffers(cmd, buffers, _cullInstancesKernel);
            int count = split.cpuVisibleChunkCount;
            if (phase == 0 && count > 0)
            {
                BindNativeRetestBuffers(cmd, buffers, _resetRetestStateKernel);
                cmd.SetComputeIntParam(cullingShader, _ID_RetestInstanceWordCount, buffers.RetestDrawnInstances.count);
                cmd.SetComputeIntParam(cullingShader, _ID_RetestChunkWordCount, buffers.RetestRejectedChunks.count);
                CmdDispatchCull(cmd, "BRGIR.Retest.Reset", _resetRetestStateKernel,
                    (math.max(buffers.RetestDrawnInstances.count, buffers.RetestRejectedChunks.count) + 63) / 64);
            }
            var hzb = context.hzbState;
            bool testHZB = ValidateHZBInput(hzb) && hzb.hzbValid;
            if (testHZB)
            {
                BindHZBTest(cmd, hzb, phase == 0 ? Config.hzbPixelExpansion : 0f,
                    phase == 0 ? HZBTranslationScale(hzb, context) : 0f);
                if (!atlasBound)
                {
                    cmd.SetComputeTextureParam(cullingShader, _cullChunksKernel, _ID_HZBTexture, hzb.input.texture.rt);
                    cmd.SetComputeTextureParam(cullingShader, _cullInstancesKernel, _ID_HZBTexture, hzb.input.texture.rt);
                }
            }
            else cmd.DisableKeyword(cullingShader, _hzbEnabledKeyword);

            bool cullChunks = phase == 0 && testHZB;
            DispatchResetCullingState(cmd, buffers.DrawBucketBuffer, buffers.IndirectArgsBuffer,
                buffers.VisibleChunkCountBuffer, _bucketCount, _drawCommandCount, cullChunks ? 0 : count);
            if (count > 0)
            {
                if (cullChunks)
                {
                    cmd.SetBufferData(_cpuVisibleChunkIdsBuffer, buffers.CpuVisibleChunkIds, 0, 0, count);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_Chunks, _chunkBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_VisibleChunks, buffers.VisibleChunksBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_VisibleChunkCount, buffers.VisibleChunkCountBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_CpuVisibleChunkIds, _cpuVisibleChunkIdsBuffer);
                    cmd.SetComputeBufferParam(cullingShader, _cullChunksKernel, _ID_RetestRejectedChunks, buffers.RetestRejectedChunks);
                    cmd.SetComputeIntParam(cullingShader, _ID_CpuVisibleChunkCount, count);
                    CmdDispatchCull(cmd, "BRGIR.Retest.InitialChunks", _cullChunksKernel,
                        (count + kThreadsChunks - 1) / kThreadsChunks);
                }
                else if (phase != 2) cmd.SetBufferData(buffers.VisibleChunksBuffer, buffers.CpuVisibleChunkIds, 0, 0, count);
                CmdDispatchCullIndirect(cmd, phase == 0 ? "BRGIR.Retest.Initial" : phase == 1 ?
                    "BRGIR.Retest.Recovery" : "BRGIR.Retest.Final", _cullInstancesKernel, buffers.VisibleChunkCountBuffer,
                    count, cullChunks);
                DispatchFinalizeDrawArgs(cmd, buffers);
            }
            cmd.DisableKeyword(cullingShader, _retestEnabledKeyword);
            context.nativePhase = phase;
            if (phase == 2)
            {
#if UNITY_EDITOR
                if (_showChunkCullInfo)
                    CaptureCameraChunkCullInfo(cmd, buffers, context.cameraId, 0, count, cullChunks);
                DispatchDebugSphereCompaction(cmd, buffers);
                RequestCameraReadback(cmd, buffers, context.cameraId);
#endif
                context.nativeRetest = false;
                _nativeRetestStates[context.cameraId] = NativeRetestStatus.Completed;
            }
        }
    }
}
