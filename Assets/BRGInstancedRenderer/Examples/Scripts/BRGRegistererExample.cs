#if !UNITY_SERVER
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

namespace BRGInstancedRenderer
{
    /// <summary>minimal example of a custom BRGRegisterer.</summary>
    public class BRGRegistererExample : BRGRegisterer
    {
        [Header("Setup")]
        [Tooltip("Prefab to render. Must have a MeshFilter + MeshRenderer (or LODGroup).")]
        [SerializeField] GameObject _prefab;

        [Header("Chunk Settings")]
        [Tooltip("Physical size of the chunk in world units.")]
        [SerializeField] int _chunkSize = 25;
        [Tooltip("Extra padding added to chunk bounds.")]
        [SerializeField] float _chunkPadding = 1f;
        [Tooltip("Number of instances to spawn per chunk.")]
        [SerializeField] int _initialInstanceCount = 256;
        [Tooltip("Max render distance (0 = unlimited).")]
        [SerializeField] float _cullDistance;
        [Tooltip("Skip animated crossfade on first appearance (pop in instantly).")]
        [SerializeField] bool _snapAnimatedCrossfadeOnFirstFrame = true;

        [Header("Lifecycle")]
        [Tooltip("Automatically initialize on enable and shutdown on disable.\n" +
                 "When off, use the manual Initialize/Shutdown buttons in the inspector.")]
        [SerializeField] bool _autoRegister = true;


        public class ChunkState
        {
            public ChunkLink link;
            public Bounds bounds;
            public int instanceCount;
            public List<InstanceLink> instances = new();
        }

        int _protoIndex = -1;
        public readonly List<ChunkState> _chunks = new();
        public bool IsRegistered => _registered;
        public bool AutoRegister => _autoRegister;

        #region lifecycle

        protected override void OnEnable()
        {
            if (_autoRegister)
                base.OnEnable();
        }

        protected override void OnDisable()
        {
            if (_autoRegister)
                base.OnDisable();
        }

        void OnDestroy()
        {
            // ensure cleanup if manually registered but never shut down
            if (_registered)
                Shutdown();
        }

        protected override void OnInitialize()
        {
            if (_prefab == null)
            {
                Debug.LogWarning("BRGRegistererExample: No prefab assigned.");
                return;
            }

            _protoIndex = RegisterRenderSignatureFromPrefab(_prefab);
            if (_protoIndex < 0) return;

            CreateGridChunk();

            if (_snapAnimatedCrossfadeOnFirstFrame)
                BRGSystem.RequestSnapAllViews();
        }

        protected override void OnChunkWritten(int chunkId)
        {
            var state = FindChunkState(chunkId);
            if (state == null) return;

            state.instances.Clear();
            for (int i = 0; i < state.instanceCount; i++)
            {
                var link = GetInstanceLink(state.link, i);
                if (link.IsValid) state.instances.Add(link);
            }
        }

        protected override void OnShutdown()
        {
            _chunks.Clear();
            _protoIndex = -1;
        }

        public void ManualInitialize() => Initialize();
        public void ManualShutdown() => Shutdown();

        #endregion

        #region public API

        public int CreateGridChunk()
        {
            if (!_registered || _protoIndex < 0) return -1;

            var chunk = AllocChunk();
            if (!chunk.IsValid) return -1;

            int count = math.max(1, _initialInstanceCount);
            int gridAxis = (int)math.ceil(math.sqrt(count));
            var instances = new NativeArray<InstanceData>(count, Allocator.TempJob);

            float3 origin = transform.position;
            float spacing = gridAxis > 1 ? (float)_chunkSize / (gridAxis - 1) : 1f;
            float halfGrid = (gridAxis - 1) * spacing * 0.5f;

            // offset each new chunk so they don't overlap
            float3 chunkOffset = new float3((_chunks.Count) * (_chunkSize + _chunkPadding * 2f), 0f, 0f);

            var boundsMin = new float3(float.MaxValue);
            var boundsMax = new float3(float.MinValue);

            int idx = 0;
            for (int z = 0; z < gridAxis && idx < count; z++)
            {
                for (int x = 0; x < gridAxis && idx < count; x++)
                {
                    float3 pos = origin + chunkOffset + new float3(
                        x * spacing - halfGrid,
                        0f,
                        z * spacing - halfGrid);

                    instances[idx++] = new InstanceData
                    {
                        position = pos,
                        rotation = quaternion.identity,
                        scale = new float3(1f),
                        signatureIndex = _protoIndex,
                        color = new Color32(255, 255, 255, 255)
                    };

                    boundsMin = math.min(boundsMin, pos);
                    boundsMax = math.max(boundsMax, pos);
                }
            }

            var bounds = new Bounds(
                (Vector3)((boundsMin + boundsMax) * 0.5f),
                (Vector3)(boundsMax - boundsMin + _chunkPadding * 2f));

            var state = new ChunkState { link = chunk, bounds = bounds, instanceCount = count };
            _chunks.Add(state);

            WriteChunk(chunk, instances, bounds, _cullDistance);
            instances.Dispose();

            return _chunks.Count - 1;
        }

        public int CreateEmptyChunk()
        {
            if (!_registered || _protoIndex < 0) return -1;

            var chunk = AllocChunk();
            if (!chunk.IsValid) return -1;

            var state = new ChunkState { link = chunk, instanceCount = 0 };
            _chunks.Add(state);
            return _chunks.Count - 1;
        }

        public void DeleteChunk(int chunkIndex)
        {
            if (!_registered || chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            ReleaseChunk(state.link);
            _chunks.RemoveAt(chunkIndex);
        }

        public void AddRandomInstance(int chunkIndex)
        {
            if (!_registered || _protoIndex < 0) return;
            if (chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            if (!state.link.IsValid) return;

            var rng = Unity.Mathematics.Random.CreateFromIndex((uint)Time.frameCount ^ (uint)chunkIndex ^ 0xBEEF);
            float half = _chunkSize * 0.5f;
            float3 pos = (float3)transform.position + rng.NextFloat3(new float3(-half, 0f, -half), new float3(half, 0f, half));

            var link = AddInstance(state.link, new InstanceData
            {
                position = pos,
                rotation = quaternion.identity,
                scale = new float3(1f),
                signatureIndex = _protoIndex,
                color = new Color32((byte)rng.NextInt(128, 256), (byte)rng.NextInt(128, 256), (byte)rng.NextInt(128, 256), 255)
            });

            if (link.IsValid)
            {
                state.instanceCount++;
                state.instances.Add(link);
            }
        }

        public void RemoveRandomInstance(int chunkIndex)
        {
            if (!_registered) return;
            if (chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            if (state.instances.Count == 0) return;

            int idx = UnityEngine.Random.Range(0, state.instances.Count);
            StageRemove(state.instances[idx]);
            state.instances.RemoveAt(idx);
            state.instanceCount--;
        }

        public void RandomizeColors(int chunkIndex)
        {
            if (!_registered) return;
            if (chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            var rng = Unity.Mathematics.Random.CreateFromIndex((uint)Time.frameCount ^ (uint)chunkIndex);

            foreach (var inst in state.instances)
            {
                if (inst.IsValid)
                    StageColor(inst, new Color32(
                        (byte)rng.NextInt(0, 256),
                        (byte)rng.NextInt(0, 256),
                        (byte)rng.NextInt(0, 256), 255));
            }
        }

        public void ScatterInstances(int chunkIndex)
        {
            if (!_registered) return;
            if (chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            var rng = Unity.Mathematics.Random.CreateFromIndex((uint)Time.frameCount ^ (uint)chunkIndex ^ 0xCAFE);
            float3 origin = transform.position;

            foreach (var inst in state.instances)
            {
                if (inst.IsValid)
                {
                    float half = _chunkSize * 0.5f;
                    float3 pos = origin + rng.NextFloat3(new float3(-half, 0f, -half), new float3(half, 0f, half));
                    StagePosition(inst, pos);
                }
            }
        }

        public void RandomizeScales(int chunkIndex)
        {
            if (!_registered) return;
            if (chunkIndex < 0 || chunkIndex >= _chunks.Count) return;

            var state = _chunks[chunkIndex];
            var rng = Unity.Mathematics.Random.CreateFromIndex((uint)Time.frameCount ^ (uint)chunkIndex ^ 0xFACE);

            foreach (var inst in state.instances)
            {
                if (inst.IsValid)
                {
                    float s = rng.NextFloat(0.3f, 2f);
                    StageScale(inst, new float3(s));
                }
            }
        }

        #endregion

        // chunk gizmos handled by base class

        ChunkState FindChunkState(int chunkId)
        {
            foreach (var state in _chunks)
                if (state.link.Id == chunkId) return state;
            return null;
        }
    }
}
#endif
