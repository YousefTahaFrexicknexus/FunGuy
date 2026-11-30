#if !UNITY_SERVER
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

namespace BRGInstancedRenderer.Examples
{
    /// <summary>example script: left click destroys trees in a radius, right click plants a random tree. does not touch TerrainData.</summary>
    [RequireComponent(typeof(TerrainBRGRegisterer))]
    public class TerrainTreeChopper : MonoBehaviour
    {
        [Header("Destroy (left click)")]
        [Tooltip("World-space (XZ) radius around the click in which trees are destroyed.")]
        [SerializeField] private float destroyRange = 5f;

        [Header("Plant (right click)")]
        [Tooltip("Random uniform scale range applied on top of the tree prefab's own scale.")]
        [SerializeField] private float plantMinScale = 0.8f;
        [SerializeField] private float plantMaxScale = 1.2f;

        [Tooltip("Give each planted tree a random tint (needs \"Enable Per-Instance Color\" in the BRG config).")]
        [SerializeField] private bool randomColor = true;

        [Header("Picking")]
        [Tooltip("Camera used for picking. Falls back to Camera.main when unset.")]
        [SerializeField] private Camera pickCamera;

        private TerrainBRGRegisterer _registerer;
        private Terrain _terrain;
        private Vector3 _terrainPos;
        private Vector3 _terrainSize;

        // one tree instance we can remove: world position + its BRG handle
        private struct TreeRecord
        {
            public float3 pos;
            public InstanceLink link;
        }

        // chunkId -> its tree records (terrain trees + trees planted into it)
        private readonly Dictionary<int, List<TreeRecord>> _chunkRecords = new();
        // chunkId -> AABB of its records, used to resolve a click to a single chunk
        private readonly Dictionary<int, Bounds> _chunkBounds = new();

        // a tree prototype we can plant: global signature index + prefab base scale
        private struct PlantProto
        {
            public int signatureIndex;
            public float3 baseScale;
        }
        private readonly List<PlantProto> _plantProtos = new();
        private bool _protosRegistered;

        void OnEnable()
        {
            _registerer = GetComponent<TerrainBRGRegisterer>();
            _terrain = GetComponent<Terrain>();
            if (_registerer == null || _terrain == null || _terrain.terrainData == null)
            {
                Debug.LogError("TerrainTreeChopper: requires a TerrainBRGRegisterer and a Terrain with data.");
                enabled = false;
                return;
            }

            _terrainPos = _terrain.transform.position;
            _terrainSize = _terrain.terrainData.size;

            // seed records from trees already registered, then track future (re)writes
            _chunkRecords.Clear();
            _chunkBounds.Clear();
            foreach (int chunkId in _registerer.TreeChunkIds)
                BuildChunkRecords(new ChunkLink(chunkId), _registerer.GetChunkOwnedTrees(chunkId));
            _registerer.OnTreeChunkWritten += BuildChunkRecords;
        }

        void OnDisable()
        {
            if (_registerer != null)
            {
                _registerer.OnTreeChunkWritten -= BuildChunkRecords;
                // release the prototype refs we added (best effort - registerer may already be down)
                if (_protosRegistered && _registerer.Registration.IsRegistered)
                    foreach (var p in _plantProtos)
                        _registerer.Registration.UnregisterRenderSignature(p.signatureIndex);
            }
            _chunkRecords.Clear();
            _chunkBounds.Clear();
            _plantProtos.Clear();
            _protosRegistered = false;
        }

        void Update()
        {
            bool destroy = Input.GetMouseButtonDown(0);
            bool plant = Input.GetMouseButtonDown(1);
            if (!destroy && !plant) return;

            if (!TryPickTerrain(out var point)) return;

            // resolve the click to a single chunk, then only touch that chunk
            int chunkId = FindChunkForPoint(point);
            if (chunkId < 0) return;

            if (destroy) DestroyInRange(chunkId, point);
            else Plant(chunkId, point);
        }

        // raycast this terrain, return the hit point
        bool TryPickTerrain(out Vector3 point)
        {
            point = default;
            var cam = pickCamera != null ? pickCamera : Camera.main;
            if (cam == null) return false;

            var ray = cam.ScreenPointToRay(Input.mousePosition);
            if (!Physics.Raycast(ray, out var hit, 5000f)) return false;

            // only react to clicks on this terrain (tree capsules also report the TerrainCollider)
            if (hit.collider.gameObject != gameObject) return false;

            point = hit.point;
            return true;
        }

        // chunk whose footprint contains the point, else the nearest chunk (by XZ center)
        int FindChunkForPoint(Vector3 p)
        {
            int nearest = -1;
            float nearestSqr = float.MaxValue;
            foreach (var kvp in _chunkBounds)
            {
                var b = kvp.Value;
                if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z)
                    return kvp.Key;

                float dx = b.center.x - p.x;
                float dz = b.center.z - p.z;
                float sqr = dx * dx + dz * dz;
                if (sqr < nearestSqr) { nearestSqr = sqr; nearest = kvp.Key; }
            }
            return nearest;
        }

        // destroy every tree in this chunk within destroyRange (XZ) of the click
        void DestroyInRange(int chunkId, Vector3 worldPoint)
        {
            if (!_chunkRecords.TryGetValue(chunkId, out var list)) return;

            float rangeSqr = destroyRange * destroyRange;
            int write = 0;
            for (int read = 0; read < list.Count; read++)
            {
                var rec = list[read];
                float dx = rec.pos.x - worldPoint.x;
                float dz = rec.pos.z - worldPoint.z;
                if (dx * dx + dz * dz <= rangeSqr)
                {
                    _registerer.StageRemove(rec.link);
                    continue; // drop it
                }
                list[write++] = rec;
            }
            list.RemoveRange(write, list.Count - write);
        }

        // plant a random tree at the click, added to the resolved chunk
        void Plant(int chunkId, Vector3 worldPoint)
        {
            if (!_registerer.Registration.IsRegistered) return;
            if (!EnsurePlantProtos()) return;

            var proto = _plantProtos[Random.Range(0, _plantProtos.Count)];

            // sit on the surface even if the ray hit a tree capsule instead of bare ground
            float y = _terrainPos.y + _terrain.SampleHeight(worldPoint);
            float3 world = new float3(worldPoint.x, y, worldPoint.z);

            float scaleMul = Random.Range(plantMinScale, plantMaxScale);
            var data = new InstanceData
            {
                position = world,
                rotation = quaternion.Euler(0f, Random.Range(0f, math.PI * 2f), 0f),
                scale = proto.baseScale * scaleMul,
                signatureIndex = proto.signatureIndex,
            };

            var link = _registerer.Registration.AddInstance(new ChunkLink(chunkId), data);
            if (!link.IsValid)
            {
                Debug.LogWarning("TerrainTreeChopper: AddInstance failed (pool full?).");
                return;
            }

            // random tint (only visible if "Enable Per-Instance Color" is on in the BRG config)
            if (randomColor)
                _registerer.StageColor(link, new Color32(
                    (byte)Random.Range(0, 256), (byte)Random.Range(0, 256), (byte)Random.Range(0, 256), 255));

            if (!_chunkRecords.TryGetValue(chunkId, out var list))
                _chunkRecords[chunkId] = list = new List<TreeRecord>();
            list.Add(new TreeRecord { pos = world, link = link });

            // grow the chunk footprint so future clicks near the new tree resolve here
            if (_chunkBounds.TryGetValue(chunkId, out var b)) b.Encapsulate((Vector3)world);
            else b = new Bounds((Vector3)world, Vector3.zero);
            _chunkBounds[chunkId] = b;
        }

        // register the terrain's tree prefabs once so we have signature indices to plant (deduped by the core)
        bool EnsurePlantProtos()
        {
            if (_protosRegistered) return _plantProtos.Count > 0;
            _protosRegistered = true;

            var prefabs = _registerer.ResolveTreePrefabs();
            if (prefabs != null)
            {
                foreach (var prefab in prefabs)
                {
                    if (prefab == null) continue;
                    int sig = _registerer.Registration.RegisterRenderSignatureFromPrefab(prefab);
                    if (sig >= 0)
                        _plantProtos.Add(new PlantProto { signatureIndex = sig, baseScale = prefab.transform.localScale });
                }
            }

            if (_plantProtos.Count == 0)
                Debug.LogWarning("TerrainTreeChopper: no plantable tree prototypes on this terrain.");
            return _plantProtos.Count > 0;
        }

        // (re)build the record list for a chunk. terrainTreeIndices order matches the chunk's InstanceLinks.
        void BuildChunkRecords(ChunkLink chunk, NativeArray<int> terrainTreeIndices)
        {
            if (!terrainTreeIndices.IsCreated) return;

            var trees = _registerer.CachedTreeInstanceData;
            if (trees == null) return;

            if (!_chunkRecords.TryGetValue(chunk.Id, out var list))
                _chunkRecords[chunk.Id] = list = new List<TreeRecord>(terrainTreeIndices.Length);
            else
                list.Clear();

            for (int i = 0; i < terrainTreeIndices.Length; i++)
            {
                var link = _registerer.Registration.GetInstanceLink(chunk, i);
                if (!link.IsValid) continue;

                int terrainIndex = terrainTreeIndices[i];
                if (terrainIndex < 0 || terrainIndex >= trees.Length) continue;

                Vector3 world = _terrainPos + Vector3.Scale(trees[terrainIndex].position, _terrainSize);
                list.Add(new TreeRecord { pos = world, link = link });
            }

            RecomputeChunkBounds(chunk.Id, list);
        }

        // cache the XZ footprint of a chunk from its records
        void RecomputeChunkBounds(int chunkId, List<TreeRecord> list)
        {
            if (list.Count == 0) { _chunkBounds.Remove(chunkId); return; }

            float3 min = list[0].pos;
            float3 max = min;
            for (int i = 1; i < list.Count; i++)
            {
                min = math.min(min, list[i].pos);
                max = math.max(max, list[i].pos);
            }

            var b = new Bounds();
            b.SetMinMax((Vector3)min, (Vector3)max);
            _chunkBounds[chunkId] = b;
        }
    }
}
#endif
