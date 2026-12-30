# Changes before and up to 1.0.0

In detail, from the test versions. Players see the short CHANGELOG.md.

## 1.0.0

The first public release. What is new since the last test version, 0.1.1:

- Renamed from Base Doctor to Hearth Sense, with the new ID `xyz.alcan.hearthsense` and plugin folder `HearthSense`.
- One inspect key (F8) replaces F8, F9, F10 and F11. It shows the cause of what you're looking at for a configurable time, then fades out. Press it with nothing in view to check the whole area.
- New checks:
  - taming and breeding;
  - portals (unlinked, items that can't go through);
  - carts and ships;
  - station upgrades out of range;
  - fermenter time left;
  - rain wear, and rain getting through a leaky piece;
  - base zone and ward when inspecting.
- While building: plain-language reasons a piece won't place, and a check of the spot before placing a fire, bed, fermenter, beehive, station or sapling.
- Beehives always show honey, time to the next one, cover against the limit, and the night rest, not only problems.
- The hammer view and inspecting now use the same full smoke simulation, so the arrows stay the same when you press the inspect key.
- Performance: the smoke simulation now runs in small slices across frames (0.6 ms per frame by default, configurable), hover text only uses finished results, and support colours are re-lit a slice per frame. No more long frames from Hearth Sense in big bases.
- Pieces at fault are tinted as well as glowing, like the hammer highlight, so they show up on thatch in daylight. Windmill and beehive cover problems name what blocks them, including the ground, which cannot glow.
- One key, two ways: press F8 to sense something for a while, hold it to switch the hover details on or off for good (off by default).
- Smoke paths after a key press now use at most about 3 ms a frame (was 8 ms), spread over a few more frames. A collapse is linked to a removed piece for 30 s instead of 10 s.
- Changing a setting (or holding the key to switch the details) no longer throws away and redoes every smoke path; only smoke settings do.
- Removed the "6. Profiling" settings (Log Frame Cost, Run Smoke Benchmark); use a separate profiler mod instead.
- Smoke paths for a fire are no longer restarted from scratch when you press the key at another fire; the half-done run is kept and finished later.
- Finished smoke paths are kept by where the fire is and what stands around it, so a fire that comes back into view, is relit, or whose pieces are loaded again reuses its old path instead of simulating again. Doors swinging no longer count as a change.
- Next to nothing per frame when idle (details off, nothing sensed, no hammer): hover checks, support colours and smoke paths skip their per-frame work entirely.
- Pieces appearing or vanishing are handed on once per frame instead of one by one, so a base loading or unloading costs next to nothing.
- The build and destroy hooks do nothing at all unless support colours or smoke paths are in use.
- Recent collapses leave a ghost outline where the piece stood.
- Smoke: puffs now feel the same contact friction as in the game, so smoke creeps along ceilings instead of gliding, and the base lift matches Smoke.Awake exactly.
- Exit rings lie flat when smoke leaves upward through a roof hole and stand upright, facing out, when it leaves sideways through a wall gap or under the eaves.
- Keymaster support: when Keymaster is installed, the inspect key is registered through its hotkey API and can be rebound there. Nothing changes without it.
- Removing a piece with the hammer no longer does extra work, and touches less of the game.
- Cover is read from the game's own check, so a beehive, fermenter, bed or fire close to its limit is never judged differently.

## 0.1.1

- F11 pins what you're looking at: its hover text, support chain and highlights stay while you step back to follow
  the house down. Press again to let go; it lets go by itself if the piece is removed.
- With F10 on, smoke is simulated puff by puff like the game: spawn rate, blocked vent, per-puff sideways drift,
  fading lift and mass, sliding around pieces and puffs shoving each other, the puff limit and fade-out. The arrows
  follow tracer puffs through it, and smothering uses the game's 4-second blocked-vent rule. It only runs while F10
  is on and only reruns when nearby pieces change.
- Smoke only warns (red path, ring, vent arrow, hover line) when the trapped smoke would pile down to the fire and
  smother it. Trapped but harmless smoke is yellow.
- Smoke that hits a flat ceiling now drifts sideways to the nearest opening, like real puffs do, instead of
  stopping dead; smoke escaping beside a roof cap shows green.
- The vent marker is never straight above the fire, where rain would get in.
- Smoke no longer passes through roof planks: puffs pushed by the crowd are swept instead of teleported, and
  any puff overlapping a piece is pushed back out first.
- "Smoke is choking it" now uses the fire's own blocked state, so a brief puff over the vent no longer
  triggers it. A red arrow points from the fire to the piece above trapping the smoke, which glows. The "smoke building up" puff-count warning is gone.
- Fixed a NullReferenceException when deconstructing the piece you were looking at with the hammer.

## 0.1.0

- First build: hover diagnosis for fires and torches, fermenters, beehives, smelters, kilns, furnaces, windmills,
  crafting stations, beds and crops.
- Pieces at fault glow, and the game's 17 cover rays are drawn so you can see which gaps let weather in.
- Support view: hover a build piece with the hammer to see the pieces carrying it, the weak link, room left and
  the best fix using pieces you know. F9 colours all pieces around you by support. Collapse markers say why a piece
  fell, and are never left for pieces you removed yourself.
- Smoke paths: with the hammer out or F10, moving arrows show where each nearby fire's and smelter's smoke goes, and
  a red arrow marks where to cut a vent when it gets trapped. Fire hover text warns about trapped smoke early.
- German translation.
- Every check uses the game's own thresholds and check points, read from the current game code.
