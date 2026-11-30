// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

#if UNITY_6000_5_OR_NEWER && !UNITY_WEBGL_RENDERER_ONLY
namespace UnityEngine.Rendering
{
    public partial class GPUResidentDrawer
    {
        internal static OcclusionCullingCommon BRGIRGetOcclusionCullingCommon()
            => s_Instance?.m_OcclusionCullingCommon;
    }
}
#endif

namespace BRGInstancedRenderer
{
    /// <summary>bridge to Unity's internal occlusion data via asmref.</summary>
    public static partial class BRGHZBBridge
    {
        public struct HZBCameraData
        {
            public Matrix4x4 viewProjMatrix;      // camera-relative VP
            public Vector4 viewOriginWorldSpace;
            public Vector4 facingDirWorldSpace;    // view +Z in world space
            public Vector4 radialDirWorldSpace;
        }

        public sealed class HZBPyramidData
        {
            public RTHandle texture;
            public Vector2Int textureSize;
            public Vector2Int depthSize;
            public int layoutHeight;
            public int mipCount;
            public int subviewCount;
            public Vector2 depthSizeInOccluderPixels;
            public readonly int[] mipBounds = new int[32];
            public readonly HZBCameraData[] subviews = new HZBCameraData[2];
            public HZBPyramidHandle source;
            public bool valid;

            public void Clear()
            {
                texture = null;
                source = default;
                valid = false;
            }
        }

        public readonly struct HZBPyramidHandle
        {
            public readonly RTHandle texture;
            public readonly int version;
            internal readonly ViewID viewID;
            internal readonly Vector2Int depthSize;
            internal readonly int subviewCount;
            internal readonly Vector2Int textureSize;
            internal readonly Vector2Int layoutSize;
            internal readonly int mipCount;

            internal HZBPyramidHandle(RTHandle texture, int version, ViewID viewID, Vector2Int depthSize,
                int subviewCount, Vector2Int textureSize, Vector2Int layoutSize, int mipCount)
            {
                this.texture = texture;
                this.version = version;
                this.viewID = viewID;
                this.depthSize = depthSize;
                this.subviewCount = subviewCount;
                this.textureSize = textureSize;
                this.layoutSize = layoutSize;
                this.mipCount = mipCount;
            }
        }

        public static bool TryGetPyramid(Camera camera, int width, int height, int subviewCount,
            out HZBPyramidHandle handle)
        {
            handle = default;
#if !UNITY_WEBGL_RENDERER_ONLY
            if (camera == null || camera.cameraType != CameraType.Game)
                return false;

#if UNITY_6000_4_OR_NEWER
            ViewID viewID = camera.GetEntityId();
#else
            ViewID viewID = camera.GetInstanceID();
#endif
            if (!TryGetContext(viewID, new Vector2Int(width, height), subviewCount, out var context))
                return false;

            handle = CreateHandle(viewID, context);
            return true;
#else
            return false;
#endif
        }

        public static bool TryReadPyramid(in HZBPyramidHandle handle, bool requireNewVersion,
            HZBPyramidData destination) => TryReadPyramid(handle, requireNewVersion, destination, false);

        public static bool TryRefreshPyramid(HZBPyramidData snapshot) =>
            snapshot != null && snapshot.valid && snapshot.source.texture != null
            && snapshot.source.texture == snapshot.texture
            && TryReadPyramid(snapshot.source, true, snapshot, true);

        private static bool TryReadPyramid(in HZBPyramidHandle handle, bool requireNewVersion,
            HZBPyramidData destination, bool preserveOnFailure)
        {
            if (destination == null)
                return false;

            var capturedHandle = handle;
            if (!preserveOnFailure) destination.Clear();
#if !UNITY_WEBGL_RENDERER_ONLY
            if (!TryGetMatchingContext(capturedHandle, out var context) || !HasValidSubviews(context))
                return false;
            if (requireNewVersion ? context.version <= capturedHandle.version : context.version != capturedHandle.version)
                return false;

            if (preserveOnFailure)
                for (int i = 0; i < context.subviewCount; i++)
                    if (!SupportsHZBProjection(context.subviewData[i].viewProjMatrix,
                        context.subviewData[i].facingDirWorldSpace, context.subviewData[i].radialDirWorldSpace)) return false;

            destination.texture = context.occluderDepthPyramid;
            destination.textureSize = context.occluderDepthPyramidSize;
            destination.depthSize = context.depthBufferSize;
            destination.layoutHeight = context.occluderMipLayoutSize.y;
            destination.mipCount = context.occluderMipBounds.Length;
            destination.subviewCount = context.subviewCount;
            destination.depthSizeInOccluderPixels = context.depthBufferSizeInOccluderPixels;
            for (int i = 0; i < destination.mipCount; i++)
            {
                var bounds = context.occluderMipBounds[i];
                destination.mipBounds[i * 4] = bounds.offset.x;
                destination.mipBounds[i * 4 + 1] = bounds.offset.y;
                destination.mipBounds[i * 4 + 2] = bounds.size.x;
                destination.mipBounds[i * 4 + 3] = bounds.size.y;
            }
            for (int i = destination.mipCount * 4; i < destination.mipBounds.Length; i++)
                destination.mipBounds[i] = 0;
            for (int i = 0; i < destination.subviewCount; i++)
            {
                var data = context.subviewData[i];
                destination.subviews[i] = new HZBCameraData
                {
                    viewProjMatrix = data.viewProjMatrix,
                    viewOriginWorldSpace = data.viewOriginWorldSpace,
                    facingDirWorldSpace = data.facingDirWorldSpace,
                    radialDirWorldSpace = data.radialDirWorldSpace,
                };
            }
            for (int i = destination.subviewCount; i < destination.subviews.Length; i++)
                destination.subviews[i] = default;

            destination.source = CreateHandle(capturedHandle.viewID, context);
            destination.valid = true;
            return true;
#else
            return false;
#endif
        }

        public static bool IsPyramidValid(in HZBPyramidHandle handle)
        {
#if !UNITY_WEBGL_RENDERER_ONLY
            return TryGetMatchingContext(handle, out var context)
                && context.version == handle.version && HasValidSubviews(context);
#else
            return false;
#endif
        }

#if !UNITY_WEBGL_RENDERER_ONLY
        private static HZBPyramidHandle CreateHandle(ViewID viewID, in OccluderContext context)
        {
            return new HZBPyramidHandle(context.occluderDepthPyramid, context.version, viewID,
                context.depthBufferSize, context.subviewCount, context.occluderDepthPyramidSize,
                context.occluderMipLayoutSize, context.occluderMipBounds.Length);
        }

        private static bool HasValidSubviews(in OccluderContext context)
        {
            int mask = (1 << context.subviewCount) - 1;
            return (context.subviewValidMask & mask) == mask;
        }

        private static bool TryGetMatchingContext(in HZBPyramidHandle handle, out OccluderContext context)
        {
            context = default;
            return handle.texture != null
                && TryGetContext(handle.viewID, handle.depthSize, handle.subviewCount, out context)
                && context.occluderDepthPyramid == handle.texture
                && context.occluderDepthPyramidSize == handle.textureSize
                && context.occluderMipLayoutSize == handle.layoutSize
                && context.occluderMipBounds.Length == handle.mipCount;
        }

        private static bool TryGetContext(ViewID viewID, Vector2Int depthSize, int subviewCount,
            out OccluderContext context)
        {
            context = default;
            if (!SystemInfo.usesReversedZBuffer || depthSize.x <= 0 || depthSize.y <= 0
                || subviewCount < 1 || subviewCount > 2 || !GPUResidentDrawer.IsInstanceOcclusionCullingEnabled())
                return false;

#if UNITY_6000_5_OR_NEWER
            var common = GPUResidentDrawer.BRGIRGetOcclusionCullingCommon();
#else
            var common = GPUResidentDrawer.instance?.batcher?.occlusionCullingCommon;
#endif
            if (common == null || !common.GetOccluderContext(viewID, out context)
                || context.depthBufferSize != depthSize || !context.subviewData.IsCreated
                || context.subviewCount != subviewCount || !context.occluderMipBounds.IsCreated
                || context.occluderMipBounds.Length < 1 || context.occluderMipBounds.Length > 8)
                return false;

            var texture = context.occluderDepthPyramid?.rt;
            var textureSize = context.occluderDepthPyramidSize;
            var layoutSize = context.occluderMipLayoutSize;
            if (texture == null || !texture.IsCreated() || texture.dimension != TextureDimension.Tex2D
                || texture.graphicsFormat != GraphicsFormat.R32_SFloat || texture.antiAliasing != 1
                || texture.width != textureSize.x || texture.height != textureSize.y
                || layoutSize.x <= 0 || layoutSize.y <= 0 || layoutSize.x > textureSize.x
                || layoutSize.y > textureSize.y / subviewCount)
                return false;

            var mipSize = new Vector2Int((depthSize.x - 1) / 8 + 1, (depthSize.y - 1) / 8 + 1);
            var mipOffset = Vector2Int.zero;
            var expectedLayoutSize = Vector2Int.zero;
            for (int i = 0; i < context.occluderMipBounds.Length; i++)
            {
                var bounds = context.occluderMipBounds[i];
                if (bounds.offset != mipOffset || bounds.size != mipSize)
                    return false;

                expectedLayoutSize.x = Mathf.Max(expectedLayoutSize.x, mipOffset.x + mipSize.x);
                expectedLayoutSize.y = Mathf.Max(expectedLayoutSize.y, mipOffset.y + mipSize.y);
                if (i == 0)
                    mipOffset.y += mipSize.y;
                else
                    mipOffset.x += mipSize.x;
                mipSize = (mipSize + Vector2Int.one) / 2;
            }
            return expectedLayoutSize == layoutSize;
        }
#endif

        public static HZBCameraData ComputeCameraData(Camera camera)
        {
            return ComputeCameraData(camera.worldToCameraMatrix,
                GL.GetGPUProjectionMatrix(camera.projectionMatrix, true), Vector3.zero);
        }

        // explicit-matrix overload for per-eye stereo subviews
        public static HZBCameraData ComputeCameraData(Matrix4x4 viewMatrix, Matrix4x4 gpuProjMatrix, Vector3 viewOffsetWorldSpace)
        {
            var inverseView = viewMatrix.inverse;
            Vector3 xAxis = inverseView.GetColumn(0);
            Vector3 yAxis = inverseView.GetColumn(1);
            Vector3 facingAxis = inverseView.GetColumn(2);
            Vector3 origin = viewOffsetWorldSpace + (Vector3)inverseView.GetColumn(3);
            viewMatrix.SetColumn(3, new Vector4(0f, 0f, 0f, 1f));

            return new HZBCameraData
            {
                viewProjMatrix = gpuProjMatrix * viewMatrix,
                viewOriginWorldSpace = origin,
                facingDirWorldSpace = facingAxis.normalized,
                radialDirWorldSpace = (xAxis + yAxis).normalized,
            };
        }
    }
}
#endif
