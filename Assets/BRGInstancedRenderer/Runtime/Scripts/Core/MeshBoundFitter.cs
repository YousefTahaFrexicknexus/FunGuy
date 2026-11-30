// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    /// <summary>
    /// Fills a <see cref="RegisteredMesh"/>'s farthest-vertex radius, measured about the mesh's own
    /// bounds centre. Readable meshes fit inline, the rest through an async readback.
    /// </summary>
    [BurstCompile]
    internal class MeshBoundFitter
    {
        private class MeshTighteningReadbackRequest
        {
            public RegisteredMesh reg;
            public GraphicsBuffer vertexBuffer;
            public int strideFloats;
            public int offsetFloats;
            public int vertexCount;
            public uint generation;
            public bool superseded;
        }

        private readonly List<MeshTighteningReadbackRequest> _pending = new();
        private uint _generation;
        private bool _newFits;
        private bool _loggedDecodeFailure;

        public int PendingCount => _pending.Count;

        /// <summary>True once, after any fit has landed since the last call.</summary>
        public bool ConsumeNewFits()
        {
            bool v = _newFits;
            _newFits = false;
            return v;
        }

        /// <summary>
        /// Measures the mesh and fills the record. Call before anything drops the mesh's CPU copy,
        /// which would force the readback path.
        /// </summary>
        public void Fit(RegisteredMesh reg)
        {
            if (reg == null || reg.fitted || reg.fitPending) return;

            Mesh mesh = reg.mesh;
            if (mesh == null) return;

            reg.fitCentre = mesh.bounds.center;

            int stream = 0, strideFloats = 0, offsetFloats = 0;
            if (!TryGetPositionLayout(mesh, ref stream, ref strideFloats, ref offsetFloats))
            {
                Unfittable(reg);
                return;
            }

            if (mesh.isReadable) FitReadable(reg, mesh, stream, strideFloats, offsetFloats);
            else SubmitReadback(reg, mesh, stream, offsetFloats);
        }

#if UNITY_EDITOR
        // import-time bake: edit mode reads non-readable meshes, so no readback path
        internal void FitInline(RegisteredMesh reg)
        {
            if (reg == null || reg.fitted || reg.fitPending) return;

            Mesh mesh = reg.mesh;
            if (mesh == null) return;

            reg.fitCentre = mesh.bounds.center;

            int stream = 0, strideFloats = 0, offsetFloats = 0;
            if (!TryGetPositionLayout(mesh, ref stream, ref strideFloats, ref offsetFloats))
            {
                Unfittable(reg);
                return;
            }

            FitReadable(reg, mesh, stream, strideFloats, offsetFloats);
        }
#endif

        public void Dispose()
        {
            _generation++;
            // the callbacks release the buffers, the bumped generation makes them skip the rest
            if (_pending.Count > 0) AsyncGPUReadback.WaitAllRequests();
            for (int i = 0; i < _pending.Count; i++)
            {
                _pending[i].vertexBuffer?.Release();
                _pending[i].vertexBuffer = null;
            }
            _pending.Clear();
            _newFits = false;
        }

        #region Fit paths

        private void FitReadable(RegisteredMesh reg, Mesh mesh, int stream, int strideFloats, int offsetFloats)
        {
            using var meshData = Mesh.AcquireReadOnlyMeshData(mesh);
            var raw = meshData[0].GetVertexData<byte>(stream);
            if (!ReduceAndValidate(mesh, raw, strideFloats, offsetFloats, mesh.vertexCount, reg.fitCentre,
                    out float radius, out float cylRadius))
            {
                Unfittable(reg);
                return;
            }
            Publish(reg, radius, cylRadius);
        }

        private void SubmitReadback(RegisteredMesh reg, Mesh mesh, int stream, int offsetFloats)
        {
            GraphicsBuffer vb = mesh.GetVertexBuffer(stream);
            if (vb == null || (vb.stride & 3) != 0)
            {
                vb?.Release();
                Unfittable(reg);
                return;
            }

            var request = new MeshTighteningReadbackRequest
            {
                reg = reg,
                vertexBuffer = vb,
                strideFloats = vb.stride >> 2,
                offsetFloats = offsetFloats,
                vertexCount = mesh.vertexCount,
                generation = _generation,
            };
            reg.fitPending = true;
            _pending.Add(request);
            AsyncGPUReadback.Request(vb, r => OnReadbackComplete(request, r));
        }

        private void OnReadbackComplete(MeshTighteningReadbackRequest request, AsyncGPUReadbackRequest r)
        {
            _pending.Remove(request);
            request.vertexBuffer?.Release();
            request.vertexBuffer = null;

            if (request.generation != _generation || request.superseded) return;

            RegisteredMesh reg = request.reg;
            reg.fitPending = false;
            if (reg.mesh == null) return;   // destroyed while the copy was in flight

            if (r.hasError)
            {
                Unfittable(reg);
                return;
            }

            // the NativeArray is only valid while this callback runs
            var data = r.GetData<byte>();
            if (!ReduceAndValidate(reg.mesh, data, request.strideFloats, request.offsetFloats,
                    request.vertexCount, reg.fitCentre, out float radius, out float cylRadius))
            {
                Unfittable(reg);
                return;
            }

            Publish(reg, radius, cylRadius);
        }

        #endregion

        #region Prefit

        /// <summary>
        /// Adopts pre-measured bounds for a freshly registered mesh, skipping the reduction. False
        /// when the record is already fitted or the entry is empty.
        /// </summary>
        public bool TrySetPrefit(RegisteredMesh reg, in PrefitCullBounds fit)
        {
            if (!ValidatePrefit(reg, fit)) return false;
            ApplyPrefit(reg, fit);
            _newFits = true;
            return true;
        }

        /// <summary>
        /// Adopts pre-measured bounds for a mesh whose fit has not landed, discarding the readback
        /// still in flight.
        /// </summary>
        public bool TryReplaceFitWithPrefit(RegisteredMesh reg, in PrefitCullBounds fit)
        {
            if (!ValidatePrefit(reg, fit)) return false;

            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].reg != reg) continue;
                _pending[i].superseded = true;
                break;
            }
            reg.fitPending = false;
            ApplyPrefit(reg, fit);
            _newFits = true;
            return true;
        }

        // the import baker keeps baked data current, so adoption only checks record state
        private static bool ValidatePrefit(RegisteredMesh reg, in PrefitCullBounds fit)
        {
            if (reg == null || reg.fitted || !fit.IsValid) return false;
            return reg.mesh != null;
        }

        private static void ApplyPrefit(RegisteredMesh reg, in PrefitCullBounds fit)
        {
            reg.fitCentre = fit.centre;
            reg.fitRadius = fit.radius;
            reg.fitCylRadius = fit.cylRadius;
            reg.fitted = true;
        }

        #endregion

        #region Reduce & validate

        private bool ReduceAndValidate(Mesh mesh, NativeArray<byte> raw, int strideFloats, int offsetFloats,
            int vertexCount, float3 centre, out float radius, out float cylRadius)
        {
            radius = 0f;
            cylRadius = 0f;
            if (vertexCount <= 0 || (raw.Length & 3) != 0) return false;

            var src = raw.Reinterpret<float>(1);
            if ((long)(vertexCount - 1) * strideFloats + offsetFloats + 3 > src.Length) return false;

            Reduce(src, strideFloats, offsetFloats, vertexCount, centre,
                out radius, out cylRadius, out float3 fitMin, out float3 fitMax);

            // a decode has to reproduce mesh.bounds exactly. an authored-wider bound fails this and must:
            // the billboard grass quad sweeps about world Y at draw time, so its vertices do not span
            // what gets drawn
            var bounds = mesh.bounds;
            float3 lo = bounds.min, hi = bounds.max;
            float3 tol = math.max((float3)bounds.size * 1e-3f, 1e-4f);
            if (math.all(math.abs(fitMin - lo) <= tol) && math.all(math.abs(fitMax - hi) <= tol))
                return true;

            // outside the authored bound is garbage, not a widening
            if (math.any(fitMin < lo - tol) || math.any(fitMax > hi + tol))
            {
                if (!_loggedDecodeFailure)
                {
                    _loggedDecodeFailure = true;
                    Debug.LogWarning($"BRGIR: vertex readback for '{mesh.name}' does not match its bounds " +
                        $"({fitMin}..{fitMax} vs {lo}..{hi}). Falling back to AABB cull bounds.");
                }
            }
            return false;
        }

        [BurstCompile]
        private static void Reduce(in NativeArray<float> src, int strideFloats, int offsetFloats,
            int vertexCount, in float3 centre, out float radius, out float cylRadius,
            out float3 fitMin, out float3 fitMax)
        {
            float bestSq = 0f, bestCylSq = 0f;
            float3 lo = float.MaxValue, hi = float.MinValue;
            for (int v = 0; v < vertexCount; v++)
            {
                int b = v * strideFloats + offsetFloats;
                float3 p = new float3(src[b], src[b + 1], src[b + 2]);
                lo = math.min(lo, p);
                hi = math.max(hi, p);
                float3 d = p - centre;
                bestSq = math.max(bestSq, math.dot(d, d));
                bestCylSq = math.max(bestCylSq, d.x * d.x + d.z * d.z);
            }
            radius = math.sqrt(bestSq);
            cylRadius = math.sqrt(bestCylSq);
            fitMin = lo;
            fitMax = hi;
        }

        #endregion

        #region Bookkeeping

        private static bool TryGetPositionLayout(Mesh mesh, ref int stream, ref int strideFloats,
            ref int offsetFloats)
        {
            if (mesh.vertexCount <= 0
                || !mesh.HasVertexAttribute(VertexAttribute.Position)
                || mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32
                || mesh.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                return false;

            stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            int stride = mesh.GetVertexBufferStride(stream);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            // the reduce indexes floats, not bytes
            if (stride <= 0 || ((stride | offset) & 3) != 0) return false;
            strideFloats = stride >> 2;
            offsetFloats = offset >> 2;
            return true;
        }

        private void Publish(RegisteredMesh reg, float radius, float cylRadius)
        {
            reg.fitRadius = radius;
            reg.fitCylRadius = cylRadius;
            reg.fitted = true;
            _newFits = true;
        }

        // infinity leaves the prototype's min() on its AABB bound, and marks it fitted so it never retries
        private void Unfittable(RegisteredMesh reg)
            => Publish(reg, float.PositiveInfinity, float.PositiveInfinity);

        #endregion
    }
}
