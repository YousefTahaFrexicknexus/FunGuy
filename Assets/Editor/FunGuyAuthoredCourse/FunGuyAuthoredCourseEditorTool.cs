// Editor-only. Never changes source BlockSpawner, source prefabs or production gameplay scene.
// Authored-course Phase 2 prototype placement. Phase 3 will provide an opt-in runtime bridge.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FunGuyAuthoredCourseEditorTool
{
    public const string OriginalScene = "Assets/_Game/Scenes/MushroomRunnerGameplay.unity";
    public const string PrototypeScene = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    public const string ManifestPath = "Assets/_Game/Scenes/MushroomRunnerAuthoredCourseManifest.json";
    public const string RootName = "AuthoredEnvironment";
    private const int MaximumPlacements = 256;
    private static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    private static readonly string AuditFolder = Path.GetFullPath("work/authored-course-phase2-20261111");

    [Serializable]
    private class Entry
    {
        public int index;
        public string sourceDataPath;
        public string sourceDataGuid;
        public string sourcePrefabPath;
        public string sourcePrefabGuid;
        public string assetName;
        public float length;
        public bool valid;
        [NonSerialized] public GameObject prefab;
    }

    [Serializable]
    private class Placement
    {
        public int ordinal;
        public int sourceIndex;
        public float startZ;
        public float endZ;
        public string stableId;
        public string blockDataGuid;
        public string prefabGuid;
        public string prefabPath;
        [NonSerialized] public GameObject prefab;
    }

    [Serializable]
    private class Manifest
    {
        public string prototypeScenePath;
        public string prototypeSceneGuid;
        public string originalSceneGuid;
        public float spawnStartZ;
        public float finiteGenerationEndZ;
        public float authoredEndZ;
        public bool sequenceLoop;
        public int placedCount;
        public int planCount;
        public List<Placement> placements = new List<Placement>();
    }

    private class PlanResult
    {
        public float cursor;
        public float limit;
        public int sequenceIndex;
        public bool exhausted;
        public List<Placement> placements = new List<Placement>();
        public List<string> warnings = new List<string>();
    }

    private static float ReadFloat(SerializedObject so, string name)
    {
        var prop = so.FindProperty(name);
        if (prop == null) throw new InvalidOperationException("Missing BlockSpawner field " + name);
        return prop.floatValue;
    }

    private static bool ReadBool(SerializedObject so, string name)
    {
        var prop = so.FindProperty(name);
        if (prop == null) throw new InvalidOperationException("Missing BlockSpawner field " + name);
        return prop.boolValue;
    }

    private static BlockSpawner FindSpawner()
    {
        var scene = SceneManager.GetActiveScene();
        var candidates = UnityEngine.Object.FindObjectsByType<BlockSpawner>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        var found = candidates.Where(x => x != null && x.gameObject.scene == scene).ToArray();
        if (found.Length != 1)
            throw new InvalidOperationException("Expected one BlockSpawner in active scene " + scene.path +
                                                "; found " + found.Length);
        return found[0];
    }

    private static bool Valid(Entry e)
    {
        return e != null && e.valid && !float.IsInfinity(e.length) &&
               !float.IsNaN(e.length) && e.length > 0f;
    }

    private static List<Entry> SourceEntries(SerializedObject so)
    {
        var array = so.FindProperty("blockSequence");
        if (array == null || !array.isArray) throw new InvalidOperationException("Missing serialized blockSequence");
        var entries = new List<Entry>();
        for (int i = 0; i < array.arraySize; i++)
        {
            var asset = array.GetArrayElementAtIndex(i).objectReferenceValue as BlockData;
            var prefab = asset != null ? asset.prefab : null;
            var entry = new Entry
            {
                index = i,
                sourceDataPath = asset != null ? AssetDatabase.GetAssetPath(asset) : "",
                sourceDataGuid = asset != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)) : "",
                sourcePrefabPath = prefab != null ? AssetDatabase.GetAssetPath(prefab) : "",
                sourcePrefabGuid = prefab != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)) : "",
                assetName = prefab != null ? prefab.name : "",
                length = asset != null ? asset.zLength : 0f,
                prefab = prefab
            };
            entry.valid = prefab != null && !string.IsNullOrEmpty(entry.sourcePrefabGuid) &&
                          entry.length > 0f && !float.IsNaN(entry.length) && !float.IsInfinity(entry.length);
            entries.Add(entry);
        }
        return entries;
    }

    private static string PlacementId(int ordinal, int sourceIndex, float startZ, float endZ)
    {
        return string.Format(CI, "ACSEG_{0:000}_SRC_{1:00}_Z{2:0000000}_{3:0000000}",
                             ordinal, sourceIndex, Mathf.RoundToInt(startZ), Mathf.RoundToInt(endZ));
    }

    // Matches the BlockSpawner TrySpawnNext skip/advance/finite-cap loop, with an editor safety cap.
    private static PlanResult Simulate(IList<Entry> sequence, float startZ, float finiteMaxZ, bool loop)
    {
        var result = new PlanResult { cursor = startZ, limit = finiteMaxZ, sequenceIndex = 0 };
        if (finiteMaxZ <= 0f || float.IsInfinity(finiteMaxZ) || float.IsNaN(finiteMaxZ))
            throw new InvalidOperationException("Phase 2 requires an explicit finite course maximum; refusing indefinite editor placement.");
        if (sequence == null || sequence.Count == 0) return result;
        while (!result.exhausted && result.cursor < finiteMaxZ)
        {
            if (result.placements.Count >= MaximumPlacements)
                throw new InvalidOperationException("Refused >" + MaximumPlacements + " placements (runaway guard).");
            bool spawned = false;
            for (int attempt = 0; attempt < sequence.Count; attempt++)
            {
                if (result.sequenceIndex >= sequence.Count)
                {
                    if (loop) result.sequenceIndex = 0;
                    else { result.exhausted = true; break; }
                }
                int index = result.sequenceIndex++;
                Entry data = sequence[index];
                if (!Valid(data))
                {
                    result.warnings.Add("Skipping invalid BlockSpawner entry " + index);
                    continue; // Invalid entries do not advance Z, exactly as source TrySpawnNext().
                }
                float next = result.cursor + data.length;
                if (float.IsInfinity(next) || float.IsNaN(next))
                    throw new InvalidOperationException("Course Z overflow at entry " + index);
                var p = new Placement
                {
                    ordinal = result.placements.Count,
                    sourceIndex = index,
                    startZ = result.cursor,
                    endZ = next, // Whole final block retained past cap, just like BlockSpawner.
                    stableId = PlacementId(result.placements.Count, index, result.cursor, next),
                    blockDataGuid = data.sourceDataGuid,
                    prefabGuid = data.sourcePrefabGuid,
                    prefabPath = data.sourcePrefabPath,
                    prefab = data.prefab
                };
                result.placements.Add(p);
                result.cursor = next;
                spawned = true;
                break;
            }
            if (!spawned) result.exhausted = true;
        }
        return result;
    }

    private static PlanResult BuildPlan(out float start, out float cap, out bool loop)
    {
        var so = new SerializedObject(FindSpawner());
        start = ReadFloat(so, "initialSpawnZ");
        cap = ReadFloat(so, "maximumDistance");
        loop = ReadBool(so, "loopSequence");
        return Simulate(SourceEntries(so), start, cap, loop);
    }

    private static void RequirePrototype()
    {
        if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Cannot author course while playing/entering Play Mode.");
        var scene = SceneManager.GetActiveScene();
        if (scene.path != PrototypeScene || !scene.isLoaded)
            throw new InvalidOperationException("Open exact isolated scene first: " + PrototypeScene);
        if (AssetDatabase.AssetPathToGUID(OriginalScene) == AssetDatabase.AssetPathToGUID(PrototypeScene))
            throw new InvalidOperationException("Source and prototype have same GUID; refused.");
    }

    private static Transform FindRoot(bool create)
    {
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects().Where(g => g.name == RootName).ToArray();
        if (roots.Length > 1) throw new InvalidOperationException("Duplicate AuthoredEnvironment roots: " + roots.Length);
        if (roots.Length == 1) return roots[0].transform;
        if (!create) return null;
        var go = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        Undo.RegisterCreatedObjectUndo(go, "Create authored environment root");
        return go.transform;
    }

    private static int Count<T>(GameObject go) where T : Component
    {
        return go.GetComponentsInChildren<T>(true).Length;
    }

    private static List<string> Validate(PlanResult plan, int expectedCount)
    {
        RequirePrototype();
        var problems = new List<string>();
        var root = FindRoot(false);
        if (root == null) { problems.Add("Missing AuthoredEnvironment root"); return problems; }
        if (root.position != Vector3.zero || Quaternion.Angle(root.rotation, Quaternion.identity) > 0.001f ||
            (root.localScale - Vector3.one).sqrMagnitude > 0.000001f)
            problems.Add("AuthoredEnvironment root changed from identity transform");
        if (root.childCount != expectedCount)
            problems.Add("Expected " + expectedCount + " authored children, found " + root.childCount);
        var ids = new HashSet<string>();
        for (int i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (!ids.Add(child.name)) problems.Add("Duplicate child ID: " + child.name);
            if (i >= expectedCount || i >= plan.placements.Count)
            {
                problems.Add("Extra child: " + child.name);
                continue;
            }
            var p = plan.placements[i];
            if (child.name != p.stableId) problems.Add("Bad stable ID " + i + " " + child.name);
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject))
                problems.Add("Not a linked prefab instance " + i);
            var corresponding = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject) as GameObject;
            if (corresponding != p.prefab)
                problems.Add("Prefab source mismatch at segment " + i);
            if (Vector3.Distance(child.position, new Vector3(0f, 0f, p.startZ)) > 0.001f)
                problems.Add("World position mismatch at " + i);
            if (Quaternion.Angle(child.rotation, Quaternion.identity) > 0.01f)
                problems.Add("Rotation mismatch at " + i);
            if ((child.localScale - p.prefab.transform.localScale).sqrMagnitude > 0.0001f)
                problems.Add("Scale mismatch at " + i);
            if (Count<Collider>(child.gameObject) != Count<Collider>(p.prefab))
                problems.Add("Collider count differs from prefab at " + i);
            if (Count<Renderer>(child.gameObject) != Count<Renderer>(p.prefab))
                problems.Add("Renderer count differs from prefab at " + i);
            if (Count<MushroomLauncher>(child.gameObject) != Count<MushroomLauncher>(p.prefab))
                problems.Add("Launcher count differs from prefab at " + i);
        }
        return problems;
    }

    private static string WriteText(string fileName, string data)
    {
        Directory.CreateDirectory(AuditFolder);
        string path = Path.Combine(AuditFolder, fileName);
        File.WriteAllText(path, data);
        return path;
    }

    private static Manifest CreateManifest(PlanResult plan, float start, float cap, bool loop, int placed)
    {
        var result = new Manifest
        {
            prototypeScenePath = PrototypeScene,
            prototypeSceneGuid = AssetDatabase.AssetPathToGUID(PrototypeScene),
            originalSceneGuid = AssetDatabase.AssetPathToGUID(OriginalScene),
            spawnStartZ = start,
            finiteGenerationEndZ = cap,
            authoredEndZ = plan.cursor,
            sequenceLoop = loop,
            placedCount = placed,
            planCount = plan.placements.Count,
            placements = plan.placements
        };
        return result;
    }

    private static void WriteManifest(Manifest manifest)
    {
        // JsonUtility ignores [NonSerialized] prefab refs; stable GUIDs/paths/Z persist.
        File.WriteAllText(ManifestPath, JsonUtility.ToJson(manifest, true));
        AssetDatabase.ImportAsset(ManifestPath, ImportAssetOptions.ForceUpdate);
    }

    public static string DryRun()
    {
        float start, cap; bool loop;
        var plan = BuildPlan(out start, out cap, out loop);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("ordinal,source_index,start_z,end_z,length,prefab_guid,blockdata_guid,prefab_path,stable_id");
        foreach (var p in plan.placements)
            sb.AppendLine(string.Join(",", new [] {
                p.ordinal.ToString(CI), p.sourceIndex.ToString(CI),
                p.startZ.ToString("F2",CI), p.endZ.ToString("F2",CI),
                (p.endZ - p.startZ).ToString("F2",CI), p.prefabGuid, p.blockDataGuid,
                "\"" + p.prefabPath.Replace("\"","\"\"") + "\"", p.stableId
            }));
        var output = WriteText("F03_dry_run_source_sequence.csv", sb.ToString());
        var warningPath=WriteText("F03_dry_run_warnings.txt",
            "sourceScene=" + SceneManager.GetActiveScene().path + "\nstartZ=" + start +
            "\ncapZ=" + cap + "\nauthoredEndZ=" + plan.cursor + "\nloop=" + loop +
            "\nplanned=" + plan.placements.Count + "\n" + string.Join("\n", plan.warnings.ToArray()));
        return "DRYRUN PASS count=" + plan.placements.Count + ", start=" + start + ", cap=" +
               cap + ", authored end=" + plan.cursor + ", warnings=" + plan.warnings.Count +
               ", saved=" + output + "; " + warningPath;
    }

    private static void Must(bool condition, string title)
    {
        if (!condition) throw new InvalidOperationException("F04 editor self-test FAILED: " + title);
    }

    public static string RunPlanningSelfTests()
    {
        var validA=new Entry{index=0,valid=true,length=160,sourcePrefabGuid="A",sourceDataGuid="a"};
        var validB=new Entry{index=1,valid=true,length=160,sourcePrefabGuid="A",sourceDataGuid="b"};
        var no=new Entry{index=2,valid=false,length=0};
        var invalidNaN=new Entry{index=3,valid=true,length=float.NaN};
        var invalidInfinity=new Entry{index=4,valid=true,length=float.PositiveInfinity};
        var invalidNegative=new Entry{index=5,valid=true,length=-8};
        var tests=new List<string>();
        Action<bool,string> check=(condition,label)=>{Must(condition,label);tests.Add("PASS " + label);};
        var r=Simulate(new[]{validA,validB},0f,2360f,true);
        check(r.placements.Count==15&&r.cursor==2400f,"finite cap 2360 retains complete last block to 2400");
        check(r.placements[0].startZ==0&&r.placements[14].startZ==2240,"15 starts exactly 0..2240");
        check(r.placements[0].prefabGuid==r.placements[1].prefabGuid&&
              r.placements[0].stableId!=r.placements[1].stableId,"repeated prefab GUID has distinct stable instance IDs");
        r=Simulate(new[]{no,validA,invalidNaN,invalidInfinity,invalidNegative,validB},0f,320f,false);
        check(r.placements.Count==2&&r.placements[0].sourceIndex==1&&r.placements[1].sourceIndex==5,
              "null/missing and zero/NaN/Infinity/negative length skipped without Z advancement");
        check(r.placements[1].endZ==320f,"invalid entry skips do not shift the Z cursor");
        r=Simulate(new[]{no,invalidNaN,invalidInfinity,invalidNegative},0f,320f,true);
        check(r.placements.Count==0&&r.exhausted,"all invalid looping entries terminate safely");
        r=Simulate(new[]{validA,validB},0f,2000f,false);
        check(r.placements.Count==2&&r.exhausted,"non-looping sequence stops on exhaustion");
        r=Simulate(new[]{validA,validB},0f,225f,true);
        check(r.placements.Count==2&&r.cursor==320f,"capped distance retains final full 160-unit prefab");
        r=Simulate(new[]{validA},100f,320f,true);
        check(r.placements.Count==2&&r.placements[0].startZ==100&&r.cursor==420,
              "initial world Z offset and cap semantics");
        try {Simulate(new[]{validA},0f,0f,true);throw new Exception("unbounded accepted");}
        catch(InvalidOperationException) {tests.Add("PASS explicitly disallow unbounded Editor placement");}
        var output=WriteText("F04_editor_planning_self_tests.txt",string.Join("\n",tests.ToArray()));
        return "F04 PASS " + tests.Count + " tests -> " + output;
    }

    public static string PlacePrefix(int count)
    {
        RequirePrototype();
        float start,cap;bool loop;
        var plan=BuildPlan(out start,out cap,out loop);
        if(count<1||count>plan.placements.Count)
            throw new InvalidOperationException("PlacePrefix invalid count " + count);
        var root=FindRoot(true);
        if(root.childCount>count)
            throw new InvalidOperationException("Refusing stage regression: root has " + root.childCount + " children.");
        var errors=new List<string>();
        // Check existing prefix before making any changes. No automatic destructive replacement.
        for(int i=0;i<root.childCount;i++)
        {
            var p=plan.placements[i];
            var child=root.GetChild(i);
            if(child.name!=p.stableId || PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject)!=p.prefab)
                errors.Add("Existing segment " + i + " not a matching linked instance");
        }
        if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors.ToArray()));
        int before=root.childCount;
        for(int i=before;i<count;i++)
        {
            var p=plan.placements[i];
            var instance=PrefabUtility.InstantiatePrefab(p.prefab,SceneManager.GetActiveScene()) as GameObject;
            if(instance==null)throw new InvalidOperationException("InstantiatePrefab failed for " + p.prefabPath);
            Undo.RegisterCreatedObjectUndo(instance,"Author linked prefab " + i);
            instance.transform.SetParent(root,true);
            instance.transform.SetPositionAndRotation(new Vector3(0f,0f,p.startZ),Quaternion.identity);
            instance.transform.localScale=p.prefab.transform.localScale;
            instance.name=p.stableId;
        }
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        errors=Validate(plan,count);
        WriteText("F0"+(count==3?"5":count==11?"6":"7")+
                  "_placed_validation.txt","stage="+count+" before="+before+
                  " now="+root.childCount+" errors="+errors.Count+"\n"+string.Join("\n",errors.ToArray()));
        if(errors.Count!=0)throw new InvalidOperationException("Placement validation failed:\n"+string.Join("\n",errors.ToArray()));
        WriteManifest(CreateManifest(plan,start,cap,loop,count));
        // Save only the exact isolated prototype; do not alter build scenes or source gameplay.
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        return "STAGE " + count + " PASS placed=" + (count-before) + ", scene children=" + root.childCount +
               ", authoredEndZ=" + plan.cursor + ", cap=" + cap +
               ", original still separate. scene=" + SceneManager.GetActiveScene().path;
    }

    public static string ValidateCurrent()
    {
        RequirePrototype();
        float start,cap;bool loop;
        var plan=BuildPlan(out start,out cap,out loop);
        var root=FindRoot(false);
        int n=root==null?0:root.childCount;
        var errors=Validate(plan,n);
        var manifest=AssetDatabase.LoadAssetAtPath<TextAsset>(ManifestPath);
        if(manifest==null)errors.Add("Manifest asset missing");
        else
        {
            var obj=JsonUtility.FromJson<Manifest>(manifest.text);
            if(obj==null||obj.planCount!=plan.placements.Count||obj.placedCount!=n||
               Mathf.Abs(obj.finiteGenerationEndZ-cap)>0.001f)
                errors.Add("Manifest metadata mismatches scene and source plan");
            else for(int i=0;i<n;i++)
            {
                if(obj.placements[i].stableId!=plan.placements[i].stableId ||
                   obj.placements[i].prefabGuid!=plan.placements[i].prefabGuid)
                    errors.Add("Manifest identity mismatch at " + i);
            }
        }
        var summary="VALIDATE placed=" + n + " planned=" + plan.placements.Count +
                    " cap=" + cap + " end=" + plan.cursor + " errors=" + errors.Count;
        WriteText("F08_placement_validation.txt",summary+"\n"+string.Join("\n",errors.ToArray()));
        return summary+(errors.Count==0?" PASS":" FAIL: "+string.Join(";",errors.ToArray()));
    }

    public static string SaveReopenValidate()
    {
        RequirePrototype();
        var initial=ValidateCurrent();
        if(initial.Contains(" FAIL"))throw new InvalidOperationException("Before reopen validation failed: "+initial);
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        // Explicitly unload the prototype by opening the source scene, then return.
        EditorSceneManager.OpenScene(OriginalScene,OpenSceneMode.Single);
        var scene=EditorSceneManager.OpenScene(PrototypeScene,OpenSceneMode.Single);
        if(!scene.isLoaded||scene.isDirty)throw new InvalidOperationException("Prototype failed reopen or is unexpectedly dirty");
        var result=ValidateCurrent();
        if(result.Contains(" FAIL"))throw new InvalidOperationException("Reopen validation failed: "+result);
        var root=FindRoot(false);
        if(root==null||root.childCount!=15)throw new InvalidOperationException("Expected all 15 prefabs after reopen");
        var summary="F11 PASS save/reopen exactly 15 linked scene prefabs, manifest matches, fresh scene dirty="+scene.isDirty+"\n"+result;
        WriteText("F11_save_reopen_validation.txt",summary);
        return summary;
    }

    public static string OpenPrototype()
    {
        if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Cannot switch scene in Play Mode.");
        if(SceneManager.GetActiveScene().isDirty)
            throw new InvalidOperationException("Active scene has unsaved edits. Save or discard intentionally before switching.");
        var loaded=EditorSceneManager.OpenScene(PrototypeScene,OpenSceneMode.Single);
        Debug.Log("[AuthoredCourse] Fixed-mode prototype may be tested in Editor Play Mode. Full-course QA is pending; no player build has been authorized.");
        return "OPENED isolated authored prototype "+loaded.path+" with fixed-mode environment provider; Editor Play Mode tests are supported.";
    }

    public static string OpenOriginal()
    {
        if(Application.isPlaying||EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Cannot switch scene in Play Mode.");
        if(SceneManager.GetActiveScene().isDirty)
            throw new InvalidOperationException("Current scene has unsaved edits.");
        var scene=EditorSceneManager.OpenScene(OriginalScene,OpenSceneMode.Single);
        return "OPENED original production scene "+scene.path;
    }

    [MenuItem("Tools/FunGuy/Authored Course/00 Dry Run (No Scene Edits)")]
    private static void MenuDryRun() { Debug.Log("[AuthoredCourse] "+DryRun()); }

    [MenuItem("Tools/FunGuy/Authored Course/01 Planning Edge-Case Self-Tests")]
    private static void MenuTests() { Debug.Log("[AuthoredCourse] "+RunPlanningSelfTests()); }

    [MenuItem("Tools/FunGuy/Authored Course/10 Place Swamp 0-2")]
    private static void MenuSwamp() { Debug.Log("[AuthoredCourse] "+PlacePrefix(3)); }

    [MenuItem("Tools/FunGuy/Authored Course/20 Extend Through 10")]
    private static void MenuMiddle() { Debug.Log("[AuthoredCourse] "+PlacePrefix(11)); }

    [MenuItem("Tools/FunGuy/Authored Course/30 Complete All 15")]
    private static void MenuAll() { Debug.Log("[AuthoredCourse] "+PlacePrefix(15)); }

    [MenuItem("Tools/FunGuy/Authored Course/40 Validate Linked Placements")]
    private static void MenuValidate() { Debug.Log("[AuthoredCourse] "+ValidateCurrent()); }

    [MenuItem("Tools/FunGuy/Authored Course/50 Save Reopen Validate 15")]
    private static void MenuReopen() { Debug.Log("[AuthoredCourse] "+SaveReopenValidate()); }

    [MenuItem("Tools/FunGuy/Authored Course/60 Open Authored Prototype (Fixed Mode)")]
    private static void MenuOpenPrototype() { Debug.Log("[AuthoredCourse] "+OpenPrototype()); }

    [MenuItem("Tools/FunGuy/Authored Course/70 Open Original Gameplay")]
    private static void MenuOpenOriginal() { Debug.Log("[AuthoredCourse] "+OpenOriginal()); }
}
#endif
