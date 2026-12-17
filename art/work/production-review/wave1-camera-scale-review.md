# Coalition wave 1 — in-game camera-scale review (2026-12-13, Heretic)

Gate for wave 2 per the five wave-1 manifests ("in-game camera review pending").
Method: `coalition-wave1-tripoint` scenario (tri-point map + the six review units
placed at the shot targets), `godot --path game -- --shots`, three scripted shots
at camera distance 22 (close) plus the shipped 60/80/90 shots (default zoom).
Shots: /tmp/rts-shots-wave1 (default zoom), /tmp/rts-shots-close (close-up).

## Verdict: PASS — camera scale reads correctly

- All five wave-1 GLBs load and render in game: grenadier, marksman, ghost
  (soldier meshes: head, torso, limbs, weapon props) and recon-buggy, sam-rover
  (vehicles: chassis, wheels, turret housing, antennae).
- Scale hierarchy correct: infantry ~45-65 px at distance 22; vehicles ~80-160 px;
  vehicles clearly larger than infantry. All units grounded with contact shadows.
- No z-fighting on units. Team tint applies (blue faction tint).
- Default zoom (60-92 on the 260x232 map): units render 6-15 px, consistent with
  the existing game feel; the 30v30 playtest case stays readable (T21 doc).

## Defects to record (none block wave 2)

1. Marksman: weapon prop sinks slightly below the foot plane (clipping artifact).
2. Ghost: antenna renders as a thin single-pixel spike (thin-geometry artifact).
3. Faction tint is heavily saturated at distance and hides model detail.
4. Rifleman rendered as a white capsule proxy IN THIS WORKTREE ONLY: game/assets
   here holds just the five wave-1 GLBs; rifleman.glb lives in the other checkouts
   (assets are Drive-synced per checkout, not tracked). Not a wave-1 defect.
5. White box/capsule proxies appear for scenario units without local GLBs.

## Repro

- Scenarios (untracked, kept for wave 2): content/scenarios/coalition-wave1-review.json
  (24x18 flat) and coalition-wave1-tripoint.json (tri-point + six review units).
- Shot distances were temporarily set to 22 in game/Main.cs ShotList for the
  close-up pass, then reverted.
