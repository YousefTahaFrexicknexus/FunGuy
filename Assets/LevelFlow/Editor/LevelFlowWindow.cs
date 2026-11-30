using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace LevelFlow.Editor
{
    public sealed class LevelFlowWindow : EditorWindow
    {
        private static readonly string[] TabNames = { "search", "replace", "shuffle", "randomize" };

        [SerializeField] private int selectedTab;
        [SerializeField] private SearchSettings search = new SearchSettings();
        [SerializeField] private ReplaceSettings replace = new ReplaceSettings();
        [SerializeField] private ShuffleSettings shuffle = new ShuffleSettings();
        [SerializeField] private RandomizeSettings randomize = new RandomizeSettings();

        private readonly HelpBox[] statuses = new HelpBox[4];
        private readonly List<GameObject> searchMatches = new List<GameObject>();
        private bool hasSearched;
        private bool searchIsStale;
        private bool uiReady;
        private int targetCount;

        [MenuItem("Tools/Level Flow")]
        public static void Open()
        {
            var window = GetWindow<LevelFlowWindow>();
            window.titleContent = new GUIContent("Level Flow");
            window.minSize = new Vector2(420, 480);
            window.Show();
        }

        private void OnEnable()
        {
            Selection.selectionChanged += OnSelectionChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Undo.undoRedoPerformed += OnHierarchyChanged;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelectionChanged;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Undo.undoRedoPerformed -= OnHierarchyChanged;
            uiReady = false;
        }

        public void CreateGUI()
        {
            uiReady = false;
            search = search ?? new SearchSettings();
            replace = replace ?? new ReplaceSettings();
            replace.prefabs = replace.prefabs ?? new List<GameObject>();
            shuffle = shuffle ?? new ShuffleSettings();
            randomize = randomize ?? new RandomizeSettings();
            minSize = new Vector2(420, 480);
            titleContent = new GUIContent("Level Flow");

            rootVisualElement.Clear();
            var scriptPath = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(this));
            var directory = Path.GetDirectoryName(scriptPath);
            var assetPath = (directory ?? "").Replace('\\', '/') + "/LevelFlowWindow.uxml";
            var layout = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(assetPath);
            if (layout == null)
            {
                rootVisualElement.Add(new HelpBox(
                    "Level Flow could not load its layout. Keep LevelFlowWindow.cs, LevelFlowWindow.uxml, " +
                    "and LevelFlowWindow.uss together in the same Editor folder, then reopen this window.",
                    HelpBoxMessageType.Error));
                return;
            }

            layout.CloneTree(rootVisualElement);
            rootVisualElement.Q("levelFlowRoot").EnableInClassList("light-theme", !EditorGUIUtility.isProSkin);
            for (var i = 0; i < TabNames.Length; i++)
            {
                var tab = i;
                rootVisualElement.Q<Button>(TabNames[i] + "Tab").clicked += () => SelectTab(tab);
                statuses[i] = new HelpBox("Ready.", HelpBoxMessageType.Info);
                statuses[i].AddToClassList("status");
                rootVisualElement.Q(TabNames[i] + "Status").Add(statuses[i]);
            }

            BuildSearchControls();
            BuildReplaceControls();
            BuildShuffleControls();
            BuildRandomizeControls();
            rootVisualElement.Q<Button>("searchButton").clicked += () => Search(false);
            rootVisualElement.Q<Button>("searchSelectButton").clicked += () => Search(true);
            rootVisualElement.Q<Button>("replaceButton").clicked += () => RunOperation(1,
                () => LevelFlowOperations.Replace(Selection.gameObjects, replace), "Replaced");
            rootVisualElement.Q<Button>("shuffleButton").clicked += () => RunOperation(2,
                () => LevelFlowOperations.Shuffle(Selection.gameObjects, shuffle), "Shuffled");
            rootVisualElement.Q<Button>("randomizeButton").clicked += () => RunOperation(3,
                () => LevelFlowOperations.Randomize(Selection.gameObjects, randomize), "Randomized");

            uiReady = true;
            SelectTab(Mathf.Clamp(selectedTab, 0, 3));
            RefreshContext();
        }

        private void BuildSearchControls()
        {
            var host = rootVisualElement.Q("searchControls");
            var keywordGroup = new VisualElement();
            var prefabGroup = new VisualElement();
            var tagGroup = new VisualElement();
            Action refreshGroups = () =>
            {
                SetVisible(keywordGroup, search.type == SearchType.Keyword);
                SetVisible(prefabGroup, search.type == SearchType.Prefab);
                SetVisible(tagGroup, search.type == SearchType.Tag);
            };
            AddEnum(host, "Search type", search.type, value =>
            {
                search.type = (SearchType)value;
                refreshGroups();
                SearchChanged();
            });

            AddEnum(keywordGroup, "Name matching", search.nameMatch,
                value => { search.nameMatch = (NameMatch)value; SearchChanged(); });
            var keyword = AddField(keywordGroup, new TextField("Keyword") { value = search.keyword });
            keyword.RegisterValueChangedCallback(evt => { search.keyword = evt.newValue; SearchChanged(); });
            AddToggle(keywordGroup, "Case sensitive", search.caseSensitive,
                value => { search.caseSensitive = value; SearchChanged(); });
            AddHint(keywordGroup, "Enter part or all of a GameObject name.");

            var prefab = AddField(prefabGroup, new ObjectField("Prefab asset")
            {
                objectType = typeof(GameObject), allowSceneObjects = false, value = search.prefab
            });
            prefab.RegisterValueChangedCallback(evt =>
            {
                var value = evt.newValue as GameObject;
                if (value != null && !LevelFlowOperations.IsPrefabAsset(value))
                {
                    prefab.SetValueWithoutNotify(evt.previousValue);
                    SetStatus(0, "Choose a prefab asset from the Project window.", HelpBoxMessageType.Warning);
                    return;
                }
                search.prefab = value;
                SearchChanged();
            });
            AddEnum(prefabGroup, "Prefab matching", search.prefabMatch,
                value => { search.prefabMatch = (PrefabMatch)value; SearchChanged(); });
            AddHint(prefabGroup, "Same Prefab matches the exact source. Prefab Family also includes variants sharing the same base prefab.");

            var tag = AddField(tagGroup, new TagField("Tag") { value = search.tag });
            tag.RegisterValueChangedCallback(evt => { search.tag = evt.newValue; SearchChanged(); });
            host.Add(keywordGroup);
            host.Add(prefabGroup);
            host.Add(tagGroup);
            AddToggle(host, "Include inactive", search.includeInactive,
                value => { search.includeInactive = value; SearchChanged(); });
            refreshGroups();
        }

        private void BuildReplaceControls()
        {
            rootVisualElement.Q("replacementDropZone").AddManipulator(new PrefabDropManipulator(AddDroppedPrefabs));
            rootVisualElement.Q<Button>("addPrefabButton").clicked += () =>
            {
                replace.prefabs.Add(null);
                RebuildPrefabList();
            };
            rootVisualElement.Q<Button>("clearPrefabsButton").clicked += () =>
            {
                replace.prefabs.Clear();
                RebuildPrefabList();
            };
            RebuildPrefabList();

            var host = rootVisualElement.Q("replaceControls");
            var modeHint = new Label();
            modeHint.AddToClassList("field-hint");
            var overrides = new VisualElement();
            Action refreshMode = () =>
            {
                SetVisible(overrides, replace.transformMode == ReplacementTransformMode.Override);
                modeHint.text = replace.transformMode == ReplacementTransformMode.Identity
                    ? "Identity sets local position and rotation to zero, and local scale to one."
                    : replace.transformMode == ReplacementTransformMode.UseReplacedObject
                        ? "Keeps the replaced object's local position, rotation, and scale."
                        : "Choose a source separately for position, rotation, and scale. All values are local to the retained parent.";
            };
            AddEnum(host, "Transform", replace.transformMode, value =>
            {
                replace.transformMode = (ReplacementTransformMode)value;
                refreshMode();
            });
            host.Add(modeHint);
            AddTransformOverride(overrides, "Position", replace.positionSource, replace.customPosition,
                value => replace.positionSource = value, value => replace.customPosition = value);
            AddTransformOverride(overrides, "Rotation (degrees)", replace.rotationSource, replace.customEulerAngles,
                value => replace.rotationSource = value, value => replace.customEulerAngles = value);
            AddTransformOverride(overrides, "Scale", replace.scaleSource, replace.customScale,
                value => replace.scaleSource = value, value => replace.customScale = value);
            host.Add(overrides);
            AddHint(overrides, "Prefab uses the prefab's saved local value. Replaced Object uses the target's current local value. Custom uses your value below.");
            refreshMode();

            var warning = new HelpBox(
                "Replacement removes the original object and its children. Custom components and references are not transferred. " +
                "The target's name, active state, tag, layer, parent, and sibling order are kept. " +
                "To replace an inherited prefab child, open its owning prefab. The Prefab Mode root cannot be replaced.",
                HelpBoxMessageType.Warning);
            warning.AddToClassList("status");
            rootVisualElement.Q("replaceWarning").Add(warning);
        }

        private void AddTransformOverride(VisualElement host, string label, TransformValueSource source,
            Vector3 customValue, Action<TransformValueSource> setSource, Action<Vector3> setCustom)
        {
            var group = AddGroup(host, label);
            var custom = new Vector3Field("Custom value") { value = customValue };
            AddEnum(group, "Value source", source, value =>
            {
                var selectedSource = (TransformValueSource)value;
                setSource(selectedSource);
                SetVisible(custom, selectedSource == TransformValueSource.Custom);
            });
            AddField(group, custom);
            custom.RegisterValueChangedCallback(evt => setCustom(evt.newValue));
            SetVisible(custom, source == TransformValueSource.Custom);
        }

        private void RebuildPrefabList()
        {
            var list = rootVisualElement.Q("prefabList");
            list.Clear();
            for (var i = 0; i < replace.prefabs.Count; i++)
            {
                var index = i;
                var row = new VisualElement();
                row.AddToClassList("prefab-row");
                var field = new ObjectField((i + 1).ToString())
                {
                    objectType = typeof(GameObject), allowSceneObjects = false, value = replace.prefabs[i]
                };
                field.AddToClassList("prefab-field");
                field.RegisterValueChangedCallback(evt =>
                {
                    var value = evt.newValue as GameObject;
                    if (value != null && !LevelFlowOperations.IsPrefabAsset(value))
                    {
                        field.SetValueWithoutNotify(evt.previousValue);
                        SetStatus(1, "Only prefab assets from the Project window can be added.", HelpBoxMessageType.Warning);
                        return;
                    }
                    replace.prefabs[index] = value;
                    RefreshPrefabCount();
                    RefreshActions();
                });
                var remove = new Button(() =>
                {
                    replace.prefabs.RemoveAt(index);
                    RebuildPrefabList();
                }) { text = "Remove", tooltip = "Remove this slot from the replacement list" };
                remove.AddToClassList("remove-button");
                row.Add(field);
                row.Add(remove);
                list.Add(row);
            }
            RefreshPrefabCount();
            RefreshActions();
        }

        private void RefreshPrefabCount()
        {
            var count = ValidPrefabs().Count();
            rootVisualElement.Q<Label>("prefabCountLabel").text =
                count + " unique prefab" + (count == 1 ? "" : "s") + ". Fill or remove empty slots. Duplicate prefabs count once.";
            rootVisualElement.Q<Button>("clearPrefabsButton").SetEnabled(replace.prefabs.Count > 0);
        }

        private IEnumerable<GameObject> ValidPrefabs()
        {
            return replace.prefabs.Where(LevelFlowOperations.IsPrefabAsset).Distinct();
        }

        private void AddDroppedPrefabs(UnityEngine.Object[] objects)
        {
            var added = 0;
            foreach (var item in objects)
            {
                var prefab = item as GameObject;
                if (!LevelFlowOperations.IsPrefabAsset(prefab) || replace.prefabs.Contains(prefab))
                    continue;
                replace.prefabs.Add(prefab);
                added++;
            }
            RebuildPrefabList();
            var skipped = objects.Length - added;
            SetStatus(1, "Added " + added + " prefab" + (added == 1 ? "" : "s") + "." +
                (skipped > 0 ? " Skipped " + skipped + " duplicate or non-prefab item(s)." : ""),
                added > 0 ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning);
        }

        private void BuildShuffleControls()
        {
            var host = rootVisualElement.Q("shuffleControls");
            AddEnum(host, "Coordinate space", shuffle.space, value => shuffle.space = (CoordinateSpace)value);
            AddToggle(host, "Shuffle position", shuffle.position, value => { shuffle.position = value; RefreshActions(); });
            AddToggle(host, "Shuffle rotation", shuffle.rotation, value => { shuffle.rotation = value; RefreshActions(); });
            AddToggle(host, "Shuffle scale", shuffle.scale, value => { shuffle.scale = value; RefreshActions(); });
        }

        private void BuildRandomizeControls()
        {
            var host = rootVisualElement.Q("randomizeControls");
            AddEnum(host, "Coordinate space", randomize.space, value => randomize.space = (CoordinateSpace)value);
            AddVectorRange(host, "Random position", "Position", randomize.position,
                value => randomize.position = value, randomize.minPosition, randomize.maxPosition,
                value => randomize.minPosition = value, value => randomize.maxPosition = value);
            AddVectorRange(host, "Random rotation", "Rotation (degrees)", randomize.rotation,
                value => randomize.rotation = value, randomize.minEulerAngles, randomize.maxEulerAngles,
                value => randomize.minEulerAngles = value, value => randomize.maxEulerAngles = value);

            var scaleGroup = new VisualElement();
            scaleGroup.AddToClassList("property-group");
            AddToggle(host, "Random scale", randomize.scale, value =>
            {
                randomize.scale = value;
                SetVisible(scaleGroup, value);
                RefreshActions();
            });
            host.Add(scaleGroup);
            var perAxis = new VisualElement();
            var uniform = new VisualElement();
            Action refreshScaleMode = () =>
            {
                SetVisible(perAxis, randomize.scaleMode == ScaleMode.PerAxis);
                SetVisible(uniform, randomize.scaleMode == ScaleMode.Uniform);
            };
            AddEnum(scaleGroup, "Scale mode", randomize.scaleMode, value =>
            {
                randomize.scaleMode = (ScaleMode)value;
                refreshScaleMode();
            });
            AddVector(perAxis, "Minimum", randomize.minScale, value => randomize.minScale = value);
            AddVector(perAxis, "Maximum", randomize.maxScale, value => randomize.maxScale = value);
            AddFloat(uniform, "Minimum", randomize.minUniformScale, value => randomize.minUniformScale = value);
            AddFloat(uniform, "Maximum", randomize.maxUniformScale, value => randomize.maxUniformScale = value);
            AddHint(uniform, "Each object gets one random value, applied equally to X, Y, and Z.");
            scaleGroup.Add(perAxis);
            scaleGroup.Add(uniform);
            refreshScaleMode();
            SetVisible(scaleGroup, randomize.scale);
        }

        private void AddVectorRange(VisualElement host, string toggleLabel, string heading, bool enabled,
            Action<bool> setEnabled, Vector3 minimum, Vector3 maximum, Action<Vector3> setMin, Action<Vector3> setMax)
        {
            var group = new VisualElement();
            group.AddToClassList("property-group");
            AddToggle(host, toggleLabel, enabled, value =>
            {
                setEnabled(value);
                SetVisible(group, value);
                RefreshActions();
            });
            var label = new Label(heading);
            label.AddToClassList("property-heading");
            group.Add(label);
            AddVector(group, "Minimum", minimum, setMin);
            AddVector(group, "Maximum", maximum, setMax);
            host.Add(group);
            SetVisible(group, enabled);
        }

        private void Search(bool select)
        {
            try
            {
                var result = LevelFlowOperations.Search(search);
                searchMatches.Clear();
                searchMatches.AddRange(result);
                hasSearched = true;
                searchIsStale = false;
                if (select)
                    Selection.objects = result.Cast<UnityEngine.Object>().ToArray();
                SetStatus(0, "Found " + result.Count + " matching GameObject" + (result.Count == 1 ? "." : "s.") +
                    (select ? " Selection updated." : " Current selection kept."), HelpBoxMessageType.Info);
                RefreshContext();
            }
            catch (Exception exception)
            {
                SetStatus(0, exception.Message, HelpBoxMessageType.Error);
            }
        }

        private void RunOperation(int tab, Func<OperationResult> operation, string verb)
        {
            try
            {
                var result = operation();
                if (tab == 1)
                    Selection.objects = result.objects.Cast<UnityEngine.Object>().ToArray();
                searchIsStale = true;
                SetStatus(tab, verb + " " + result.Count + " GameObject" + (result.Count == 1 ? "." : "s.") +
                    (result.skipped > 0 ? " Skipped " + result.skipped + " selected item(s)." : "") +
                    " Use Undo to restore the previous state.", HelpBoxMessageType.Info);
                RefreshContext();
            }
            catch (Exception exception)
            {
                SetStatus(tab, exception.Message, HelpBoxMessageType.Error);
                RefreshContext();
            }
        }

        private void SelectTab(int tab)
        {
            selectedTab = tab;
            for (var i = 0; i < TabNames.Length; i++)
            {
                SetVisible(rootVisualElement.Q(TabNames[i] + "Page"), i == selectedTab);
                rootVisualElement.Q<Button>(TabNames[i] + "Tab").EnableInClassList("selected", i == selectedTab);
            }
            if (uiReady)
                RefreshContext();
        }

        private void OnSelectionChanged()
        {
            if (uiReady)
                RefreshContext();
        }

        private void OnHierarchyChanged()
        {
            searchIsStale = true;
            if (uiReady)
                RefreshContext();
        }

        private void OnFocus()
        {
            if (uiReady)
                RefreshContext();
        }

        private void SearchChanged()
        {
            searchIsStale = true;
            if (uiReady)
                RefreshContext();
        }

        private void RefreshContext()
        {
            if (!uiReady)
                return;
            int skipped;
            targetCount = LevelFlowOperations.GetTargets(Selection.gameObjects, out skipped).Count;
            rootVisualElement.Q<Label>("scopeLabel").text = "Scope: " + LevelFlowOperations.ScopeLabel;
            rootVisualElement.Q<Label>("selectionLabel").text = Selection.gameObjects.Length + " GameObject" +
                (Selection.gameObjects.Length == 1 ? " selected" : "s selected");
            rootVisualElement.Q<Label>("targetLabel").text = targetCount + " editable top-level target" +
                (targetCount == 1 ? "" : "s") + (skipped > 0 ? " · " + skipped + " skipped" : "") +
                ". Selected children of selected parents, assets, and objects outside this stage are excluded from edits.";
            rootVisualElement.Q<Label>("searchCountLabel").text = !hasSearched ? "No search run yet." :
                "Last search: " + searchMatches.Count + " match" + (searchMatches.Count == 1 ? "" : "es") +
                (searchIsStale ? ". Settings or hierarchy changed; search again to refresh." : ".");
            RefreshActions();
        }

        private void RefreshActions()
        {
            if (!uiReady)
                return;
            rootVisualElement.Q<Button>("replaceButton").SetEnabled(targetCount > 0 && replace.prefabs.Count > 0
                && replace.prefabs.All(LevelFlowOperations.IsPrefabAsset));
            rootVisualElement.Q<Button>("shuffleButton").SetEnabled(targetCount > 1 && (shuffle.position || shuffle.rotation || shuffle.scale));
            rootVisualElement.Q<Button>("randomizeButton").SetEnabled(targetCount > 0 && (randomize.position || randomize.rotation || randomize.scale));
        }

        private void SetStatus(int tab, string text, HelpBoxMessageType type)
        {
            if (statuses[tab] == null)
                return;
            statuses[tab].text = text;
            statuses[tab].messageType = type;
        }

        private static T AddField<T>(VisualElement parent, T field) where T : VisualElement
        {
            field.AddToClassList("field");
            parent.Add(field);
            return field;
        }

        private static void AddEnum(VisualElement parent, string label, Enum value, Action<Enum> onChange)
        {
            var field = AddField(parent, new EnumField(label, value));
            field.RegisterValueChangedCallback(evt => onChange(evt.newValue));
        }

        private static void AddToggle(VisualElement parent, string label, bool value, Action<bool> onChange)
        {
            var field = AddField(parent, new Toggle(label) { value = value });
            field.RegisterValueChangedCallback(evt => onChange(evt.newValue));
        }

        private static void AddVector(VisualElement parent, string label, Vector3 value, Action<Vector3> onChange)
        {
            var field = AddField(parent, new Vector3Field(label) { value = value });
            field.RegisterValueChangedCallback(evt => onChange(evt.newValue));
        }

        private static void AddFloat(VisualElement parent, string label, float value, Action<float> onChange)
        {
            var field = AddField(parent, new FloatField(label) { value = value });
            field.RegisterValueChangedCallback(evt => onChange(evt.newValue));
        }

        private static VisualElement AddGroup(VisualElement parent, string heading)
        {
            var group = new VisualElement();
            group.AddToClassList("property-group");
            var label = new Label(heading);
            label.AddToClassList("property-heading");
            group.Add(label);
            parent.Add(group);
            return group;
        }

        private static void AddHint(VisualElement parent, string text)
        {
            var label = new Label(text);
            label.AddToClassList("field-hint");
            parent.Add(label);
        }

        private static void SetVisible(VisualElement element, bool visible)
        {
            element.EnableInClassList("hidden", !visible);
        }

        private sealed class PrefabDropManipulator : PointerManipulator
        {
            private readonly Action<UnityEngine.Object[]> onDrop;

            public PrefabDropManipulator(Action<UnityEngine.Object[]> onDrop)
            {
                this.onDrop = onDrop;
            }

            protected override void RegisterCallbacksOnTarget()
            {
                target.RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
                target.RegisterCallback<DragPerformEvent>(OnDragPerform);
                target.RegisterCallback<DragLeaveEvent>(OnDragLeave);
                target.RegisterCallback<DragExitedEvent>(OnDragExited);
            }

            protected override void UnregisterCallbacksFromTarget()
            {
                target.UnregisterCallback<DragUpdatedEvent>(OnDragUpdated);
                target.UnregisterCallback<DragPerformEvent>(OnDragPerform);
                target.UnregisterCallback<DragLeaveEvent>(OnDragLeave);
                target.UnregisterCallback<DragExitedEvent>(OnDragExited);
            }

            private static bool HasPrefab()
            {
                return DragAndDrop.objectReferences.OfType<GameObject>().Any(LevelFlowOperations.IsPrefabAsset);
            }

            private void OnDragUpdated(DragUpdatedEvent evt)
            {
                var valid = HasPrefab();
                DragAndDrop.visualMode = valid ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                target.EnableInClassList("drop-active", valid);
                evt.StopPropagation();
            }

            private void OnDragPerform(DragPerformEvent evt)
            {
                target.RemoveFromClassList("drop-active");
                if (HasPrefab())
                {
                    var objects = DragAndDrop.objectReferences.ToArray();
                    DragAndDrop.AcceptDrag();
                    onDrop(objects);
                }
                evt.StopPropagation();
            }

            private void OnDragLeave(DragLeaveEvent evt)
            {
                target.RemoveFromClassList("drop-active");
            }

            private void OnDragExited(DragExitedEvent evt)
            {
                target.RemoveFromClassList("drop-active");
            }
        }
    }
}
