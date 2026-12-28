using Rts.Sim.Core;
using Rts.Sim.Orders;
using Rts.Sim.World;

namespace Rts.Sim.Combat;

/// <summary>Tick step 4 (see ../../CONTEXT.md): acquire targets, fire on cooldown, apply damage.
/// Cleanup (step 6) despawns the dead. Deterministic: store order everywhere, no RNG, no floats.</summary>
public static class CombatSystem
{
    /// <summary>One tick of combat. Chase distance: a unit ordered to attack a target outside its
    /// weapons range gets a fresh MoveOrder toward that target each tick it is idle-pathed.
    /// `events` (optional) receives a Shot per hit and a Death per kill (T09). `lowPower(faction)`
    /// (economy.md low-power rule): while true, that side's defense buildings hold fire.</summary>
    public static void Step(UnitStore units, Dictionary<EntityId, MoveOrder> orders, int tick, SimWorld? events = null,
        Func<int, bool>? lowPower = null, GameMap? map = null)
    {
        OwnedVerbs.RefreshAuras(units, tick); // T29 Marking: post-move positions, before anyone fires
        Support.Refresh(units, tick, lowPower); // shields (Anchor, Warden) and cloaks, before anyone fires
        foreach (var u in units.Units)
        {
            if (u.Hp.Raw <= 0) continue; // killed earlier this tick: no actions
            if (u.Building is { ConstructionRemaining: > 0 }) continue; // a turret fires once it is built
            if (u.Building != null && u.Damage.Raw != 0 && (lowPower?.Invoke(u.Faction) == true || u.IsDown(tick)))
            {
                u.TargetId = EntityId.None; // offline: no power, sabotaged or switched off
                continue;
            }
            if (u.Inside != EntityId.None) { Garrisoned(u, units, tick, events, map); continue; } // a passenger (sim/transport)

            if (u.Repairing) { u.TargetId = EntityId.None; continue; } // a Repair Tower mends or shoots, not both

            // auto-acquire for attack-move: nearest living enemy in sight, first wins on ties (store order)
            if (u.AttackMoving && !HasLiveTarget(u, units))
            {
                if (orders.ContainsKey(u.Id))
                {
                    if (u.Stance != UnitStance.HoldFire) u.TargetId = Acquire(u, units, tick, map: map);
                }
                else u.AttackMoving = false; // route finished: from here on the unit guards where it stopped
            }

            if (u.Damage.Raw != 0) Guard(u, units, orders, tick, map);

            if (u.CooldownRemaining > 0) u.CooldownRemaining--;

            if (u.TargetId == EntityId.None || u.Damage.Raw == 0) continue;
            var target = units.Find(u.TargetId);
            // T25: a weapon that can't engage the target's domain (rifle vs jet, torpedo vs tank)
            // drops it like a dead one: the order was impossible, not pending.
            if (target == null || target.Hp.Raw <= 0 || !CanHit(u, target) || !Support.CanSee(u.Faction, target, tick))
            {
                u.TargetId = EntityId.None;
                if (u.AttackMoving) continue; // resume route
                orders.Remove(u.Id);
                continue;
            }

            var dist = (target.Position - u.Position).Length;
            if (dist < u.Ability.MinRange) { u.TargetId = EntityId.None; continue; } // under its guns: look again next tick
            var fireRange = u.Range + u.Radius + target.HitRadius;
            var losOk = HasLineOfSight(map, u, target);
            var hasVision = u.Range <= u.Sight
                || dist <= u.Sight + u.Radius + target.HitRadius
                || (target.IsMarked(tick) && target.MarkedBy == u.Faction)
                || Spotted(u.Faction, target, units, map);
            if (dist <= fireRange && losOk && hasVision)
            {
                // T29 Phase: a phased unit can't fire, and nothing can hit a phased target (the
                // attack waits; it is not dropped)
                if (u.CooldownRemaining == 0 && !u.IsPhased(tick) && !target.IsPhased(tick))
                {
                    // counter matrix: base damage x canon cell (tools/refmodel_counter_matrix.py).
                    // Chip floor: a live weapon always does >= 1 whole damage — soft-with-cliffs
                    // means chip, never bounce (ADR 0005); floor decided in the reference model.
                    Hit(u, target, u.Damage, tick, events);
                    if (u.Ability.LineDamage) LineHits(u, target, fireRange, units, tick, events);
                    if (u.Ability.SplashRadius.Raw > 0) SplashHits(u, target, units, tick, events);
                    u.CooldownRemaining = u.CooldownTicks;
                    if (u.Cloaked) u.RevealedUntilTick = tick + Support.RevealTicks; // firing gives a cloaked unit away
                    // Phase Turret: blinks out between shots (half its cooldown)
                    if (u.Ability.PhasesBetweenShots) u.PhaseUntilTick = tick + 1 + u.CooldownTicks / 2;
                }
            }
            else if (u.Speed.Raw == 0 || u.Stance == UnitStance.HoldPosition)
            {
                // static guard, Hold Position unit, or defense building: out of reach, never chase
                if (u.Guarding || u.Building != null || u.Stance == UnitStance.HoldPosition) { u.TargetId = EntityId.None; u.Guarding = false; }
            }
            else if (u.AttackMoving && !orders.ContainsKey(u.Id))
            {
                // route finished with an enemy in sight but out of reach: guard here, which goes after it (on a leash)
                u.AttackMoving = false;
                u.Guarding = true;
                u.GuardAnchor = u.Position;
            }
            else if (!u.AttackMoving)
            {
                // chase: walk to the target unless already pathing there
                var o = orders.TryGetValue(u.Id, out var existing) ? existing : null;
                if (o == null || o.Target != target.Position)
                    orders[u.Id] = new MoveOrder(target.Position, new List<FixVec2>(), tick);
            }
        }
    }

    /// <summary>One hit of `damage` from `u`: the counter matrix, Marking ×1.25, shields, the chip
    /// floor (a live weapon always does >= 1, ADR 0005), on-hit marks, Shot / Death events.</summary>
    public static void Hit(Unit u, Unit target, Fix64 damage, int tick, SimWorld? events)
    {
        var applied = damage * DamageMatrix.Get(u.DamageType, target.Armor);
        applied = OwnedVerbs.WithMark(applied, u, target, tick); // T29 Marking ×1.25
        applied = Support.WithShield(applied, target);           // Anchor / Warden
        if (applied.Raw < Fix64.OneRaw) applied = Fix64.One;
        if (u.MarksOnHit) OwnedVerbs.Mark(target, u.Faction, tick + OwnedVerbs.OnHitTicks);
        var wasAlive = target.Hp.Raw > 0;
        target.Hp -= applied;
        events?.Emit(SimEventKind.Shot, u.Id, target.Id, applied);
        if (wasAlive && target.Hp.Raw <= 0)
            events?.Emit(SimEventKind.Death, target.Id, u.Id, faction: target.Faction);
    }

    /// <summary>Bunkers: a passenger shoots out with this much extra range, measured from the bunker.</summary>
    public static readonly Fix64 GarrisonRangeBonus = Fix64.FromInt(2);

    /// <summary>A passenger only fights from inside a garrison (Bunker, Spotlight Bunker): it keeps
    /// shooting its target, or the nearest visible enemy, within its range plus the bonus from the
    /// bunker. Anything else it rides in keeps it quiet.</summary>
    private static void Garrisoned(Unit u, UnitStore units, int tick, SimWorld? events, GameMap? map)
    {
        if (u.Damage.Raw == 0) return;
        if (u.CooldownRemaining > 0) u.CooldownRemaining--;
        if (units.Find(u.Inside) is not { Ability.Garrison: true } h || h.Hp.Raw <= 0 || h.IsDown(tick)) { u.TargetId = EntityId.None; return; }
        var reach = u.Range + GarrisonRangeBonus + Fix64.One;
        bool Ok(Unit? e) => e is { Hp.Raw: > 0 } && e.Faction != u.Faction && e.Faction != Factions.Neutral && e.Inside == EntityId.None
            && CanHit(u, e) && !e.IsPhased(tick) && Support.CanSee(u.Faction, e, tick)
            && (e.Position - h.Position).Length <= reach + e.HitRadius
            && HasLineOfSight(map, h, e, u.DamageType);
        var t = u.TargetId != EntityId.None ? units.Find(u.TargetId) : null;
        if (!Ok(t))
        {
            t = null;
            var bestD = Fix64.Zero;
            var bestLow = true;
            foreach (var e in units.Units)
            {
                if (!Ok(e)) continue;
                var low = e.Ability.LowPriority;
                var d = (e.Position - h.Position).LengthSquared;
                if (t == null || (!low && bestLow) || (low == bestLow && d < bestD))
                {
                    t = e;
                    bestD = d;
                    bestLow = low;
                }
            }
        }
        u.TargetId = t?.Id ?? EntityId.None;
        if (t == null || u.CooldownRemaining > 0 || u.IsPhased(tick)) return;
        Hit(u, t, u.Damage, tick, events);
        u.CooldownRemaining = u.CooldownTicks;
    }

    /// <summary>Line damage: half-width of the line (plus the victim's radius).</summary>
    public static readonly Fix64 LineHalfWidth = Fix64.Ratio(1, 2);

    /// <summary>Rift weapons pierce: every other enemy the shot's line crosses, from the shooter
    /// out to full range through the target, takes the same hit.</summary>
    private static void LineHits(Unit u, Unit primary, Fix64 reach, UnitStore units, int tick, SimWorld? events)
    {
        var d = primary.Position - u.Position;
        var len = d.Length;
        if (len.Raw == 0) return;
        var dir = new FixVec2(d.X / len, d.Y / len);
        foreach (var e in units.Units)
        {
            if (e == primary || e.Faction == u.Faction || e.Hp.Raw <= 0 || e.Inside != EntityId.None) continue;
            if (!CanHit(u, e) || e.IsPhased(tick) || !Support.CanSee(u.Faction, e, tick)) continue;
            var rel = e.Position - u.Position;
            var along = rel.X * dir.X + rel.Y * dir.Y;
            if (along.Raw < 0 || along > reach) continue;
            var side = rel.X * dir.Y - rel.Y * dir.X;
            if (Fix64.Abs(side) > LineHalfWidth + e.Radius) continue;
            Hit(u, e, u.Damage, tick, events);
        }
    }

    /// <summary>A shell bursts on its target: every other enemy within SplashRadius of the target's
    /// centre (measured to the victim's edge; a building to its footprint, at least one cell wider, as for
    /// superweapon strikes) takes the hit too, full damage at the centre falling evenly to half at
    /// the edge. Never the shooter's own side.</summary>
    private static void SplashHits(Unit u, Unit primary, UnitStore units, int tick, SimWorld? events)
    {
        var r = u.Ability.SplashRadius;
        foreach (var e in units.Units)
        {
            if (e == primary || e.Faction == u.Faction || e.Hp.Raw <= 0 || e.Inside != EntityId.None) continue;
            if (!CanHit(u, e) || e.IsPhased(tick) || !Support.CanSee(u.Faction, e, tick)) continue;
            var d = (e.Position - primary.Position).Length - e.Radius - (e.Building is { } eb ? Fix64.Max(Fix64.One, eb.Extent) : Fix64.Zero);
            if (d > r) continue;
            if (d.Raw < 0) d = Fix64.Zero;
            Hit(u, e, u.Damage * (Fix64.One - d / (r + r)), tick, events);
        }
    }

    /// <summary>Leash: a guard gives up a chase once it is this many sight ranges from its anchor.</summary>
    private static readonly Fix64 LeashSights = Fix64.Ratio(3, 2);

    /// <summary>T05 hold / chase / return. A unit with no order and no target holds its spot and
    /// engages the nearest enemy in sight (becoming Guarding, anchored where it stood). It chases
    /// until the leash or until nothing is left to fight in sight, then walks back (Returning,
    /// no acquiring on the way) and holds again. Any player order clears all of this.</summary>
    private static void Guard(Unit u, UnitStore units, Dictionary<EntityId, MoveOrder> orders, int tick, GameMap? map)
    {
        var hasOrder = orders.ContainsKey(u.Id);
        if (u.Returning)
        {
            if (hasOrder) return;
            u.Returning = false; // home: hold again
        }
        if (u.AttackMoving) return;
        if (u.BridgeTarget >= 0) return; // T26: a bridge job is a player order: no auto-acquiring
        if (u.Building != null)
        {
            // a defense never moves: it shoots the nearest enemy in range (sight = range; a coastal gun
            // needs a friend's eyes past its own) and looks again once that one dies, leaves or is lost from sight
            if (u.Range > u.Sight && units.Find(u.TargetId) is { } held && (held.Position - u.Position).LengthSquared > u.Sight * u.Sight
                && !(FiresOnSpotted(u, held) && Spotted(u.Faction, held, units, map))) u.TargetId = EntityId.None;
            if (!HasLiveTarget(u, units)) u.TargetId = Acquire(u, units, tick, map: map);
            return;
        }

        if (u.Stance == UnitStance.HoldFire) return;
        var hasLive = HasLiveTarget(u, units);
        if (u.Stance == UnitStance.HoldPosition)
        {
            if (hasOrder || hasLive) return;
            var inRange = Acquire(u, units, tick, onlyInRange: true, map: map);
            if (inRange != EntityId.None) u.TargetId = inRange;
            return;
        }
        if (u.Guarding)
        {
            if (u.Stance != UnitStance.Aggressive)
            {
                var leash = u.Sight * LeashSights;
                if ((u.Position - u.GuardAnchor).LengthSquared > leash * leash)
                {
                    ReturnToAnchor(u, orders, tick);
                    return;
                }
            }
            if (hasLive) return;
            var next = Acquire(u, units, tick, map: map);
            if (next != EntityId.None) { u.TargetId = next; return; }
            if (u.Stance == UnitStance.Aggressive)
            {
                u.Guarding = false;
                return;
            }
            ReturnToAnchor(u, orders, tick);
            return;
        }

        if (hasOrder || hasLive) return; // under a player order or an explicit attack
        var found = Acquire(u, units, tick, map: map);
        if (found == EntityId.None) return;
        u.GuardAnchor = u.Position;
        u.Guarding = true;
        u.TargetId = found;
    }

    private static void ReturnToAnchor(Unit u, Dictionary<EntityId, MoveOrder> orders, int tick)
    {
        u.TargetId = EntityId.None;
        u.Guarding = false;
        u.Returning = true;
        orders[u.Id] = new MoveOrder(u.GuardAnchor, new List<FixVec2>(), tick);
    }

    private static bool HasLiveTarget(Unit u, UnitStore units)
    {
        if (u.TargetId == EntityId.None) return false;
        var t = units.Find(u.TargetId);
        return t != null && t.Hp.Raw > 0;
    }

    /// <summary>T25: the weapon's `targets` include the target's domain (buildings are ground).</summary>
    public static bool CanHit(Unit u, Unit target) =>
        target.Faction != Factions.Neutral && Domains.CanEngage(u.Targets, target.Domain); // T28: neutrals are untouchable

    /// <summary>A gun that shoots further than it sees can use a friend's eyes: mobile guns at
    /// anything, turrets only at ships (coastal guns; other turrets are outranged by artillery on purpose).</summary>
    private static bool FiresOnSpotted(Unit u, Unit target) =>
        u.Range > u.Sight && (u.Building == null || target.Domain == MoveDomain.Naval);

    /// <summary>Direct-fire ground/naval shots cannot shoot straight through solid cliff walls;
    /// aircraft and arcing artillery/missiles fire over cliffs. Deterministic integer Bresenham.</summary>
    public static bool HasLineOfSight(GameMap? map, Unit shooter, Unit target, DamageType? overrideDamage = null)
    {
        if (map == null) return true;
        if (shooter.Domain == MoveDomain.Air || target.Domain == MoveDomain.Air) return true;
        var dtype = overrideDamage ?? shooter.DamageType;
        if (dtype is DamageType.Explosive or DamageType.Missile) return true;
        return ClearTerrainLine(map, shooter.Position, target.Position);
    }

    /// <summary>True when no interior Terrain.Cliff cell lies strictly between `from` and `to`.</summary>
    public static bool ClearTerrainLine(GameMap? map, FixVec2 from, FixVec2 to)
    {
        if (map == null) return true;
        var x0 = GameMap.CellOf(from.X);
        var y0 = GameMap.CellOf(from.Y);
        var x1 = GameMap.CellOf(to.X);
        var y1 = GameMap.CellOf(to.Y);
        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;
        var x = x0;
        var y = y0;
        while (x != x1 || y != y1)
        {
            if ((x != x0 || y != y0) && map.InBounds(x, y) && map.TerrainAt(x, y) == Terrain.Cliff)
                return false;
            var e2 = err * 2;
            if (e2 > -dy) { err -= dy; x += sx; }
            if (e2 < dx) { err += dx; y += sy; }
        }
        return true;
    }

    public static bool Spotted(int faction, Unit e, UnitStore units, GameMap? map = null)
    {
        foreach (var s in units.Units)
            if (s.Faction == faction && s.Hp.Raw > 0 && s.Inside == EntityId.None
                && (s.Position - e.Position).LengthSquared <= s.Sight * s.Sight
                && (s.Domain == MoveDomain.Air || e.Domain == MoveDomain.Air || ClearTerrainLine(map, s.Position, e.Position)))
                return true;
        return false;
    }

    /// <summary>Nearest enemy inside sight range, or inside weapon range and spotted by a friend, that
    /// the weapon can engage; normal-priority targets always beat LowPriority lookout towers, and store
    /// order breaks distance ties.</summary>
    private static EntityId Acquire(Unit u, UnitStore units, int tick, bool onlyInRange = false, GameMap? map = null)
    {
        var best = EntityId.None;
        var bestD = Fix64.Zero;
        var bestLow = true;
        var minR2 = u.Ability.MinRange * u.Ability.MinRange;
        var sight2 = u.Sight * u.Sight;
        var range2 = u.Range * u.Range;
        foreach (var e in units.Units)
        {
            if (e.Faction == u.Faction || e.Hp.Raw <= 0 || !CanHit(u, e) || e.IsPhased(tick)) continue; // T29: phased = untargetable
            if (e.Inside != EntityId.None || !Support.CanSee(u.Faction, e, tick)) continue; // carried, or cloaked and undetected
            var low = e.Ability.LowPriority;
            if (best != EntityId.None && low && !bestLow) continue; // never downgrade from normal target to low-priority tower
            var d = (e.Position - u.Position).LengthSquared;
            if (best != EntityId.None && low == bestLow && d >= bestD) continue; // cheap reject before LOS/Spotted
            if (d < minR2) continue;
            if (onlyInRange)
            {
                var fireRange = u.Range + u.Radius + e.HitRadius;
                if (d > fireRange * fireRange) continue;
            }
            if (d > sight2)
            {
                if (!FiresOnSpotted(u, e) || d > range2) continue;
                if (!HasLineOfSight(map, u, e)) continue;
                if (!Spotted(u.Faction, e, units, map)) continue;
                best = e.Id;
                bestD = d;
                bestLow = low;
                continue;
            }
            if (!HasLineOfSight(map, u, e)) continue;
            best = e.Id;
            bestD = d;
            bestLow = low;
        }
        return best;
    }
}
