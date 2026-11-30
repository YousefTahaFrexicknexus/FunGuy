using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

namespace BRGInstancedRenderer.DemoScenes
{
    /// <summary>
    /// Example: moves and tints a grid of instances every frame, with a mode dropdown
    /// comparing the three ways to submit the updates - see <see cref="UpdateMode"/>.
    /// Per-instance color needs enablePerInstanceColor on in the config.
    /// </summary>
    public class InstanceLinkWaveDemo : BRGRegisterer
    {
        public enum UpdateMode
        {
            // per-instance Stage* calls. slowest, but repeated writes to the same slot in
            // one frame are merged. the safe default for gameplay code
            Simple,
            // per-instance Set*Unsafe calls. skips the merge step; the caller must write
            // each slot at most once per frame
            Unsafe,
            // two Set*BatchUnsafe calls submit the job's entry arrays directly. fastest
            // at scale, same one-write-per-slot contract as Unsafe mode
            Batched,
        }

        [Header("Mode")]
        [Tooltip("How per-frame updates reach the GPU. See the UpdateMode comments for the trade-offs.")]
        [SerializeField] UpdateMode _updateMode = UpdateMode.Batched;

        [Header("Setup")]
        [Tooltip("Prefab to render. Must have a MeshFilter + MeshRenderer (or LODGroup).")]
        [SerializeField] GameObject _prefab;

        [Header("Grid")]
        [Tooltip("Number of instances along the X axis.")]
        [SerializeField] int _gridWidth = 12;
        [Tooltip("Number of instances along the Z axis.")]
        [SerializeField] int _gridDepth = 12;
        [Tooltip("Distance between neighbouring instances, in world units.")]
        [SerializeField] float _spacing = 1.5f;

        [Header("Wave")]
        [Tooltip("How far up/down each instance travels from its resting height.")]
        [SerializeField] float _amplitude = 1.5f;
        [Tooltip("How fast the wave ripples outward (radians per second).")]
        [SerializeField] float _waveSpeed = 3f;
        [Tooltip("Spatial frequency of the wave (radians per world unit). Higher = tighter rings.")]
        [SerializeField] float _waveFrequency = 0.6f;

        [Header("Color")]
        [Tooltip("How much of the hue wheel the wave's height range maps across. " +
                 "1 = peaks and troughs span a full rainbow.")]
        [SerializeField] float _hueSpread = 1f;
        [Tooltip("Speed the rainbow scrolls through the hue wheel over time (0 = pure height-based color).")]
        [SerializeField] float _hueCycleSpeed = 0.15f;
        [Range(0f, 1f)]
        [SerializeField] float _colorSaturation = 0.9f;
        [Range(0f, 1f)]
        [SerializeField] float _colorValue = 1f;

        ChunkLink _chunk = ChunkLink.Invalid;
        int _protoIndex = -1;
        int _count;
        NativeArray<int> _slots;
        NativeArray<float3> _basePositions;
        NativeArray<float> _radii; // distance from center, drives the wave phase
        NativeArray<BRGRenderer.GPUTRSPatchEntry> _patches;
        NativeArray<BRGRenderer.GPUColorEntry> _colorEntries; // packed, for batched mode
        NativeArray<Color32> _colors32;                       // raw, for simple/unsafe modes
        JobHandle _waveHandle;
        bool _jobScheduled;

        // applied at the last build - detects inspector changes that need a rebuild
        GameObject _builtPrefab;
        int _builtWidth, _builtDepth;
        float _builtSpacing, _builtAmplitude;
        float3 _builtOrigin;
        bool _validateQueued;

        static readonly ProfilerMarker s_markerCompleteJob = new ProfilerMarker("WaveDemo.CompleteJob");
        static readonly ProfilerMarker s_markerSubmitData = new ProfilerMarker("WaveDemo.SubmitData");

        #region lifecycle

        protected override void OnInitialize()
        {
            if (_prefab == null)
            {
                Debug.LogWarning("InstanceLinkWaveDemo: no prefab assigned.");
                return;
            }

            _protoIndex = RegisterRenderSignatureFromPrefab(_prefab);
            if (_protoIndex < 0)
            {
                Debug.LogWarning("InstanceLinkWaveDemo: prefab needs a MeshFilter + MeshRenderer with a material.");
                return;
            }

            int width = math.max(1, _gridWidth);
            int depth = math.max(1, _gridDepth);
            int count = width * depth;

            _chunk = AllocChunk();
            if (!_chunk.IsValid) return;

            var instances = new NativeArray<InstanceData>(count, Allocator.TempJob);
            _basePositions = new NativeArray<float3>(count, Allocator.Persistent);
            _radii = new NativeArray<float>(count, Allocator.Persistent);

            float3 origin = transform.position;
            // center the grid on this GameObject so the ripple radiates from the middle
            float2 halfExtent = new float2((width - 1) * _spacing, (depth - 1) * _spacing) * 0.5f;

            for (int z = 0; z < depth; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = z * width + x;

                    float3 pos = origin + new float3(
                        x * _spacing - halfExtent.x,
                        0f,
                        z * _spacing - halfExtent.y);

                    float radius = math.length(pos.xz - origin.xz);

                    _basePositions[i] = pos;
                    _radii[i] = radius;

                    // color is set per-frame via color staging, not here
                    instances[i] = new InstanceData
                    {
                        position = pos,
                        rotation = quaternion.identity,
                        scale = new float3(1f),
                        signatureIndex = _protoIndex
                    };
                }
            }

            // pad bounds by the wave amplitude so rising/falling instances aren't culled
            var bounds = new Bounds(
                (Vector3)origin,
                new Vector3(width * _spacing, _amplitude * 2f + 1f, depth * _spacing));

            WriteChunk(_chunk, instances, bounds);
            instances.Dispose();

            BRGSystem.RequestSnapAllViews();

            _builtPrefab = _prefab;
            _builtWidth = width;
            _builtDepth = depth;
            _builtSpacing = _spacing;
            _builtAmplitude = _amplitude;
            _builtOrigin = origin;
        }

        // resolve a stable global slot per instance once the chunk is written
        protected override void OnChunkWritten(int chunkId)
        {
            if (chunkId != _chunk.Id || !_basePositions.IsCreated || _slots.IsCreated) return;

            int total = _basePositions.Length;
            _slots = new NativeArray<int>(total, Allocator.Persistent);
            _patches = new NativeArray<BRGRenderer.GPUTRSPatchEntry>(total, Allocator.Persistent);
            _colorEntries = new NativeArray<BRGRenderer.GPUColorEntry>(total, Allocator.Persistent);
            _colors32 = new NativeArray<Color32>(total, Allocator.Persistent);

            // compact invalid links out so every entry maps to a live slot
            int write = 0;
            for (int i = 0; i < total; i++)
            {
                var link = GetInstanceLink(_chunk, i);
                if (!link.IsValid) continue;
                _slots[write] = link.GlobalBRGSlotIndex;
                _basePositions[write] = _basePositions[i];
                _radii[write] = _radii[i];
                write++;
            }
            _count = write;
        }

        void Update()
        {
            if (_validateQueued) ApplyInspectorChanges();
            if (!_registered || _count == 0) return;

            // every mode computes via the job; they differ only in how results are submitted
            ScheduleWaveJob(Time.realtimeSinceStartup); // realtime so the wave animates in edit mode too
        }

        // OnValidate can fire during serialization, so changes are applied here instead
        void OnValidate() => _validateQueued = true;

        void ApplyInspectorChanges()
        {
            if (!_registered) return;
            _validateQueued = false;

            if (_prefab != _builtPrefab
                || math.max(1, _gridWidth) != _builtWidth
                || math.max(1, _gridDepth) != _builtDepth
                || _spacing != _builtSpacing)
            {
                Shutdown();
                Initialize();
            }
            else if (_amplitude != _builtAmplitude && _chunk.IsValid)
            {
                // bounds padding depends on amplitude - resize in place, no rebuild
                _builtAmplitude = _amplitude;
                RecalculateChunkBounds(_chunk, new Bounds(
                    (Vector3)_builtOrigin,
                    new Vector3(_builtWidth * _spacing, _amplitude * 2f + 1f, _builtDepth * _spacing)));
            }
        }

        // complete the job late so it overlaps other main-thread work, then submit
        // through the selected staging path
        void LateUpdate()
        {
            bool ranJob;
            using (s_markerCompleteJob.Auto())
                ranJob = CompleteScheduledJob();

            // tracker may have been shut down between Update and LateUpdate
            if (!ranJob || !_registered) return;

            using (s_markerSubmitData.Auto())
            {
                switch (_updateMode)
                {
                    case UpdateMode.Simple: SubmitSimple(); break;
                    case UpdateMode.Unsafe: SubmitUnsafe(); break;
                    case UpdateMode.Batched: SubmitBatched(); break;
                }
            }
        }

        protected override void OnShutdown()
        {
            CompleteScheduledJob();
            // chunk is auto-freed by the base class
            _chunk = ChunkLink.Invalid;
            _protoIndex = -1;
            _count = 0;
            if (_slots.IsCreated) _slots.Dispose();
            if (_basePositions.IsCreated) _basePositions.Dispose();
            if (_radii.IsCreated) _radii.Dispose();
            if (_patches.IsCreated) _patches.Dispose();
            if (_colorEntries.IsCreated) _colorEntries.Dispose();
            if (_colors32.IsCreated) _colors32.Dispose();
        }

        #endregion

        #region simple

        void SubmitSimple()
        {
            for (int i = 0; i < _count; i++)
            {
                StagePosition(_slots[i], _patches[i].position);
                StageColor(_slots[i], _colors32[i]);
            }
        }

        #endregion

        #region unsafe

        void SubmitUnsafe()
        {
            for (int i = 0; i < _count; i++)
            {
                SetPositionUnsafe(_slots[i], _patches[i].position);
                SetColorUnsafe(_slots[i], _colors32[i]);
            }
        }

        #endregion

        #region batched

        void SubmitBatched()
        {
            SetTRSBatchUnsafe(_patches, _slots, _count);
            SetColorBatchUnsafe(_colorEntries, _count);
        }

        #endregion

        #region wave job

        void ScheduleWaveJob(float t)
        {
            var job = new WaveJob
            {
                slots = _slots,
                basePositions = _basePositions,
                radii = _radii,
                patches = _patches,
                colorEntries = _colorEntries,
                colors32 = _colors32,
                time = t,
                amplitude = _amplitude,
                waveSpeed = _waveSpeed,
                waveFrequency = _waveFrequency,
                hueSpread = _hueSpread,
                hueCycleSpeed = _hueCycleSpeed,
                saturation = _colorSaturation,
                value = _colorValue,
            };
            _waveHandle = job.ScheduleParallel(_count, 64, default);
            _jobScheduled = true;
            JobHandle.ScheduleBatchedJobs(); // kick worker threads now, not at Complete
        }

        // true if a job was pending
        bool CompleteScheduledJob()
        {
            if (!_jobScheduled) return false;
            _waveHandle.Complete();
            _jobScheduled = false;
            return true;
        }

        [BurstCompile]
        struct WaveJob : IJobFor
        {
            [ReadOnly] public NativeArray<int> slots;
            [ReadOnly] public NativeArray<float3> basePositions;
            [ReadOnly] public NativeArray<float> radii;
            [WriteOnly] public NativeArray<BRGRenderer.GPUTRSPatchEntry> patches;
            [WriteOnly] public NativeArray<BRGRenderer.GPUColorEntry> colorEntries;
            [WriteOnly] public NativeArray<Color32> colors32;

            public float time;
            public float amplitude;
            public float waveSpeed;
            public float waveFrequency;
            public float hueSpread;
            public float hueCycleSpeed;
            public float saturation;
            public float value;

            public void Execute(int i)
            {
                float offset = amplitude * math.sin(radii[i] * waveFrequency - time * waveSpeed);
                float3 pos = basePositions[i];
                pos.y += offset;

                uint slot = (uint)slots[i];
                patches[i] = new BRGRenderer.GPUTRSPatchEntry
                {
                    slotIndex = slot,
                    flags = BRGRegistrationTracker.kPatchPosition,
                    position = pos
                };

                // output both color formats so every mode submits identical data
                Color32 color = ColorForHeight(offset, time, amplitude, hueSpread, hueCycleSpeed, saturation, value);
                colors32[i] = color;
                colorEntries[i] = new BRGRenderer.GPUColorEntry
                {
                    slotIndex = slot,
                    packedColor = BRGRegistrationTracker.PackColor(color)
                };
            }
        }

        // hue from wave height, plus a slow time scroll. static + pure math so
        // burst can compile it inside the job
        static Color32 ColorForHeight(float offset, float t, float amplitude,
            float hueSpread, float hueCycleSpeed, float saturation, float value)
        {
            float normHeight = offset / math.max(amplitude, 1e-4f) * 0.5f + 0.5f; // 0..1
            float hue = math.frac(normHeight * hueSpread + t * hueCycleSpeed);
            float3 rgb = ((HueToRgb(hue) - 1f) * saturation + 1f) * value;
            return new Color32(
                (byte)(rgb.x * 255f + 0.5f),
                (byte)(rgb.y * 255f + 0.5f),
                (byte)(rgb.z * 255f + 0.5f), 255);
        }

        static float3 HueToRgb(float h)
        {
            return math.saturate(new float3(
                math.abs(h * 6f - 3f) - 1f,
                2f - math.abs(h * 6f - 2f),
                2f - math.abs(h * 6f - 4f)));
        }

        #endregion
    }
}
