using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace LevelFlow.Editor
{
    public static class LevelFlowOperations
    {
        public static string ScopeLabel
        {
            get
            {
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                return stage == null ? "All loaded scenes" : "Prefab Mode: " + stage.prefabContentsRoot.name;
            }
        }

        public static bool IsPrefabAsset(GameObject value)
        {
            return value != null && EditorUtility.IsPersistent(value)
                && PrefabUtility.IsPartOfPrefabAsset(value)
                && AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(value)) == value;
        }

        public static List<GameObject> Search(SearchSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (settings.type == SearchType.Keyword && string.IsNullOrWhiteSpace(settings.keyword))
                throw new InvalidOperationException("Enter a keyword before searching.");
            if (settings.type == SearchType.Prefab && !IsPrefabAsset(settings.prefab))
                throw new InvalidOperationException("Choose a prefab asset from the Project window.");
            if (settings.type == SearchType.Tag && !UnityEditorInternal.InternalEditorUtility.tags.Contains(settings.tag))
                throw new InvalidOperationException("Choose a tag that exists in this project.");

            string prefabPath = settings.type == SearchType.Prefab ? AssetDatabase.GetAssetPath(settings.prefab) : null;
            var families = new Dictionary<string, string>();
            string family = settings.type == SearchType.Prefab && settings.prefabMatch == PrefabMatch.PrefabFamily
                ? FamilyPath(prefabPath, families) : null;
            var comparison = settings.caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            var matches = new List<GameObject>();
            foreach (GameObject candidate in EnumerateScope())
            {
                if (!settings.includeInactive && !candidate.activeInHierarchy) continue;
                bool match;
                switch (settings.type)
                {
                    case SearchType.Keyword:
                        match = settings.nameMatch == NameMatch.Equals
                            ? string.Equals(candidate.name, settings.keyword, comparison)
                            : candidate.name.IndexOf(settings.keyword, comparison) >= 0;
                        break;
                    case SearchType.Tag:
                        match = candidate.CompareTag(settings.tag);
                        break;
                    case SearchType.Prefab:
                        string path = null;
                        if (stage != null && candidate == stage.prefabContentsRoot) path = stage.assetPath;
                        else if (PrefabUtility.IsAnyPrefabInstanceRoot(candidate))
                            path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(candidate);
                        match = !string.IsNullOrEmpty(path) && (settings.prefabMatch == PrefabMatch.SamePrefab
                            ? path == prefabPath : FamilyPath(path, families) == family);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(settings.type));
                }
                if (match) matches.Add(candidate);
            }
            return matches;
        }

        // Selected children travel with their selected ancestor, so each hierarchy is edited once.
        public static List<GameObject> GetTargets(IEnumerable<GameObject> selection, out int skipped)
        {
            var supplied = (selection ?? Enumerable.Empty<GameObject>()).Where(x => x != null).Distinct().ToList();
            var eligible = supplied.Where(IsEditable).ToList();
            var set = new HashSet<GameObject>(eligible);
            var roots = eligible.Where(go => !HasSelectedAncestor(go.transform, set)).ToList();
            skipped = supplied.Count - roots.Count;
            return roots;
        }

        public static OperationResult Replace(IEnumerable<GameObject> selection, ReplaceSettings settings, int? seed = null)
        {
            RequireEditMode();
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            int skipped;
            var targets = GetTargets(selection, out skipped);
            RequireTargets(targets, 1);
            if (settings.prefabs == null || settings.prefabs.Count == 0 || settings.prefabs.Any(p => !IsPrefabAsset(p)))
                throw new InvalidOperationException("Fill every replacement slot with a prefab asset, or remove empty slots.");
            var prefabs = settings.prefabs.Distinct().ToList();
            ValidateReplacementValues(settings);
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            foreach (var target in targets)
            {
                if (stage != null && target == stage.prefabContentsRoot)
                    throw new InvalidOperationException("The Prefab Mode root cannot be replaced. Select objects inside it.");
                if (!CanRemove(target))
                    throw new InvalidOperationException("Cannot replace inherited prefab object '" + target.name
                        + "'. Open its owning prefab in Prefab Mode to edit it. No objects were replaced.");
            }
            if (stage != null)
                foreach (var prefab in prefabs)
                    if (AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(prefab), true).Contains(stage.assetPath))
                        throw new InvalidOperationException("A replacement would create a circular prefab reference. Remove '"
                            + prefab.name + "' from the list.");

            var random = MakeRandom(seed);
            var snapshots = targets.Select(x => new ReplacementSnapshot(x)).ToList();
            var replacements = new List<GameObject>();
            var previousSelection = Selection.objects;
            const string undoName = "Level Flow: Replace";
            int group = BeginUndo(undoName);
            try
            {
                foreach (var snapshot in snapshots)
                {
                    var prefab = prefabs[random.Next(prefabs.Count)];
                    var created = (GameObject)PrefabUtility.InstantiatePrefab(prefab, snapshot.scene);
                    if (created == null) throw new InvalidOperationException("Unity could not instantiate " + prefab.name + ".");
                    Undo.RegisterCreatedObjectUndo(created, undoName);
                    Undo.SetTransformParent(created.transform, snapshot.parent, undoName);
                    Undo.RegisterFullObjectHierarchyUndo(created, undoName);
                    created.name = snapshot.name;
                    created.tag = snapshot.tag;
                    created.layer = snapshot.layer;
                    created.SetActive(snapshot.active);
                    ApplyReplacementTransform(created.transform, prefab.transform, snapshot, settings);
                    created.transform.SetSiblingIndex(snapshot.siblingIndex);
                    RecordPrefabOverrides(created);
                    RecordPrefabOverrides(created.transform);
                    Undo.DestroyObjectImmediate(snapshot.original);
                    replacements.Add(created);
                }
                FinishUndo(group, replacements);
                Selection.objects = replacements.Cast<Object>().ToArray();
                return new OperationResult(replacements, skipped);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                Selection.objects = previousSelection;
                throw;
            }
        }

        public static OperationResult Shuffle(IEnumerable<GameObject> selection, ShuffleSettings settings, int? seed = null)
        {
            RequireEditMode();
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (!settings.position && !settings.rotation && !settings.scale)
                throw new InvalidOperationException("Enable at least one transform property to shuffle.");
            int skipped;
            var targets = GetTargets(selection, out skipped);
            RequireTargets(targets, 2);
            var snapshots = targets.Select(x => new TransformSnapshot(x.transform, settings.space)).ToArray();
            var random = MakeRandom(seed);
            int[] positions = settings.position ? RandomCycle(targets.Count, random) : null;
            int[] rotations = settings.rotation ? RandomCycle(targets.Count, random) : null;
            int[] scales = settings.scale ? RandomCycle(targets.Count, random) : null;
            MutateTransforms("Level Flow: Shuffle", targets, (transform, i) =>
            {
                if (settings.position) SetPosition(transform, snapshots[positions[i]].position, settings.space);
                if (settings.rotation) SetRotation(transform, snapshots[rotations[i]].rotation, settings.space);
                if (settings.scale) transform.localScale = snapshots[scales[i]].scale;
            });
            return new OperationResult(targets, skipped);
        }

        public static OperationResult Randomize(IEnumerable<GameObject> selection, RandomizeSettings settings, int? seed = null)
        {
            RequireEditMode();
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (!settings.position && !settings.rotation && !settings.scale)
                throw new InvalidOperationException("Enable at least one transform property to randomize.");
            int skipped;
            var targets = GetTargets(selection, out skipped);
            RequireTargets(targets, 1);
            if (settings.position) { RequireFinite(settings.minPosition); RequireFinite(settings.maxPosition); }
            if (settings.rotation) { RequireFinite(settings.minEulerAngles); RequireFinite(settings.maxEulerAngles); }
            if (settings.scale)
            {
                if (settings.scaleMode == ScaleMode.Uniform)
                {
                    RequireFinite(settings.minUniformScale);
                    RequireFinite(settings.maxUniformScale);
                }
                else { RequireFinite(settings.minScale); RequireFinite(settings.maxScale); }
            }
            var random = MakeRandom(seed);
            MutateTransforms("Level Flow: Randomize", targets, (transform, i) =>
            {
                if (settings.position) SetPosition(transform, Sample(settings.minPosition, settings.maxPosition, random), settings.space);
                if (settings.rotation) SetRotation(transform, Quaternion.Euler(Sample(settings.minEulerAngles, settings.maxEulerAngles, random)), settings.space);
                if (settings.scale)
                    transform.localScale = settings.scaleMode == ScaleMode.Uniform
                        ? Vector3.one * Sample(settings.minUniformScale, settings.maxUniformScale, random)
                        : Sample(settings.minScale, settings.maxScale, random);
            });
            return new OperationResult(targets, skipped);
        }

        private static IEnumerable<GameObject> EnumerateScope()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
            {
                foreach (var transform in stage.prefabContentsRoot.GetComponentsInChildren<Transform>(true))
                    if ((transform.gameObject.hideFlags & HideFlags.HideInHierarchy) == 0) yield return transform.gameObject;
                yield break;
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                        if ((transform.gameObject.hideFlags & HideFlags.HideInHierarchy) == 0) yield return transform.gameObject;
            }
        }

        private static bool IsEditable(GameObject go)
        {
            if (EditorUtility.IsPersistent(go) || !go.scene.IsValid() || !go.scene.isLoaded) return false;
            for (var node = go.transform; node != null; node = node.parent)
                if ((node.gameObject.hideFlags & (HideFlags.NotEditable | HideFlags.HideInHierarchy)) != 0) return false;
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null ? stage.IsPartOfPrefabContents(go)
                : !EditorSceneManager.IsPreviewScene(go.scene) && StageUtility.GetCurrentStageHandle().Contains(go);
        }

        private static bool HasSelectedAncestor(Transform transform, HashSet<GameObject> selection)
        {
            for (var parent = transform.parent; parent != null; parent = parent.parent)
                if (selection.Contains(parent.gameObject)) return true;
            return false;
        }

        private static bool CanRemove(GameObject go)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(go) || PrefabUtility.IsOutermostPrefabInstanceRoot(go)) return true;
            for (var node = go.transform; node != null; node = node.parent)
            {
                // An added nested prefab is removable; its inherited children are still protected.
                if (node != go.transform && PrefabUtility.IsAnyPrefabInstanceRoot(node.gameObject)) return false;
                if (PrefabUtility.IsAddedGameObjectOverride(node.gameObject)) return true;
            }
            return false;
        }

        private static string FamilyPath(string path, Dictionary<string, string> cache)
        {
            string result;
            if (cache.TryGetValue(path, out result)) return result;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var original = asset != null ? PrefabUtility.GetCorrespondingObjectFromOriginalSource(asset) : null;
            result = original == null ? path : AssetDatabase.GetAssetPath(original);
            cache[path] = result;
            return result;
        }

        private static void ApplyReplacementTransform(Transform target, Transform prefab, ReplacementSnapshot original, ReplaceSettings settings)
        {
            if (settings.transformMode == ReplacementTransformMode.Identity)
            {
                target.localPosition = Vector3.zero;
                target.localRotation = Quaternion.identity;
                target.localScale = Vector3.one;
            }
            else if (settings.transformMode == ReplacementTransformMode.UseReplacedObject)
            {
                target.localPosition = original.position;
                target.localRotation = original.rotation;
                target.localScale = original.scale;
            }
            else
            {
                target.localPosition = Choose(settings.positionSource, prefab.localPosition, original.position, settings.customPosition);
                target.localRotation = settings.rotationSource == TransformValueSource.Prefab ? prefab.localRotation
                    : settings.rotationSource == TransformValueSource.ReplacedObject ? original.rotation : Quaternion.Euler(settings.customEulerAngles);
                target.localScale = Choose(settings.scaleSource, prefab.localScale, original.scale, settings.customScale);
            }
        }

        private static Vector3 Choose(TransformValueSource source, Vector3 prefab, Vector3 original, Vector3 custom)
        {
            return source == TransformValueSource.Prefab ? prefab : source == TransformValueSource.ReplacedObject ? original : custom;
        }

        private static void ValidateReplacementValues(ReplaceSettings settings)
        {
            if (settings.transformMode != ReplacementTransformMode.Override) return;
            if (settings.positionSource == TransformValueSource.Custom) RequireFinite(settings.customPosition);
            if (settings.rotationSource == TransformValueSource.Custom) RequireFinite(settings.customEulerAngles);
            if (settings.scaleSource == TransformValueSource.Custom) RequireFinite(settings.customScale);
        }

        private static void MutateTransforms(string name, List<GameObject> targets, Action<Transform, int> mutation)
        {
            int group = BeginUndo(name);
            try
            {
                Undo.RecordObjects(targets.Select(x => (Object)x.transform).ToArray(), name);
                for (int i = 0; i < targets.Count; i++)
                {
                    mutation(targets[i].transform, i);
                    RecordPrefabOverrides(targets[i].transform);
                }
                FinishUndo(group, targets);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static int BeginUndo(string name)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            return group;
        }

        private static void FinishUndo(int group, List<GameObject> targets)
        {
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(group);
            foreach (var scene in targets.Select(x => x.scene).Distinct()) EditorSceneManager.MarkSceneDirty(scene);
            SceneView.RepaintAll();
        }

        private static void RecordPrefabOverrides(Object value)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(value)) PrefabUtility.RecordPrefabInstancePropertyModifications(value);
        }

        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Use Level Flow in Edit Mode after scripts finish compiling.");
        }

        private static void RequireTargets(List<GameObject> targets, int minimum)
        {
            if (targets.Count < minimum)
                throw new InvalidOperationException("Select at least " + minimum + " editable top-level hierarchy object"
                    + (minimum == 1 ? "" : "s") + " in the current stage.");
        }

        private static System.Random MakeRandom(int? seed)
        {
            return new System.Random(seed ?? Guid.NewGuid().GetHashCode());
        }

        // Sattolo's algorithm: a random cycle, with no object assigned its own source index.
        private static int[] RandomCycle(int count, System.Random random)
        {
            var order = Enumerable.Range(0, count).ToArray();
            for (int i = count - 1; i > 0; i--)
            {
                int j = random.Next(i);
                int saved = order[i];
                order[i] = order[j];
                order[j] = saved;
            }
            return order;
        }

        private static void SetPosition(Transform transform, Vector3 value, CoordinateSpace space)
        {
            if (space == CoordinateSpace.World) transform.position = value; else transform.localPosition = value;
        }

        private static void SetRotation(Transform transform, Quaternion value, CoordinateSpace space)
        {
            if (space == CoordinateSpace.World) transform.rotation = value; else transform.localRotation = value;
        }

        private static Vector3 Sample(Vector3 min, Vector3 max, System.Random random)
        {
            return new Vector3(Sample(min.x, max.x, random), Sample(min.y, max.y, random), Sample(min.z, max.z, random));
        }

        private static float Sample(float a, float b, System.Random random)
        {
            double min = Math.Min(a, b), max = Math.Max(a, b);
            return (float)(min + (max - min) * random.NextDouble());
        }

        private static void RequireFinite(Vector3 value)
        {
            RequireFinite(value.x); RequireFinite(value.y); RequireFinite(value.z);
        }

        private static void RequireFinite(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidOperationException("Transform values must be finite numbers.");
        }

        private sealed class TransformSnapshot
        {
            public readonly Vector3 position, scale;
            public readonly Quaternion rotation;
            public TransformSnapshot(Transform transform, CoordinateSpace space)
            {
                position = space == CoordinateSpace.World ? transform.position : transform.localPosition;
                rotation = space == CoordinateSpace.World ? transform.rotation : transform.localRotation;
                scale = transform.localScale;
            }
        }

        private sealed class ReplacementSnapshot
        {
            public readonly GameObject original;
            public readonly Transform parent;
            public readonly Scene scene;
            public readonly int siblingIndex, layer;
            public readonly string name, tag;
            public readonly bool active;
            public readonly Vector3 position, scale;
            public readonly Quaternion rotation;
            public ReplacementSnapshot(GameObject go)
            {
                original = go; parent = go.transform.parent; scene = go.scene;
                siblingIndex = go.transform.GetSiblingIndex(); name = go.name; tag = go.tag;
                layer = go.layer; active = go.activeSelf;
                position = go.transform.localPosition; rotation = go.transform.localRotation; scale = go.transform.localScale;
            }
        }
    }
}
