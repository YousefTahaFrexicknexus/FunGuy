// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace BRGInstancedRenderer
{
    internal struct DetailGeometry
    {
        public int flags;
        public int vertexCount;
        public float radius;
    }

    internal static class DetailGeometryCache
    {
        private const int Format = 1;
        private const int HeaderSize = 16;
        private const int EntrySize = 12;

        internal static bool TryDecode(byte[] data, int offset, int length, int resolution, int samplesPerPatch,
            int layerCount, out DetailGeometry[] geometry)
        {
            geometry = null;
            if (data == null || offset < 0 || length < HeaderSize || (long)offset + length > data.Length
                || resolution <= 0 || samplesPerPatch <= 0 || resolution % samplesPerPatch != 0
                || layerCount < 0 || layerCount > 256 || length != HeaderSize + layerCount * EntrySize
                || BitConverter.ToInt32(data, offset) != Format
                || BitConverter.ToInt32(data, offset + 4) != resolution
                || BitConverter.ToInt32(data, offset + 8) != samplesPerPatch
                || BitConverter.ToInt32(data, offset + 12) != layerCount)
                return false;

            var result = new DetailGeometry[layerCount];
            int cursor = offset + HeaderSize;
            for (int i = 0; i < layerCount; i++, cursor += EntrySize)
            {
                int flags = BitConverter.ToInt32(data, cursor);
                int vertices = BitConverter.ToInt32(data, cursor + 4);
                float radius = BitConverter.ToSingle(data, cursor + 8);
                if ((flags & ~127) != 0 || ((flags >> 2) & 3) > 2
                    || vertices < 0 || radius < 0f || float.IsNaN(radius) || float.IsInfinity(radius))
                    return false;
                result[i] = new DetailGeometry { flags = flags, vertexCount = vertices, radius = radius };
            }
            geometry = result;
            return true;
        }

#if UNITY_EDITOR
        internal static byte[] Encode(DetailGeometry[] geometry, int resolution, int samplesPerPatch)
        {
            var data = new byte[HeaderSize + geometry.Length * EntrySize];
            BitConverter.GetBytes(Format).CopyTo(data, 0);
            BitConverter.GetBytes(resolution).CopyTo(data, 4);
            BitConverter.GetBytes(samplesPerPatch).CopyTo(data, 8);
            BitConverter.GetBytes(geometry.Length).CopyTo(data, 12);
            int cursor = HeaderSize;
            foreach (var entry in geometry)
            {
                BitConverter.GetBytes(entry.flags).CopyTo(data, cursor);
                BitConverter.GetBytes(entry.vertexCount).CopyTo(data, cursor + 4);
                BitConverter.GetBytes(entry.radius).CopyTo(data, cursor + 8);
                cursor += EntrySize;
            }
            return data;
        }
#endif
    }

    /// <summary>Terrain data extracted ahead of time so the runtime can skip reading it back from TerrainData.
    /// The payload is written during a player build and stays empty in the editor by design.</summary>
    public class BRGExtractedTerrainData : ScriptableObject
    {
        internal const uint Magic = 0x58475242;   // BRGX
        internal const uint Version = 1;
        internal const int HeaderBytes = 16;
        internal const int SectionEntryBytes = 16;

        internal enum Section : uint
        {
            DetailLayers = 1,
            TreeChunks = 2,
            Holes = 3,
            Heightmap = 4,
            DetailPatchOrder = 5,
            DetailPrototypeGeometry = 6,
        }

        [SerializeField, HideInInspector] internal byte[] payload;

#if UNITY_EDITOR
        // editor-only so TerrainData never becomes a build dependency of this asset
        [SerializeField] internal TerrainData sourceTerrainData;

        /// <summary>The terrain this asset was extracted from. Editor-only; dropped from player builds.
        /// Rebind through <c>BRGExtractedTerrainDataBaker</c>, which also drops the stale cache.</summary>
        public TerrainData SourceTerrainData => sourceTerrainData;

        // never serialized, so it cannot reach version control or survive a domain reload
        [NonSerialized] private Dictionary<uint, byte[]> _editorSections;
        [NonSerialized] private byte[] _editorPayload;

        // trees and details fill their sections at different points in init, so the cache accumulates
        internal void SetEditorSection(Section id, byte[] data)
        {
            _editorSections ??= new Dictionary<uint, byte[]>();
            _editorSections[(uint)id] = data;
            _editorPayload = null;
        }

        internal byte[] EditorPayload
        {
            get
            {
                if (_editorPayload == null && _editorSections != null && _editorSections.Count > 0)
                    _editorPayload = Pack(_editorSections);
                return _editorPayload;
            }
        }

        internal int EditorSectionCount => _editorSections?.Count ?? 0;

        /// <summary>Drops the in-memory editor cache. Call whenever the terrain's trees or detail data change.</summary>
        public void InvalidateEditorCache()
        {
            _editorSections = null;
            _editorPayload = null;
        }
#endif

        internal byte[] Payload
        {
            get
            {
#if UNITY_EDITOR
                return EditorPayload;
#else
                return payload;
#endif
            }
        }

        /// <summary>True when a serialized payload exists, i.e. this asset carries data that ships in a build.
        /// The editor cache does not count; it is rebuilt on demand and never serialized.</summary>
        public bool HasPayload => payload != null && payload.Length >= HeaderBytes;

        //[magic][version][sectionCount][pad], then sectionCount * [id][offset][length][pad], then section data
        internal bool TryGetSection(Section id, out int offset, out int length)
        {
            offset = 0;
            length = 0;
            var p = Payload;
            if (p == null || p.Length < HeaderBytes) return false;
            if (BitConverter.ToUInt32(p, 0) != Magic) return false;
            if (BitConverter.ToUInt32(p, 4) != Version) return false;

            long count = BitConverter.ToUInt32(p, 8);
            long tableEnd = HeaderBytes + count * SectionEntryBytes;
            if (tableEnd > p.Length) return false;

            for (int i = 0; i < count; i++)
            {
                int entry = HeaderBytes + i * SectionEntryBytes;
                if (BitConverter.ToUInt32(p, entry) != (uint)id) continue;

                long o = BitConverter.ToUInt32(p, entry + 4);
                long n = BitConverter.ToUInt32(p, entry + 8);
                if (o < tableEnd || o + n > p.Length) return false;

                offset = (int)o;
                length = (int)n;
                return true;
            }
            return false;
        }

#if UNITY_EDITOR
        // the one writer for this format; the editor cache and the build bake both go through it
        internal static byte[] Pack(Dictionary<uint, byte[]> sections)
        {
            int count = sections.Count;
            int dataStart = HeaderBytes + count * SectionEntryBytes;
            int total = dataStart;
            foreach (var kv in sections) total += kv.Value.Length;

            var bytes = new byte[total];
            BitConverter.GetBytes(Magic).CopyTo(bytes, 0);
            BitConverter.GetBytes(Version).CopyTo(bytes, 4);
            BitConverter.GetBytes((uint)count).CopyTo(bytes, 8);

            // sorted by id so identical bakes produce identical bytes
            var ids = new List<uint>(sections.Keys);
            ids.Sort();

            int entry = HeaderBytes;
            int cursor = dataStart;
            foreach (var id in ids)
            {
                var data = sections[id];
                BitConverter.GetBytes(id).CopyTo(bytes, entry);
                BitConverter.GetBytes((uint)cursor).CopyTo(bytes, entry + 4);
                BitConverter.GetBytes((uint)data.Length).CopyTo(bytes, entry + 8);
                Buffer.BlockCopy(data, 0, bytes, cursor, data.Length);
                entry += SectionEntryBytes;
                cursor += data.Length;
            }
            return bytes;
        }
#endif
    }
}
