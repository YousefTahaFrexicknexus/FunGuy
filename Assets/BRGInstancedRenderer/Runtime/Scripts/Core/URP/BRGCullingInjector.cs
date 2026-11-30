// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer.URP
{
    /// <summary>auto-registers render graph passes for deferred BRG GPU culling in URP.</summary>
    static partial class BRGCullingInjector
    {
        private static BRGCullingPass s_CullingPass;

        private static BRGCullingPass s_Pass0;
        private static BRGHZBBuildPass s_HZBBuild;
        private static bool s_NativeRetestHookAvailable;
        private static readonly FieldInfo s_ActivePassQueueField = typeof(ScriptableRenderer).GetField(
            "m_ActiveRenderPassQueue", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo s_FrameDataField = typeof(ScriptableRenderer).GetField(
            "m_frameData", BindingFlags.NonPublic | BindingFlags.Instance);

        private static bool s_CompatibilityRetestHookAvailable;
        private static bool s_WarnedRetestUnavailable;

        // per-camera pending pass info, stored in beginCameraRendering and consumed in OnDeferredCullingCached
        private struct PendingPassInfo
        {
            public ScriptableRenderer renderer;
            public bool useHZB;
            public bool requiresDepthTexture;
            public bool requiresIntermediateTexture;
        }
        private static readonly System.Collections.Generic.Dictionary<ViewID, PendingPassInfo> s_PendingPasses = new();

        private static readonly System.Func<Camera, float> s_ShadowDistanceProvider = GetSceneShadowDistance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Init()
        {
            s_CullingPass = new BRGCullingPass(BRGPassNames.DeferredCulling, bindHZBAtlas: false)
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingShadows
            };

            s_Pass0 = new BRGCullingPass(BRGPassNames.CullingPass0, bindHZBAtlas: true)
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingShadows
            };
            s_HZBBuild = new BRGHZBBuildPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques
            };
            RenderPipelineManager.activeRenderPipelineTypeChanged -= OnPipelineTypeChanged;
            RenderPipelineManager.activeRenderPipelineTypeChanged += OnPipelineTypeChanged;

            s_PendingPasses.Clear();
            s_WarnedRetestUnavailable = false;
            OnPipelineTypeChanged();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        static void InitEditor() => Init();
#endif

        // urp can be installed alongside hdrp: only hook up while urp is the active pipeline
        static void OnPipelineTypeChanged()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            BRGRenderer.OnDeferredCullingCached -= OnDeferredCullingCached;
            BRGURPRetestBridge.StageBeginning -= OnNativeStageBeginning;
            BRGURPRetestBridge.Phase -= OnNativePhase;
            BRGURPRetestBridge.ReadResources -= OnNativeReadResources;
            BRGURPRetestBridge.DepthSamplingRequested -= OnDepthSamplingRequested;
            UnsubscribeCompatibility();
            s_NativeRetestHookAvailable = false;
            s_CompatibilityRetestHookAvailable = false;

            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
            {
                // hdrp's injector answers the same event; only clear the provider if it is still ours
                if (BRGRenderer.SceneShadowDistanceProvider == s_ShadowDistanceProvider)
                    BRGRenderer.SceneShadowDistanceProvider = null;
                s_PendingPasses.Clear();
                return;
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            BRGRenderer.OnDeferredCullingCached += OnDeferredCullingCached;
            BRGRenderer.SceneShadowDistanceProvider = s_ShadowDistanceProvider;
            var marker = typeof(UniversalRenderer).GetField("BRGIRRetestHookVersion", BindingFlags.Public | BindingFlags.Static);
            s_NativeRetestHookAvailable = marker != null && marker.IsLiteral && marker.FieldType == typeof(int)
                && (int)marker.GetRawConstantValue() == 2;
            var compatibilityMarker = typeof(UniversalRenderer).GetField("BRGIRCompatibilityRetestHookVersion", BindingFlags.Public | BindingFlags.Static);
            s_CompatibilityRetestHookAvailable = compatibilityMarker != null && compatibilityMarker.IsLiteral
                && compatibilityMarker.FieldType == typeof(int) && (int)compatibilityMarker.GetRawConstantValue() == 1;
            BRGURPRetestBridge.DepthSamplingRequested += OnDepthSamplingRequested;
            SubscribeCompatibility();
            if (s_NativeRetestHookAvailable)
            {
                BRGURPRetestBridge.StageBeginning += OnNativeStageBeginning;
                BRGURPRetestBridge.Phase += OnNativePhase;
                BRGURPRetestBridge.ReadResources += OnNativeReadResources;
            }

#if UNITY_EDITOR
            BRGInstancedRendererConfig.HZBRetestPassCompatible = s_NativeRetestHookAvailable;
#endif
        }

        static bool IsRenderGraphEnabled()
        {
#if !UNITY_6000_3_OR_NEWER
            return GraphicsSettings.TryGetRenderPipelineSettings<RenderGraphSettings>(out var settings)
                && !settings.enableRenderCompatibilityMode;
#else
            return true;
#endif
        }

        static bool OnNativeStageBeginning(RenderGraph graph, object data, int stage)
        {
            if (!BRGRenderer.HasInstance || data is not ContextContainer frameData) return false;
            var brg = BRGRenderer.Instance;
            var cameraData = frameData.Get<UniversalCameraData>();
            var camera = cameraData.camera;
            var viewID = BRGHelpers.GetViewID(camera);
            if (!brg.WantsNativeRetest(viewID) || camera.cameraType != CameraType.Game
                || BRGCameraSettings.IsExcluded(camera) || cameraData.xr.viewCount > BRGRenderer.k_MaxHZBSubviews)
                return false;
            var descriptor = cameraData.cameraTargetDescriptor;
            brg.EnsureHZBAtlas(camera, descriptor.width, descriptor.height, GetSubviewCount(cameraData));
            var earlyPassEnd = stage == 2 ? RenderPassEvent.AfterRenderingOpaques : RenderPassEvent.AfterRenderingPrePasses;
            // the XR motion vector pass draws before the occlusion stages
            bool xrMotionPass = cameraData.xr.enabled && cameraData.xr.hasMotionVectorPass;
            return brg.TryArmNativeRetest(viewID, stage == 1 || xrMotionPass || HasEarlyCustomPass(cameraData.renderer, earlyPassEnd));
        }

        static bool HasEarlyCustomPass(ScriptableRenderer renderer, RenderPassEvent exclusiveEnd)
        {
            try
            {
                if (renderer == null || s_ActivePassQueueField?.GetValue(renderer) is not List<ScriptableRenderPass> passes)
                    return true;
                foreach (var pass in passes)
                {
                    if (pass == null || pass is BRGCullingPass || pass is BRGHZBBuildPass) continue;
                    if (pass.renderPassEvent < exclusiveEnd) return true;
                }
                return false;
            }
            catch { return true; }
        }
        static void OnNativePhase(RenderGraph graph, object data, TextureHandle depth, int stage, int phase, bool nativeUpdated)
        {
            if (!BRGRenderer.HasInstance || data is not ContextContainer frameData) return;
            var brg = BRGRenderer.Instance;
            var cameraData = frameData.Get<UniversalCameraData>();
            var descriptor = cameraData.cameraTargetDescriptor;
            var viewID = BRGHelpers.GetViewID(cameraData.camera);
            if (!brg.HasNativeRetest(viewID)) return;
            bool depthIsArray = descriptor.dimension == TextureDimension.Tex2DArray;
            bool drawsToTarget = frameData.Get<UniversalResourceData>().isActiveTargetBackBuffer;
            if (!BRGHZBBuildPass.DepthMatchesDescriptor(cameraData.targetTexture, descriptor, drawsToTarget))
                depth = TextureHandle.nullHandle;
            BRGRenderGraphPasses.RecordNativeRetestPhase(graph, brg, cameraData.camera, GetSubviewCount(cameraData),
                nativeUpdated && BRGHZBBuildPass.CanUseSharedHZB(cameraData, drawsToTarget), phase, depth,
                descriptor.width, descriptor.height, sourceIsTexArray: depthIsArray);
        }

        static void OnNativeReadResources(RenderGraph graph, object data, IBaseRenderGraphBuilder builder)
        {
            if (!BRGRenderer.HasInstance || data is not ContextContainer frameData) return;
            var cameraData = frameData.Get<UniversalCameraData>();
            BRGRenderGraphPasses.DeclareNativeRetestReads(graph, BRGRenderer.Instance,
                BRGHelpers.GetViewID(cameraData.camera), builder);
        }

        static bool OnDepthSamplingRequested(object data) => data is UniversalCameraData cameraData
            && BRGRenderer.HasInstance && BRGRenderer.Instance.WantsNativeRetest(BRGHelpers.GetViewID(cameraData.camera));

        internal static int GetSubviewCount(UniversalCameraData data) => data.xr.enabled ? data.xr.viewCount : 1;

        internal static void SetHZBCameraData(BRGRenderer brg, UniversalCameraData data)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, BRGHelpers.GetViewID(data.camera));
            for (int eye = 0; eye < GetSubviewCount(data); eye++)
                view.SetHZBCameraData(BRGHZBBridge.ComputeCameraData(data.GetViewMatrix(eye),
                    GL.GetGPUProjectionMatrix(data.GetProjectionMatrix(eye), true), Vector3.zero), eye);
        }

        // mirrors UniversalRenderPipeline.InitializeAdditionalCameraData, which is what urp feeds to
        // ScriptableCullingParameters.shadowDistance. that struct is not reachable from a brg callback,
        // and camera.TryGetCullingParameters would report QualitySettings.shadowDistance, which urp ignores
        static float GetSceneShadowDistance(Camera camera)
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return 0f;

            bool anyShadowsEnabled = asset.supportsMainLightShadows || asset.supportsAdditionalLightShadows;
            float distance = Mathf.Min(asset.shadowDistance, camera.farClipPlane);
            if (!anyShadowsEnabled || distance < camera.nearClipPlane) return 0f;

            // scene view keeps the asset value, urp applies the per-camera override only off it
            if (camera.cameraType != CameraType.SceneView
                && camera.TryGetComponent<UniversalAdditionalCameraData>(out var additional)
                && !additional.renderShadows)
                return 0f;

            return distance;
        }

        static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized) return;
            if (BRGCameraSettings.IsExcluded(camera)) return;

            // scene view cameras may not have UniversalAdditionalCameraData - fall back to
            // the default renderer from the pipeline asset
            var renderer = camera.TryGetComponent(out UniversalAdditionalCameraData camData)
                ? camData.scriptableRenderer
                : UniversalRenderPipeline.asset.scriptableRenderer;
            if (renderer == null) return;

            // signal deferred culling for this camera
            bool useHZB = brg.IsGPUOcclusionEnabled && camera.cameraType == CameraType.Game
                && (camera.targetTexture == null || camera.targetTexture.format != RenderTextureFormat.Depth);
            ViewID viewID = BRGHelpers.GetViewID(camera);
            bool renderGraph = IsRenderGraphEnabled();
            bool nativeRetest = useHZB && brg.HZBRetestActive && renderer is UniversalRenderer
                && (renderGraph ? s_NativeRetestHookAvailable : s_CompatibilityRetestHookAvailable);
            if (useHZB && brg.HZBRetestActive && !nativeRetest)
            {
                useHZB = false;
                if (!s_WarnedRetestUnavailable)
                {
                    s_WarnedRetestUnavailable = true;
                    Debug.LogWarning("[BRG URP] Occlusion is disabled for a camera whose renderer has no compiled retest integration. Recompile URP and inspect the BRGIR hook diagnostics.");
                }
            }
            brg.EnqueueDeferredCulling(viewID, useHZB);
            if (nativeRetest) brg.RequestNativeRetest(viewID);
            bool requiresDepthTexture = useHZB && !nativeRetest && UsesMSAA(renderer, camera, camData);
            s_PendingPasses[viewID] = new PendingPassInfo
            {
                renderer = renderer,
                useHZB = useHZB,
                requiresDepthTexture = requiresDepthTexture,
                // backbuffer depth lacks the y-flip the hzb projection assumes
                requiresIntermediateTexture = useHZB && !requiresDepthTexture && camera.targetTexture == null,
            };
        }

        private static bool UsesMSAA(ScriptableRenderer renderer, Camera camera, UniversalAdditionalCameraData additionalData)
        {
            if (additionalData != null && additionalData.renderType == CameraRenderType.Overlay)
            {
                if (s_FrameDataField?.GetValue(renderer) is ContextContainer frameData && frameData.Contains<UniversalCameraData>())
                {
                    var cameraData = frameData.Get<UniversalCameraData>();
                    if (cameraData.camera == camera) return cameraData.cameraTargetDescriptor.msaaSamples > 1;
                }
                return true;
            }
            return camera.allowMSAA && UniversalRenderPipeline.asset.msaaSampleCount > 1 && renderer.supportedRenderingFeatures.msaa
                && (camera.targetTexture == null || camera.targetTexture.antiAliasing > 1);
        }

        static void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            s_PendingPasses.Remove(BRGHelpers.GetViewID(camera));
            ReleaseCompatibility(camera);
        }

        // called from CacheCameraCullingContext to enqueue passes
        static void OnDeferredCullingCached(ViewID cameraId)
        {
            if (!s_PendingPasses.Remove(cameraId, out var info)) return;

            if (info.useHZB)
            {
                s_HZBBuild.ConfigureInput(info.requiresDepthTexture ? ScriptableRenderPassInput.Depth : ScriptableRenderPassInput.None);
                s_HZBBuild.requiresIntermediateTexture = info.requiresIntermediateTexture;
                info.renderer.EnqueuePass(s_Pass0);
                info.renderer.EnqueuePass(s_HZBBuild);
            }
            else
            {
                info.renderer.EnqueuePass(s_CullingPass);
            }
        }
    }

    // render pass and profiler names
    static class BRGPassNames
    {
        public const string DeferredCulling = "BRGIR Camera Compute Dispatches";
        public const string CullingPass0 = "BRGIR Camera Compute Dispatches (Pass 0)";
        public const string HZBBuild = "BRGIR HZB Build Compute Dispatches";
    }

    // deferred culling; with bindHZBAtlas, also tests against last frame's depth pyramid (pass 0)
    internal class BRGCullingPass : ScriptableRenderPass
    {
        private readonly string _passName;
        private readonly bool _bindHZBAtlas;

        public BRGCullingPass(string passName, bool bindHZBAtlas)
        {
            _passName = passName;
            _bindHZBAtlas = bindHZBAtlas;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.HasPendingDeferredCulling) return;

            var cameraData = frameData.Get<UniversalCameraData>();
            int subviews = BRGCullingInjector.GetSubviewCount(cameraData);
            bool bindHZB = _bindHZBAtlas && subviews > 0 && subviews <= BRGRenderer.k_MaxHZBSubviews;
            if (_bindHZBAtlas && !bindHZB) brg.DisableCameraHZB(BRGHelpers.GetViewID(cameraData.camera));
            if (bindHZB)
            {
                BRGCullingInjector.SetHZBCameraData(brg, cameraData);
                brg.EnsureHZBAtlas(cameraData.camera, cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height, subviews);
                brg.PrepareHZBHistory(cameraData.camera, cameraData.cameraTargetDescriptor.width,
                    cameraData.cameraTargetDescriptor.height, subviews,
                    BRGHZBBuildPass.CanUseSharedHZB(cameraData, frameData.Get<UniversalResourceData>().isActiveTargetBackBuffer));
            }
            BRGRenderGraphPasses.RecordDeferredCullingPass(renderGraph, brg, BRGHelpers.GetViewID(cameraData.camera), _passName, bindHZB);
        }

#if !UNITY_6000_3_OR_NEWER
#pragma warning disable 618, 672
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.HasPendingDeferredCulling) return;

            var cameraData = renderingData.cameraData;
            if (_bindHZBAtlas && !cameraData.xr.enabled)
                SetHZBCameraData(brg, cameraData.camera, cameraData.GetViewMatrix(), cameraData.GetProjectionMatrix());
            var cmd = CommandBufferPool.Get(_passName);
            BRGCullingInjector.PrepareCompatibilityRetest(brg, cameraData.renderer, cameraData.camera);
            brg.ExecuteDeferredCulling(cmd, BRGHelpers.GetViewID(cameraData.camera));
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
#pragma warning restore 618, 672
#endif

        private static void SetHZBCameraData(BRGRenderer brg, Camera camera, Matrix4x4 view, Matrix4x4 projection)
        {
            var captured = BRGRenderer.DeferredCullingView.Capture(brg, BRGHelpers.GetViewID(camera));
            captured.SetHZBCameraData(BRGHZBBridge.ComputeCameraData(view, GL.GetGPUProjectionMatrix(projection, true), Vector3.zero));
        }
    }

    // HZB build: construct mip chain from this frame's depth
    internal class BRGHZBBuildPass : ScriptableRenderPass
    {
        // a camera drawing straight into its target texture ignores render scale, so its depth is target-sized
        internal static bool DepthMatchesDescriptor(RenderTexture target, RenderTextureDescriptor descriptor, bool drawsToTarget)
            => !drawsToTarget || target == null || (target.width == descriptor.width && target.height == descriptor.height);

        internal static bool CanUseSharedHZB(UniversalCameraData cameraData, bool drawsToTarget)
        {
#if UNITY_6000_0_OR_NEWER && !UNITY_WEBGL_RENDERER_ONLY
            var descriptor = cameraData.cameraTargetDescriptor;
            if (cameraData.camera.cameraType != CameraType.Game || !SystemInfo.usesReversedZBuffer ||
                descriptor.msaaSamples != 1 || descriptor.useDynamicScale || cameraData.xr.enabled ||
                !DepthMatchesDescriptor(cameraData.targetTexture, descriptor, drawsToTarget))
                return false;

            var sizeCamera = cameraData.baseCamera != null ? cameraData.baseCamera : cameraData.camera;
            int width = (int)(sizeCamera.pixelWidth * cameraData.renderScale);
            int height = (int)(sizeCamera.pixelHeight * cameraData.renderScale);
            return width > 0 && height > 0 && descriptor.width == width && descriptor.height == height;
#else
            return false;
#endif
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (!brg.IsGPUOcclusionEnabled) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            ViewID viewID = BRGHelpers.GetViewID(cameraData.camera);
            int subviews = BRGCullingInjector.GetSubviewCount(cameraData);
            if (brg.WantsNativeRetest(viewID) || subviews > BRGRenderer.k_MaxHZBSubviews) return;
            bool drawsToTarget = resourceData.isActiveTargetBackBuffer;
            // follow the request, URP can lower msaa after it was made
            var depth = !DepthMatchesDescriptor(cameraData.targetTexture, cameraData.cameraTargetDescriptor, drawsToTarget)
                ? TextureHandle.nullHandle
                : (input & ScriptableRenderPassInput.Depth) != 0 ? resourceData.cameraDepthTexture : resourceData.activeDepthTexture;

            // XR single-pass depth is a Texture2DArray (one slice per eye)
            bool depthIsArray = cameraData.xr.enabled && cameraData.xr.singlePassEnabled;

            brg.EnsureHZBAtlas(cameraData.camera, cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height, subviews);
            BRGRenderGraphPasses.RecordHZBBuildPass(renderGraph, brg, cameraData.camera, subviews,
                CanUseSharedHZB(cameraData, drawsToTarget), BRGPassNames.HZBBuild, depth,
                cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height,
                sourceIsTexArray: depthIsArray);
        }

#if !UNITY_6000_3_OR_NEWER
        private static readonly FieldInfo s_DepthTextureField = typeof(UniversalRenderer).GetField(
            "m_DepthTexture", BindingFlags.Instance | BindingFlags.NonPublic);

#pragma warning disable 618, 672
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (!brg.IsGPUOcclusionEnabled) return;

            var cameraData = renderingData.cameraData;
            var cam = cameraData.camera;
            var descriptor = cameraData.cameraTargetDescriptor;
            var cameraId = BRGHelpers.GetViewID(cam);
            // a camera rendered mid-frame leaves its own culling context current
            if (brg.WantsNativeRetest(cameraId) || !brg.IsCurrentCullingCamera(cameraId)) return;
            brg.BeginHZBUpdate();
            var source = cameraData.renderer.cameraDepthTargetHandle;
            bool drawsToTarget = source != null && source.nameID == new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget);
            if (!DepthMatchesDescriptor(cameraData.targetTexture, descriptor, drawsToTarget)) return;
            // follow the request, URP can lower msaa after it was made
            if ((input & ScriptableRenderPassInput.Depth) != 0)
                source = cameraData.renderer is UniversalRenderer universal ? s_DepthTextureField?.GetValue(universal) as RTHandle : null;
            else if (descriptor.msaaSamples > 1)
                return;
            if (source == null) return;
            var cmd = CommandBufferPool.Get(BRGPassNames.HZBBuild);
            brg.EnsureHZBAtlas(cam, descriptor.width, descriptor.height);
            var sourceTexture = source.rt != null ? source.rt : source.externalTexture as RenderTexture;
            var sourceElement = sourceTexture == null || GraphicsFormatUtility.IsDepthStencilFormat(sourceTexture.depthStencilFormat)
                ? RenderTextureSubElement.Depth : RenderTextureSubElement.Default;
            cmd.SetComputeTextureParam(brg.OcclusionShader, brg.HZBDownscaleKernel, brg.ID_HZBSource, source, 0, sourceElement);
            bool sourceIsArray = sourceTexture != null
                ? sourceTexture.dimension == TextureDimension.Tex2DArray : BRGRenderer.HZBSubviewCountFor(cam) == 2;
            brg.SetHZBSource(cmd, sourceIsArray, 1);
            brg.ExecuteHZBBuild(cmd, descriptor.width, descriptor.height);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
#pragma warning restore 618, 672
#endif
    }

}
