# Level Flow

A Unity editor tool for finding, replacing, shuffling, and randomizing hierarchy objects.

## Install and open

1. Import `LevelFlowTool.unitypackage` using **Assets > Import Package > Custom Package**, or copy the source distribution's `Assets/LevelFlow` folder into your project's `Assets` folder. Use one method.
2. Let Unity finish compiling.
3. Open **Tools > Level Flow**. Dock the window wherever convenient.

Targets **Unity 2022.3 LTS and newer**. Uses built-in UI Toolkit and editor APIs; no extra packages are needed. The `Editor` folder keeps the tool out of player builds. Keep the scripts, UXML, and USS together if you move them.

## Search

- **Keyword:** match the GameObject name with Contains or Equals, optionally case sensitive. Empty keywords are rejected.
- **Prefab / Same Prefab:** find roots instantiated from the exact prefab asset, including nested instances. Variants remain distinct.
- **Prefab / Prefab Family:** find roots sharing the same original base prefab, including sibling variants. This is what “similar” means here; it is not a visual or name-based similarity check.
- **Tag:** choose one of your project's tags.
- **Include inactive:** enabled by default.

**Search** reports the match count and leaves the selection as it is. **Search & Select** replaces the hierarchy selection with the matches. A zero-result search clears the selection when using Search & Select. The window also shows the current selected GameObject count.

Search covers all loaded scenes. In Prefab Mode it covers only the open prefab's contents, including its root; surrounding scene context and the prefab editing environment are excluded. Project assets are never search results. Prefab searches return instance roots, not every child of a matching instance.

## Replace

Select hierarchy objects, then drag one or many prefab assets from the Project window onto the drop area. Add, edit, or remove individual list slots as needed. Fill or remove empty slots before replacing. Duplicate entries count once.

Each target gets one randomly chosen prefab, with equal probability per unique prefab. New objects stay connected to their prefab assets.

| Transform mode | Result |
| --- | --- |
| Identity | Local position `(0, 0, 0)`, rotation `(0, 0, 0)`, scale `(1, 1, 1)` |
| Use Replaced Object | Copy the target's local position, rotation, and scale |
| Override | Choose independently for position, rotation, and scale: Prefab, Replaced Object, or Custom |

**Prefab** uses the saved local transform of the prefab asset. **Custom** exposes a vector for that property; rotation uses Euler degrees. All replacement transforms are local to the retained parent.

Replacement keeps the target's name, active state, tag, layer, parent, scene, and sibling order. It removes the old object and its children. Old components, child objects, static flags, and external references are not transferred or remapped. The replacement contains the prefab's own components and children.

The Prefab Mode root cannot be replaced. Unity's inherited prefab children must be edited in their owning prefab; the tool rejects these targets without unpacking them. Outermost prefab instances and removable added overrides can be replaced. Circular nesting is rejected before changes begin.

## Shuffle

Select at least two editable targets. Enable any combination of Position, Rotation, and Scale, then click **Shuffle selected**.

Each enabled property uses an independent random cycle: every target receives another target's stored value. All original values are used exactly once for each property. Identical source values can make a shuffle appear unchanged. Checking all three independently rearranges position, rotation, and scale; it does not keep transform triples paired.

Position and rotation use the chosen **World** or **Local** space. Scale always uses local scale. Unchecked properties keep their values.

## Randomize

Enable any combination of Position, Rotation, and Scale, then enter the ranges and click **Randomize selected**.

- Position and rotation take minimum and maximum vectors. Position is an absolute coordinate, not an offset; rotation is sampled as Euler angles in degrees.
- Scale takes a minimum/maximum vector in **Per Axis** mode.
- **Uniform** scale takes two floats. Each target gets one sampled number on all three axes.
- Reversed endpoints are sorted per axis. Equal endpoints fix that axis to a single value. NaN and infinity are rejected.
- Position and rotation use World or Local space; scale is always local. Disabled properties are untouched.

## Selection, saving, and Undo

All edits operate on the current hierarchy selection. If both a parent and its descendant are selected, only the parent is edited; its hierarchy moves with it. Assets, locked or hidden objects, and objects outside the current editing stage are excluded. The window shows the effective target and skipped counts.

Each Replace, Shuffle, or Randomize action is one Undo step and supports Redo. Replacement validates the batch before changing it; unexpected failures roll back the operation. Transform edits record prefab overrides. Use the tool in Edit Mode and save scenes or prefabs normally; Prefab Mode Auto Save follows your Unity setting.

## Validation

The tool is intended for Unity 2022.3+. The included release was compiled and tested using Unity 6000.3.13f1; Unity 2022.3 was not installed on the validation machine. See the accompanying `Validation.md` for the final test results.

API references: [Prefab stages](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/SceneManagement.PrefabStage.IsPartOfPrefabContents.html), [exact prefab source paths](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot.html), [prefab instantiation](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PrefabUtility.InstantiatePrefab.html), [creation Undo](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Undo.RegisterCreatedObjectUndo.html).
