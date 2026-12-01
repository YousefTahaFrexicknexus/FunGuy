# FunGuy World 1 and Vertical Slice GDD

**Version:** 1.0 — Pre-production plan  
**Date:** 18 November 2026  
**Project:** FunGuy / MushroomRunner  
**Platform:** PC, landscape  
**Implementation baseline:** All work in this plan is not started.  
**Purpose:** Define the World 1 experience and a practical plan for producing one representative level first, with coordinated 3D, Code, and Game Design work.

This is the planning baseline for four distinct levels, three playable characters, shared movement systems, a PC HUD, and the Autumn dog boss. Confirmed requirements define the intended result. Proposed directions provide material for design review. Undecided details remain explicit so production can proceed without treating guesses as approved rules.

## 1 Product vision and scope

FunGuy is a playful 3D movement-focused platformer for PC. Fast movement, readable routes, expressive characters, and skillful timing create the challenge. The world should feel welcoming and mischievous even when the player is mastering difficult movement. Failure should explain what happened and offer a clear next action.

The intended play loop is: enter a level, read the next movement challenge, traverse and collect coins, discover optional routes, recover through the agreed checkpoint rules, and reach a clear result. Autumn adds a pursuing dog whose attacks can be avoided or countered. The exact movement repertoire beyond the requirements below remains a design decision; historical prototype controls and tuning are references, not new commitments.

### 1.1 Status legend

| Label | Meaning |
| --- | --- |
| Confirmed requirement | Required intended design from the current brief; not a completion claim. |
| Proposed direction | A planning suggestion that needs approval before it becomes a production rule. |
| TBD / Decision required | A choice or value remains unresolved. See DEC IDs in Section 14. |
| Not started | Default implementation state for every task in this plan. |
| Implemented | Future state: work exists, but acceptance has not necessarily passed. |
| Verified / Accepted | Future state: the stated criteria have passed with recorded evidence. |

All task and acceptance boxes remain unchecked. A checked box must later identify the tested version, relevant setup, result, and evidence. A historical checklist does not complete a task here.

### 1.2 Delivery boundaries

| Milestone | Required scope | Decisions still needed |
| --- | --- | --- |
| First vertical slice | One representative level, complete from start to finish; Ground Slam, upper boundary, PC HUD, character presentation, and checkpoint integration. | Selected level; depth of Frog/Chick and unlock integration; whether the Autumn boss is included. |
| Full World 1 | Woods, Spring, Swamp, Autumn; all three characters and both unlock routes; hidden Swamp level; complete Autumn dog encounter and all outcomes. | Detailed level briefs, tuning, progression rules, and final reward. |

The slice is a complete player experience at its agreed scope. If its selected level is not Autumn, the full dog encounter remains a World 1 deliverable. If Autumn is selected but the boss is excluded, the slice completion gate and temporary ending must be explicitly approved; they do not redefine the finished Autumn level.

### 1.3 Proposed production sequence

1. **Define:** resolve slice scope, core movement, health, HUD meaning, rig contract, and the selected level brief.
2. **Prove:** establish a playable blockout with representative challenges, movement, checkpoint recovery, and readable HUD behavior.
3. **Produce:** replace approved blockout elements with final character/environment work and integrate feedback, presentation, and progression.
4. **Accept the slice:** complete the checks in Section 12 using an agreed PC test setup.
5. **Complete World 1:** develop the remaining level identities and progression, then validate the Autumn boss and the world-wide checks in Section 13.

These are dependency gates, not dates or staffing assignments. Final polish follows approval of the movement and route it must support.

## 2 World 1 level and environment overview

**Confirmed order:** Woods → Spring → Swamp → Autumn. Each level needs a distinct art identity, challenge identity, and five-stage difficulty curve. Changing foliage alone does not create a distinct level.

The following challenge directions are **proposals**, based on the draft's broad roles. They add no approved moving-platform, breakable-object, or enemy mechanic. Exact geometry, hazards, and quantities require DEC-02.

| Level | Initial art direction | Proposed challenge identity | Production emphasis |
| --- | --- | --- | --- |
| Woods | Dense trees, natural platforms, clear openings and woodland atmosphere. | Route reading and landing confidence: establish a readable next target before asking for precision. | Teach the agreed movement vocabulary with safe introductions and visible recovery. |
| Spring | Fresh vegetation, bright flowers, lively color and open reveals. | Movement rhythm: vary spacing and timing, then combine familiar actions into flowing sequences. | Maintain landing contrast against bright vegetation and effects. |
| Swamp | Darker vegetation, water, muddy terrain and concealed spaces. | Discovery and route choice: distinguish the main path from clues to an optional hidden route. | Keep hazards readable in low contrast; hidden content must be discoverable through intentional cues. |
| Autumn | Warm foliage, falling leaves and a coherent woodland finale. | Movement mastery under pursuit: combine learned challenges with readable dog warnings and counter opportunities. | Preserve attention for the dog, the next landing, and the escape route. |

Water, mud, fog and leaves are visual themes until their gameplay effects are approved. A water surface is not automatically a damage volume, and fog must not become an unannounced difficulty rule.

### 2.1 Initial five-stage level outlines

- **Woods:** introduce a readable route and basic movement; develop target spacing and route reading; combine the learned actions; present a final sequence using those same lessons; deliver a clear finish and result.
- **Spring:** introduce the level's rhythm in a forgiving space; develop timing variation; combine timing with the agreed route choices; deliver a sustained rhythm challenge; release pressure at the finish.
- **Swamp:** introduce main-route and optional-route visual language; develop discovery clues; combine exploration with movement; test the level's established movement demands; complete the main route independently of the optional hidden-level visit.
- **Autumn:** establish the environment and early pursuit cues; develop dog presence and teach attack reads; combine counter opportunities with familiar movement; stage the final pursuit/encounter; present defeat, escape/completion, or boss defeat distinctly.

These outlines describe progression intent. Level lengths, checkpoint spacing, mandatory actions, and the exact final sequences remain TBD. Optional content must not silently become a main-route requirement.

## 3 Level design template and review checklist

Use one brief per level, referencing the same shared feature IDs instead of copying mechanic specifications. GD-002 produces all four briefs; CODE-008 and 3D-001/002 depend on them.

| Brief field | Required entry before production approval |
| --- | --- |
| Identity and learning goal | What the player learns or masters, and how this differs from the other three levels. |
| Route and limits | Start, finish, main route, optional routes, play space, upper boundary, and unreachable/decorative areas. |
| Five-stage curve | Introduction, development, combination/mastery, final challenge, and completion; list the actions tested in each. |
| Challenge schedule | Each challenge's cue, required action, failure cause, safe response, and escalation from its previous appearance. |
| Checkpoints and recovery | Intended retry point and state restored after each failure; connection to GD-007. |
| Collectibles and secrets | Coin placement purpose, optional-route clues, and any unlock relationship. |
| Presentation | Palette, lighting, props, sound cues, landmark placement, and gameplay-camera readability. |
| Validation | Required characters, movement states, approved speed range, screen formats, and evidence to capture. |

**Review criteria for GD-002:** every stage has a purpose; new challenges receive a readable introduction; later challenges test combinations rather than unexplained new rules; the next required action remains visible from the actual gameplay camera; failure and recovery are understandable; completion occurs at the authored finish.

For each level, record the signature challenge, its escalation, and one comparison showing why it is not a reskin of another level. The first playable route must be reviewed before final collision-bearing art is approved.

## 4 Characters and unlock progression

| Character | Availability | Required identity and presentation |
| --- | --- | --- |
| Mushroom Guy | Initially available. | Clear starting-character identity and individual personality animation. |
| Frog | Unlockable. Route assignment TBD. | Distinct silhouette, idle, gesture/reaction, and selection feedback. |
| Small Chick | Unlockable. Route assignment TBD. | Distinct silhouette, idle, gesture/reaction, and selection feedback. |

### 4.1 Unlock routes

One unlockable character is earned by discovering and completing a small hidden level inside Swamp. The other is earned by reaching a coin threshold. Assignment, threshold, coin accumulation period, whether coins are spent or merely counted, and treatment of coins after failure are TBD (DEC-03). No character is assigned a route by this document.

The hidden level needs an entrance clue, entry conditions, its own challenge/completion signal, and a defined return route. Failure/retry rules and whether it shares Swamp checkpoints are TBD (DEC-04). It is part of full World 1 even when Swamp is outside the first slice.

Unlocks must persist once earned. The selected persistence model must prevent a repeat completion or repeated threshold event from producing inconsistent unlocks. Define reset/new-save behavior before validation; no cloud, account, or purchase requirement is implied.

### 4.2 Character selection

Each character needs an individual idle and at least one personality gesture or reaction. Selection gives immediate, unambiguous feedback and a smooth transition. Locked entries show their actual unlock condition; unavailable characters cannot enter gameplay. An earned unlock refreshes the screen without requiring an application restart.

Presentation animation must not change the active run's movement, health, or progression. The selected character must be the character that enters the level. Personality direction is TBD; no unapproved traits or new abilities are assigned.

**Acceptance:** a fresh profile exposes Mushroom Guy; locked characters show the approved conditions; each route unlocks only its assigned character; unlocks survive closing and reopening the game; each character has distinct presentation; the confirmed selection appears in gameplay. Character gameplay differences remain DEC-05, so visuals must not silently change movement rules.

## 5 Character rigging contract

**Confirmed strategy:** individual selection rigs are allowed. Gameplay uses a shared rig/rigging contract across Mushroom Guy, Frog, and Small Chick, with proportion handling and character-specific overrides where needed. Shared behavior does not require forcing identical anatomy onto every mesh.

GD-005, 3D-004, and CODE-002 must agree the contract before final gameplay animation production. The contract records scale and orientation, root/pivot, required movement states, animation parameters/events, contact references, attachment points, allowed mesh offsets, and how visual animation relates to the gameplay collision body. Exact skeleton topology and names remain implementation decisions.

Selection-to-gameplay transition preserves character identity without exposing presentation-only transforms or changing the gameplay collider unexpectedly. Ground Slam uses the same action and state interface across all characters. Body proportions and animation overrides must not alter the designed counter opportunity without an explicit gameplay decision.

**Acceptance matrix:** validate running, jumping, falling, landing, and Ground Slam for each character. Inspect deformation, feet/contact alignment where applicable, silhouette, animation transitions, and movement/collision alignment. Validate selection-to-gameplay transitions and recovery from interrupted animation states.

The slice requires a functional rig-contract check on all three characters. This may use representative meshes and motion tests; the required final gameplay/presentation polish for Frog and Small Chick is a separate slice-scope decision (DEC-01).

## 6 Ground Slam

**Confirmed inputs:** `S + Space` and `Down Arrow + Space` invoke the same downward slam action. The move needs clear motion, animation, impact feedback, and a return to valid control. Its dog-head counter is required; other enemy or environmental interactions are undecided.

| Rule | Requirement or decision |
| --- | --- |
| Activation | Allowed movement states, simultaneous/held-input interpretation, buffering, and conflict with jump are TBD. |
| Descent | Controlled downward action; exact speed, acceleration, gravity relationship, and horizontal momentum treatment are TBD. |
| Steering | Full, reduced, or disabled steering is TBD. |
| Interruption | Cancellation, ceiling contact, collision, damage, checkpoint, and level-end behavior require an explicit state transition. |
| Landing | Identify valid impact surfaces, impact event, recovery, and return-to-control rule; durations and re-input behavior are TBD. |
| Feedback | Readable slam pose, descent, landing response, audio and VFX synchronized with the actual impact. |
| Interactions | Dog-head counter follows Section 10. Other enemies, switches, breakables and surface effects are not committed. |

**State outline for specification:** eligible movement → activation → slam descent → valid impact → recovery → ordinary movement. Rejected input leaves the player in its valid current state. GD-006 must define all interruption exits and command priority before CODE-003 is accepted; this outline does not select airborne-only activation.

### 6.1 Acceptance criteria

- Both input combinations produce the same action under identical approved conditions.
- Disallowed activation states reject the action without losing normal control or consuming an unrelated action.
- Holding, pressing, releasing, and rapidly repeating the input follow the approved rules, including the overlap with jump.
- Descent and steering match the approved specification across all three characters; fast travel does not skip the intended impact/counter collision.
- One impact produces one gameplay event and one coordinated feedback response.
- Landing, damage, checkpoint reset, and level completion leave no stuck slam state or locked controls.
- Boss interaction uses the approved counter window; unsupported environmental interactions do not occur.

DEC-06 blocks final tuning and acceptance. It does not block character pose exploration or input/state planning.

## 7 Invisible upper movement boundary

An invisible upper boundary prevents the player from travelling above the intended maximum height. Contact must feel smooth and avoid abrupt stopping, unstable physics, visible wall geometry, or a trapped character.

GD-006 defines the height reference, limit, approach behavior, and interaction with movement. Exact height, global versus level/section configuration, and the handling of changing terrain elevation remain TBD (DEC-07). Do not reuse a prototype camera height or jump maximum as the production ceiling.

**Acceptance:** at the approved maximum upward motion, no character can cross the defined limit beyond the agreed collision tolerance; repeated contact causes no jitter, oscillation, or sideways impulse; the player can return to normal descent; Ground Slam transitions remain valid; respawn positions are legal; camera/animation remain readable. Run these checks at relevant level boundaries and with every approved upward movement source.

The implementation technique is open. A clamp, damping zone, collider, or other method is not approved merely by being named here. The final technique must meet the same observable checks.

## 8 Landscape PC HUD

Redesign the mobile-oriented presentation for a landscape PC game. Establish a readable information hierarchy and preserve the player's view of the route, landing areas, and dog warnings. No specific screen position, font size, or target resolution is locked yet.

| Element | Confirmed purpose | Decision before implementation acceptance |
| --- | --- | --- |
| Level progress | Communicate progress toward the authored finish and the farthest progress reached during the current run. | Current position, run-best value, or both; metric and checkpoint/run reset semantics. |
| Speed bar | Retain speed information and the speed system while adapting presentation to PC. | Displayed velocity measure, scale/range, label, and distinction from multiplier. |
| Multiplier bar | Retain multiplier information/system and show its current state clearly. | Tier/fill meaning, transitions, feedback, and approved gameplay values. |

### 8.1 Progress semantics

DEC-08 must settle the bar's behavior, including backwards movement, checkpoint teleport, optional routes, hidden-level entry/exit, restart, and final completion. The run-best record and current-position readout are separate concepts even if the final visual design combines them.

**Proposed direction:** a current-position fill plus a persistent run-best marker would make a checkpoint setback visible while retaining the player's furthest reach. This is a candidate for review, not the chosen display rule. Define what starts a new run before specifying when the marker resets.

Progress must reference the authored finish rather than multiplied score, a terrain block's visual end, or a generator endpoint that does not equal the finish. The metric may be route distance or another approved measure; a world-Z formula is not assumed for branching routes.

### 8.2 HUD acceptance

Match the display against controlled gameplay values at start, mid-level, retreat, checkpoint respawn, restart, and finish. Confirm the approved run-best behavior and optional-route treatment. Speed and multiplier must remain distinguishable and reflect their agreed sources. At every agreed PC resolution, aspect ratio, and UI scale, labels and bars remain legible and avoid covering the next landing or attack cue. Validate keyboard focus, selection screens, and return to gameplay.

The actual health/damage and boss-health presentation remains DEC-10/13. The HUD must communicate damage and outcomes coherently, but a permanent boss health bar is not currently required.

## 9 Checkpoints and progression state

Checkpoint rules connect movement, unlocks, HUD state, and the boss. GD-007 must define a single state policy before these systems are accepted. A checkpoint retry, a fresh run, and application relaunch are different events and must not share reset behavior accidentally.

| State | Required treatment |
| --- | --- |
| Player position and movement | Restore to a legal checkpoint pose and valid movement/animation state; approved velocity and input reset rule TBD. |
| Player health | Dog bite removes exactly one health unit. Starting/maximum health, other damage, invulnerability and replenishment rules TBD. |
| Coins and unlock progress | Earned unlocks persist; coin collection, spending, retry duplication and run/session accounting TBD. |
| HUD progress | Follow DEC-08; never count a teleport as travelled progress merely because position changed. |
| Speed and multiplier | Retain the systems; exact checkpoint/reset values require an explicit rule. |
| Boss | Health/counters, phase, attack, position, and re-entry policy require DEC-11. |
| Completion and rewards | Report the chosen outcome consistently; prevent repeat result/reward events from one completion. |

If a dog bite is fatal, player defeat is the terminal outcome. Whether any checkpoint transition appears before that result, and how simultaneous damage/finish/counter events are ordered, require explicit decisions. A fatal bite must not unintentionally start a new active boss cycle.

## 10 Autumn dog boss

**Working name:** World 1 Dog Boss. Final name TBD. The dog is huge, fast, goofy, and mistakenly thinks the player is a ball. It is playful in motive and dangerous in action. The encounter belongs to the end of Autumn in the full World 1 scope.

### 10.1 Introduction and recurring presence

The player hears heavy running footsteps nearby. The dog appears alongside, making its scale and pace clear. It sometimes overtakes the player, barks, and veers off to the side ahead. This teasing may recur before an attack. After a successful counter, the dog can again be seen running nearby before the next sequence.

The encounter must preserve route visibility while establishing the dog's personality. Repetition frequency, encounter start position, camera treatment, and whether any player control changes occur are TBD. Do not assume a separate arena or a cinematic control lock.

### 10.2 Main attack and warning

Rustling ahead signals the dog's approach; fog/visibility may also change. A danger indicator may be environmental, UI-based, or combined. Game Design, 3D, and Code must agree a warning that identifies the threat early enough to react at the approved movement speeds.

When the player enters the attack trigger/range, the dog emerges and lunges quickly to bite. The telegraph must precede the damaging opportunity rather than arrive with it. Trigger placement, warning duration, lunge range/speed, and damaging window remain TBD (DEC-09).

Fairness review must include high-speed approaches, checkpoint re-entry, reduced visibility, optional routes near the attack, and overlap with other hazards. A warning is not accepted from a static screenshot alone.

### 10.3 Counterplay

**Jump counter:** the player lands on the dog's head during the attack opportunity and damages it. The allowed approach, valid head region, and player rebound/recovery are TBD.

**Ground Slam counter:** the player collides with the dog's head during its upward headbutt-like motion, before the bite sequence completes and before the dog returns to the ground. The active timing, collision references, and resulting player motion must be playtested. Being in Ground Slam does not automatically make every contact safe.

A successful counter damages the dog, plays a clear hurt response/noise, and makes it leave the immediate encounter. The dog then returns to its running-alongside behavior before another attack sequence, unless the counter defeated it. Counter damage, required number of counters, vulnerability duration, and repeated-contact handling require DEC-10.

One valid counter must not cause multiple damage events from repeated overlap. Bite and counter collision arbitration, including same-frame contacts, must be specified explicitly rather than left to incidental animation timing.

### 10.4 Underground alternate attack

Sometimes the dog emerges from underground with its mouth open. This variant requires an advance, readable cue and a safe opportunity to react. Frequency, eligible locations, trigger condition, ground treatment, head timing, and whether jump/slam use identical counter rules remain TBD (DEC-12).

The attack cannot be accepted until it is demonstrably reactable in its actual route context. It must not spawn damaging contact on top of the player without a valid response window.

### 10.5 Bite and checkpoint consequence

A successful bite removes one health unit and resets the player to a checkpoint, subject to the fatal-outcome rule in Section 9. The player needs clear damage feedback and a readable return to control. Health units must not be called lives unless the health model explicitly makes them equivalent.

DEC-11 specifies whether boss damage persists, whether the sequence restarts, where the dog re-enters, and when warnings resume. Include attack cancellation, stale hitbox cleanup, repeated bites, and checkpoint placement in that decision. Do not silently assume the whole boss resets or that all progress is retained.

### 10.6 Encounter state outline

This is an implementation planning outline. State names may change; the required behavior must remain traceable.

| State | Visible behavior | Exit and decision notes |
| --- | --- | --- |
| Dormant | No active encounter attack. | Authored Autumn encounter entry; trigger TBD. |
| Presence | Footsteps, alongside running, overtaking, bark and side departure. | Repeat or enter warning; cadence TBD. |
| Telegraph | Forward rustle/danger cue, optional fog; underground cue for that variant. | Eligible player trigger/range after the approved reaction opportunity. |
| Attack | Tree-side lunge or underground emergence; valid damage and counter windows. | Counter, bite, miss/dodge, or terminal event. |
| Counter response | One boss damage event, hurt feedback, retreat/disappearance. | Boss defeated, or re-entry to Presence. |
| Miss recovery | Player evades and dog finishes its attack. | Safe return path and delay TBD; no stale damage volume. |
| Checkpoint recovery | Bite feedback and approved player/boss state restoration. | Re-entry warning/presence rule TBD; defeat terminates play. |
| Terminal result | Player defeat, escape/completion, or boss defeat. | Present one final outcome and stop active attacks. |

Pause, loading, and interruption handling must freeze or cancel gameplay consistently. The result arbiter must resolve simultaneous finish, fatal bite, and defeating counter according to the approved priority rule (DEC-13).

### 10.7 Three end outcomes

| Outcome | Required result |
| --- | --- |
| Player defeated | End the level/run and present loss according to the health rules. |
| Finish reached with dog alive | End the level as a distinct escape/completion outcome. Boss defeat is not required for this valid result. |
| Dog defeated | End the level with a boss-defeat outcome and grant the selected special recognition/reward. |

An achievement is a reward candidate, not a commitment. Final reward, repeat-earning policy, save behavior, and any effect on later progression are TBD (DEC-14). Escape and boss defeat must not share indistinguishable result presentation.

### 10.8 Dual rig strategy

**Rig A** is the simplified distant/alongside presentation: running, overtaking, barking and veering away. **Rig B** is the detailed close attack/head presentation: jaw, bite, upward head movement, counter contact and hurt response.

Both must preserve the same apparent character, scale, silhouette, direction, motion, materials and personality. Stage the handoff so the player cannot see a duplicate dog, teleport, scale jump, or competing active hit areas. Rig B exposes reliable gameplay references for the bite and head counters. Visual animation alone is not the collision contract.

3D-006 and CODE-009 define the handoff and attack lifecycle together. Maximum close-up fidelity, distant cost, and rig budgets depend on the agreed PC target (DEC-15). No bone count or performance result is assumed.

### 10.9 Boss acceptance

- Introduction includes audible footsteps and readable alongside/ahead behavior with the intended goofy tone.
- Every bite entry, including underground, has an approved cue and a demonstrated response opportunity across the supported speed range.
- Jump and Ground Slam counters work only in their approved windows on all three characters; each successful event applies damage once.
- A nonfatal counter triggers hurt feedback, retreat and a valid next sequence; a defeating counter produces the terminal result.
- Bite removes exactly one health unit per accepted event, and checkpoint recovery follows the approved persistence policy.
- Dodges and missed attacks cannot leave an active hitbox, stuck state, or unavailable route.
- Defeat, escape and boss defeat each stop combat and produce their distinct result, including simultaneous-event cases.
- Rig handoffs preserve visual continuity and one active gameplay representation.
- The approved reward is granted according to its persistence and repetition rules; restart cannot accidentally duplicate it.

## 11 Production workstreams

All tasks below are **Not started**. IDs remain stable across revisions. “Depends on” identifies decisions or deliverables required for final acceptance; early sketches or technical exploration may proceed while those dependencies are open. Acceptance in feature sections is reused rather than duplicated.

### 11.1 Game Design

- [ ] **GD-001 — Lock slice scope.** Record selected level, included characters/polish, unlock coverage, boss inclusion, and temporary ending if needed. **Accept:** one explicit inclusion/exclusion matrix resolves DEC-01.
- [ ] **GD-002 — Produce four level briefs.** Use Section 3 and approve a distinct challenge identity and five-stage curve for each. **Depends on:** GD-005/006 movement envelope. **Accept:** each brief has a start, finish, route, checkpoint plan and observable challenge review; resolves DEC-02.
- [ ] **GD-003 — Specify unlock progression and the hidden level.** Assign both characters, coin rules, secret entry/challenge/return and persistence. **Accept:** fresh-save, retry and already-unlocked cases have unambiguous outcomes; resolves DEC-03/04.
- [ ] **GD-004 — Define character personalities and selection behavior.** Specify idle, gesture, selection and locked feedback per character. **Accept:** 3D can animate each brief without inventing personality requirements.
- [ ] **GD-005 — Define shared movement and rig needs.** Resolve character parity/differences, required moves, PC controls beyond slam, camera needs and gameplay rig contract with 3D/Code. **Accept:** all three use an agreed behavior/state matrix; resolves DEC-05.
- [ ] **GD-006 — Specify Ground Slam and the ceiling.** Complete Section 6 rules and the boundary profile. **Depends on:** GD-005. **Accept:** input priority, movement, impacts, interruptions and limits are testable; resolves DEC-06/07.
- [ ] **GD-007 — Define health and checkpoint state.** Complete Section 9 for retry, restart and relaunch. **Accept:** all listed state has an explicit reset/persist rule, including fatal bite handling; resolves the health portion of DEC-10 and DEC-11.
- [ ] **GD-008 — Approve HUD behavior and layouts.** Choose progress semantics and readable landscape layouts; preserve speed/multiplier systems. **Depends on:** GD-005/007. **Accept:** sample states cover start, retreat, checkpoint, hidden level and finish; resolves DEC-08.
- [ ] **GD-009 — Specify the dog encounter.** Define attack schedule, telegraphs, windows, counter/bite arbitration, damage and underground variation. **Depends on:** GD-002/005/006/007. **Accept:** every state and attack has a reaction, recovery and exit rule; resolves DEC-09/10/12.
- [ ] **GD-010 — Define endings and recognition.** Specify all three result presentations, event precedence, reward and persistence. **Depends on:** GD-007/009. **Accept:** escape remains valid and simultaneous terminal events resolve once; resolves DEC-13/14.
- [ ] **GD-011 — Set validation targets and review results.** Agree hardware, resolutions, performance budget, usability checks and playtest recording. **Depends on:** GD-001. **Accept:** Section 12/13 checks have an agreed setup and evidence format; resolves DEC-15/16.

### 11.2 3D Art and Animation

- [ ] **3D-001 — Establish four environment art briefs.** Define palette, lighting, landmarks, foliage, props and route contrast for each theme. **Depends on:** GD-002. **Accept:** side-by-side views distinguish all four and preserve the next gameplay target.
- [ ] **3D-002 — Produce level environments.** Build approved play surfaces and supporting scenery for the slice, then remaining levels. **Depends on:** 3D-001, GD-002, CODE-008 blockout validation. **Accept:** authored geometry supports each route without obscuring hazards or creating unintended shortcuts.
- [ ] **3D-003 — Produce three playable character models.** Establish silhouettes, proportions and gameplay scale. **Depends on:** GD-004/005. **Accept:** characters remain identifiable in the gameplay camera and fit the agreed collision/rig contract.
- [ ] **3D-004 — Build shared gameplay rig support and motion sets.** Validate run, jump, fall, land and slam per character. **Depends on:** GD-005/006, 3D-003, CODE-002 contract. **Accept:** Section 5 matrix passes without deformation or contact defects.
- [ ] **3D-005 — Animate character selection.** Build individual rigs where needed, idles, gestures, reactions and transitions. **Depends on:** GD-004, 3D-003, CODE-005 interface. **Accept:** every required selection state reads clearly and transitions to its gameplay identity.
- [ ] **3D-006 — Produce the dog and both rigs.** Establish oversized/goofy design, running Rig A and attack/head Rig B. **Depends on:** GD-009, CODE-009 contract. **Accept:** head/bite references work and handoff preserves scale, direction and silhouette.
- [ ] **3D-007 — Animate dog behavior and encounter cues.** Produce running/overtaking/bark, side exit/re-entry, bite, upward head exposure, underground emergence, hurt and retreat. **Depends on:** 3D-006, GD-009/010. **Accept:** windows align with gameplay and both attack warnings are readable in motion.
- [ ] **3D-008 — Produce gameplay feedback and presentation assets.** Ground Slam impact, damage/counter effects, HUD artwork and outcome presentation; coordinate audio assets and triggers with Code. **Depends on:** GD-006/008/009/010. **Accept:** feedback identifies the event without concealing landing targets or warnings.
- [ ] **3D-009 — Validate presentation across the agreed PC matrix.** Review all characters, environments, rig handoffs and effects in motion. **Depends on:** integrated work and GD-011. **Accept:** visual defects and budget overruns are resolved or explicitly recorded as blockers.

### 11.3 Code

- [ ] **CODE-001 — Establish the movement and input foundation.** Implement the approved player controls/state interface and connect speed/multiplier behavior retained by the brief. **Depends on:** GD-005. **Accept:** behavior matches the approved model; UI reads authoritative values without owning gameplay state.
- [ ] **CODE-002 — Integrate the gameplay rig contract.** Support character meshes/proportions and approved overrides. **Depends on:** GD-005, 3D-003/004 contract. **Accept:** Section 5 matrix passes on all three; switching characters leaves no stale state.
- [ ] **CODE-003 — Implement Ground Slam.** One action for both input combinations, with motion, interruption and impact handling. **Depends on:** CODE-001/002, GD-006, 3D-004/008. **Accept:** Section 6 criteria pass.
- [ ] **CODE-004 — Implement the invisible ceiling.** Use the approved per-world/level/section policy. **Depends on:** GD-006, CODE-001/003. **Accept:** Section 7 checks pass for every character and upward movement source.
- [ ] **CODE-005 — Integrate selection, unlocks and saves.** Bind presentation, coin route and hidden-level completion to persistent character availability. **Depends on:** GD-003/004/005, 3D-005. **Accept:** Section 4 fresh-save, unlock, relaunch and selection checks pass.
- [ ] **CODE-006 — Implement checkpoint and health state.** Restore the agreed player/progression state and separate retry from new-run reset. **Depends on:** GD-007, CODE-001/005. **Accept:** Section 9 state policy passes, including repeated failure and fatal events.
- [ ] **CODE-007 — Implement the landscape PC HUD.** Connect progress, run-best, speed and multiplier to approved sources and layouts. **Depends on:** GD-008, CODE-001/006/008, 3D-008. **Accept:** Section 8 sample-state and screen-format checks pass.
- [ ] **CODE-008 — Integrate level routes, secrets and endings.** Connect authored starts/finishes, checkpoints and the hidden-level transitions. **Depends on:** GD-002/003/007 and approved blockout. **Accept:** every included route can be completed and its actual finish matches progress/result logic.
- [ ] **CODE-009 — Implement the dog lifecycle and rig handoff.** Build Section 10 states, triggers, appearance transitions and attack cleanup. **Depends on:** GD-009, 3D-006/007 contract, CODE-006/008. **Accept:** the dog can cycle through presence, both attack variants and recovery without duplication or a stuck state.
- [ ] **CODE-010 — Implement dog damage and counterplay.** Integrate bite, jump/slam windows, collision arbitration and checkpoint boss state. **Depends on:** CODE-003/006/009, GD-007/009. **Accept:** Section 10 damage and counter criteria pass for every character.
- [ ] **CODE-011 — Implement terminal outcomes and rewards.** Resolve loss, escape and boss defeat, including persistence and same-frame cases. **Depends on:** GD-010, CODE-005/008/010. **Accept:** one correct result and the approved reward behavior per completion.
- [ ] **CODE-012 — Validate the integrated experience.** Exercise the required scope, reset/save paths and performance on the agreed PC setup. **Depends on:** GD-011 and applicable task completion. **Accept:** Section 12 or 13 has recorded results; unresolved critical defects block acceptance.

### 11.4 Integration handoffs

Approve the shared movement/rig contract before final slam and character polish; approve playable routes before final environment placement. Resolve HUD/reset semantics and boss timing/hit references jointly before integration acceptance. Joint contracts are shared deliverables, not circular prerequisites that each discipline must finish alone. Attach them to the relevant task IDs.

## 12 Integrated vertical slice acceptance

Acceptance applies only after DEC-01 defines the slice. Scope-dependent exclusions must be recorded explicitly; an unresolved requirement cannot be marked passed or silently removed. All required gameplay work remains not started.

- [ ] **VS-01 Scope:** selected level, character/polish coverage, unlock coverage, boss inclusion and completion gate are recorded (GD-001).
- [ ] **VS-02 Complete level:** the selected route works from start through all five difficulty stages to its approved finish, with final environment identity and signature challenge (GD-002, 3D-001/002, CODE-008).
- [ ] **VS-03 Characters:** Mushroom Guy is fully playable; all three pass the functional rig-contract matrix; additional character polish and selection meet the agreed scope (3D-003/004/005, CODE-002/005).
- [ ] **VS-04 Movement:** both Ground Slam inputs, ordinary movement, landing/recovery and ceiling behavior pass their feature checks (CODE-001/003/004).
- [ ] **VS-05 HUD:** progress semantics, run-best, speed and multiplier remain correct through movement, failure and finish at supported screen formats (CODE-007).
- [ ] **VS-06 Recovery and progression:** included checkpoint, health, coin, unlock and save flows pass retry/restart/relaunch cases (CODE-005/006/008).
- [ ] **VS-07 Boss if included:** both attacks, both counters, all three outcomes, checkpoint policy and rig handoffs pass Section 10; otherwise the approved slice exclusion and ending are documented (CODE-009/010/011).
- [ ] **VS-08 Presentation:** characters, route, feedback and warnings are legible in actual movement; no critical rig, visual, animation or UI defects remain (3D-009).
- [ ] **VS-09 Performance and playtest:** agreed hardware, resolution and budgets are measured; playtest observations support readability, recovery and difficulty goals; blocking findings are resolved (GD-011, CODE-012).
- [ ] **VS-10 Acceptance record:** identify tested version, scope, test setup, results, evidence and remaining nonblocking issues. Do not substitute an unchecked plan for this record.

## 13 Full World 1 completion

- [ ] **W1-01 Four levels:** Woods, Spring, Swamp and Autumn are complete in order, with distinct art/challenge identities and reviewed five-stage curves.
- [ ] **W1-02 Full roster:** all three characters have complete gameplay motion, selection personality, locked/unlocked presentation and validated shared-rig behavior.
- [ ] **W1-03 Both unlock routes:** the hidden Swamp level and coin route work with final assignments, threshold, persistence and retry rules.
- [ ] **W1-04 Shared mechanics:** Ground Slam and ceiling behavior pass in all four levels with all characters, including boundary and interruption cases.
- [ ] **W1-05 HUD and recovery:** progress, speed, multiplier, health feedback and checkpoint behavior remain correct throughout the world and secret transitions.
- [ ] **W1-06 Autumn finale:** all Section 10 boss criteria pass, including underground emergence, both counters, both rigs, all terminal outcomes and reward persistence.
- [ ] **W1-07 World progression:** level availability, transitions, replay and post-World-1 endpoint follow the approved DEC-16 policy.
- [ ] **W1-08 Final quality:** integrated gameplay, presentation and agreed PC performance checks pass; critical defects and unresolved acceptance dependencies are closed.

World completion requires full scope. Passing a slice check does not automatically pass the same feature in every other environment or with every later interaction.

## 14 Decisions and risks

### 14.1 Open decision register

All entries are open unless resolved in a later recorded revision. No owner or due date has been assigned.

| ID | Decision required | Blocks final acceptance of |
| --- | --- | --- |
| DEC-01 | Slice level; boss inclusion; Frog/Chick polish and playable scope; unlock coverage; any temporary ending. | GD-001, VS-01 and scope-dependent work. |
| DEC-02 | Final signature challenges, hazards, geometry, lengths and difficulty curves for all levels. | GD-002, 3D-001/002, CODE-008. |
| DEC-03 | Character-to-unlock assignment; coin target, spend/count model, accumulation and retry persistence. | GD-003, CODE-005. |
| DEC-04 | Hidden Swamp entry, challenge, failure/retry, completion and return flow. | GD-003, CODE-005/008. |
| DEC-05 | Character movement parity/differences, non-slam controls, camera behavior and gameplay rig contract. | GD-005, 3D-003/004, CODE-001/002. |
| DEC-06 | Slam activation, input priority, movement, steering, recovery, interruptions and non-boss interactions. | GD-006, CODE-003. |
| DEC-07 | Ceiling height/reference, scope, approach response and validation tolerance. | GD-006, CODE-004. |
| DEC-08 | HUD progress metric/current-versus-best display; run definition/reset; speed/multiplier meanings and layout. | GD-008, CODE-007. |
| DEC-09 | Dog name/art reference, introduction pacing, main-attack cues, range, timing and fairness criteria. | GD-009, 3D-006/007, CODE-009. |
| DEC-10 | Health model; boss damage/counter count; jump/slam windows, hit areas, collision priority and player recovery. | GD-007/009, CODE-006/010. |
| DEC-11 | Checkpoint placement/state rules, boss persistence, re-entry, fatal bite and player reset state. | GD-007, CODE-006/010. |
| DEC-12 | Underground attack frequency, location, cue, trigger and counter rules. | GD-009, 3D-007, CODE-009/010. |
| DEC-13 | Outcome presentation, simultaneous-event priority and any boss-health display. | GD-010, CODE-011. |
| DEC-14 | Boss-defeat recognition/reward and repeat/persistence rules. | GD-010, CODE-011. |
| DEC-15 | PC hardware, screen formats/UI scales, frame-time/memory budgets and performance acceptance method. | GD-011, 3D-009, CODE-012. |
| DEC-16 | Level access/replay/transition policy, World 1 endpoint, and playtest success criteria. | GD-011, CODE-008/012, W1-07/08. |

**First decisions to resolve:** DEC-01 selects what to finish first; DEC-05/06 establish the movement/rig foundation; DEC-02 defines the selected route; DEC-10/11 define failure and recovery; DEC-08 defines HUD meaning. Boss-specific decisions become early dependencies if the boss is included in the slice.

### 14.2 Production risks

- **Scope growth:** three polished characters, a secret level and the boss can exceed a one-level slice. Control through the explicit DEC-01 matrix while preserving full World 1 commitments.
- **Art before movement approval:** finished geometry or animation may not fit the final movement/counter window. Review blockouts and shared contracts before final production.
- **Unfair attack reads at speed:** a warning that works slowly may fail at maximum approach speed. Test the full approved movement envelope and checkpoint re-entry.
- **Rig and collision mismatch:** character proportions and dog handoffs can make a visible counter differ from the actual hit area. Review motion and gameplay references together.
- **State disagreement:** health, coins, multiplier, progress and boss damage may reset differently by accident. Use one explicit retry/restart/relaunch policy.
- **Unmeasurable completion:** “smooth,” “fair,” and “performant” need agreed setups and criteria. Define these before signoff; leave results unchecked until measured.
- **Historical assumptions:** prototype tuning, biome order and completed optimization logs may be mistaken for this plan's requirements. Resolve against the current brief and keep evidence separate.

## 15 Source traceability and change log

### 15.1 Source basis

| Source | Role in this GDD |
| --- | --- |
| SRC-01 Final GDD prompt | Required World 1 design, document structure, deliverables and documentation-only constraints. |
| SRC-02 Markdown working draft v0.3 | Product tone, feature detail, initial environment directions and production checklist context. |
| SRC-03 Word working draft v0.3 | Companion presentation/content reference; not a separately approved later design. |
| SRC-04 User clarification on 18 November 2026 | This work is a plan; treat implementation tasks as not started. |
| SRC-05–12 Project background references | Movement/HUD/reset terminology, level endpoint caveats, and historical prototype context; no acceptance credit. |

See `FUNGUY_GDD_SOURCE_AUDIT.md` for exact paths, review coverage, dates/status and conflict handling. The four-level order and Autumn naming follow the current brief. Historical generated-course layouts, tuning values, performance results and completed prototype checkboxes are not adopted as production decisions or completion evidence.

### 15.2 Change log

**Version 1.0 — 18 November 2026:** established the pre-production baseline from v0.3; added proposed distinct level challenge outlines, stable task/decision/acceptance IDs, dependency handoffs, detailed boss state and checkpoint policies, separate slice and World 1 gates, and source traceability. Clarified health versus lives, the required boss slam counter, conditional slice scope, and current-versus-best HUD progress. All work remains unchecked; tuning and unresolved choices remain TBD.

**Documentation boundary:** this release plans future work. It makes no implementation, playtest, performance or acceptance claims and does not authorize implementation changes, builds, branch changes or commits.
