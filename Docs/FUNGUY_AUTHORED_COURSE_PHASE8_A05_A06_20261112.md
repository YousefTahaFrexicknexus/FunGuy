# FunGuy — Phase 8 A05 GI contributor pilot / A06 probe receiver setup

**Date:** 2026-11-12 · **Project:** `D:/Work/FunGuy` · **Branch:** `Test-Great-Look`  
**Scene:** `Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity`

**Outcome:** A05 **PARTIAL / OPEN**: safe two-rock fixed-geometry GI pilot configured, but actual baked colour contribution remains unverified due to the Toon material's missing Meta pass; A06 **COMPLETE**: two stationary prototype rock instances now use **Receive GI = Light Probes** and settings persisted through save/reload. No bake, player build, restart, source prefab edit or Git commit.

## A05 — eligible small fixed-rock contributor pilot

Re-inspected the active Editor scene and read the native MeshRenderer settings before modification. The two selected rock prefab *instances* are separate fixed scenery on either side of the first Spring lily pad, both from the unchanged source asset `Assets/Toon Fantasy Nature/Prefabs/Rocks/TFF_Rock_Large_03A.prefab`:

| Trial renderer name | Bounds center | Hierarchy | Previous flags | New flags |
|---|---|---|---|---|
| `TFF_Rock_Large_03A` | `(-16.310,-0.820,816.720)` | `AuthoredEnvironment/ACSEG_005_SRC_05_Z0000800_0000960/--- Foliage ---/LeftSide` | None | Contribute GI |
| `TFF_Rock_Large_03A (3)` | `(16.998,0.570,815.282)` | `AuthoredEnvironment/ACSEG_005_SRC_05_Z0000800_0000960/--- Foliage ---/LeftSide (1)` | None | Contribute GI |

Both candidates were enabled, had valid meshes, **zero Rigidbody and Animator/Animation components anywhere in their ancestor hierarchy**, and started with `receiveGI=Lightmaps` and `lightProbeUsage=BlendProbes`. Only their *scene instances* received `StaticEditorFlags.ContributeGI`; their original source prefab, transforms, materials, UVs, shaders, colliders and LOD settings were not changed.

The global scene had **one pre-existing GI-contributor renderer** outside the two selected candidates; its settings were preserved. Scene-wide ContributeGI renderer count went from **1 to 3**, exactly the two intentional additions. **Zero of the 184 `TFF_Lotus_*` or `WaterBlock` renderer objects** have ContributeGI after this change. The source water, moving pads, and runner were not edited. No duplicate bake-only copies, replacement renderers or proxy meshes were introduced.

**Crucial limitation:** both selected rocks use the shared `Toon/TFF_CustomToonOutline` shader and `TFF_Atlas_1A_D` material, for which `Material.FindPass("Meta") == -1`. An additional active-scene audit of surface candidates overlapping Spring found **zero active compatible Meta-pass renderers**, although some inactive `PlayerPath` instances have URP/Lit materials with a Meta pass. This does **not** prove black/bad baked albedo, but it prevents approval of correct coloured bounced-light contribution without a controlled bake and lightmapper/albedo inspection. The two-rock pilot can be used to test geometric occlusion and static placement, but **do not expand GI flags to the canopy or whole course** yet.

Unity's APV guidelines require Contribute Global Illumination for bake contributors and recommend Receive Global Illumination = Light Probes for probe-lit renderers: <https://docs.unity.com/en-us/engine/6000.3/manual/lighting-overview/lighting/probevolumes/use>. Unity's lightmapping documentation also stresses static-contributor selection and shader support: <https://docs.unity.com/en-us/engine/6000.7/manual/lighting-overview/direct-and-indirect-lighting/lightmapping/baking-before-runtime/lightmapping>.

**A05 remains open** until actual rock albedo/Meta handling and the small pilot bake can be judged. Do not treat the two flags alone as successful green bounced lighting.

## A06 — APV receiver mode: persisted

For each pilot rock, changed only the scene-instance MeshRenderer setting:
- `receiveGI: Lightmaps → LightProbes`
- `lightProbeUsage: BlendProbes` **retained**
- Shared material: `TFF_Atlas_1A_D` **retained**
- Static flag: `ContributeGI` only, not Navigation Static, Occluder Static, Reflection Probe Static, or Batch Static.

Recorded prefab-instance modifications on the prototype scene only. After a scene save, Unity once again normalized two unrelated prefab font overrides. These were restored exactly (`89.45` and `135.2`) by comparing against the pre-action scene backup. The final YAML diff contains **only two `m_StaticEditorFlags: 1` overrides and two `m_ReceiveGI: 2` overrides** for the selected rock instances. There are no other prefab overrides or font changes.

After explicitly reopening the saved scene from disk, Unity verified **both** rock instances were still enabled, Contribute GI, Receive GI = Light Probes, BlendProbes, using the original Toon material. The full scene reported clean (`scene.isDirty=false`), prototype local APV volume present, the original PC pipeline active, unchanged directional sun Euler `(77.6474,90,90)`, and saved volumetric shaft 16 samples. No lightmap/probe bake was running.

**A06 passes its specific configuration/persistence completion check.** This does not demonstrate the actual light contribution on the rocks or moving runner. That requires baked probes and remains A04/A07/D09 work.

## Evidence and backup

All investigation and scripts are in `work/authored-course-phase8-20261112/A05_GI_pilot_20261112/`:
- `baseline_hashes.json` and `prototype_scene_before_A05.unity` preserve the exact pre-pilot scene and protected source asset hashes.
- `scene_candidates.tsv` and `active_meta_candidates.txt` contain read-only candidate audits.
- `verify_rock_targets.csbody.txt` records fixed-rock safety checks.
- `A05_A06_set_pilot.csbody.txt` applies only guarded scene-instance changes.
- `A05_scene_intended_only.diff` proves four intentional prefab overrides and no other scene differences.
- `reload_and_verify.csbody.txt` validates the on-disk persistence and dynamic exclusion.

**No baked GI colour should be expected in gameplay yet.** Production PC renderer and pipeline, source prefabs, original gameplay scene, sun orientation, and shaft material remain unchanged. Next executable action is **A05** actual GI albedo/Meta pilot validation with an authorized isolated bake or alternate *prototype-owned* Meta-capable contributor strategy. Until then leave A05 open and avoid multiplying unverified static GI flags.