// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    /// <summary>bakes child renderers into a compact instance blob and renders them via BRG with no
    /// per-instance GameObjects or BRGGameObjectLink. render signatures are stored on the component, so
    /// the source GameObjects are destroyed after baking. use Expand to recreate them for editing.</summary>
    [AddComponentMenu("BRG Instanced Renderer/BRG Instance Group")]
    [ExecuteAlways]
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public partial class BRGInstanceGroup : BRGRegisterer
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-instance-group.html";
#endif

        // 44B blittable per-instance record packed into _instanceBlob
        struct PackedInstance
        {
            public float3 position;
            public quaternion rotation;
            public float3 scale;
            public int protoIndex;
        }

        // serializable per-LOD render data. mesh is either a direct asset ref or, for combined LODs,
        // the source meshes+matrices to recombine at runtime (the combined mesh isn't an asset).
        [Serializable]
        public class BakedLod
        {
            public Mesh directMesh;
            public Mesh[] sourceMeshes;
            public Matrix4x4[] sourceMatrices;
            public Material[] materials;
            public float screenSize;
            public float fadeWidth;
            public ShadowCastingMode shadowMode = ShadowCastingMode.On;
            public MotionVectorGenerationMode motionMode = MotionVectorGenerationMode.Camera;
        }

        // self-contained snapshot of a RenderSignature, captured at bake from ExtractRenderSignature
        [Serializable]
        public class BakedSignature
        {
#if UNITY_EDITOR
            public GameObject sourcePrefab; // used by Expand to re-instantiate the original
#endif
            public BakedLod[] lods;
            public float lodReferenceSize;
            public LODFadeMode fadeMode;
            public uint percentageFadeMask;
            public bool usesMeshLod;
            public int[] meshLodIndices;
            public PrefitCullBounds[] prefitCullBounds;

            // RenderSignature scalar params (extra data already applied)
            public MotionVectorGenerationMode motionVectorMode;
            public bool animateCrossFading;
            public int maxShadowCascade = 4;
            public int minShadowLOD;
            public float maxShadowDistance;
            public int maxShadowCrossfadeCascade = -99;
            public float lodFadeDuration;
            public BRGPrototypeGroup prototypeGroup;
            public bool enableDistanceDensity;
            public DistanceDensityMode distanceDensityMode = DistanceDensityMode.ScreenSize;
            public float densityStartScreenSize = 0.1f;
            public float densityStartDistance = 50f;
            public float densityEndDistance = 150f;
            public float densityMinFraction = 0.3f;
            public float densityFadeWidth = 0.05f;
            public int layer;
            public uint renderingLayerMask = 0xffffffff;
            public uint overrideMask;
        }

        [SerializeField] ChunkMode _chunkMode = ChunkMode.Static;
        [SerializeField, Min(10f)] float _chunkSize = 256f;
        [SerializeField, Tooltip("Max render distance per chunk (0 = no limit)")]
        float _cullDistance;
        [SerializeField, Tooltip("When enabled, instances with different property overrides (e.g. material, " +
            "shadow, LOD settings) bake as separate prototypes. When disabled, all instances of the same prefab " +
            "share one prototype and per-instance overrides are ignored.")]
        bool _detectPrefabOverrides;
        [SerializeField] List<BakedSignature> _signatures = new();
        [SerializeField, HideInInspector] byte[] _instanceBlob;
        [SerializeField] int _instanceCount;
        [SerializeField] bool _baked;

        // runtime state
        int[] _globalProtoIndices;

        public bool IsBaked => _baked;
        public int InstanceCount => _instanceCount;
        public int PrototypeCount => _signatures?.Count ?? 0;

        protected override void OnEnable()
        {
            if (!_baked || _instanceCount == 0) return;
            base.OnEnable();
        }

        protected override void OnInitialize()
        {
            if (!_baked || _signatures == null || _signatures.Count == 0 || _instanceCount == 0) return;

            uint version = RegistrationVersion;
            _globalProtoIndices = new int[_signatures.Count];
            for (int i = 0; i < _signatures.Count; i++)
            {
                var sig = BuildSignature(_signatures[i], i);
                _globalProtoIndices[i] = sig != null ? RegisterExtractedRenderSignature(sig) : -1;
            }

            var unpacked = default(NativeArray<InstanceData>);
            var extents = default(NativeArray<float>);
            var protoMap = default(NativeArray<int>);
            var layout = default(BRGChunkBuilder.Layout);
            try
            {
                int packedCount = PackedInstanceCount();
                if (packedCount == 0) return;

                unpacked = new NativeArray<InstanceData>(packedCount, Allocator.TempJob,
                    NativeArrayOptions.ClearMemory);
                UnpackInstances(unpacked);

                extents = new NativeArray<float>(_signatures.Count, Allocator.TempJob,
                    NativeArrayOptions.UninitializedMemory);
                FillPrototypeExtents(extents);

                // chunk by local prototype index (matches extents), remap to global after bounds
                protoMap = new NativeArray<int>(_globalProtoIndices, Allocator.TempJob);
                layout = BRGChunkBuilder.Build(unpacked, extents, MaxInstancesPerChunkConfigured(),
                    _chunkMode, _chunkSize);

                BRGChunkBuilder.RemapSignatureIndices(ref layout.instances, ref protoMap);
                WriteChunkRanges(ref layout);
            }
            finally
            {
                layout.Dispose();
                if (protoMap.IsCreated) protoMap.Dispose();
                if (extents.IsCreated) extents.Dispose();
                if (unpacked.IsCreated) unpacked.Dispose();
            }

            if (version != RegistrationVersion || BRGSystem == null) return;
            BRGSystem.RequestSnapAllViews();
        }

        void WriteChunkRanges(ref BRGChunkBuilder.Layout layout)
        {
            uint version = RegistrationVersion;
            bool globalBounds = _chunkMode == ChunkMode.DynamicGlobalChunk;
            for (int r = 0; r < layout.ranges.Length; r++)
            {
                var range = layout.ranges[r];

                var link = AllocChunk();
                if (!link.IsValid)
                {
                    Debug.LogWarning($"BRGInstanceGroup: failed to allocate chunk, {range.count} instances dropped");
                    continue;
                }

                Vector3 center = (Vector3)((range.boundsMin + range.boundsMax) * 0.5f);
                Bounds bounds = globalBounds
                    ? new Bounds(center, Vector3.one * 100000f)
                    : new Bounds(center, (Vector3)(range.boundsMax - range.boundsMin));

                WriteChunk(link, layout.instances.GetSubArray(range.start, range.count), bounds, _cullDistance);
                if (version != RegistrationVersion) return;
            }
        }

        protected override void OnShutdown()
        {
            _globalProtoIndices = null;
        }

        int PackedInstanceCount()
            => _instanceBlob != null ? _instanceBlob.Length / UnsafeUtility.SizeOf<PackedInstance>() : 0;

        // blob has no color field, the caller's ClearMemory is what leaves it at default
        unsafe void UnpackInstances(NativeArray<InstanceData> dst)
        {
            int packedStride = UnsafeUtility.SizeOf<PackedInstance>();
            int dstStride = UnsafeUtility.SizeOf<InstanceData>();
#if DEBUG
            Debug.Assert(packedStride == 44 && dstStride == 48,
                "BRGInstanceGroup: instance layout changed, the blob stride copy would corrupt every instance");
#endif
            fixed (byte* src = _instanceBlob)
                UnsafeUtility.MemCpyStride(dst.GetUnsafePtr(), dstStride, src, packedStride, packedStride, dst.Length);
        }

        void FillPrototypeExtents(NativeArray<float> extents)
        {
            for (int i = 0; i < _signatures.Count; i++)
                extents[i] = BRGSystem.TryGetPrototypeCullBounds(_globalProtoIndices[i], out float3 center, out float radius)
                    ? math.length(center) + radius : 1f;
        }

        int MaxInstancesPerChunkConfigured()
        {
            var cfg = BRGInstancedRendererConfig.Instance;
            return cfg != null ? cfg.maxPoolRefsPerChunk * BRGRenderer.kPoolSize : MaxInstancesPerChunk;
        }

        // rebuild a RenderSignature from a stored snapshot, recombining meshes where needed
        RenderSignature BuildSignature(BakedSignature b, int index)
        {
            if (b == null || b.lods == null || b.lods.Length == 0) return null;

            int n = b.lods.Length;
            var proto = new PrototypeData
            {
                lodMeshes = new Mesh[n],
                lodMaterials = new Material[n][],
                lodScreenSizes = new float[n],
                lodFadeTransitionWidths = new float[n],
                lodShadowCastingModes = new ShadowCastingMode[n],
                lodMotionVectorModes = new MotionVectorGenerationMode[n],
                LodReferenceSize = b.lodReferenceSize,
                fadeMode = b.fadeMode,
                percentageFadeMask = b.percentageFadeMask,
                prefitCullBounds = (PrefitCullBounds[])b.prefitCullBounds?.Clone(),
            };
#if UNITY_6000_2_OR_NEWER
            proto.usesMeshLod = b.usesMeshLod;
            proto.meshLodIndices = (b.meshLodIndices != null && b.meshLodIndices.Length > 0) ? b.meshLodIndices : null;
#endif

            var cache = BRGSystem?.MeshCombineCache;
            RenderSignature sig;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    var lod = b.lods[i];
                    proto.lodMeshes[i] = ResolveLodMesh(lod, cache, index, i);
                    proto.lodMaterials[i] = lod.materials;
                    proto.lodScreenSizes[i] = lod.screenSize;
                    proto.lodFadeTransitionWidths[i] = lod.fadeWidth;
                    proto.lodShadowCastingModes[i] = lod.shadowMode;
                    proto.lodMotionVectorModes[i] = lod.motionMode;
                }
                proto.mesh = proto.lodMeshes[0];
                proto.materials = proto.lodMaterials[0];

                sig = new RenderSignature
                {
                    asset = proto,
                    motionVectorMode = b.motionVectorMode,
                    animateCrossFading = b.animateCrossFading,
                    maxShadowCascade = b.maxShadowCascade,
                    minShadowLOD = b.minShadowLOD,
                    // re-derived from the live group rather than replayed from the bake, so a group edited
                    // after baking still applies. every other group-owned value is read live the same way.
                    // a baked runtime override still wins, matching NotifyGroupShadowDistanceChanged
                    maxShadowDistance = ((RenderSignature.OverrideField)b.overrideMask
                                         & RenderSignature.OverrideField.MaxShadowDistance) != 0
                        ? b.maxShadowDistance
                        : BRGRenderer.GroupMaxShadowDistance(b.prototypeGroup),
                    maxShadowCrossfadeCascade = b.maxShadowCrossfadeCascade,
                    lodFadeDuration = b.lodFadeDuration,
                    prototypeGroup = b.prototypeGroup,
                    enableDistanceDensity = b.enableDistanceDensity,
                    distanceDensityMode = b.distanceDensityMode,
                    densityStartScreenSize = b.densityStartScreenSize,
                    densityStartDistance = b.densityStartDistance,
                    densityEndDistance = b.densityEndDistance,
                    densityMinFraction = b.densityMinFraction,
                    densityFadeWidth = b.densityFadeWidth,
                    layer = b.layer,
                    renderingLayerMask = b.renderingLayerMask,
                    overrideMask = (RenderSignature.OverrideField)b.overrideMask,
                };
            }
            catch
            {
                BRGRenderer.ReleaseSignatureCombinedMeshes(new RenderSignature { asset = proto }, cache);
                throw;
            }
            return BRGRenderer.ValidateExtractedSignature(sig, cache);
        }

        Mesh ResolveLodMesh(BakedLod lod, MeshCombineCache cache, int protoIndex, int lodIndex)
        {
            if (lod.directMesh != null) return lod.directMesh;
            if (lod.sourceMeshes == null || lod.sourceMeshes.Length == 0) return null;

            // combining disabled: use first source mesh, ignore offset transforms
            if (!BRGInstancedRendererConfig.Instance.combineMultiMeshLODs)
                return lod.sourceMeshes[0];

            string debugName = $"{name}_proto{protoIndex}_LOD{lodIndex}_Combined";
            if (cache != null)
                return cache.GetOrCombine(lod.sourceMeshes, lod.sourceMatrices, debugName);

            var combines = new CombineInstance[lod.sourceMeshes.Length];
            for (int r = 0; r < combines.Length; r++)
            {
                combines[r].mesh = lod.sourceMeshes[r];
                combines[r].transform = lod.sourceMatrices[r];
                combines[r].subMeshIndex = 0;
            }
            var mesh = new Mesh { name = debugName };
            mesh.CombineMeshes(combines, mergeSubMeshes: false, useMatrices: true);
            mesh.RecalculateBounds();
            return mesh;
        }

        // pack a flat instance list into the serialized blob
        void PackInstances(List<PackedInstance> packed)
        {
            _instanceCount = packed.Count;
            if (packed.Count == 0) { _instanceBlob = Array.Empty<byte>(); return; }

            var na = new NativeArray<PackedInstance>(packed.Count, Allocator.Temp);
            for (int i = 0; i < packed.Count; i++) na[i] = packed[i];
            _instanceBlob = na.Reinterpret<byte>(UnsafeUtility.SizeOf<PackedInstance>()).ToArray();
            na.Dispose();
        }
    }
}
