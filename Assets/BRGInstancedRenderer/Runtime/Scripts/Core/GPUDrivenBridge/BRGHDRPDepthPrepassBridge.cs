// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using System;
using UnityEngine.Rendering.RenderGraphModule;

namespace BRGInstancedRenderer
{
    /// <summary>connects HDRP's compiled render hooks to BRGIR.</summary>
    public static class BRGHDRPDepthPrepassBridge
    {
        public readonly struct CameraCullingContext
        {
            internal readonly object camera;
            internal readonly float shadowDistance;

            internal CameraCullingContext(object camera, float shadowDistance)
            {
                this.camera = camera;
                this.shadowDistance = shadowDistance;
            }
        }

        private static CameraCullingContext s_CameraCulling;

        public static CameraCullingContext BeginCameraCulling(object camera, float shadowDistance)
        {
            var previous = s_CameraCulling;
            s_CameraCulling = new CameraCullingContext(camera, shadowDistance);
            return previous;
        }

        public static void EndCameraCulling(CameraCullingContext previous) => s_CameraCulling = previous;

        public static bool TryGetShadowDistance(object camera, out float distance)
        {
            distance = s_CameraCulling.shadowDistance;
            return camera != null && ReferenceEquals(camera, s_CameraCulling.camera);
        }

        public static event Action<object> ShadowCullingBegan;
        public static event Action ShadowCullingEnded;

        public static void BeginShadowCulling(object camera) => ShadowCullingBegan?.Invoke(camera);

        public static void EndShadowCulling() => ShadowCullingEnded?.Invoke();

        public static event Action<RenderGraph, object, TextureHandle> AfterDepthPrepass;
        public static event Func<RenderGraph, object, int, bool> BeginStage;
        public static event Action<RenderGraph, object, TextureHandle, int, int, bool> Phase;
        public static event Action<RenderGraph, object, TextureHandle, int> StageCompleted;
        public static event Action<RenderGraph, object, IBaseRenderGraphBuilder> RasterReads;
#if !UNITY_6000_5_OR_NEWER
#pragma warning disable CS0618
        public static event Action<RenderGraph, object, RenderGraphBuilder> LegacyRasterReads;

        public static void DeclareLegacyRasterReads(RenderGraph renderGraph, object camera, RenderGraphBuilder builder)
            => LegacyRasterReads?.Invoke(renderGraph, camera, builder);
#pragma warning restore CS0618
#endif

        public static void Invoke(RenderGraph renderGraph, object camera, TextureHandle depthBuffer)
            => AfterDepthPrepass?.Invoke(renderGraph, camera, depthBuffer);

        public static bool TryBeginStage(RenderGraph renderGraph, object camera, int stage)
            => BeginStage?.Invoke(renderGraph, camera, stage) ?? false;

        public static uint PreparePass(RenderGraph renderGraph, object camera, TextureHandle depthBuffer,
            int stage, int iteration, bool nativeActive, bool brgActive, uint batchLayerMask)
        {
            if (brgActive && iteration == 0)
                Phase?.Invoke(renderGraph, camera, depthBuffer, stage, 0, false);
            return BRGURPRetestBridge.GetBatchLayerMask(batchLayerMask, nativeActive, brgActive, iteration);
        }

        public static void CompletePass(RenderGraph renderGraph, object camera, TextureHandle depthBuffer,
            int stage, int iteration, bool nativeActive, bool brgActive)
        {
            if (brgActive)
                Phase?.Invoke(renderGraph, camera, depthBuffer, stage, iteration + 1, nativeActive);
            // the loop runs a second iteration when either retest is active
            if (iteration == (nativeActive || brgActive ? 1 : 0))
                StageCompleted?.Invoke(renderGraph, camera, depthBuffer, stage);
        }

        public static void DeclareRasterReads(RenderGraph renderGraph, object camera, IBaseRenderGraphBuilder builder)
            => RasterReads?.Invoke(renderGraph, camera, builder);
    }
}
#endif