# sim/combat — acquire, fire, damage, death, guard

Tick step 4 (see `../CONTEXT.md`). `CombatSystem.Step(units, orders, tick)` per tick, in store order:
1. skip units killed this tick;
2. attack-movers without a live target auto-acquire the nearest enemy in sight (ties → lowest id); an attack-mover whose route has finished stops attack-moving and guards from there, also when it already has a target in sight but out of reach (it used to stand there for good);
3. guard (T05, armed units only) — hold, chase, return:
   - idle (no order, no target) → hold; nearest enemy in sight → `Guarding`, `GuardAnchor` = where it stood;
   - guarding past the leash (`1.5 × Sight` from the anchor), or nothing left in sight → `Returning` with a `MoveOrder` to the anchor; no acquiring on the way; arrival → idle again;
   - immobile armed units (speed 0) fire in range only and never chase;
   - any player order (`move`, `attack-move`, `attack`, `stop`) clears target, attack-move and guard state (`OrderSystem.Disengage`);
4. tick down the weapon cooldown;
5. target in `Range + radii` → deal `Damage × DamageMatrix[DamageType, target.Armor]` (floor 1 — chip, never bounce) on cooldown; out of range and not attack-moving → issue/refresh a chase `MoveOrder` to the target (navigation moves them);
6. dead target → clear target (attack-movers resume route; plain attackers drop the order; guards re-acquire or return).

Events (T09, when given the world): one `Shot` per hit (subject = shooter, target = victim, amount = damage applied) and one `Death` per kill (subject = dead unit, target = killer, faction = dead unit's).
Step 6 cleanup: `UnitStore.DespawnDead()`. No RNG, no floats — fights are replays.
Defense buildings fire too: a building with a `weapon` (content) gets it in its profile with sight = range (coastal guns: `stats.sight` 16, range 42-45, so past 16 they hit only ships a friend sees, and let go when nobody does); once built it shoots the nearest enemy in range, drops a target that leaves range, never moves and never guards/returns (`CombatSystem.Guard`, building branch). Test: `DeployTests.A_built_guard_turret_shoots_enemies_in_range_and_never_moves`.

Guard state is not in the state hash directly; it shows up through positions and HP. Scenario: `content/scenarios/guard-hold.json`.
Weapon/HP/sight/faction/armor/damageType numbers come from `content/units/*.json` via `UnitProfile` (sim/units).
`DamageMatrix` cells are design canon (`docs/factions/counter-matrix.md`) — do not tune them here;
naval-extension cells not in canon stay 1.0, cross-domain engagement is a targeting fact, not a multiplier.
Targeting (T25): `CanHit` = the weapon's `targets` (unit file `weapon.targets`: ground / air / sea; a
weapon without the field is ground-only) include the target's domain — air needs `air`, naval needs
`sea`, hover is hit by `ground` or `sea`, land units and buildings need `ground`. Acquire skips what
it can't hit; an explicit attack on one is dropped. Hand-built test profiles hit everything.
Spotted fire: a weapon that shoots further than its owner sees also acquires what any friend sees, inside its
range (`FiresOnSpotted`): mobile guns at anything, turrets only at ships. So artillery needs a scout to outrange a
turret, and a coastal gun needs one to use its reach. On an attack-move such a gun halts while its target is in
range (`../navigation` `StandsToFire`) instead of driving into the turrets it outranges.
Bridges (T26, `BridgeSystem.Step`, right after CombatSystem in step 7): bridges live in
`../world` `BridgeStore`, not the roster — no faction, never auto-acquired, never counted by the
match. A unit with `BridgeTarget` (set by a `bridge` command) and no unit target works on it:
armed units that can hit ground walk into `Range + radius + 0.5` of the nearest bridge cell and
fire on cooldown (`Damage × DamageMatrix[type, Structure]`, floor 1; event `BridgeHit`); at 0 hp
it collapses (event `BridgeDown`): cells turn to water (`GameMap.SetBridgeIntact`, ships still
pass, paths across re-plan), land units standing on it die (`Death`, killer = the last shooter),
attackers drop the job. Engineers (`Unit.Engineer`, role `engineer`) walk to a damaged or fallen
bridge and within 1.5 cells mend it to full in one touch and are consumed (event
`BridgeRepaired`); on a sound bridge they drop the job. A bridge job is an order: no guard
auto-acquire while it lasts. Static guns never chase a bridge. Tests: `../tests/BridgeTests.cs`.
Owned verbs (T29, `docs/factions/owned-verbs.md`, knobs in `OwnedVerbs.cs`): **Marking** — the step
opens with `RefreshAuras` (post-move positions): aura sources (`MarkRadius`: Comms Rig 8, Spotter
Drone 7, Sensor Command 14) mark living unphased enemies in radius until tick + 30, but only while
their faction has a finished aura building (the Sensor Command network gate); a `MarksOnHit`
weapon (Rifleman) marks what it hits until tick + 40. A hit on a target marked by the shooter's
faction does ×1.25 after the matrix cell (before the chip floor). Binary, no stacking. Line of
sight is not modelled yet (radius only). **Phase** — a phased unit (tick < `PhaseUntilTick`) is
never acquired, can't be hit (an attack on it waits, it isn't dropped) and can't fire (bridges
included); it still moves. Tests: `../tests/OwnedVerbsTests.cs`.
Captures (T28, `CaptureSystem.Step`, right after BridgeSystem in step 7): an engineer with a
`CaptureTarget` (set by `CaptureCommand`; not the Weaver, `CannotCapture`) walks to it and takes it
on touch, instant: any cell next to a building's footprint (diagonals count), or within 1.5 of an
MCV. Capturable = a live building of anyone else (neutral included) or an enemy MCV; anything else,
or something already yours, drops the job. The captured unit's `Faction` changes (hp kept; the hash
mixes Faction only once it differs from `SpawnFaction`); a building's queue is refunded to the old
owner and cleared, its rally dropped; an MCV stops; the new owner's units stop shooting it. The
engineer is consumed (no death event); event `Captured` (subject = captured, target = engineer,
faction = new owner). Neutrals (`Factions.Neutral` = -1, the oil derrick) are never a target
(`CanHit` refuses them; no marks, no Sapper blast); once captured they are ordinary buildings.
A destroyed restorable building (the derrick, `BuildingState.Restorable`) is not removed: at the
start of the capture step it becomes a wreck (`Wrecked`, 1 hp, neutral, queue cleared), so it is
untargetable and pays nobody; capturing the wreck restores it to full hp for the engineer's side.
Weapons, blasts and superweapons reach a building at its footprint's edge, not its centre (`Unit.HitRadius`, `BuildingState.Extent`).
Weaver and Fixer (`RepairsStructures`): a `CaptureCommand` on their own side's damaged, finished building
or vehicle walks them beside it and heals its `MendPerTick` (`RepairPerTick`, 25 hp/s, when the data gives none) until full; not
consumed. `RepairSystem` (after the capture step) runs what repairers do alone: a Fixer with no order mends the
most hurt vehicle or building in `MendRadius`, one at a time, and drives off (`Flees`) when an armed enemy it sees
can nearly shoot it; a Repair Tower does the same while `Repairing` (`RepairModeCommand`) and then never shoots. Mindbender
(`MindControl`, not an engineer): a `CaptureCommand` on any live enemy or neutral unit or building
(not a hut, a wreck or a phased unit) walks it to within `ChannelRange` (5: a unit's edge, a
footprint's nearest cell), then it stands and channels (`ChannelTicks`, reset when out of range).
A building is taken for good after `ChannelBuildingTicks` (6 s); a unit after `ChannelUnitTicks`
(3 s) is controlled (`ControlledBy`, `OriginalFaction`, `ControlledSinceTick`; `MaxControlled` 3,
a fourth frees the one held longest). At the start of each step a controlled unit goes back to
`OriginalFaction` when its Mindbender is dead, on another side or beyond `Leash` (12); its owner's
Mindbender channelling it takes it back. Not consumed. `Captured` is emitted for each change
(faction = new owner). Hash mixes channel and control state only while set.
Bridge huts: `ProductionSystem.SpawnBridgeHuts` puts a neutral `neutral-bridge-hut` on each
landing of every bridge and causeway (`Bridge.Landings`: open land touching it, one per 8-connected
end, its first cell row-major). A hut marks no footprint (units walk past) and is never a target; an
engineer sent to it (same `capture` command) repairs its bridge on touch (`BridgeSystem.Repair`,
event `BridgeRepaired`, engineer consumed) and the hut stays neutral; with the bridge whole the job
drops. Engineers walk to a cell touching a building's footprint that a path reaches (not the
open cell nearest its centre, which can be an island: the Tri-Point derrick's bridge stubs).
What ownership then allows lives in production (captured trees) and economy (the drip). Tests:
`../tests/CaptureTests.cs`.
Abilities (content `verbs`, `world/Abilities`; numbers are our tuning, canon names the verbs only):
- Low power: a defense building holds fire while its side is at low power, or it is sabotaged, switched off or being sold (`Unit.IsDown`; `Step(..., lowPower)`).
- `Support.Refresh` (start of combat, every tick, derived and unhashed): shields (Anchor, Warden on ships only: allies in `ShieldRadius` take `ShieldPercent` less, no stacking), Field Repair heals other allied units in `HealRadius`, the Weaver infantry only (`HealsInfantryOnly`) and not while it has a repair job, cloaking (`Stealth` units, except while an enemy is inside their `RevealRadius`: the Marksman, 6; the Mindbender cloaks friends in `CloakRadius`), detection (`DetectRadius` units and buildings set `DetectedMask`). A building source must be finished, powered and not sabotaged. A cloaked unit that fires is revealed for `RevealTicks`. Acquiring skips what `Support.CanSee` says the side can't see, and passengers.
- Phase Turret (`phasesBetweenShots`): phased for half its cooldown after each shot. Line damage (Rift Node / Lance / Hull): each shot also hits every enemy on the line to full range (`LineHalfWidth`).
- Splash (`splashRadius`: Cannon Tower, Artillery Tower; `SplashHits`): each shot also hits the other enemies round the target, full damage at its centre falling evenly to half at the edge, each through the matrix. Never its own side. `minRange` (Artillery Tower): closer enemies are not acquired, and a target that comes inside is dropped. Shots land at once: shells have no flight time.
- Garrisons: infantry inside a bunker fire out with `GarrisonRangeBonus`, measured from the bunker, and can't be shot.
- `Carriers`: a carrier keeps `Wing` aircraft of type `Launches` alive (one rebuilt every `RebuildTicks`); they take its target or the nearest enemy within `LaunchRange` of it, fly home when idle and die with it.
- `Control` (Tri-Point rigs, `holdCapture`): a strict majority of ground units within `HoldRadius` that isn't the owner takes it after `HoldTicks` (15 s); a contested rig freezes, otherwise progress decays. States: neutral / occupied / contested / held / fortified.
- `CaptureSystem` also runs the Operative (`sabotages`: a capture shuts the building down for 30 s, consumed) and the Hijacker (`hijacks`: steals a ground vehicle, consumed).
Tests: `../tests/AbilityTests.cs` (the `Arena` helper builds a real MatchWorld).
Not modelled yet: projectiles, targeting priorities, multi-shot, domain (ground/air) targeting flags.
