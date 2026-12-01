# Phase 10 G04 — Far-background proxy investigations (2026-11-17)

**Branch:** Test-Great-Look. **Scene:** Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity. **MCP:** local Unity 8090. **Decision: REJECT both pilots; no scene edits retained.** The G04 investigation is complete as a negative experiment, not proof an impostor passes production C08 requirements.

## Geometry and eligibility
At real SpringMain, gameplay Camera Z807, FOV70, shadow range120 and far clip200, the authored scene contains 15 fixed environment segments. The authored hierarchy has 2,601 active MeshRenderers; 296 renderer bounds intersect the gameplay camera frustum, 137 have forward minimum Z at least camera+85 and 88 also have maximum Z less than camera+195. PrefabUtility's nearest prefab-instance lookup returned null on the duplicated/unpacked authored objects; using it to decide collider safety is incorrect.

An Aspen Tree 01A at transform Z969.72 has world canopy bounds approximately 128×235×129m, proving object origin distance is NOT sufficient for far impostor classification. Selected a genuinely noninteractive Aspen 03C in FrontSide at (-19,1.3,970.16), zero child Colliders; LOD0 material contains bark+foliage with 1136 triangles, LOD1 792; its actual world bounds center(-16.16,45.05,967.94) and size59.49×100.51×60.04, with closest Z937.92, or **130.9m ahead of the Camera**.

## Runtime reversible candidate comparisons
Each trial disabled only the original tree's two MeshRenderers, saving original Renderer.enabled values in Editor SessionState, spawned one top-level runtime pilot root with an in-memory mesh, used its existing original materials, and restored 2/2 renderers afterwards. Neither proxy casts shadows. No colliders, materials, original prefabs, GI/APV, scripts, pipeline assets or scene structures were edited.

| Exact Spring camera view | Proxy complexity | PC Editor draws median baseline / proxy / restored | PC Editor SetPass median baseline / proxy / restored | Game-camera RGB>=12/255 changed | Decision |
|---|---:|---|---|---:|---|
| SpringMain Camera Z807 / FOV70 | 3-tier volumetric 3D tree, 40 triangles (16 bark +24 foliage) | 511.5 / 518 / 510 | 244 / 246 / 244 | 0.13464% at 766×511 | Reject: more submissions despite cheaper mesh |
| Same camera | Crossed, double-sided card, 16 triangles (8 bark +8 foliage) | 511 / 517.5 / 511.5 | 244 / 245.5 / 244 | 0.16044% at 766×511 | Reject: more submissions and weak tree silhouette |

Each paired baseline/restored screenshot was **pixel-identical**, confirming reversible restoration. Native submitted triangle totals fluctuated by thousands despite frozen camera; do not claim concrete GPU triangle throughput or GPU milliseconds from mesh polygon counts.

## Camera steering and alternate-camera evidence
A direct Camera.transform/FOV mutation at one editor call was overwritten by Cinemachine before screenshot: the purported SpringYaw4FOV90 attempt was **invalid** (audited Camera still yaw358.06/FOV70). Its stored images may not be used as valid FOV90 evidence; original camera was explicitly restored.

Instead, use native positioned-screenshot captures at exact XYZ/rotation, 640×427, capturing actual yaw358.06 and +4° yaw2.06. Baseline yaw0 vs yaw4 images differed on 73.819% of pixels at RGB>=12/255, so this actually tested different views:

| Native positioned camera | 40tri 3D vs original, RGB>=12/255 | 16tri card vs original, RGB>=12/255 | Restored vs original |
|---|---:|---:|---:|
| Spring XYZ(0.5,20.3,807) yaw358.06 | 0.07538% | 0.09660% | 0% |
| Same position yaw2.06 (+4°) | 0.07062% | 0.09807% | 0% |
| Side diagnostic XYZ(103.84,45.05,967.94) aiming at tree | 0% | 0% | 0% |

**Important:** Side view was obscured by other foliage, so zero delta is NOT proof of side silhouette safety. Camera-rendered positioned PNGs omit GameView overlay, and the frozen tests are NOT continuous-play camera parallax, bounce, 90° FOV, native toon-water reflection or real GPU time.

Native camera frustum reachability audit at this pose: Camera enabled/intersecting target; SlingShotCamera inactive/nonintersecting at its current pose (depth938 greater than its far200); **CharSelectCamera inactive but target's AABB intersects its current frustum** (FOV60, far1000, projected depth~992). Thus extra-camera safety is NOT verified and should not be assumed.

## Evidence and decisions
Raw assets/scripts/capture files in work/authored-course-phase10-g04-20261117/:
- G04_Spring70_ABA.json, G04_SpringCard70_ABA.json, native 766×511 screenshot triples and PixelMetrics JSON
- G04_PositionedThreeView_ABA.json, G04_PositionedThreeView_PixelMetrics.json, G04_Card_ThreeView_PixelMetrics.json and positioned 640×427 captures
- G04_TrialLowPolyAspen03C.cs, G04_TrialCrossCardAspen03C.cs, G04_RestoreAspenTrial.cs
- G04_AltCameraReachability.cs, G04_FrustumQualificationFunnel.cs and bounds census

Preserve the original Aspen LOD tree; existing flat one-sided card already failed earlier C07 side/shadow tests, and neither new volumetric/card scene replacement improved native Editor submissions. G04 can be marked **exploration complete / rejected**, not a passed visual or performance replacement. Future adoption needs moving gameplay, FOV90, actual shadows/reflections and hardware GPU measurements. Move to independent Phase11 P01 matrix; G11 remains waiting on measurable GPU decor budget. No build or Git commit.
