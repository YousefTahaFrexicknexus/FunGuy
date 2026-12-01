# FunGuy

**World 1 and Vertical Slice**  
PC • Planning outline • v1.1 • 18 November 2026

## World 1

1. **Woods** — Woodland introduction.
2. **Spring** — Bright, lively scenery.
3. **Swamp** — Atmospheric exploration and a hidden level.
4. **Autumn** — Warm foliage and the dog boss finale.

Distinct art, challenges, and difficulty progression for each level.

**First vertical slice:** one complete level. Level choice and boss inclusion remain open.

## Characters

- **Mushroom Guy** — Starting character.
- **Frog and Small Chick** — Unlockable characters.
- **Unlock routes** — Hidden Swamp level / coin threshold. Assignment and amount TBD.
- **Character select** — Personality idles, gestures, selection reactions, locked/unlocked states.
- **Rigs** — Individual selection rigs as needed; shared gameplay rig contract.

## Gameplay and HUD

- **Ground Slam** — S + Space / Down Arrow + Space.
- **Invisible ceiling** — Smooth upper movement limit.
- **PC HUD** — Level progress, farthest progress this run, speed, and multiplier.
- **Checkpoints** — Player recovery and progression persistence.

## Autumn dog boss

**Huge, fast, goofy. Thinks the player is a ball.**

- **Introduction** — Heavy footsteps, alongside running, overtaking, barking, side exits.
- **Attacks** — Rustling and danger warnings before a bite lunge; underground emergence variant. Optional fog changes.
- **Counters** — Jump onto the head; timed Ground Slam during its upward head motion, before the bite ends and the dog lands.
- **Hit response** — Hurt sound, retreat, then return alongside.
- **Player bitten** — Lose one health unit and reset to a checkpoint.
- **Outcomes** — Player defeated / escape with dog alive / boss defeated.
- **Boss defeat reward** — Special recognition; reward TBD.
- **Two rigs** — Simplified running rig + detailed attack/head rig.

## Production checklist

### 3D

- [ ] Woods, Spring, Swamp, and Autumn environments.
- [ ] Mushroom Guy, Frog, and Small Chick models.
- [ ] Character selection rigs and personality animations.
- [ ] Shared gameplay rig and movement animations, including Ground Slam.
- [ ] Dog model, two rigs, and encounter animations.
- [ ] HUD artwork, gameplay effects, and attack cues.

### Code

- [ ] Ground Slam and upper movement boundary.
- [ ] Character selection, unlocks, and saving.
- [ ] PC progress, speed, and multiplier HUD.
- [ ] Levels, hidden level, checkpoints, and health.
- [ ] Dog encounter, counterplay, damage, and rig transitions.
- [ ] Level outcomes and boss reward.

### Game Design

- [ ] First vertical-slice level and scope.
- [ ] Four distinct level layouts and difficulty curves.
- [ ] Hidden Swamp level and character unlock rules.
- [ ] Movement, Ground Slam, and upper-limit rules.
- [ ] HUD meaning, checkpoint rules, and progression.
- [ ] Dog attacks, counter windows, balancing, and reward.

### Main decisions still open

Slice level and boss inclusion • Unlock assignments and coin target • Movement tuning and ceiling height • Current versus farthest progress display • Boss timing, damage, checkpoint state, and reward.
