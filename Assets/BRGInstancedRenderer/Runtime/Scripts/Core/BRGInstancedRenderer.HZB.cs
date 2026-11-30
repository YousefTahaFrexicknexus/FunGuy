// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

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
    // atlas-based HZB depth pyramid for two-pass GPU occlusion culling
    public partial class BRGRenderer
    {
        internal sealed class CameraHZBState : System.IDisposable
        {
            public readonly BRGHZBBridge.HZBPyramidData input = new();
            public RenderTexture hzbAtlas;
            public RTHandle hzbRTHandle;
            public int atlasWidth;
            public int atlasHeight;     // one subview's mip layout; texture height = atlasHeight * subviewCount
            public int topMipWidth;
            public int topMipHeight;
            public Vector2 depthSizeInOccluderPixels;
            public int mipCount;
            public int[] mipBoundsFlat;
            public bool hzbValid;
            public int subviewCount = 1;

            // camera data for the sampled pyramid
            public Matrix4x4[] prevViewProjMatrix;
            public Vector4[] prevCameraPosition;
            public Vector4[] prevFacingDir;
            public Vector4[] prevRadialDir;

            public uint lastSeenFrame;

            public CameraHZBState()
            {
                mipBoundsFlat = new int[k_MaxOccluderMips * 4];
                prevViewProjMatrix = new Matrix4x4[k_MaxHZBSubviews];
                prevCameraPosition = new Vector4[k_MaxHZBSubviews];
                prevFacingDir = new Vector4[k_MaxHZBSubviews];
                prevRadialDir = new Vector4[k_MaxHZBSubviews];
            }

            public bool IsTestable => hzbValid && input.texture?.rt != null;

            public void Invalidate()
            {
                input.Clear();
                hzbValid = false;
            }

            public void Dispose()
            {
                Invalidate();
                hzbRTHandle?.Release();
                hzbRTHandle = null;
                DestroyRT(ref hzbAtlas);
            }
        }

        private static void DestroyRT(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
#if UNITY_EDITOR
            if (Application.isPlaying)
                Object.Destroy(rt);
            else
                Object.DestroyImmediate(rt);
#else
            Object.Destroy(rt);
#endif
            rt = null;
        }

        private const int k_FirstDepthMipIndex = 3; // atlas mip 0 = depthSize / 8
        private const int k_MaxOccluderMips = 8;
        internal const int k_MaxHZBSubviews = 2;

        // single-pass stereo renders both eyes from one camera pass; multi-pass XR renders per-eye and stays mono
        internal static int HZBSubviewCountFor(Camera camera)
        {
#if ENABLE_VR_MODULE
            if (camera.stereoEnabled &&
                (UnityEngine.XR.XRSettings.stereoRenderingMode == UnityEngine.XR.XRSettings.StereoRenderingMode.SinglePassInstanced ||
                 UnityEngine.XR.XRSettings.stereoRenderingMode == UnityEngine.XR.XRSettings.StereoRenderingMode.SinglePassMultiview))
                return 2;
#endif
            return 1;
        }

        private static BRGHZBBridge.HZBCameraData ComputeStereoEyeHZBData(Camera camera, Camera.StereoscopicEye eye)
        {
            var view = camera.GetStereoViewMatrix(eye);
            var proj = camera.GetStereoProjectionMatrix(eye);
            return BRGHZBBridge.ComputeCameraData(view, GL.GetGPUProjectionMatrix(proj, true), Vector3.zero);
        }

        private readonly System.Collections.Generic.Dictionary<ViewID, CameraHZBState> _cameraHZBStates = new();
        private readonly System.Collections.Generic.List<ViewID> _cameraHZBStateKeys = new();
        private readonly System.Collections.Generic.List<ViewID> _staleHZBKeys = new();
        private const int kHZBEvictFrames = 3;



        private ComputeShader _occlusionShader;
        private LocalKeyword _hzbSourceTexArrayKeyword;
        private LocalKeyword _hzbSourceMSAA2Keyword;
        private LocalKeyword _hzbSourceMSAA4Keyword;
        private LocalKeyword _hzbSourceMSAA8Keyword;
        private int _hzbDownscaleSPDKernel = -1;   // single-pass: mips 0-4 via LDS
        private int _hzbDownscaleTailKernel = -1; // mips 5+: single workgroup, sequential UAV reads

        // scratch arrays to avoid params[] allocs
        private readonly int[] _intParams2 = new int[2];
        private readonly float[] _floatParams2 = new float[2];

        #region shader property IDs

        private static readonly int _ID_HZBTexture = Shader.PropertyToID("_HZBTexture");
        private static readonly int _ID_OccluderDepthPyramidSize = Shader.PropertyToID("_OccluderDepthPyramidSize");
        private static readonly int _ID_DepthSizeInOccluderPixels = Shader.PropertyToID("_DepthSizeInOccluderPixels");
        private static readonly int _ID_HZBMipCount = Shader.PropertyToID("_HZBMipCount");
        private static readonly int _ID_ViewProjMatrix = Shader.PropertyToID("_ViewProjMatrix");
        private static readonly int _ID_FacingDirWorldSpace = Shader.PropertyToID("_FacingDirWorldSpace");
        private static readonly int _ID_RadialDirWorldSpace = Shader.PropertyToID("_RadialDirWorldSpace");
        private static readonly int _ID_HZBSource = Shader.PropertyToID("_HZBSource");
        private static readonly int _ID_HZBMipOut = Shader.PropertyToID("_HZBMipOut");
        private static readonly int _ID_HZBSourceSize = Shader.PropertyToID("_HZBSourceSize");
        private static readonly int _ID_HZBViewportSize = Shader.PropertyToID("_HZBViewportSize");
        private static readonly int _ID_HZBCameraPosition = Shader.PropertyToID("_HZBCameraPosition");
        private static readonly int _ID_HZBPixelExpansion = Shader.PropertyToID("_HZBPixelExpansion");
        private static readonly int _ID_HZBTightness = Shader.PropertyToID("_HZBTightness");
        private static readonly int _ID_HZBTranslationScale = Shader.PropertyToID("_HZBTranslationScale");
        private static readonly int _ID_HZBShadowSegments = Shader.PropertyToID("_HZBShadowSegments");
        private static readonly int _ID_HZBTailStartMip = Shader.PropertyToID("_HZBTailStartMip");
        private static readonly int _ID_HZBTailMipCount = Shader.PropertyToID("_HZBTailMipCount");
        private static readonly int _ID_HZBSubviewCount = Shader.PropertyToID("_HZBSubviewCount");
        private static readonly int _ID_HZBSubviewLayoutHeight = Shader.PropertyToID("_HZBSubviewLayoutHeight");

        // must set the entire HLSL array at once via the base property name
        private static readonly int _ID_OccluderMipBounds = Shader.PropertyToID("_OccluderMipBounds");

        #endregion

        internal bool IsGPUOcclusionEnabled => Config.UseGPUOcclusionCulling &&
#if UNITY_EDITOR
                                               // the frame debugger re-executes a frame many times,
                                               // so the pyramid would come from a part-drawn depth
                                               // buffer and occlude everything
                                               !_editorRefreshPending && !FrameDebugger.enabled &&
#endif
                                               _occlusionShader != null &&
                                               _hzbDownscaleSPDKernel >= 0;


        internal ComputeShader OcclusionShader => _occlusionShader;
        internal int HZBDownscaleKernel => _hzbDownscaleSPDKernel;
        internal int ID_HZBSource => _ID_HZBSource;

        // expose for render graph TextureHandle binding
        internal ComputeShader CullingShaderRef => cullingShader;
        internal int CullChunksKernelRef => _cullChunksKernel;
        internal int CullInstancesKernelRef => _cullInstancesKernel;
        internal static int ID_HZBTextureRef => _ID_HZBTexture;
        internal static int ID_HZBMipOutRef => _ID_HZBMipOut;
        internal int HZBDownscaleTailKernel => _hzbDownscaleTailKernel;


        public RenderTexture GetCameraHZBAtlas(ViewID cameraInstanceID)
        {
            if (_cameraHZBStates.TryGetValue(cameraInstanceID, out var state))
                return state.input.valid ? state.input.texture?.rt : null;
            return null;
        }

        public RenderTexture GetCameraHZBAtlas(Camera camera)
        {
            if (camera == null) return null;
            return GetCameraHZBAtlas(BRGHelpers.GetViewID(camera));
        }

        internal bool IsCameraHZBShared(Camera camera) =>
            camera != null && _cameraHZBStates.TryGetValue(BRGHelpers.GetViewID(camera), out var state) &&
            state.input.valid && state.input.source.texture != null;

        private void InitHZB()
        {
            _occlusionShader = Config.occlusionShader;
            if (_occlusionShader == null) return;

            _hzbSourceTexArrayKeyword = new LocalKeyword(_occlusionShader, "HZB_SOURCE_TEXARRAY");
            _hzbSourceMSAA2Keyword = new LocalKeyword(_occlusionShader, "HZB_SOURCE_MSAA_2");
            _hzbSourceMSAA4Keyword = new LocalKeyword(_occlusionShader, "HZB_SOURCE_MSAA_4");
            _hzbSourceMSAA8Keyword = new LocalKeyword(_occlusionShader, "HZB_SOURCE_MSAA_8");
            _hzbDownscaleSPDKernel = _occlusionShader.FindKernel("HZBDownscaleSPD");
            _hzbDownscaleTailKernel = _occlusionShader.FindKernel("HZBDownscaleTail");
            if (_hzbDownscaleSPDKernel < 0 || _hzbDownscaleTailKernel < 0)
            {
                Debug.LogWarning("BRGInstancedRenderer: missing HZB generation compute kernels - GPU occlusion disabled.");
                _occlusionShader = null;
                _hzbDownscaleSPDKernel = -1;
                _hzbDownscaleTailKernel = -1;
            }
        }

#if UNITY_EDITOR
        // occlusion is off while the frame debugger is open, so nothing refreshes the pyramids.
        // drop them each frame or the first frame after it closes tests against a pre-capture view
        internal void InvalidateHZBStates()
        {
            foreach (var kvp in _cameraHZBStates)
                kvp.Value.Invalidate();
        }
#endif

        internal void OnGPUOcclusionToggled()
        {
            _bufferPoolGeneration++;

            if (!IsGPUOcclusionEnabled)
            {
                ClearAllHZBStates();
            }
            else
            {
                // invalidate all existing states
                foreach (var kvp in _cameraHZBStates)
                    kvp.Value.Invalidate();
            }
        }

        private void ClearAllHZBStates()
        {
            foreach (var kvp in _cameraHZBStates)
                kvp.Value.Dispose();
            _cameraHZBStates.Clear();
            _cameraHZBStateKeys.Clear();
            if (_currentCullingContext != null) _currentCullingContext.hzbState = null;
        }

        private void ShutdownHZB()
        {
            ClearAllHZBStates();
            _occlusionShader = null;
        }

        private void EvictStaleHZBStates()
        {
            if (_cameraHZBStates.Count == 0) return;

            _staleHZBKeys.Clear();
            for (int i = 0; i < _cameraHZBStateKeys.Count; i++)
            {
                var key = _cameraHZBStateKeys[i];
                if (_cameraHZBStates.TryGetValue(key, out var state) &&
                    _renderCycleCounter - state.lastSeenFrame > kHZBEvictFrames)
                {
                    _staleHZBKeys.Add(key);
                }
            }

            for (int i = 0; i < _staleHZBKeys.Count; i++)
            {
                var key = _staleHZBKeys[i];
                if (_cameraHZBStates.TryGetValue(key, out var state))
                {
                    state.Dispose();
                    _cameraHZBStates.Remove(key);
                    _cameraHZBStateKeys.Remove(key);
                }
            }
        }

        private CameraHZBState AcquireCameraHZBState(ViewID cameraID)
        {
            if (!_cameraHZBStates.TryGetValue(cameraID, out var state))
            {
                state = new CameraHZBState();
                _cameraHZBStates[cameraID] = state;
                _cameraHZBStateKeys.Add(cameraID);
            }
            state.lastSeenFrame = _renderCycleCounter;
            return state;
        }

        // called from the build-pass record with the render-scaled depth dims
        internal void EnsureHZBAtlas(Camera camera, int scaledWidth, int scaledHeight, int subviewCount = 0)
        {
            if (!IsGPUOcclusionEnabled || camera.cameraType != CameraType.Game) return;
            EnsureHZBTexture(AcquireCameraHZBState(BRGHelpers.GetViewID(camera)), scaledWidth, scaledHeight,
                subviewCount > 0 ? subviewCount : HZBSubviewCountFor(camera));
        }

        // compute L-shaped mip layout matching OccluderContext
        private static void ComputeMipBounds(CameraHZBState state, int topMipW, int topMipH)
        {
            state.topMipWidth = topMipW;
            state.topMipHeight = topMipH;

            int totalW = 0, totalH = 0;
            int offX = 0, offY = 0;
            int mipW = topMipW, mipH = topMipH;

            int count = 0;
            for (int i = 0; i < k_MaxOccluderMips; i++)
            {
                if (mipW < 1 || mipH < 1) break;

                state.mipBoundsFlat[i * 4 + 0] = offX;
                state.mipBoundsFlat[i * 4 + 1] = offY;
                state.mipBoundsFlat[i * 4 + 2] = mipW;
                state.mipBoundsFlat[i * 4 + 3] = mipH;
                count++;

                totalW = math.max(totalW, offX + mipW);
                totalH = math.max(totalH, offY + mipH);

                if (i == 0)
                {
                    offX = 0;
                    offY += mipH;
                }
                else
                {
                    offX += mipW;
                }
                mipW = (mipW + 1) / 2;
                mipH = (mipH + 1) / 2;
            }

            state.mipCount = count;
            state.atlasWidth = totalW;
            state.atlasHeight = totalH;
        }

        // ceil so right/bottom partial tiles get a texel
        private static int OccluderMipSize(int depthSize) =>
            math.max(1, (depthSize + ((1 << k_FirstDepthMipIndex) - 1)) >> k_FirstDepthMipIndex);

        /// <summary>
        /// Ensure per-camera HZB atlas matches depth buffer dimensions. Recreates on size or subview count change.
        /// Subview mip layouts stack vertically (texture height = atlasHeight * subviewCount).
        /// </summary>
        private static void EnsureHZBTexture(CameraHZBState state, int screenWidth, int screenHeight, int subviewCount)
        {
            int topMipW = OccluderMipSize(screenWidth);
            int topMipH = OccluderMipSize(screenHeight);

            // refreshed even when mip size is unchanged
            state.depthSizeInOccluderPixels = new Vector2(
                screenWidth / (float)(1 << k_FirstDepthMipIndex),
                screenHeight / (float)(1 << k_FirstDepthMipIndex));

            if (state.hzbAtlas != null && state.hzbAtlas.IsCreated() && state.hzbRTHandle?.rt == state.hzbAtlas &&
                state.topMipWidth == topMipW && state.topMipHeight == topMipH &&
                state.subviewCount == subviewCount)
                return;

            state.Dispose();

            ComputeMipBounds(state, topMipW, topMipH);
            state.subviewCount = subviewCount;

            var desc = new RenderTextureDescriptor(state.atlasWidth, state.atlasHeight * subviewCount, RenderTextureFormat.RFloat, 0)
            {
                dimension = UnityEngine.Rendering.TextureDimension.Tex2D,
                useMipMap = false,
                autoGenerateMips = false,
                enableRandomWrite = true,
                sRGB = false,
                msaaSamples = 1,
            };

            state.hzbAtlas = new RenderTexture(desc);
            state.hzbAtlas.name = "BRGIR_HZB_Atlas";
            state.hzbAtlas.hideFlags = HideFlags.HideAndDontSave;
            state.hzbAtlas.filterMode = FilterMode.Point;
            state.hzbAtlas.wrapMode = TextureWrapMode.Clamp;
            state.hzbAtlas.Create();

            state.hzbRTHandle = RTHandles.Alloc(state.hzbAtlas);
        }

        private void BindHZBTest(CommandBuffer cmd, CameraHZBState hzbState, float pixelExpansion, float translationScale)
        {
            cmd.EnableKeyword(cullingShader, _hzbEnabledKeyword);
            cmd.SetComputeFloatParam(cullingShader, _ID_HZBPixelExpansion, pixelExpansion);
            cmd.SetComputeFloatParam(cullingShader, _ID_HZBTranslationScale, translationScale);
            cmd.SetComputeIntParam(cullingShader, _ID_HZBTightness, (int)Config.hzbTightness);
            cmd.SetComputeMatrixArrayParam(cullingShader, _ID_ViewProjMatrix, hzbState.prevViewProjMatrix);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_FacingDirWorldSpace, hzbState.prevFacingDir);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_RadialDirWorldSpace, hzbState.prevRadialDir);
            cmd.SetComputeVectorArrayParam(cullingShader, _ID_HZBCameraPosition, hzbState.prevCameraPosition);
            var input = hzbState.input;
            var size = input.textureSize;
            cmd.SetComputeVectorParam(cullingShader, _ID_OccluderDepthPyramidSize,
                new Vector4(size.x, size.y, 1f / size.x, 1f / size.y));
            _floatParams2[0] = input.depthSizeInOccluderPixels.x; _floatParams2[1] = input.depthSizeInOccluderPixels.y;
            cmd.SetComputeFloatParams(cullingShader, _ID_DepthSizeInOccluderPixels, _floatParams2);
            cmd.SetComputeIntParam(cullingShader, _ID_HZBMipCount, input.mipCount);
            cmd.SetComputeIntParams(cullingShader, _ID_OccluderMipBounds, input.mipBounds);
            cmd.SetComputeIntParam(cullingShader, _ID_HZBSubviewCount, input.subviewCount);
            cmd.SetComputeIntParam(cullingShader, _ID_HZBSubviewLayoutHeight, input.layoutHeight);
        }

        private static float HZBTranslationScale(CameraHZBState hzbState, CameraCullingContext camera)
        {
            float delta = Vector3.Distance(hzbState.prevCameraPosition[0], camera.hzbCameraPosition[0]);
            if (delta <= 0.001f || camera.cameraHalfFOV <= 0f) return 0f;
            float focalLengthPixels = hzbState.input.mipBounds[3] / (2f * camera.cameraHalfFOV);
            return delta * focalLengthPixels;
        }

        private static bool ValidateHZBInput(CameraHZBState state, CameraCullingContext context = null)
        {
            if (state == null || !state.input.valid) return false;
            var input = state.input;
            bool projectionSupported = true;
            if (context != null)
                for (int sv = 0; sv < state.subviewCount; sv++)
                    projectionSupported &= BRGHZBBridge.SupportsHZBProjection(context.viewProjMatrix[sv], context.facingDir[sv], context.radialDir[sv]);
            if (projectionSupported && input.texture?.rt != null && input.texture.rt.IsCreated() &&
                (input.source.texture == null || (input.source.texture == input.texture && BRGHZBBridge.IsPyramidValid(input.source))))
                return true;

            state.Invalidate();
            return false;
        }

        internal void PrepareHZBHistory(Camera camera, int width, int height, int subviewCount, bool allowShared)
        {
            if (!_cameraHZBStates.TryGetValue(BRGHelpers.GetViewID(camera), out var state)) return;
            if (!ValidateHZBInput(state)) return;
            var input = state.input;
            bool shared = input.source.texture != null;
            if (input.depthSize == new Vector2Int(width, height) && input.subviewCount == subviewCount &&
                (!shared || allowShared))
                return;

            state.Invalidate();
        }

        internal bool RefreshSharedHZBHistory(ViewID cameraId)
        {
            if (!_cameraHZBStates.TryGetValue(cameraId, out var state)
                || !state.hzbValid || !BRGHZBBridge.TryRefreshPyramid(state.input)) return false;
            return CaptureHZBCameraData(state);
        }

        private static bool CaptureHZBCameraData(CameraHZBState state)
        {
            for (int sv = 0; sv < state.input.subviewCount; sv++)
            {
                var data = state.input.subviews[sv];
                if (!BRGHZBBridge.SupportsHZBProjection(data.viewProjMatrix, data.facingDirWorldSpace, data.radialDirWorldSpace))
                {
                    state.Invalidate();
                    return false;
                }
                state.prevViewProjMatrix[sv] = data.viewProjMatrix;
                state.prevCameraPosition[sv] = data.viewOriginWorldSpace;
                state.prevFacingDir[sv] = data.facingDirWorldSpace;
                state.prevRadialDir[sv] = data.radialDirWorldSpace;
            }
            state.hzbValid = true;
            return true;
        }

        internal bool IsCurrentCullingCamera(ViewID cameraId) =>
            _currentCullingContext != null && _currentCullingContext.cameraId.Equals(cameraId);

        internal bool BeginHZBUpdate()
        {
            var state = _currentCullingContext?.hzbState;
            if (state == null) return false;
            state.Invalidate();
            return true;
        }

        internal bool TryUseSharedHZB(in BRGHZBBridge.HZBPyramidHandle candidate)
        {
            var state = _currentCullingContext?.hzbState;
            if (state == null || candidate.texture == null) return false;
            if (!BRGHZBBridge.TryReadPyramid(candidate, true, state.input)) return false;
            return CaptureHZBCameraData(state);
        }

        private bool _warnedHZBSizeMismatch;

        private static readonly int _ID_HZBSourceSlices = Shader.PropertyToID("_HZBSourceSlices");

        internal void SetHZBSourceSlices(CommandBuffer cmd, int first = 0, int second = 1) =>
            cmd.SetComputeVectorParam(_occlusionShader, _ID_HZBSourceSlices, new Vector4(first, second, 0, 0));

        // 0 when the depth can't be sampled
        internal static int HZBSourceSamples(int msaaSamples, bool bindMS) =>
            msaaSamples <= 1 ? 1 : !bindMS ? 0 : msaaSamples == 2 || msaaSamples == 4 || msaaSamples == 8 ? msaaSamples : 0;

        internal void SetHZBSource(CommandBuffer cmd, bool texArray, int samples, int slice0 = 0, int slice1 = 1)
        {
            if (_occlusionShader == null) return;
            SetHZBSourceSlices(cmd, slice0, slice1);
            cmd.SetKeyword(_occlusionShader, _hzbSourceTexArrayKeyword, texArray);
            cmd.SetKeyword(_occlusionShader, _hzbSourceMSAA2Keyword, samples == 2);
            cmd.SetKeyword(_occlusionShader, _hzbSourceMSAA4Keyword, samples == 4);
            cmd.SetKeyword(_occlusionShader, _hzbSourceMSAA8Keyword, samples == 8);
        }

        /// <summary>
        /// build the atlas-based HZB mip chain for the current camera.
        /// sourceTextureWidth/Height: actual depth texture dimensions for UV computation.
        /// when 0, defaults to depthWidth/depthHeight (correct when viewport == texture, e.g. URP).
        /// </summary>
        internal void ExecuteHZBBuild(CommandBuffer cmd, int depthWidth, int depthHeight,
            bool skipHZBOutputBinding = false,
            int sourceTextureWidth = 0, int sourceTextureHeight = 0)
        {
            if (!BeginHZBUpdate()) return;
            var hzbState = _currentCullingContext.hzbState;
            if (_occlusionShader == null || _hzbDownscaleSPDKernel < 0 || hzbState == null)
                return;
#if UNITY_EDITOR
            using var _hzb = s_MarkerHZBBuildRecord.Auto();
#endif

            // texture pre-created on main thread; skip if atlas missing or dimensions changed
            if (hzbState.hzbAtlas == null) return;
            for (int sv = 0; sv < hzbState.subviewCount; sv++)
                if (!BRGHZBBridge.SupportsHZBProjection(_currentCullingContext.viewProjMatrix[sv],
                    _currentCullingContext.facingDir[sv], _currentCullingContext.radialDir[sv])) return;
            int expectedW = OccluderMipSize(depthWidth);
            int expectedH = OccluderMipSize(depthHeight);
            if (hzbState.topMipWidth != expectedW || hzbState.topMipHeight != expectedH)
            {
                if (!_warnedHZBSizeMismatch)
                {
                    _warnedHZBSizeMismatch = true;
                    Debug.LogWarning($"[BRGIR] HZB atlas size mismatch (atlas {hzbState.topMipWidth}x{hzbState.topMipHeight} vs depth {expectedW}x{expectedH}); occlusion disabled this frame. EnsureHZBAtlas must be called with the build's depth dims.");
                }
                return;
            }
            _warnedHZBSizeMismatch = false;

            const int kSPDTile = 16;
            const int kSPDMipLevels = 5; // mips 0-4 in one dispatch

            // _HZBSourceSize must be the actual texture dimensions for correct UV mapping.
            // In HDRP, the viewport can differ from the texture size (e.g. render texture cameras).
            _intParams2[0] = sourceTextureWidth > 0 ? sourceTextureWidth : depthWidth;
            _intParams2[1] = sourceTextureHeight > 0 ? sourceTextureHeight : depthHeight;
            cmd.SetComputeIntParams(_occlusionShader, _ID_HZBSourceSize, _intParams2);
            _intParams2[0] = depthWidth; _intParams2[1] = depthHeight;
            cmd.SetComputeIntParams(_occlusionShader, _ID_HZBViewportSize, _intParams2);
            cmd.SetComputeIntParams(_occlusionShader, _ID_OccluderMipBounds, hzbState.mipBoundsFlat);
            cmd.SetComputeIntParam(_occlusionShader, _ID_HZBSubviewLayoutHeight, hzbState.atlasHeight);
            if (!skipHZBOutputBinding)
                cmd.SetComputeTextureParam(_occlusionShader, _hzbDownscaleSPDKernel, _ID_HZBMipOut, hzbState.hzbAtlas);

            int groupsX = (hzbState.topMipWidth + kSPDTile - 1) / kSPDTile;
            int groupsY = (hzbState.topMipHeight + kSPDTile - 1) / kSPDTile;

#if DEBUG
            cmd.BeginSample("BRGIR.HZBDownscaleSPD");
#endif
            cmd.DispatchCompute(_occlusionShader, _hzbDownscaleSPDKernel, groupsX, groupsY, hzbState.subviewCount);
#if DEBUG
            cmd.EndSample("BRGIR.HZBDownscaleSPD");
#endif

            // mips 5+: separate dispatch, single workgroup per subview
            if (kSPDMipLevels < hzbState.mipCount)
            {
                if (!skipHZBOutputBinding)
                    cmd.SetComputeTextureParam(_occlusionShader, _hzbDownscaleTailKernel, _ID_HZBMipOut, hzbState.hzbAtlas);
                cmd.SetComputeIntParam(_occlusionShader, _ID_HZBTailStartMip, kSPDMipLevels);
                cmd.SetComputeIntParam(_occlusionShader, _ID_HZBTailMipCount, hzbState.mipCount);
#if DEBUG
                cmd.BeginSample("BRGIR.HZBDownscaleTail");
#endif
                cmd.DispatchCompute(_occlusionShader, _hzbDownscaleTailKernel, 1, 1, hzbState.subviewCount);
#if DEBUG
                cmd.EndSample("BRGIR.HZBDownscaleTail");
#endif
            }

            var input = hzbState.input;
            input.texture = hzbState.hzbRTHandle;
            input.textureSize = new Vector2Int(hzbState.atlasWidth, hzbState.atlasHeight * hzbState.subviewCount);
            input.depthSize = new Vector2Int(depthWidth, depthHeight);
            input.layoutHeight = hzbState.atlasHeight;
            input.depthSizeInOccluderPixels = hzbState.depthSizeInOccluderPixels;
            input.mipCount = hzbState.mipCount;
            input.subviewCount = hzbState.subviewCount;
            input.source = default;
            System.Array.Copy(hzbState.mipBoundsFlat, input.mipBounds, hzbState.mipBoundsFlat.Length);
            for (int sv = 0; sv < input.subviewCount; sv++)
            {
                input.subviews[sv] = new BRGHZBBridge.HZBCameraData
                {
                    viewProjMatrix = _currentCullingContext.viewProjMatrix[sv],
                    viewOriginWorldSpace = _currentCullingContext.hzbCameraPosition[sv],
                    facingDirWorldSpace = _currentCullingContext.facingDir[sv],
                    radialDirWorldSpace = _currentCullingContext.radialDir[sv],
                };
            }
            input.valid = true;
            CaptureHZBCameraData(hzbState);
        }

    }
}
