#if !UNITY_SERVER
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

namespace BRGInstancedRenderer.Examples
{
    /// <summary>exacmple script: shows how to use instance links, assigns a random color to every tree instance.</summary>
    public class TerrainTreeRandomColor : MonoBehaviour
    {
        TerrainBRGRegisterer _registerer;

        void OnEnable()
        {
            _registerer = GetComponent<TerrainBRGRegisterer>();
            if (_registerer == null)
            {
                Debug.LogError("TerrainTreeRandomColor: No TerrainBRGRegisterer found on this GameObject.");
                return;
            }

            // initialize the dictionary
            TerrainTreeIndexToInstanceLink = new Dictionary<int, InstanceLink>();

            // color all existing trees
            foreach (int chunkId in _registerer.TreeChunkIds)
                ColorAllTreesInChunk(new ChunkLink(chunkId), _registerer.GetChunkOwnedTrees(chunkId));

            _registerer.OnTreeChunkWritten += ColorAllTreesInChunk;
        }

        void OnDisable()
        {
            if (_registerer != null)
                _registerer.OnTreeChunkWritten -= ColorAllTreesInChunk;
            TerrainTreeIndexToInstanceLink = null;
        }

        [System.NonSerialized] public Dictionary<int, InstanceLink> TerrainTreeIndexToInstanceLink;

        void ColorAllTreesInChunk(ChunkLink chunk, NativeArray<int> terrainTreeIndices)
        {
            if (!terrainTreeIndices.IsCreated) return;
            for (int i = 0; i < terrainTreeIndices.Length; i++)
            {
                var link = _registerer.Registration.GetInstanceLink(chunk, i);
                if (!link.IsValid) continue;
                _registerer.Registration.SetColorUnsafe(link, RandomColor());

                // this is just example code to show how you can get the trees position, or even link "tree id" to "instance link".
                // use it to spawn tree colliders or something.
                // int treeIndexInTerrainTreeBuffer = terrainTreeIndices[i];   // the index of the tree in the TerrainData.treeInstances.
                // TerrainTreeIndexToInstanceLink.Add(treeIndexInTerrainTreeBuffer, link); // fix later.
                // TerrainTreeIndexToInstanceLink[treeIndexInTerrainTreeBuffer] = link;

                // get the TreeInstance data from terrain for whatever reason
                // TreeInstance treeData = _registerer.CachedTreeInstanceData[treeIndexInTerrainTreeBuffer];
                // _registerer.Registration.StagePosition(link, treeData.position);
                //_registerer.Registration.StageSetEnabled(link, true);
                //_registerer.Registration.StageSetEnabled(link, false);
            }
        }

        static Color32 RandomColor()
        {
            return new Color32(
                (byte)Random.Range(0, 256),
                (byte)Random.Range(0, 256),
                (byte)Random.Range(0, 256),
                255);
        }
    }
}
#endif
