// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if URP_INSTALLED
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    public partial class TerrainBRGRegisterer
    {
        #region texture grass

        // maps TerrainData waving grass to _WaveAndDistance, measured from unity's grass draw
        private const float grassWaveSizeScale = 0.4f;
        private const float grassWindStrengthScale = 6.0f;
        private const float grassWindSpeedScale = 0.05f;

        private static readonly int _ID_MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int _ID_Cutoff = Shader.PropertyToID("_Cutoff");
        private static readonly int _ID_GrassInvHeight = Shader.PropertyToID("_GrassInvHeight");
        private static readonly int _ID_WindSpeed = Shader.PropertyToID("_WindSpeed");
        private static readonly int _ID_WaveSize = Shader.PropertyToID("_WaveSize");
        private static readonly int _ID_WindStrength = Shader.PropertyToID("_WindStrength");
        private static readonly int _ID_WavingTint = Shader.PropertyToID("_WavingTint");
        private static readonly int _ID_HealthyColor = Shader.PropertyToID("_HealthyColor");
        private static readonly int _ID_DryColor = Shader.PropertyToID("_DryColor");
        private static readonly int _ID_NoiseSpread = Shader.PropertyToID("_NoiseSpread");

        private static Shader s_grassShader;

        // grass meshes/materials are shared across terrains so identical layers dedup in core
        private class GrassMaterialEntry
        {
            public Material material;
            public int refCount;
            public long baseKey;
            public long key;
            public readonly List<int> protoIndices = new();
        }
        private static readonly Dictionary<long, GrassMaterialEntry> s_grassMaterials = new();
        private static Mesh s_grassQuad;
        private static Mesh s_grassQuadBillboard;

        private readonly List<GrassMaterialEntry> _acquiredGrassEntries = new();
        private float _lastWavingSpeed = float.NaN;
        private float _lastWavingAmount = float.NaN;
        private float _lastWavingStrength = float.NaN;
        private Color _lastWavingTint = new(-1f, -1f, -1f, -1f);

        // builds and registers a prototype for a texture-mode detail (grass / grass billboard).
        // returns the global proto index, or -1 if not a texture detail or the shader is missing.
        private int BuildTextureGrassPrototype(DetailPrototype proto)
        {
            if (proto.usePrototypeMesh || proto.prototypeTexture == null) return -1;

            var config = BRGInstancedRendererConfig.Instance;
            if (!config.allowTextureGrass)
            {
                Debug.LogError($"TerrainBRGRegisterer: detail layer '{proto.prototypeTexture.name}' uses texture grass, but 'Allow Texture Grass' is off in the BRGIR config. Enable it to render texture-mode grass through BRG.");
                return -1;
            }

            s_grassShader = config.TextureGrassShader;
            if (s_grassShader == null)
            {
                Debug.LogError("TerrainBRGRegisterer: Hidden/BRGIR/TerrainTextureGrass shader not found, cannot render texture grass.");
                return -1;
            }

            Mesh mesh = GetGrassQuad(proto.renderMode == DetailRenderMode.GrassBillboard);
            GrassMaterialEntry entry = AcquireGrassMaterial(proto);

            var data = new PrototypeData
            {
                mesh = mesh,
                materials = new[] { entry.material },
                lodMeshes = new[] { mesh },
                lodMaterials = new Material[][] { new[] { entry.material } },
                lodScreenSizes = new float[] { 0f },
                lodFadeTransitionWidths = new float[] { 0f },
                lodShadowCastingModes = new ShadowCastingMode[] { ShadowCastingMode.Off },
                lodMotionVectorModes = new MotionVectorGenerationMode[] { MotionVectorGenerationMode.Camera },
                fadeMode = LODFadeMode.None,
            };
            var size = mesh.bounds.size;
            data.LodReferenceSize = Mathf.Max(size.x, Mathf.Max(size.y, size.z));

            var sig = new RenderSignature { asset = data };
            sig.layer = _terrain.gameObject.layer;
            sig.renderingLayerMask = 0xffffffff;

            int idx = RegisterRenderSignature(sig);
            if (idx < 0)
            {
                ReleaseGrassEntry(entry);
                return -1;
            }
            if (!entry.protoIndices.Contains(idx)) entry.protoIndices.Add(idx);
            _acquiredGrassEntries.Add(entry);
            return idx;
        }

        // unit quad, base at y=0, centered on x, facing -z. per-instance scale sizes it
        private static Mesh GetGrassQuad(bool billboard)
        {
            ref Mesh quad = ref billboard ? ref s_grassQuadBillboard : ref s_grassQuad;
            if (quad != null) return quad;

            var mesh = new Mesh { name = billboard ? "BRGGrassQuadBillboard" : "BRGGrassQuad" };
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 0f),
                new Vector3(-0.5f, 1f, 0f),
                new Vector3( 0.5f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 1f), new Vector2(1f, 1f),
            };
            var n = new Vector3(0f, 0f, -1f);
            mesh.normals = new[] { n, n, n, n };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();

            // _BILLBOARD rebuilds the quad around world Y at draw time, so the drawn geometry is the
            // swept cylinder rather than the flat quad. RecalculateBounds gives z-extent 0, which the
            // cull kernel's oriented box would then miss entirely. assumes yaw-only instance rotation
            // and equal x/z scale, which is what terrain details author
            if (billboard)
                mesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), Vector3.one);
            quad = mesh;
            return mesh;
        }

        // texture/colors/noise/render mode; wind added separately so a wind edit can re-key
        private static long ComputeGrassBaseKey(DetailPrototype proto)
        {
            var h = new Hash64();
            h.Add(BRGHelpers.IdentityHash(proto.prototypeTexture));
            h.Add(proto.healthyColor);
            h.Add(proto.dryColor);
            h.Add(proto.noiseSpread);
            h.Add(proto.renderMode == DetailRenderMode.GrassBillboard);
            h.Add(BRGHelpers.IdentityHash(s_grassShader));
            return h.ToHashCode();
        }

        private long ComposeGrassKey(long baseKey)
        {
            var h = new Hash64();
            h.Add(baseKey);
            h.Add(_terrainData.wavingGrassSpeed);
            h.Add(_terrainData.wavingGrassAmount);
            h.Add(_terrainData.wavingGrassStrength);
            h.Add(_terrainData.wavingGrassTint);
            return h.ToHashCode();
        }

        private GrassMaterialEntry AcquireGrassMaterial(DetailPrototype proto)
        {
            long baseKey = ComputeGrassBaseKey(proto);
            long key = ComposeGrassKey(baseKey);

            if (s_grassMaterials.TryGetValue(key, out var entry))
            {
                if (entry.material != null)
                {
                    entry.refCount++;
                    return entry;
                }
                // material destroyed externally - drop stale entry and recreate
                s_grassMaterials.Remove(key);
            }

            var mat = new Material(s_grassShader) { name = "BRGGrass_" + proto.prototypeTexture.name };
            mat.hideFlags = HideFlags.HideAndDontSave;
            mat.SetTexture(_ID_MainTex, proto.prototypeTexture);
            // unity bakes the gamma color bytes into grass vertex colors and reads them as linear (no
            // conversion). DetailPrototype colors are linear, so .gamma gives those bytes, sent raw via SetVector
            mat.SetVector(_ID_HealthyColor, (Vector4)proto.healthyColor.gamma);
            mat.SetVector(_ID_DryColor, (Vector4)proto.dryColor.gamma);
            mat.SetFloat(_ID_NoiseSpread, proto.noiseSpread);
            mat.SetFloat(_ID_Cutoff, 0.5f);
            mat.SetFloat(_ID_GrassInvHeight, 1f);
            ApplyWindToMaterial(mat);
            if (proto.renderMode == DetailRenderMode.GrassBillboard)
                mat.EnableKeyword("_BILLBOARD");

            entry = new GrassMaterialEntry { material = mat, refCount = 1, baseKey = baseKey, key = key };
            s_grassMaterials[key] = entry;
            return entry;
        }

        // at zero refs the protos are force-removed before the material is destroyed, so no proto
        // ever rides the purge grace period holding a destroyed material
        private void ReleaseGrassEntry(GrassMaterialEntry entry)
        {
            entry.refCount--;
            if (entry.refCount > 0) return;

            // the stale-drop path can reoccupy this key with a live successor entry
            if (s_grassMaterials.TryGetValue(entry.key, out var occupant) && occupant == entry)
                s_grassMaterials.Remove(entry.key);
            if (BRGSystem != null)
            {
                for (int i = 0; i < entry.protoIndices.Count; i++)
                {
                    int idx = entry.protoIndices[i];
                    // slot may have been purged and reused - only remove a proto still holding this material
                    var sig = BRGSystem.GetPrototype(idx);
                    if (sig?.materials != null && sig.materials.Length > 0 && sig.materials[0] == entry.material
                        && BRGSystem.GetPrototypeRefCount(idx) == 0)
                        BRGSystem.RemovePrototype(idx);
                }
            }
            entry.protoIndices.Clear();

            if (entry.material != null)
            {
                if (Application.isPlaying) Destroy(entry.material);
                else DestroyImmediate(entry.material);
            }

            // last material gone: no grass protos remain, quads are unreferenced
            if (s_grassMaterials.Count == 0)
            {
                DestroyGrassQuad(ref s_grassQuad);
                DestroyGrassQuad(ref s_grassQuadBillboard);
            }
        }

        private static void DestroyGrassQuad(ref Mesh quad)
        {
            if (quad == null) return;
            if (Application.isPlaying) Destroy(quad);
            else DestroyImmediate(quad);
            quad = null;
        }

        private void ApplyWindToMaterial(Material mat)
        {
            // TerrainData property names are rotated vs the inspector labels:
            // wavingGrassStrength = "Speed", wavingGrassSpeed = "Size", wavingGrassAmount = "Bending"
            mat.SetFloat(_ID_WindSpeed, _terrainData.wavingGrassStrength * grassWindSpeedScale);
            mat.SetFloat(_ID_WaveSize, _terrainData.wavingGrassSpeed * grassWaveSizeScale);
            mat.SetFloat(_ID_WindStrength, _terrainData.wavingGrassAmount * grassWindStrengthScale);
            mat.SetColor(_ID_WavingTint, _terrainData.wavingGrassTint);
        }

        // returns true when a shared wind edit forced a full refresh
        private bool UpdateGrassWindIfChanged()
        {
            if (_terrainData == null || _acquiredGrassEntries.Count == 0) return false;

            float spd = _terrainData.wavingGrassSpeed;
            float amt = _terrainData.wavingGrassAmount;
            float str = _terrainData.wavingGrassStrength;
            Color tint = _terrainData.wavingGrassTint;
            if (spd == _lastWavingSpeed && amt == _lastWavingAmount && str == _lastWavingStrength && tint == _lastWavingTint) return false;

            _lastWavingSpeed = spd;
            _lastWavingAmount = amt;
            _lastWavingStrength = str;
            _lastWavingTint = tint;

            // sole owner: mutate in place and move the cache entry to the new wind key.
            // shared: never mutate - rebuild this terrain's protos against the new key instead
            bool needsRefresh = false;
            for (int i = 0; i < _acquiredGrassEntries.Count; i++)
            {
                var entry = _acquiredGrassEntries[i];
                if (entry.material == null) continue;
                long newKey = ComposeGrassKey(entry.baseKey);
                if (newKey == entry.key) continue;
                if (entry.refCount > 1 || s_grassMaterials.ContainsKey(newKey)) { needsRefresh = true; continue; }

                if (s_grassMaterials.TryGetValue(entry.key, out var occupant) && occupant == entry)
                    s_grassMaterials.Remove(entry.key);
                entry.key = newKey;
                s_grassMaterials[newKey] = entry;
                ApplyWindToMaterial(entry.material);
            }

            if (needsRefresh) Refresh();
            return needsRefresh;
        }

        private void ReleaseGrassEntries()
        {
            for (int i = 0; i < _acquiredGrassEntries.Count; i++)
                ReleaseGrassEntry(_acquiredGrassEntries[i]);
            _acquiredGrassEntries.Clear();
            _lastWavingSpeed = _lastWavingAmount = _lastWavingStrength = float.NaN;
            _lastWavingTint = new(-1f, -1f, -1f, -1f);
        }

        #endregion
    }
}
#endif
