# 05 — Geometry, prefabs and assets
[Back to handbook](README.md)

## Principle: preserve geometry that makes the course readable, remove invisible work
The biggest geometry win was **submission/shadow work** without removing visible scenery. Don't optimize by blindly decimating every tree. Use exact gameplay camera, static and real movement, and isolate each change.

## Step 1 — classify shadow casters
In Hierarchy filter MeshRenderer, select relevant objects with same prefab/material/mesh (within your level root). Mesh Renderer > Lighting > Cast Shadows = Off for validated tiny decorative objects. Keep Receive Shadows where needed. This controls the ShadowCaster pass; visible mesh and collision are unchanged. Do not use SetActive(false) for a shadow-only trial. Confirm changes on the actual renderer of every LOD (not just LOD0), preserve other unrelated flags, prefab overrides and materials. Save scene overrides if only one level differs; use a new prefab variant for approved reusable changes.

| Group | Saved change | Editor evidence | Visual evidence |
|---|---|---|---|
| Grass |364 scene overrides; 580 active grass, 0 cast after | BeforeSpring596→550, Spring612→564, Fall571→526, LateSwamp511→508 | .2389/.3781/0/0% significant |
| Coin bundle |All4 renderers per bundle Off; typical8 bundles/32 renderers |29–30 fewer draws across4 poses | ≤.0263%, restored identical |
| Lotus flowers |77 scene overrides; 91 flowers0 cast, 82 leaf casters kept |Spring530→524, Fall487→481 | no significant change at sampled views |
| Mushroom stems |Stem Off; cap On, all other components retained | Spring531→515, Fall481→463, LateSwamp470→470 | modest; keep landing grounding |

Numbers are **Editor draw submissions**, not actual GPU time or additive savings. Some settings already differ in main. Inspect current prefab first. Main WIP levels have no scene-local m_CastShadows overrides; some source direct MeshRenderers already Off, nested renderer settings require expanded audit. Apply only if caster is active/needed. 
![Actual grass A/B](Images/05_Grass_Comparison.jpg)

### Apply to spawned objects
Original grid profile `Assets/_Game/Funguy.MushroomRunner/ScriptableObjects/Config/Generation/GridCourseGenerationProfile.asset` and GridCourseStreamer prefab. Test created in SceneOptimizations:
- CoinBundle_NoCastShadows_Authored.prefab
- MushroomLauncher_StemNoCastShadows_Authored.prefab
- ChillingMushroom_StemNoCastShadows_Authored.prefab
- HolyMushroom_StemNoCastShadows_Authored.prefab
- GridCourseGenerationProfile_AuthoredOptimized.asset.
New profile references variants; no runtime scanner. Clone your current profile (not ours from older movement design), keep spawning chances, surface tags, difficulty and pool settings; change only prefab references. For mushrooms retain cap caster, collider, launcher, animation. Verify pooled objects reset correctly, material/mesh references remain shared, no physics change.

## Step 2 — LOD and distance culling
Use actual camera envelope: 70–90° vertical FOV in prototype, far200, following player8–10m behind, speed up to ~55–60m/s in controlled tests; actual high staged finale peakY66.8 not universal maximum. Main level cameras serialized FOV85.93/far200. New movement balance may differ.
- Near0–35m: full silhouette and mechanics; prioritize pads, landing surfaces, collision, close trunks.
- Mid35–80m: silhouette and useful shadows; keep recognizable tree shapes.
- Far80–160m: prefer genuine simpler meshes; carefully consider distant proxies only if visual/parallax safe.
- 160–200m: inspect actual camera frustum, high jump, wide FOV. Culling distance changes must not expose voids or pop geometry.
Use LODGroup thresholds (screen-relative), inspect actual transitions, crossfade can render two LODs temporarily. Avoid forcing lowest LOD based only on distance. Forced Aspen last LOD at30–180m saved57 draws/~350k submitted triangles but changed20.14% pixels, ugly mid-canopies. 80–220m saved ~244k tris but more SetPass; 120–220m drew more with modest visual change. All rejected. Aggressive far impostor/proxy trials rejected for silhouette/placement/cost risk. Crossfade/reachability and GRD validated but no blanket LOD override approved. Camera sweep cannot prove natural maximum-speed handoff. 
Don't remove far collision merely because rendering is far; gameplay may reach it next. Use physics layer/filter and grid queries; only simplify colliders with interaction tests.

## Step 3 — Materials, batching and import
Keep shared mesh/material assets for repeated trees/grass, SRP Batcher and GRD compatible; don't use renderer.material per copy (creates runtime instances) or one new material per block. Material variants only for useful visual groups, preserve shader keywords. Texture atlases reduce material variety; alpha-cutout grass can still cost large overdraw. Prefer tightly fitted geometry, reasonable grass density and UV packing; inspect Scene View overdraw and actual render pass. Transparent water/fog layers cost screen coverage, not triangle count alone. GRD On/Off/On benchmark documented chapter02. GPU Resident Drawer isn't a promise all renderers batch; validate real camera culler groups.
Texture import: choose platform-specific Max Size and appropriate compression, enable mipmaps for distant surfaces where acceptable, test shimmer/memory; global texture mip limit is separate from per-texture import overrides. Our Spring atlas copy preserved 2K/no mipmaps/DXT5 because source class; we did **not** adopt a global texture reduction, arbitrary mesh compression or texture streaming. Model import: keep needed normals/tangents, collider complexity, skin weights, animation bounds; optimize only after matching actual quality and target hardware. Never disable Read/Write for mesh that a runtime script needs; test memory impact separately.

## Step 4 — VFX, particles, scripts and pooling
Foliage wind was already shader-driven (~2,051 renderer slots) rather than thousands of scripts; preserve. Particle Systems under actual Spring/Fall/Swamp had18/12/8 active systems, none AlwaysSimulate (Automatic/PauseAndCatchup). Do not force all particle culling if essential gameplay VFX and camera transition need them. Use ParticleSystem culling mode as appropriate, bound screen occupancy and emission; avoid stacking fog/particles in same pixels. Main source has per-coin CoinMagnet LateUpdate and CoinIdleAnimation DOTween. Offscreen tween pause experiment was rejected and source restored, because simple fix didn't prevent actual offscreen updates. If CPU Profiler identifies this cost, design central camera-specific CullingGroup/proximity manager and verify pool reuse/attraction; no arbitrary disable or per-frame global searches. Existing mushroom/coin pooling retained. 
Frame Debugger actual historical Spring 249 events: opaque147, directional shadows27, depth/normals18, transparency9, bloom16, SSAO5, UI19, other8. Event count != milliseconds. Use this as a pass checklist, not a ranked timing profile.

## Step 5 — don't decorate to fill a budget
Four extra decoration pilots changed only .0215–.0899% significant pixels and added submissions. Rejected. Existing landscape remains. If you add a landmark in a new level, define what it contributes to orientation/interaction; keep near-route clarity and distant silhouette. Approve based on paired actual GPU timing and visible contribution, not simply estimated spare ms. No new overlapping shaft placement.

Sources: Phase10 G02, G03/G07, G04, G06, G08, G09/G10, G11; scene optimizations applied Nov15; Phase12 section sheet. 
