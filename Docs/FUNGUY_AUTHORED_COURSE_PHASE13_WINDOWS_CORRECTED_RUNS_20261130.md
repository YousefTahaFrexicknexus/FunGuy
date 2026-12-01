# FunGuy — corrected standalone Windows profiling, 2026-11-30
Branch Test-Great-Look. Dedicated authored prototype, RTX3060 DX12 native 1920x1080 PC/P07, scale1, MSAA2, 2 cascades, atlas2048, APV loaded, quarter bloom saved. New build Builds/Windows-Authored-Prototype/20261130-102215-repair/FunGuyAuthoredQA.exe succeeded 272.308s, 0 errors/18 warnings, 2,653,257,191 bytes reported. Original executable retained. See shader repair report for exact changes. Actual app.info and runtime confirm isolated FunGuyAuthoredQA product data. Global product restored FunGuy; ProjectSettings textual content identical to backup (line-ending/serialization bytes differ), git diff empty for ProjectSettings/QualitySettings/source Windows profile. Original scene SHA e355311c8c73d97a073106243fefa2caae7ae63ceb7fdd12d5426e55b191920a and BakingSet SHA fed338dbf1ef4a991773aea4c48db3ad4d7bf2dcd23d31696c9b9652bb621ac3 unchanged. Native Editor clean 18 roots/15 authored sections, timeScale1. No commit/adoption.

## Runtime acceptance of the shader repair
Both corrected fresh player processes completed exit0, 30 unique active materials, 93 wrapper slots, invalid0, no prior unsupported-shader log errors. Four actual 1080p screenshots per run; First Hammock/Spring/Fall/LateSwamp inspected, expected terrain/foliage/water/shafts rendered without pervasive error-magenta. Original Toon passes directly embedded in isolated two wrapper shaders with unchanged GUIDs and bake Meta; no rebake or original material edits. Old failed-shader run remains diagnostic, not accepted visual benchmark. Existing convex hull warnings and DX12 upload buffer diagnostic from first player remain separate follow-up if observable regression; 18 build warnings not claimed cleared.

## H06 — current player timings
First PID41216 exit0 elapsed108.338s, 19,931 unique timestamped frame records; repeat PID27384 exit0 elapsed93.467s, 20,237 unique records. Two separately launched processes, no OS reboot or cache eviction. Fixed phases settled2s plus .25s analysis trim; screenshot captures before measured phases. Actual camera/player position, speed, resolution and selected config in every record. FrameTimingManager timestamp dedup; CPU/GPU values may have frame-report lag; unscaled frame interval used for provisional 16.7ms misses. Fixed pose speed field reflects retained staged velocity, not travel; short moving samples separate. All ready records have APV1, 15 authored sections, 0 generated environment.
| Phase | Run | Samples | CPU p50/p95/p99 ms | GPU p50/p95/p99 ms | Frame p99/max ms | >16.7ms |
|---|---|---:|---|---|---|---:|
| Hammock | First |1090|4.197/5.441/6.492|4.088/5.361/6.355|6.500/25.319|1|
| Spring Medium A Z815 cam807 | First |1254|4.411/5.559/7.025|4.372/5.095/6.926|7.026/7.364|0|
| Fall Z1450 cam1442 | First |1361|4.086/5.200/6.579|4.052/5.226/6.568|6.579/7.032|0|
| Late Swamp Z1955 cam1947 | First |1379|4.162/4.577/5.519|4.000/5.244/6.193|5.526/7.117|0|
| Hammock | Repeat |1035|4.497/5.203/5.305|4.310/5.014/5.087|5.304/5.661|0|
| Spring Medium A Z815 cam807 | Repeat |1325|4.230/4.936/5.176|4.134/4.831/5.055|5.161/6.168|0|
| Fall Z1450 cam1442 | Repeat |1376|4.165/4.649/4.865|4.048/4.733/4.884|4.862/5.131|0|
| Late Swamp Z1955 cam1947 | Repeat |1380|4.167/4.186/4.357|4.039/4.527/4.762|4.355/4.648|0|
Short moving segments, First Spring346 samples Z818.943..837.819 frame p99 12.777/max63.617ms 4 misses; Fall404 Z1453.772..1472.464 p99 6.788/max7.389 0 misses; Late Swamp401 Z-.4..1978.632 includes reset to hammock, p99 6.857/max30.691 2 misses. Repeat Spring375 Z818.812..837.819 p99 5.629/max6.667 0; Fall400 Z1453.845..1472.464 p99 5.472/max6.111 0; Late Swamp408 Z-.435..1978.63 includes reset, p99 5.714/max19.977 1. Speed ranges and per-phase valid GPU sample counts in CorrectedComparison.json and both summary.json. Largest observed intervals in screenshot/stage settle phase (First192.4944ms Spring settle; Repeat103.6824ms Spring settle); screenshot capture itself can cause stalls, not normal gameplay attribution. Startup labeled phase First88 samples max50.6193/13 misses; Repeat85 max23.9114/1 miss; first timing records at player elapsed9.4883/2.8739, so early startup frames not measured. No reset-labeled timing rows because stage/reset request synchronous between sampled frames; cannot assert separate reset spike distribution. Prior H05 true death lifecycle remains valid. H06 development timing collection complete for this PC and these staged views; full-route human motion, absolute hitch attribution, thermal/Android testing and 60FPS signoff not complete.

## L01/H07 — measured startup and process memory
| | First | Repeat |
|---|---:|---:|
| Player realtime to READY (s) |10.219|3.326|
| Coordinator startup ms |4236.201|637.839|
| OS samples |56|48|
| Peak working set MiB |1001.39|993.27|
| Peak private bytes MiB |1617.29|1624.39|
| Peak dedicated GPU process MiB |559.02|567.67|
| Peak shared GPU process MiB |276.07|275.82|
| Unity allocated first hammock MiB |318.75–318.82|320.93–320.98|
| Unity allocated final hammock MiB |326.13–326.14|324.41–324.44|
Separate process PSAPI and Windows GPU process counters; sampled peaks not exact instantaneous peaks; Unity allocator is not total process RAM. Each run staged three biome→hammock resets, loaded APV, fixed15/zero generated; memory grew modestly within short observation, no claim of leak-free long sessions. First launch after corrected build vs warm repeat, not cold boot. Startup/restart measurement development gates L01/H07 complete, with early-start frame gaps, full hardware/leak/thermal and separate reset hitch timing explicitly deferred. No sector scene load observed (keep-loaded authored geometry); no per-sector disk streaming benchmark.

## S10 — real paired shaft GPU costs, overlap pending
Fixed actual Spring camera Z807, player815, same generated state, Medium/Off/Medium/Low/Medium sequence. GPU median ms:
First 4.372/3.921/4.372/4.193/4.377, bracketed Medium-Off delta0.451, Medium-Low0.181.
Repeat 4.134/3.957/4.307/4.035/4.154, bracketed Medium-Off delta0.264, Medium-Low0.196.
Thus current tested single shaft's measured incremental GPU median cost approximately .26–.45ms (Low saves ~.18–.20ms), not a guaranteed per-shaft linear cost. Medium16 retained, low/off rollback available. S10 largest-screen-occupancy and overlapping shaft stress not tested; S12 no new placement, G11 no new decoration. Prior rejected decor candidate changes .0215–.0899% RGB significant pixels; fixed-view headroom alone doesn't justify clutter. D09 preserve existing art and 72-cell bake, prior green-fill/flat ambient rejected, true physical three-way moving comparison pending. H15 explicit adoption remains open.

## Handover
Evidence work/authored-course-phase13-windows-20261130-repair/First-PlayerData and Second-PlayerData (frames/events/summary and actual PNGs), process-First/Second.csv, player logs, CorrectedComparison.json, launcher/collector scripts and build result. UpdatedTransferDependencies.csv 134 asset/meta/rollback paths, no missing; only two repaired wrapper shader hashes changed among prior native audit paths. Ignored paths remain transfer blocker (no gitignore/staging). Build script temporary settings restore verified textually. Remaining gates D09/S10/S12/G11/H15; no unapproved production migration. 
