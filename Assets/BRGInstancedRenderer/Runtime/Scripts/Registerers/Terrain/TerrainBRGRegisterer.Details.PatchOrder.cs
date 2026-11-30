// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using Unity.Collections;
using UnityEngine;

namespace BRGInstancedRenderer
{
    internal static class DetailPatchOrder
    {
        private const int HeaderSize = 16;

        // [resolution][samples per patch][layer count][patch count], then [ushort count][byte layer ids] per patch
        internal static bool TryDecode(byte[] data, int offset, int length, int resolution, int samplesPerPatch,
            int layerCount, out int[][] orders)
        {
            orders = null;
            if (data == null || offset < 0 || length < HeaderSize || (long)offset + length > data.Length
                || resolution <= 0 || samplesPerPatch <= 0 || resolution % samplesPerPatch != 0
                || layerCount < 0 || layerCount > 256)
                return false;

            int patchCount = resolution / samplesPerPatch;
            if (BitConverter.ToInt32(data, offset) != resolution
                || BitConverter.ToInt32(data, offset + 4) != samplesPerPatch
                || BitConverter.ToInt32(data, offset + 8) != layerCount
                || BitConverter.ToInt32(data, offset + 12) != patchCount)
                return false;

            int end = offset + length;
            int cursor = offset + HeaderSize;
            long totalPatches = (long)patchCount * patchCount;
            if (totalPatches * 2 > end - cursor) return false;
            var result = new int[(int)totalPatches][];
            var seen = new bool[layerCount];
            for (int patch = 0; patch < result.Length; patch++)
            {
                if (end - cursor < 2) return false;
                int count = BitConverter.ToUInt16(data, cursor);
                cursor += 2;
                if (count > layerCount || count > end - cursor) return false;

                var order = count == 0 ? Array.Empty<int>() : new int[count];
                Array.Clear(seen, 0, seen.Length);
                for (int i = 0; i < count; i++)
                {
                    int layer = data[cursor++];
                    if (layer >= layerCount || seen[layer]) return false;
                    seen[layer] = true;
                    order[i] = layer;
                }
                // older caches may contain native painting order
                if (count > 1) Array.Sort(order);
                result[patch] = order;
            }
            if (cursor != end) return false;
            orders = result;
            return true;
        }

#if UNITY_EDITOR
        internal static byte[] Encode(int[][] orders, int resolution, int samplesPerPatch, int layerCount)
        {
            int size = HeaderSize + orders.Length * 2;
            foreach (var order in orders) size += order.Length;
            var data = new byte[size];
            BitConverter.GetBytes(resolution).CopyTo(data, 0);
            BitConverter.GetBytes(samplesPerPatch).CopyTo(data, 4);
            BitConverter.GetBytes(layerCount).CopyTo(data, 8);
            BitConverter.GetBytes(resolution / samplesPerPatch).CopyTo(data, 12);
            int cursor = HeaderSize;
            foreach (var order in orders)
            {
                BitConverter.GetBytes((ushort)order.Length).CopyTo(data, cursor);
                cursor += 2;
                foreach (int layer in order) data[cursor++] = (byte)layer;
            }
            return data;
        }
#endif

    }

    public partial class TerrainBRGRegisterer
    {
        private int[][] _cachedDetailPatchOrder;
        private NativeArray<byte> _cachedPatchLayerOrder;
        private NativeArray<int> _cachedPatchOrderStarts;

        private void CacheDetailPatchOrder(byte[] payload, int offset, int length)
        {
            int layers = _cachedDetailPrototypes.Length;
            if (!DetailPatchOrder.TryDecode(payload, offset, length, _detailResolution,
                    _detailResolutionPerPatch, layers, out _cachedDetailPatchOrder))
            {
                _cachedDetailPatchOrder = new int[_patchCount * _patchCount][];
                for (int z = 0; z < _patchCount; z++)
                    for (int x = 0; x < _patchCount; x++)
                        _cachedDetailPatchOrder[z * _patchCount + x] = ReadDetailPatchOrder(new Vector2Int(x, z));
#if UNITY_EDITOR
                FillEditorPatchOrderSection();
#endif
            }

            if (!useUnityTransforms) FlattenDetailPatchOrder();
#if !UNITY_EDITOR
            _cachedDetailPatchOrder = null;
#endif
        }

        private int[] ReadDetailPatchOrder(Vector2Int coord)
        {
            return _terrainData.GetSupportedLayers(coord.x * _detailResolutionPerPatch,
                coord.y * _detailResolutionPerPatch, _detailResolutionPerPatch, _detailResolutionPerPatch);
        }

        private static bool IsUnityInstancedDetail(DetailPrototype prototype)
        {
            if (!prototype.useInstancing || !prototype.Validate() || prototype.prototype == null
                || !prototype.prototype.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null)
                return false;

            var bounds = filter.sharedMesh.bounds;
            var min = bounds.min;
            var max = bounds.max;
            return !(float.IsPositiveInfinity(min.x) && float.IsPositiveInfinity(min.y) && float.IsPositiveInfinity(min.z))
                && !(float.IsNegativeInfinity(max.x) && float.IsNegativeInfinity(max.y) && float.IsNegativeInfinity(max.z));
        }

        private void FlattenDetailPatchOrder()
        {
            int length = 0;
            foreach (var order in _cachedDetailPatchOrder) length += order.Length;
            if (!_cachedPatchLayerOrder.IsCreated || _cachedPatchLayerOrder.Length != length)
            {
                _cachedPatchLayerOrder.DisposeIfCreated();
                _cachedPatchLayerOrder = new NativeArray<byte>(length, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);
            }
            int startCount = _cachedDetailPatchOrder.Length + 1;
            if (!_cachedPatchOrderStarts.IsCreated || _cachedPatchOrderStarts.Length != startCount)
            {
                _cachedPatchOrderStarts.DisposeIfCreated();
                _cachedPatchOrderStarts = new NativeArray<int>(startCount, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);
            }

            int cursor = 0;
            for (int patch = 0; patch < _cachedDetailPatchOrder.Length; patch++)
            {
                _cachedPatchOrderStarts[patch] = cursor;
                foreach (int layer in _cachedDetailPatchOrder[patch])
                    _cachedPatchLayerOrder[cursor++] = checked((byte)layer);
            }
            _cachedPatchOrderStarts[_cachedDetailPatchOrder.Length] = cursor;
        }

#if UNITY_EDITOR
        private void FillEditorPatchOrderSection()
        {
            int layers = _cachedDetailPrototypes.Length;
            if (extractedTerrainData != null && layers <= 256)
                extractedTerrainData.SetEditorSection(BRGExtractedTerrainData.Section.DetailPatchOrder,
                    DetailPatchOrder.Encode(_cachedDetailPatchOrder, _detailResolution, _detailResolutionPerPatch, layers));
        }

        private bool HasDetailPatchOrderChanged(Vector2Int coord)
        {
            if (_cachedDetailPatchOrder == null) return false;
            var order = ReadDetailPatchOrder(coord);
            var cached = _cachedDetailPatchOrder[coord.y * _patchCount + coord.x];
            if (order.Length != cached.Length) return true;
            for (int i = 0; i < cached.Length; i++)
                if (order[i] != cached[i]) return true;
            return false;
        }

        private bool UpdateDetailPatchOrder(Vector2Int coord)
        {
            if (_cachedDetailPatchOrder == null) return false;
            int index = coord.y * _patchCount + coord.x;
            var order = ReadDetailPatchOrder(coord);
            var cached = _cachedDetailPatchOrder[index];
            bool changed = cached.Length != order.Length;
            for (int i = 0; !changed && i < cached.Length; i++)
                changed = cached[i] != order[i];
            if (!changed) return false;
            _cachedDetailPatchOrder[index] = order;
            return true;
        }
#endif
    }
}
