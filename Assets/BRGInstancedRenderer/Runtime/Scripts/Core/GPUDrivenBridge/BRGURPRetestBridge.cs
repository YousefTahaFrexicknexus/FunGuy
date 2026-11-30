// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace BRGInstancedRenderer
{
    /// <summary>connects URP's compiled occlusion stages to BRGIR.</summary>
    public static class BRGURPRetestBridge
    {
        public const int BatchLayer = 27;
        public const uint BatchLayerMask = 1u << BatchLayer;

        public static event Func<RenderGraph, object, int, bool> StageBeginning;
        public static event Action<RenderGraph, object, TextureHandle, int, int, bool> Phase;
        public static event Action<RenderGraph, object, IBaseRenderGraphBuilder> ReadResources;

        public static event Func<object, object, bool> CompatibilityStageBeginning;
        public static event Action<ScriptableRenderContext, object, object, int> CompatibilityPhase;
        public static event Func<object, bool> CompatibilityRequested;
        public static event Func<object, bool> DepthSamplingRequested;

        private static bool s_CompatibilityStageActive;

        public static bool IsCompatibilityRecovery { get; private set; }

        public static bool TryBeginStage(RenderGraph graph, object frameData, int stage)
            => StageBeginning != null && Phase != null && ReadResources != null
                && StageBeginning.Invoke(graph, frameData, stage);

        public static void InvokePhase(RenderGraph graph, object frameData, TextureHandle depth,
            int stage, int phase, bool nativeUpdated)
            => Phase?.Invoke(graph, frameData, depth, stage, phase, nativeUpdated);

        public static void DeclareReadResources(RenderGraph graph, object frameData, IBaseRenderGraphBuilder builder)
            => ReadResources?.Invoke(graph, frameData, builder);

        public static uint GetBatchLayerMask(uint nativeMask, bool nativeActive, bool active, int iteration)
            => active && iteration != 0 ? (nativeActive ? nativeMask : 0u) | BatchLayerMask : nativeMask;

        public static bool TryBeginCompatibilityStage(object frameData, object pass)
            => s_CompatibilityStageActive = CompatibilityStageBeginning != null && CompatibilityPhase != null
                && CompatibilityStageBeginning.Invoke(frameData, pass);

        public static void InvokeCompatibilityPhase(ScriptableRenderContext context, object frameData, object pass, int phase)
        {
            IsCompatibilityRecovery = phase == 1;
            CompatibilityPhase?.Invoke(context, frameData, pass, phase);
        }

        public static void EndCompatibilityStage()
        {
            s_CompatibilityStageActive = false;
            IsCompatibilityRecovery = false;
        }

        public static FilteringSettings FilterCompatibilitySettings(FilteringSettings settings)
        {
            if (IsCompatibilityRecovery) settings.batchLayerMask = BatchLayerMask;
            return settings;
        }

        public static uint GetCompatibilityBatchLayerMask(uint mask)
            => IsCompatibilityRecovery ? BatchLayerMask : mask;

        public static ClearFlag GetCompatibilityClearFlags(ClearFlag flags)
            => IsCompatibilityRecovery ? ClearFlag.None : flags;

        public static RenderBufferStoreAction GetCompatibilityStoreAction(RenderBufferStoreAction action)
        {
            if (!s_CompatibilityStageActive) return action;
            return action == RenderBufferStoreAction.Resolve || action == RenderBufferStoreAction.StoreAndResolve
                ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
        }

        public static bool FilterCompatibilityNativePass(bool enabled, object frameData)
            => enabled && CompatibilityRequested?.Invoke(frameData) != true;

        public static void ConfigureDepthDescriptor(ref RenderTextureDescriptor descriptor, object cameraData)
        {
            if (descriptor.msaaSamples > 1 && DepthSamplingRequested?.Invoke(cameraData) == true)
                descriptor.bindMS = true;
        }

        public static void ConfigureDepthTextureDesc(ref TextureDesc descriptor, object cameraData)
        {
            if (descriptor.msaaSamples != MSAASamples.None && DepthSamplingRequested?.Invoke(cameraData) == true)
                descriptor.bindTextureMS = true;
        }
    }
}
#endif
