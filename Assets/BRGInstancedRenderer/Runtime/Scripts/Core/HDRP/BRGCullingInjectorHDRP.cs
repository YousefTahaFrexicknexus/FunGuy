// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering.RenderGraphModule;

namespace BRGInstancedRenderer.HDRP
{
    /// <summary>runs deferred BRG GPU culling from HDRP's compiled render hooks.</summary>
    static class BRGCullingInjectorHDRP
    {
        private static readonly List<CustomPassVolume> s_EarlyPassVolumes = new();

        private static bool s_NativeRetestHookAvailable;
        private static bool s_WarnedXRCulling;
        private static bool s_WarnedXRMultipass;
        private static Func<HDCamera, XRPass> s_GetXRPass;
        private static Func<HDCamera, HDCamera.ViewConstants[]> s_GetXRViewConstants;

        private static readonly Func<Camera, float> s_ShadowDistanceProvider = GetSceneShadowDistance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            RenderPipelineManager.activeRenderPipelineTypeChanged -= OnPipelineTypeChanged;
            RenderPipelineManager.activeRenderPipelineTypeChanged += OnPipelineTypeChanged;

            OnPipelineTypeChanged();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        static void InitEditor() => Init();
#endif

        // hdrp can be installed alongside urp: only hook up while hdrp is the active pipeline
        static void OnPipelineTypeChanged()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            UnsubscribeFromHooks();

            if (GraphicsSettings.currentRenderPipeline is not HDRenderPipelineAsset)
            {
                // urp's injector answers the same event; only clear the provider if it is still ours
                if (BRGRenderer.SceneShadowDistanceProvider == s_ShadowDistanceProvider)
                    BRGRenderer.SceneShadowDistanceProvider = null;
#if UNITY_EDITOR
                if (GraphicsSettings.currentRenderPipeline == null)
                    BRGInstancedRendererConfig.HZBRetestPassCompatible = false;
#endif
                return;
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            BRGRenderer.SceneShadowDistanceProvider = s_ShadowDistanceProvider;
            BRGHDRPDepthPrepassBridge.ShadowCullingBegan += OnShadowCullingBegan;
            BRGHDRPDepthPrepassBridge.ShadowCullingEnded += OnShadowCullingEnded;

            SubscribeToHooks();
#if UNITY_EDITOR
            BRGInstancedRendererConfig.HZBRetestPassCompatible = s_NativeRetestHookAvailable;
#endif
        }

        static void UnsubscribeFromHooks()
        {
            BRGHDRPDepthPrepassBridge.ShadowCullingBegan -= OnShadowCullingBegan;
            BRGHDRPDepthPrepassBridge.ShadowCullingEnded -= OnShadowCullingEnded;
            BRGHDRPDepthPrepassBridge.BeginStage -= OnBeginStage;
            BRGHDRPDepthPrepassBridge.StageCompleted -= OnStageCompleted;
            BRGHDRPDepthPrepassBridge.Phase -= OnNativePhase;
            BRGHDRPDepthPrepassBridge.RasterReads -= OnNativeRasterReads;
#if !UNITY_6000_5_OR_NEWER
            BRGHDRPDepthPrepassBridge.LegacyRasterReads -= OnLegacyNativeRasterReads;
#endif
            s_NativeRetestHookAvailable = false;
            s_WarnedXRCulling = false;
            s_WarnedXRMultipass = false;
            s_GetXRPass = null;
            s_GetXRViewConstants = null;
        }

        static void SubscribeToHooks()
        {
            if (typeof(HDRenderPipeline).GetEvent("OnAfterDepthPrepass",
                BindingFlags.Public | BindingFlags.Static) != null)
            {
#if !UNITY_EDITOR
                Debug.LogError("[BRG HDRP] The manual depth prepass patch is no longer necessary. " +
                    "The depth prepass hook is now added automatically during compilation.\n" +
                    BRGRenderer.HDRPUnembedInstructions);
#endif
                return;
            }

            var marker = typeof(HDRenderPipeline).GetField("BRGIRDepthPrepassHookVersion",
                BindingFlags.Public | BindingFlags.Static);
            if (marker == null || !marker.IsLiteral || !(marker.GetRawConstantValue() is int version) || version != 1)
            {
                Debug.LogWarning("[BRG HDRP] GPU occlusion is disabled because the compiled depth-prepass hook is unavailable. Recompile HDRP and inspect the BRGIR hook diagnostics.");
                return;
            }

            var nativeMarker = typeof(HDRenderPipeline).GetField("BRGIRNativeRetestHookVersion",
                BindingFlags.Public | BindingFlags.Static);
            if (nativeMarker == null || !nativeMarker.IsLiteral
                || !(nativeMarker.GetRawConstantValue() is int nativeVersion) || nativeVersion != 4)
            {
                Debug.LogWarning("[BRG HDRP] GPU occlusion is disabled because the compiled recovery hook is unavailable. Recompile HDRP and inspect the BRGIR hook diagnostics.");
                return;
            }
            var getXRPass = typeof(HDRenderPipeline).GetMethod("BRGIRGetXRPass", BindingFlags.Public | BindingFlags.Static);
            var getXRViews = typeof(HDRenderPipeline).GetMethod("BRGIRGetXRViewConstants", BindingFlags.Public | BindingFlags.Static);
            s_GetXRPass = getXRPass == null ? null : Delegate.CreateDelegate(typeof(Func<HDCamera, XRPass>), getXRPass, false)
                as Func<HDCamera, XRPass>;
            s_GetXRViewConstants = getXRViews == null ? null : Delegate.CreateDelegate(typeof(Func<HDCamera, HDCamera.ViewConstants[]>), getXRViews, false)
                as Func<HDCamera, HDCamera.ViewConstants[]>;
            if (s_GetXRPass == null || s_GetXRViewConstants == null)
            {
                Debug.LogWarning("[BRG HDRP] GPU occlusion is disabled because the compiled camera-data accessors are unavailable. Recompile HDRP and inspect the BRGIR hook diagnostics.");
                return;
            }
            BRGHDRPDepthPrepassBridge.BeginStage += OnBeginStage;
            BRGHDRPDepthPrepassBridge.StageCompleted += OnStageCompleted;
            BRGHDRPDepthPrepassBridge.Phase += OnNativePhase;
            BRGHDRPDepthPrepassBridge.RasterReads += OnNativeRasterReads;
#if !UNITY_6000_5_OR_NEWER
            BRGHDRPDepthPrepassBridge.LegacyRasterReads += OnLegacyNativeRasterReads;
#endif
            s_NativeRetestHookAvailable = true;
        }

        // hdrp culls shadow casters per camera after culling every camera
        static void OnShadowCullingBegan(object camera)
        {
            if (camera is HDCamera hdCamera && BRGRenderer.HasInstance)
                BRGRenderer.Instance.BeginShadowCullingCamera(hdCamera.camera);
        }

        static void OnShadowCullingEnded()
        {
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.EndShadowCullingCamera();
        }

        static bool OnBeginStage(RenderGraph renderGraph, object camera, int stage)
        {
            if (!s_NativeRetestHookAvailable || camera is not HDCamera hdCamera || !BRGRenderer.HasInstance)
                return false;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized || BRGCameraSettings.IsExcluded(hdCamera.camera)) return false;
            int selectedStage = UsesDepthPrepassForOccluders(hdCamera) ? 0 : 1;
            if (stage != selectedStage) return false;
            var cameraId = BRGHelpers.GetViewID(hdCamera.camera);
            // aov requests add graphs that reuse the first graph's culling
            var view = BRGRenderer.DeferredCullingView.Capture(brg, cameraId);
            if (!view.IsPending(brg)) return false;
            var xr = s_GetXRPass(hdCamera);
            int subviewCount = SubviewCount(hdCamera);
            if (!SupportsHZBView(hdCamera) && brg.IsGPUOcclusionEnabled && !s_WarnedXRMultipass)
            {
                s_WarnedXRMultipass = true;
                Debug.LogWarning("[BRG HDRP] GPU occlusion is unavailable for multipass XR. Instances use conservative visibility.");
            }
            bool opaqueDepth = HasOccluderDepth(hdCamera);
            if (!opaqueDepth) brg.DisableCameraHZB(cameraId);
            bool occlusion = opaqueDepth && brg.IsGPUOcclusionEnabled && hdCamera.camera.cameraType == CameraType.Game;
            bool nativeEligible = occlusion && brg.HZBRetestActive && brg.WantsNativeRetest(cameraId);
            if (occlusion)
            {
                brg.EnsureHZBAtlas(hdCamera.camera, hdCamera.actualWidth, hdCamera.actualHeight, subviewCount);
                SetHZBCameraData(hdCamera, view);
                brg.PrepareHZBHistory(hdCamera.camera, hdCamera.actualWidth, hdCamera.actualHeight, subviewCount,
                    CanUseSharedHZB(hdCamera));
            }
            BRGRenderGraphPasses.RecordDeferredCullingPass(renderGraph, brg, cameraId,
                "BRGIR Camera Compute Dispatches", bindHZBAtlas: occlusion);
            bool armed = nativeEligible && brg.TryArmNativeRetest(cameraId,
                needsEarlyVisibility: stage == 1 || HasEarlyCustomPasses(hdCamera)
                    || (hdCamera.frameSettings.IsEnabled(FrameSettingsField.RayTracing)
                        && hdCamera.volumeStack.GetComponent<RecursiveRendering>().enable.value));
            if (!armed && brg.HZBRetestActive)
            {
                if (nativeEligible && xr.enabled && view.SplitCount > 1 && !s_WarnedXRCulling)
                {
                    s_WarnedXRCulling = true;
                    Debug.LogWarning("[BRG HDRP] GPU occlusion is disabled for XR views with multiple culling splits. Their instances use conservative visibility.");
                }
                brg.DisableCameraHZB(cameraId);
            }
            return armed;
        }

        static bool SupportsHZBView(HDCamera camera)
        {
            var xr = s_GetXRPass?.Invoke(camera);
            return xr == null || !xr.enabled || xr.singlePassEnabled;
        }

        static int SubviewCount(HDCamera camera)
        {
            var xr = s_GetXRPass?.Invoke(camera);
            return xr != null && xr.enabled ? xr.viewCount : 1;
        }

        static bool HasOccluderDepth(HDCamera camera)
        {
            int subviewCount = SubviewCount(camera);
            return subviewCount >= 1 && subviewCount <= 2 && SupportsHZBView(camera)
                && camera.frameSettings.IsEnabled(FrameSettingsField.OpaqueObjects);
        }

        static void SetHZBCameraData(HDCamera camera, BRGRenderer.DeferredCullingView view)
        {
            var constants = s_GetXRViewConstants?.Invoke(camera);
            int count = SubviewCount(camera);
            if (constants == null || count < 1 || count > 2 || constants.Length < count) return;
            for (int subview = 0; subview < count; subview++)
            {
                var data = constants[subview];
                var offset = data.worldSpaceCameraPos - (Vector3)data.invViewMatrix.GetColumn(3);
                view.SetHZBCameraData(BRGHZBBridge.ComputeCameraData(data.viewMatrix, data.projMatrix, offset), subview);
            }
        }

        static bool HasEarlyCustomPasses(HDCamera camera)
        {
            if (!camera.frameSettings.IsEnabled(FrameSettingsField.CustomPass)) return false;
            foreach (var pass in CustomPassVolume.GetGlobalCustomPasses(CustomPassInjectionPoint.BeforeRendering))
                if (pass.instance != null && pass.instance.enabled) return true;
            CustomPassVolume.GetActivePassVolumes(CustomPassInjectionPoint.BeforeRendering, s_EarlyPassVolumes);
            foreach (var volume in s_EarlyPassVolumes)
                foreach (var pass in volume.customPasses)
                    if (pass != null && pass.enabled) return true;
            return false;
        }
        static void OnNativePhase(RenderGraph renderGraph, object camera, TextureHandle depthBuffer,
            int stage, int phase, bool nativeUpdated)
        {
            if (camera is not HDCamera hdCamera || !BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            var cameraId = BRGHelpers.GetViewID(hdCamera.camera);
            if (brg == null || !brg.IsInitialized || !brg.HasNativeRetest(cameraId)) return;
            var size = ApplyHardwareDynamicResolution(RTHandles.rtHandleProperties.currentRenderTargetSize);
            BRGRenderGraphPasses.RecordNativeRetestPhase(renderGraph, brg, hdCamera.camera, SubviewCount(hdCamera),
                nativeUpdated && CanUseSharedHZB(hdCamera), phase, depthBuffer,
                hdCamera.actualWidth, hdCamera.actualHeight, size.x, size.y, sourceIsTexArray: TextureXR.useTexArray);
        }

        static void OnStageCompleted(RenderGraph renderGraph, object camera, TextureHandle depthBuffer, int stage)
        {
            if (!s_NativeRetestHookAvailable || camera is not HDCamera hdCamera || !BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized || !brg.IsGPUOcclusionEnabled || brg.HZBRetestActive) return;
            if (hdCamera.camera.cameraType != CameraType.Game || !HasOccluderDepth(hdCamera)
                || stage != (PrepassHasAllOpaqueDepth(hdCamera) ? 0 : 1)) return;
            var size = ApplyHardwareDynamicResolution(RTHandles.rtHandleProperties.currentRenderTargetSize);
            BRGRenderGraphPasses.RecordHZBBuildPass(renderGraph, brg, hdCamera.camera, SubviewCount(hdCamera),
                CanUseSharedHZB(hdCamera), "BRGIR HZB Build Compute Dispatches", depthBuffer,
                hdCamera.actualWidth, hdCamera.actualHeight, size.x, size.y, sourceIsTexArray: TextureXR.useTexArray);
        }

        static void OnNativeRasterReads(RenderGraph renderGraph, object camera, IBaseRenderGraphBuilder builder)
        {
            if (camera is not HDCamera hdCamera || !BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized) return;
            BRGRenderGraphPasses.DeclareNativeRetestReads(renderGraph, brg, BRGHelpers.GetViewID(hdCamera.camera), builder);
        }

#if !UNITY_6000_5_OR_NEWER
#pragma warning disable CS0618
        static void OnLegacyNativeRasterReads(RenderGraph renderGraph, object camera, RenderGraphBuilder builder)
        {
            if (camera is not HDCamera hdCamera || !BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized) return;
            BRGRenderGraphPasses.DeclareNativeRetestReads(renderGraph, brg, BRGHelpers.GetViewID(hdCamera.camera), builder);
        }
#pragma warning restore CS0618
#endif
        static bool CanUseSharedHZB(HDCamera hdCamera)
        {
#if !UNITY_WEBGL_RENDERER_ONLY
            var camera = hdCamera.camera;
            var xr = s_GetXRPass?.Invoke(hdCamera);
            return camera.cameraType == CameraType.Game && SystemInfo.usesReversedZBuffer
                && !hdCamera.msaaEnabled
                && (xr == null || !xr.enabled || xr.singlePassEnabled && xr.viewCount == 2)
                && GPUResidentDrawer.IsInstanceOcclusionCullingEnabled();
#else
            return false;
#endif
        }

        static bool PrepassHasAllOpaqueDepth(HDCamera hdCamera) =>
            hdCamera.frameSettings.litShaderMode == LitShaderMode.Forward
            || hdCamera.frameSettings.IsEnabled(FrameSettingsField.DepthPrepassWithDeferredRendering);

        static bool UsesDepthPrepassForOccluders(HDCamera hdCamera) =>
            PrepassHasAllOpaqueDepth(hdCamera)
            || GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset asset
                && asset.currentPlatformRenderPipelineSettings.gpuResidentDrawerSettings.useDepthPrepassForOccluders;

        // hardware DRS resizes the surfaces themselves; queried sizes still report the unscaled allocation
        static Vector2Int ApplyHardwareDynamicResolution(Vector2Int textureSize)
        {
            if (DynamicResolutionHandler.instance.HardwareDynamicResIsEnabled())
            {
                textureSize.x = Mathf.CeilToInt(textureSize.x * ScalableBufferManager.widthScaleFactor);
                textureSize.y = Mathf.CeilToInt(textureSize.y * ScalableBufferManager.heightScaleFactor);
            }
            return textureSize;
        }

        static float GetSceneShadowDistance(Camera camera) =>
            BRGHDRPDepthPrepassBridge.TryGetShadowDistance(camera, out float distance) ? distance : 0f;

        static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (!s_NativeRetestHookAvailable || GL.wireframe || !BRGRenderer.HasInstance) return;
            if (camera.TryGetComponent<HDAdditionalCameraData>(out var cameraData) && cameraData.hasCustomRender) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized) return;
            if (BRGCameraSettings.IsExcluded(camera)) return;

            // signal deferred culling for this camera
            bool useHZB = brg.IsGPUOcclusionEnabled && camera.cameraType == CameraType.Game;
            var cameraId = BRGHelpers.GetViewID(camera);
            brg.EnqueueDeferredCulling(cameraId, useHZB);
            if (useHZB && brg.HZBRetestActive)
                brg.RequestNativeRetest(cameraId);
        }
    }
}
