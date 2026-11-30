// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>Render graph pass bodies shared by the URP and HDRP culling injectors.</summary>
    internal static class BRGRenderGraphPasses
    {
        private class CullPassData
        {
            public BRGRenderer brg;
            public BRGRenderer.DeferredCullingView view;
            public TextureHandle hzbAtlas;
        }

        private class HZBBuildPassData
        {
            public BRGRenderer brg;
            public BRGRenderer.DeferredCullingView view;
            public TextureHandle depth;
            public RenderTextureSubElement depthElement;
            public TextureHandle hzbOutput;
            public TextureHandle sharedAtlas;
            public BRGHZBBridge.HZBPyramidHandle sharedPyramid;
            public int depthWidth;
            public int depthHeight;
            public int sourceTexWidth;
            public int sourceTexHeight;
            public bool sourceIsTexArray;
            public int sourceSamples;
        }

        private class NativeRetestPassData
        {
            public BRGRenderer brg;
            public BRGRenderer.DeferredCullingView view;
            public int phase;
            public TextureHandle depth;
            public RenderTextureSubElement depthElement;
            public TextureHandle ownedAtlas;
            public TextureHandle sharedAtlas;
            public TextureHandle historyAtlas;
            public BRGHZBBridge.HZBPyramidHandle sharedPyramid;
            public int width;
            public int height;
            public int sourceWidth;
            public int sourceHeight;
            public bool sourceIsArray;
            public int sourceSlice0;
            public int sourceSlice1;
            public int sourceSamples;
        }

        internal static void DeclareNativeRetestReads(RenderGraph graph, BRGRenderer brg, ViewID cameraId,
            IBaseRenderGraphBuilder builder)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, cameraId);
            if (!view.IsNative) return;
            view.RecordNativeRead();
            for (int i = 0; i < view.SplitCount; i++)
            {
                var buffers = view.GetSplitBuffers(i);
                builder.UseBuffer(graph.ImportBuffer(buffers.VisibilityBuffer), AccessFlags.Read);
                builder.UseBuffer(graph.ImportBuffer(buffers.IndirectArgsBuffer), AccessFlags.Read);
            }
        }

#if UNITY_6000_0_OR_NEWER && !UNITY_6000_5_OR_NEWER
#pragma warning disable 618
        internal static void DeclareNativeRetestReads(RenderGraph graph, BRGRenderer brg, ViewID cameraId,
            RenderGraphBuilder builder)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, cameraId);
            if (!view.IsNative) return;
            view.RecordNativeRead();
            for (int i = 0; i < view.SplitCount; i++)
            {
                var buffers = view.GetSplitBuffers(i);
                builder.ReadBuffer(graph.ImportBuffer(buffers.VisibilityBuffer));
                builder.ReadBuffer(graph.ImportBuffer(buffers.IndirectArgsBuffer));
            }
        }
#pragma warning restore 618
#endif

        internal static void RecordNativeRetestPhase(RenderGraph graph, BRGRenderer brg, Camera camera, int subviewCount,
            bool shareGRD, int phase, TextureHandle depth, int depthWidth, int depthHeight, int sourceTexWidth = 0,
            int sourceTexHeight = 0, bool sourceIsTexArray = false, int sourceSlice0 = 0, int sourceSlice1 = 1)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, BRGHelpers.GetViewID(camera));
            if (!view.IsNative || phase < 0 || phase > 2) return;
            view.RecordNativePhase(phase);
            BRGHZBBridge.HZBPyramidHandle sharedPyramid = default;
            if (phase > 0 && shareGRD)
                BRGHZBBridge.TryGetPyramid(camera, depthWidth, depthHeight, subviewCount, out sharedPyramid);
            using var builder = graph.AddUnsafePass<NativeRetestPassData>(phase == 0 ? "BRGIR Native Initial" :
                phase == 1 ? "BRGIR Native Recovery" : "BRGIR Native Final", out var data);
            builder.AllowGlobalStateModification(true);
            builder.AllowPassCulling(false);
            UseCullingBuffers(builder, graph, view.GetSplitBuffers(0), includeRetest: true);
            data.brg = brg;
            data.view = view;
            data.phase = phase;
            data.depth = depth;
            data.depthElement = GetDepthElement(graph, depth);
            data.width = depthWidth;
            data.height = depthHeight;
            data.sourceWidth = sourceTexWidth;
            data.sourceHeight = sourceTexHeight;
            data.sourceIsArray = sourceIsTexArray;
            data.sourceSlice0 = sourceSlice0;
            data.sourceSlice1 = sourceSlice1;
            data.sourceSamples = GetHZBSourceSamples(graph, depth);
            data.sharedPyramid = sharedPyramid;
            data.historyAtlas = phase == 0 ? ImportHZBAtlas(builder, graph, view.HZBRTHandle, AccessFlags.Read) : default;
            data.ownedAtlas = phase > 0 ? ImportHZBAtlas(builder, graph, view.HZBOutputRTHandle, AccessFlags.ReadWrite) : default;
            data.sharedAtlas = phase > 0 ? ImportHZBAtlas(builder, graph, sharedPyramid.texture, AccessFlags.Read) : default;
            if (depth.IsValid()) builder.UseTexture(depth, AccessFlags.Read);
            builder.SetRenderFunc(static (NativeRetestPassData pass, UnsafeGraphContext ctx) =>
            {
                if (!pass.view.ActivateNative(pass.brg, pass.phase)) return;
                var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                TextureHandle atlas = pass.historyAtlas;
                if (pass.phase > 0)
                {
                    pass.brg.BeginHZBUpdate();
                    bool shared = pass.sharedAtlas.IsValid() && pass.brg.TryUseSharedHZB(pass.sharedPyramid);
                    if (shared) atlas = pass.sharedAtlas;
                    else if (pass.depth.IsValid() && pass.ownedAtlas.IsValid() && pass.sourceSamples > 0)
                    {
                        BuildHZBFromDepth(ctx, pass.brg, pass.depth, pass.depthElement, pass.ownedAtlas, pass.sourceIsArray,
                            pass.sourceSamples, pass.width, pass.height, pass.sourceWidth, pass.sourceHeight,
                            pass.sourceSlice0, pass.sourceSlice1);
                        atlas = pass.ownedAtlas;
                    }
                }
                if (atlas.IsValid()) BindHZBAtlasOnCullKernels(ctx, pass.brg, atlas);
                pass.view.ExecuteNative(pass.brg, cmd, pass.phase, atlas.IsValid());
            });
        }

        private static void UseCullingBuffers(IUnsafeRenderGraphBuilder builder, RenderGraph renderGraph,
            BRGRenderer.CullingBufferSet viewSet, bool includeRetest = false)
        {
            builder.UseBuffer(renderGraph.ImportBuffer(viewSet.DrawBucketBuffer), AccessFlags.ReadWrite);
            builder.UseBuffer(renderGraph.ImportBuffer(viewSet.VisibilityBuffer), AccessFlags.ReadWrite);
            builder.UseBuffer(renderGraph.ImportBuffer(viewSet.IndirectArgsBuffer), AccessFlags.ReadWrite);
            builder.UseBuffer(renderGraph.ImportBuffer(viewSet.VisibleChunksBuffer), AccessFlags.ReadWrite);
            builder.UseBuffer(renderGraph.ImportBuffer(viewSet.VisibleChunkCountBuffer), AccessFlags.ReadWrite);
            if (includeRetest && viewSet.RetestRejectedInstances != null)
            {
                builder.UseBuffer(renderGraph.ImportBuffer(viewSet.RetestRejectedInstances), AccessFlags.ReadWrite);
                builder.UseBuffer(renderGraph.ImportBuffer(viewSet.RetestDrawnInstances), AccessFlags.ReadWrite);
                builder.UseBuffer(renderGraph.ImportBuffer(viewSet.RetestRejectedChunks), AccessFlags.ReadWrite);
            }
        }

        private static TextureHandle ImportHZBAtlas(IUnsafeRenderGraphBuilder builder, RenderGraph renderGraph,
            RTHandle texture, AccessFlags access)
        {
            if (texture?.rt == null || !texture.rt.IsCreated()) return default;
            var handle = renderGraph.ImportTexture(texture);
            builder.UseTexture(handle, access);
            return handle;
        }

        private static RenderTextureSubElement GetDepthElement(RenderGraph graph, TextureHandle depth)
        {
            return depth.IsValid() && GraphicsFormatUtility.IsDepthStencilFormat(graph.GetRenderTargetInfo(depth).format)
                ? RenderTextureSubElement.Depth : RenderTextureSubElement.Default;
        }

        private static int GetHZBSourceSamples(RenderGraph graph, TextureHandle depth)
        {
            if (!depth.IsValid()) return 0;
            var info = graph.GetRenderTargetInfo(depth);
            return BRGRenderer.HZBSourceSamples(info.msaaSamples, info.bindMS);
        }

        private static void BuildHZBFromDepth(UnsafeGraphContext ctx, BRGRenderer brg, TextureHandle depth,
            RenderTextureSubElement element, TextureHandle output, bool sourceIsArray, int samples,
            int width, int height, int sourceWidth, int sourceHeight, int slice0 = 0, int slice1 = 1)
        {
            ctx.cmd.SetComputeTextureParam(brg.OcclusionShader, brg.HZBDownscaleKernel, brg.ID_HZBSource, depth, 0, element);
            if (output.IsValid())
            {
                ctx.cmd.SetComputeTextureParam(brg.OcclusionShader, brg.HZBDownscaleKernel, BRGRenderer.ID_HZBMipOutRef, output);
                ctx.cmd.SetComputeTextureParam(brg.OcclusionShader, brg.HZBDownscaleTailKernel, BRGRenderer.ID_HZBMipOutRef, output);
            }
            var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
            brg.SetHZBSource(cmd, sourceIsArray, samples, slice0, slice1);
            brg.ExecuteHZBBuild(cmd, width, height, output.IsValid(), sourceWidth, sourceHeight);
        }

        private static void BindHZBAtlasOnCullKernels(UnsafeGraphContext ctx, BRGRenderer brg, TextureHandle atlas)
        {
            ctx.cmd.SetComputeTextureParam(brg.CullingShaderRef, brg.CullChunksKernelRef,
                BRGRenderer.ID_HZBTextureRef, atlas);
            ctx.cmd.SetComputeTextureParam(brg.CullingShaderRef, brg.CullInstancesKernelRef,
                BRGRenderer.ID_HZBTextureRef, atlas);
        }

        /// <summary>Deferred culling pass. bindHZBAtlas imports last frame's HZB atlas and binds it via the graph (pass 0).</summary>
        public static void RecordDeferredCullingPass(RenderGraph renderGraph, BRGRenderer brg,
            ViewID cameraId, string passName, bool bindHZBAtlas)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, cameraId);
            if (!view.IsPending(brg) || view.SplitCount == 0) return;
            view.RecordPreparation();

            using (var builder = renderGraph.AddUnsafePass<CullPassData>(passName, out var data))
            {
                builder.AllowGlobalStateModification(true);
                for (int i = 0; i < view.SplitCount; i++)
                    UseCullingBuffers(builder, renderGraph, view.GetSplitBuffers(i));
                for (int i = 0; i < view.ShadowViewCount; i++)
                {
                    var shadowSet = view.GetShadowBuffers(i);
                    if (shadowSet != null)
                        UseCullingBuffers(builder, renderGraph, shadowSet);
                }
                // pass data is pooled, always assign
                data.brg = brg;
                data.view = view;
                data.hzbAtlas = bindHZBAtlas ? ImportHZBAtlas(builder, renderGraph, view.HZBRTHandle, AccessFlags.Read) : default;

                builder.SetRenderFunc(static (CullPassData passData, UnsafeGraphContext ctx) =>
                {
                    if (!passData.view.IsPending(passData.brg)) return;
                    bool atlasBound = passData.hzbAtlas.IsValid();
                    if (atlasBound)
                        BindHZBAtlasOnCullKernels(ctx, passData.brg, passData.hzbAtlas);
                    passData.brg.ExecuteDeferredCulling(CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd),
                        passData.view.CameraId, skipHZBTextureBinding: atlasBound);
                });
            }
        }

        /// <summary>HZB build from the given depth source. sourceTexWidth/Height 0 means the depth texture matches the viewport.
        /// sourceIsTexArray when the depth is a Texture2DArray (HDRP always, URP in single-pass XR).</summary>
        public static void RecordHZBBuildPass(RenderGraph renderGraph, BRGRenderer brg, Camera camera, int subviewCount,
            bool shareGRD, string passName, TextureHandle depth, int depthWidth, int depthHeight,
            int sourceTexWidth = 0, int sourceTexHeight = 0, bool sourceIsTexArray = false)
        {
            var view = BRGRenderer.DeferredCullingView.Capture(brg, BRGHelpers.GetViewID(camera));
            if (!view.IsPending(brg) || view.SplitCount == 0) return;
            BRGHZBBridge.HZBPyramidHandle sharedPyramid = default;
            if (shareGRD)
                BRGHZBBridge.TryGetPyramid(camera, depthWidth, depthHeight, subviewCount, out sharedPyramid);

            using (var builder = renderGraph.AddUnsafePass<HZBBuildPassData>(passName, out var data))
            {
                builder.AllowGlobalStateModification(true);

                data.brg = brg;
                data.view = view;
                data.depth = depth;
                data.depthElement = GetDepthElement(renderGraph, depth);
                if (depth.IsValid())
                    builder.UseTexture(depth, AccessFlags.Read);

                data.sharedPyramid = sharedPyramid;
                data.sharedAtlas = ImportHZBAtlas(builder, renderGraph, sharedPyramid.texture, AccessFlags.Read);
                data.hzbOutput = ImportHZBAtlas(builder, renderGraph, view.HZBOutputRTHandle, AccessFlags.ReadWrite);
                data.depthWidth = depthWidth;
                data.depthHeight = depthHeight;
                data.sourceTexWidth = sourceTexWidth;
                data.sourceTexHeight = sourceTexHeight;
                data.sourceIsTexArray = sourceIsTexArray;
                data.sourceSamples = GetHZBSourceSamples(renderGraph, depth);

                builder.SetRenderFunc(static (HZBBuildPassData passData, UnsafeGraphContext ctx) =>
                {
                    if (!passData.view.IsCurrent(passData.brg) || !passData.brg.BeginHZBUpdate()) return;
                    if (passData.sharedAtlas.IsValid() && passData.brg.TryUseSharedHZB(passData.sharedPyramid)) return;
                    if (!passData.depth.IsValid() || passData.sourceSamples <= 0) return;
                    BuildHZBFromDepth(ctx, passData.brg, passData.depth, passData.depthElement, passData.hzbOutput,
                        passData.sourceIsTexArray, passData.sourceSamples, passData.depthWidth, passData.depthHeight,
                        passData.sourceTexWidth, passData.sourceTexHeight);
                });
            }
        }
    }
}
