using System;
using System.Collections.Generic;
using UnityEngine;

namespace LevelFlow.Editor
{
    public enum SearchType { Keyword, Prefab, Tag }
    public enum NameMatch { Contains, Equals }
    public enum PrefabMatch { SamePrefab, PrefabFamily }
    public enum ReplacementTransformMode { Identity, UseReplacedObject, Override }
    public enum TransformValueSource { Prefab, ReplacedObject, Custom }
    public enum CoordinateSpace { World, Local }
    public enum ScaleMode { PerAxis, Uniform }

    [Serializable]
    public sealed class SearchSettings
    {
        public SearchType type;
        public NameMatch nameMatch;
        public string keyword = "";
        public bool caseSensitive;
        public GameObject prefab;
        public PrefabMatch prefabMatch;
        public string tag = "Untagged";
        public bool includeInactive = true;
    }

    [Serializable]
    public sealed class ReplaceSettings
    {
        public List<GameObject> prefabs = new List<GameObject>();
        public ReplacementTransformMode transformMode = ReplacementTransformMode.UseReplacedObject;
        public TransformValueSource positionSource = TransformValueSource.ReplacedObject;
        public TransformValueSource rotationSource = TransformValueSource.ReplacedObject;
        public TransformValueSource scaleSource = TransformValueSource.ReplacedObject;
        public Vector3 customPosition;
        public Vector3 customEulerAngles;
        public Vector3 customScale = Vector3.one;
    }

    [Serializable]
    public sealed class ShuffleSettings
    {
        public bool position = true;
        public bool rotation;
        public bool scale;
        public CoordinateSpace space = CoordinateSpace.World;
    }

    [Serializable]
    public sealed class RandomizeSettings
    {
        public bool position;
        public bool rotation = true;
        public bool scale;
        public CoordinateSpace space = CoordinateSpace.World;
        public Vector3 minPosition = new Vector3(-5, 0, -5);
        public Vector3 maxPosition = new Vector3(5, 0, 5);
        public Vector3 minEulerAngles;
        public Vector3 maxEulerAngles = new Vector3(0, 360, 0);
        public ScaleMode scaleMode;
        public Vector3 minScale = Vector3.one;
        public Vector3 maxScale = Vector3.one;
        public float minUniformScale = 0.8f;
        public float maxUniformScale = 1.2f;
    }

    public sealed class OperationResult
    {
        public readonly List<GameObject> objects;
        public readonly int skipped;
        public int Count { get { return objects.Count; } }

        public OperationResult(List<GameObject> objects, int skipped)
        {
            this.objects = objects;
            this.skipped = skipped;
        }
    }
}
