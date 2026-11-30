// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer.URP
{
    static partial class BRGCullingInjector
    {
#if !UNITY_6000_3_OR_NEWER
        private static readonly Dictionary<ViewID, ScriptableRenderPass> s_CompatibilityPasses = new();

        static void SubscribeCompatibility()
        {
            BRGURPRetestBridge.CompatibilityRequested += OnCompatibilityRequested;
            BRGURPRetestBridge.CompatibilityStageBeginning += OnCompatibilityStageBeginning;
            BRGURPRetestBridge.CompatibilityPhase += OnCompatibilityPhase;
        }

        static void UnsubscribeCompatibility()
        {
            BRGURPRetestBridge.CompatibilityRequested -= OnCompatibilityRequested;
            BRGURPRetestBridge.CompatibilityStageBeginning -= OnCompatibilityStageBeginning;
            BRGURPRetestBridge.CompatibilityPhase -= OnCompatibilityPhase;
            s_CompatibilityPasses.Clear();
            BRGURPRetestBridge.EndCompatibilityStage();
        }

        static bool OnCompatibilityRequested(object data)
        {
            if (!s_CompatibilityRetestHookAvailable || IsRenderGraphEnabled() || !BRGRenderer.HasInstance
                || data is not ContextContainer frameData || !frameData.Contains<UniversalCameraData>()) return false;
            var cameraData = frameData.Get<UniversalCameraData>();
            return cameraData.renderer is UniversalRenderer && BRGRenderer.Instance.WantsNativeRetest(BRGHelpers.GetViewID(cameraData.camera));
        }

        internal static void PrepareCompatibilityRetest(BRGRenderer brg, ScriptableRenderer renderer, Camera camera)
        {
            var cameraId = BRGHelpers.GetViewID(camera);
            if (!s_CompatibilityRetestHookAvailable || IsRenderGraphEnabled() || !brg.WantsNativeRetest(cameraId)
                || s_FrameDataField?.GetValue(renderer) is not ContextContainer frameData
                || s_ActivePassQueueField?.GetValue(renderer) is not List<ScriptableRenderPass> passes) return;
            var cameraData = frameData.Get<UniversalCameraData>();
            if (GetSubviewCount(cameraData) > BRGRenderer.k_MaxHZBSubviews) return;
            ScriptableRenderPass depth = null, gbuffer = null, opaque = null;
            foreach (var pass in passes)
            {
                if (pass == null) continue;
                switch (pass.GetType().Name)
                {
                    case "DepthOnlyPass": case "DepthNormalOnlyPass": depth ??= pass; break;
                    case "GBufferPass": gbuffer ??= pass; break;
                    case "DrawObjectsPass": case "DrawObjectsWithRenderingLayersPass":
                        if (pass.renderPassEvent < RenderPassEvent.BeforeRenderingTransparents) opaque ??= pass;
                        break;
                }
            }
            var selected = gbuffer ?? depth ?? opaque;
            if (selected == null) return;
            var descriptor = cameraData.cameraTargetDescriptor;
            SetHZBCameraData(brg, cameraData);
            brg.EnsureHZBAtlas(camera, descriptor.width, descriptor.height, GetSubviewCount(cameraData));
            brg.PrepareHZBHistory(camera, descriptor.width, descriptor.height, GetSubviewCount(cameraData), false);
            var view = BRGRenderer.DeferredCullingView.Capture(brg, cameraId);
            view.RecordPreparation();
            if (!brg.TryArmNativeRetest(cameraId, true)) return;
            for (int phase = 0; phase < 3; phase++) view.RecordNativePhase(phase);
            s_CompatibilityPasses[cameraId] = selected;
        }

        static bool OnCompatibilityStageBeginning(object data, object pass)
        {
            if (!OnCompatibilityRequested(data)) return false;
            var cameraData = ((ContextContainer)data).Get<UniversalCameraData>();
            var cameraId = BRGHelpers.GetViewID(cameraData.camera);
            return s_CompatibilityPasses.TryGetValue(cameraId, out var selected) && ReferenceEquals(selected, pass)
                && BRGRenderer.Instance.HasNativeRetest(cameraId);
        }

#pragma warning disable 618
        static void OnCompatibilityPhase(ScriptableRenderContext context, object data, object passObject, int phase)
        {
            if (!BRGRenderer.HasInstance || data is not ContextContainer frameData || passObject is not ScriptableRenderPass pass) return;
            var brg = BRGRenderer.Instance;
            var cameraData = frameData.Get<UniversalCameraData>();
            var view = BRGRenderer.DeferredCullingView.Capture(brg, BRGHelpers.GetViewID(cameraData.camera));
            if (!view.ActivateNative(brg, phase)) return;
            var cmd = CommandBufferPool.Get(phase == 0 ? "BRGIR Native Initial" : phase == 1 ? "BRGIR Native Recovery" : "BRGIR Native Final");
            try
            {
                if (phase > 0)
                {
                    brg.BeginHZBUpdate();
                    var source = pass.depthAttachmentHandle;
                    var texture = source?.rt != null ? source.rt : source?.externalTexture as RenderTexture;
                    if (texture == null && pass.GetType().Name == "DepthOnlyPass")
                    {
                        source = pass.colorAttachmentHandle;
                        texture = source?.rt != null ? source.rt : source?.externalTexture as RenderTexture;
                    }
                    if (texture == null)
                    {
                        source = cameraData.renderer.cameraDepthTargetHandle;
                        texture = source?.rt != null ? source.rt : source?.externalTexture as RenderTexture;
                    }
                    var sourceIdentifier = source != null ? source.nameID : default;
                    if (texture == null && source != null && sourceIdentifier == new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget)
                        && cameraData.targetTexture != null && GraphicsFormatUtility.IsDepthStencilFormat(cameraData.targetTexture.depthStencilFormat)
                        && BRGHZBBuildPass.DepthMatchesDescriptor(cameraData.targetTexture, cameraData.cameraTargetDescriptor, true))
                    {
                        texture = cameraData.targetTexture;
                        sourceIdentifier = new RenderTargetIdentifier(texture);
                    }
                    int samples = texture != null ? BRGRenderer.HZBSourceSamples(texture.antiAliasing, texture.bindTextureMS) : 0;
                    if (samples > 0)
                    {
                        var descriptor = cameraData.cameraTargetDescriptor;
                        var element = GraphicsFormatUtility.IsDepthStencilFormat(texture.depthStencilFormat)
                            ? RenderTextureSubElement.Depth : RenderTextureSubElement.Default;
                        cmd.SetComputeTextureParam(brg.OcclusionShader, brg.HZBDownscaleKernel, brg.ID_HZBSource, sourceIdentifier, 0, element);
                        brg.SetHZBSource(cmd, texture.dimension == TextureDimension.Tex2DArray, samples);
                        brg.ExecuteHZBBuild(cmd, descriptor.width, descriptor.height, sourceTextureWidth: texture.width, sourceTextureHeight: texture.height);
                    }
                }
                view.ExecuteNative(brg, cmd, phase, false);
                context.ExecuteCommandBuffer(cmd);
            }
            finally { CommandBufferPool.Release(cmd); }
        }
#pragma warning restore 618

        static void ReleaseCompatibility(Camera camera) => s_CompatibilityPasses.Remove(BRGHelpers.GetViewID(camera));
#else
        static void SubscribeCompatibility() { }
        static void UnsubscribeCompatibility() { }
        static void ReleaseCompatibility(Camera camera) { }
#endif
    }
}