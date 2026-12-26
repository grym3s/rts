using System.Text.Json;
using Rts.Sim.Combat;
using Rts.Sim.Core;
using Rts.Sim.Production;
using Rts.Sim.Setup;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>Shared arena for the ability tests: a real MatchWorld (the host's and the scenario
/// runner's exact wiring) on an open map, with helpers to drop units and finished buildings
/// for any side.</summary>
public sealed class Arena
{
    public MatchWorld M { get; }
    public SimWorld W => M.World;
    public List<SimEvent> Seen { get; } = new();

    public Arena(int width = 48, int height = 48, string extra = "", string? map = null)
    {
        map ??= $$"""{"width":{{width}},"height":{{height}},"blocked":[]}""";
        var json = $$"""{"schemaVersion":2,"seed":1,"map":{{map}}{{extra}}}""";
        M = MatchWorld.FromScenario(JsonDocument.Parse(json).RootElement, RepoRoot());
        W.Systems.Insert(W.Systems.Count - 2, (w, _) => Seen.AddRange(w.Events)); // before despawn and match
    }

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RTS.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    public Unit Unit(string id, int faction, double x, double y)
    {
        var p = M.UnitsCatalog.Get(id);
        return M.Units.Spawn(W.Ids.Next(), new FixVec2(Fix64.FromDouble(x), Fix64.FromDouble(y)), p.Speed, p.Radius,
            p.Profile() with { Faction = faction });
    }

    /// <summary>A finished building of `id` for `faction`, centred on the cell.</summary>
    public Unit Building(string id, int faction, int cx, int cy)
    {
        var b = ProductionSystem.SpawnStructure(M.BuildingsCatalog, M.Units, M.Map, W.Ids, id, cx, cy);
        b.Faction = faction;
        if (b.Ability.IsSuperweapon) b.ChargeLeft = b.Ability.ChargeTicks;
        return b;
    }

    public void Step(params Command[] cmds) => W.Step(cmds);
    public void Run(int ticks) { for (var i = 0; i < ticks; i++) W.Step(Array.Empty<Command>()); }
    public void RunUntil(Func<bool> done, int max = 2000) { for (var i = 0; i < max && !done(); i++) W.Step(Array.Empty<Command>()); }
}

public class AbilityTests
{
    // ---- low power, Phase Turret, line damage, Wellspring

    [Fact]
    public void A_defense_holds_fire_while_its_side_is_low_on_power()
    {
        var a = new Arena();
        a.Building("coalition-guard-turret", 0, 20, 20);
        var target = a.Unit("engineer", 1, 26.5, 20.5);
        a.Run(60);
        Assert.Equal(target.MaxHp, target.Hp); // the turret draws 20 and nothing supplies it

        var b = new Arena();
        b.Building("coalition-guard-turret", 0, 20, 20);
        b.Building("coalition-reactor", 0, 10, 10);
        var t2 = b.Unit("engineer", 1, 26.5, 20.5);
        b.Run(60);
        Assert.True(t2.Hp < t2.MaxHp);
    }

    [Fact]
    public void The_phase_turret_phases_out_after_each_shot()
    {
        var a = new Arena();
        var turret = a.Building("ascendant-phase-turret", 2, 20, 20);
        a.Building("ascendant-conduit", 2, 10, 10);
        a.Unit("bulwark", 1, 25.5, 20.5);
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == turret.Id), 200);
        Assert.True(turret.IsPhased(a.W.Tick)); // just fired: untargetable for half its cooldown
        a.Run(turret.CooldownTicks / 2 + 1);
        Assert.False(turret.IsPhased(a.W.Tick));
    }

    [Fact]
    public void The_rift_node_hits_every_enemy_on_the_line()
    {
        var a = new Arena();
        var node = a.Building("ascendant-rift-node", 2, 10, 20);
        a.Building("ascendant-conduit", 2, 4, 4);
        var near = a.Unit("engineer", 1, 16.5, 20.5);
        var far = a.Unit("engineer", 1, 21.5, 20.5);   // behind it, on the same line
        var aside = a.Unit("engineer", 1, 21.5, 26.5); // off the line
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == node.Id), 200);
        Assert.True(near.Hp < near.MaxHp);
        Assert.True(far.Hp < far.MaxHp);
        Assert.Equal(aside.MaxHp, aside.Hp);
    }

    [Fact]
    public void A_cannon_tower_shell_splashes_enemies_near_the_target_less_with_distance_and_spares_its_own_side()
    {
        var a = new Arena();
        var tower = a.Building("hegemony-cannon-tower", 1, 20, 20);
        a.Building("hegemony-furnace", 1, 10, 10);
        var hit = a.Unit("engineer", 0, 25.5, 20.5);
        var near = a.Unit("engineer", 0, 26.0, 20.5);
        var edge = a.Unit("engineer", 0, 26.6, 20.5);
        var clear = a.Unit("engineer", 0, 28.0, 20.5);
        var own = a.Unit("engineer", 1, 25.5, 21.0);
        foreach (var u in new[] { hit, near, edge, clear, own }) u.Hp = Fix64.FromInt(1000);
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == tower.Id), 200);
        var full = Fix64.FromInt(1000);
        Assert.True(hit.Hp < near.Hp, $"{hit.Hp} {near.Hp}");
        Assert.True(near.Hp < edge.Hp, $"{near.Hp} {edge.Hp}");
        Assert.True(edge.Hp < full);
        Assert.True(full - edge.Hp >= (full - hit.Hp) / Fix64.FromInt(2) - Fix64.Ratio(1, 100)); // never below half
        Assert.Equal(full, clear.Hp);
        Assert.Equal(full, own.Hp);
    }

    [Fact]
    public void The_artillery_tower_reaches_far_but_cannot_hit_what_is_close()
    {
        var a = new Arena();
        var tower = a.Building("hegemony-artillery-tower", 1, 20, 20);
        a.Building("hegemony-furnace", 1, 10, 10);
        var close = a.Unit("engineer", 0, 23.5, 20.5);
        a.Run(150);
        Assert.Equal(close.MaxHp, close.Hp);
        var far = a.Unit("engineer", 0, 34.0, 20.5); // the close one doesn't distract it
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == tower.Id), 200);
        Assert.True(far.Hp < far.MaxHp);
        Assert.Equal(close.MaxHp, close.Hp);
    }

    [Fact]
    public void Each_sides_turrets_fight_their_own_way()
    {
        var b = new Arena().M.BuildingsCatalog;
        // damage a tick to one target, through the counter matrix
        Fix64 Dps(string id, ArmorClass armor) =>
            b.Get(id).Gun!.Damage * DamageMatrix.Get(b.Get(id).Gun!.DamageType, armor) / Fix64.FromInt(b.Get(id).Gun!.CooldownTicks);
        var ground = b.All.Where(p => p.Category == "defense" && !p.RequiresShore && p.Gun is { } g && (g.Targets & TargetMask.Ground) != 0).ToList();
        Assert.Equal("coalition-guard-turret", ground.OrderByDescending(p => Dps(p.Id, ArmorClass.Infantry)).First().Id);
        Assert.True(Dps("coalition-precision-turret", ArmorClass.Heavy) > Dps("coalition-guard-turret", ArmorClass.Heavy)); // still an anti-tank answer
        Assert.All(new[] { "hegemony-cannon-tower", "hegemony-artillery-tower" }, id => Assert.True(b.Get(id).Ability!.SplashRadius.Raw > 0));
        Assert.True(ground.Where(p => p.Faction == 2).Max(p => p.Hp) < ground.Where(p => p.Faction != 2).Min(p => p.Hp));
    }

    [Theory]
    [InlineData("cultivator", 2, 550, 3)]
    [InlineData("collector", 0, 700, 5)]
    [InlineData("miner", 1, 700, 5)]
    public void Each_harvester_fills_to_its_own_load_at_its_own_speed(string id, int faction, int load, int rate)
    {
        var a = new Arena(extra: ""","veins":[{"at":[10.5,10.5],"pool":5000}]""");
        var h = a.Unit(id, faction, 10.5, 10.5);
        a.Run(10);
        Assert.Equal(10 * rate, h.Load);
        a.Run((load + rate - 1) / rate - 11); // the last tick may be a part one
        Assert.False(h.Carrying);
        a.Run(1);
        Assert.Equal(load, h.Load);
        Assert.True(h.Carrying);
    }

    [Fact]
    public void A_cultivator_wears_its_field_down_but_never_dry()
    {
        var a = new Arena(extra: ""","veins":[{"at":[10.5,10.5],"pool":5000}]""");
        var c = a.Unit("cultivator", 2, 10.5, 10.5);
        a.Run(39);
        Assert.Equal(5000 - c.Load, a.M.Econ.Veins[0].Pool);
        var fresh = c.Load;
        a.M.Econ.Veins[0].Pool = 1;
        a.Run(39);
        Assert.Equal(1, a.M.Econ.Veins[0].Pool);          // still there
        Assert.Equal(fresh * 2 / 3, c.Load - fresh);      // but a third slower
    }

    // ---- shields, field repair, infiltrators

    private static CaptureCommand Job(Arena a, Unit target, params Unit[] who) =>
        new(a.W.Tick, who[0].Faction, who.Select(u => u.Id).ToArray(), target.Id);

    [Fact]
    public void An_anchor_takes_thirty_percent_off_what_its_allies_are_hit_for()
    {
        Fix64 Taken(bool anchor)
        {
            var a = new Arena();
            var ally = a.Unit("adept", 2, 20.5, 20.5);
            if (anchor) a.Unit("anchor", 2, 18.5, 20.5);
            a.Unit("bulwark", 1, 24.5, 20.5);
            a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Target == ally.Id), 200);
            return a.Seen.First(e => e.Kind == SimEventKind.Shot && e.Target == ally.Id).Amount;
        }
        var bare = Taken(false);
        var shielded = Taken(true);
        Assert.Equal((bare * Fix64.Ratio(70, 100)).Raw, shielded.Raw);
    }

    [Fact]
    public void Field_repair_heals_nearby_units_but_not_itself_or_buildings()
    {
        var a = new Arena();
        var fr = a.Unit("field-repair", 1, 20.5, 20.5);
        var tank = a.Unit("bulwark", 1, 22.5, 20.5);
        var far = a.Unit("bulwark", 1, 35.5, 20.5);
        tank.Hp = far.Hp = fr.Hp = Fix64.FromInt(50);
        a.Run(20); // one second: 12 hp
        Assert.True(Fix64.Abs(tank.Hp - Fix64.FromInt(62)) < Fix64.Ratio(1, 100), tank.Hp.ToString());
        Assert.Equal(Fix64.FromInt(50), far.Hp);
        Assert.Equal(Fix64.FromInt(50), fr.Hp);
    }

    [Fact]
    public void An_operative_shuts_a_building_down_for_thirty_seconds_and_is_used_up()
    {
        var a = new Arena();
        var reactor = a.Building("hegemony-furnace", 1, 20, 20);
        a.Building("hegemony-cannon-tower", 1, 30, 30);
        var op = a.Unit("operative", 0, 10.5, 20.5);
        a.Step(Job(a, reactor, op));
        a.RunUntil(() => reactor.IsSabotaged(a.W.Tick), 400);
        Assert.True(reactor.IsSabotaged(a.W.Tick));
        a.Step();
        Assert.Null(a.M.Units.Find(op.Id));
        Assert.True(a.M.Power.IsLowPower(1)); // the furnace makes nothing: the tower's draw sinks Hegemony
        a.Run(CaptureSystemTicks());
        Assert.False(a.M.Power.IsLowPower(1));
    }

    private static int CaptureSystemTicks() => Rts.Sim.Combat.CaptureSystem.SabotageTicks + 2;

    [Fact]
    public void A_hijacker_steals_a_vehicle_but_not_infantry()
    {
        var a = new Arena();
        var tank = a.Unit("lancer-mbt", 0, 20.5, 20.5);
        var rifle = a.Unit("rifleman", 0, 20.5, 30.5);
        var hj = a.Unit("hijacker", 1, 10.5, 20.5);
        var hj2 = a.Unit("hijacker", 1, 10.5, 30.5);
        tank.Hp = rifle.Hp = Fix64.FromInt(1000); // nobody dies to the fight around them
        a.Step(Job(a, tank, hj), Job(a, rifle, hj2));
        Assert.Equal(EntityId.None, hj2.CaptureTarget); // infantry can't be hijacked
        a.RunUntil(() => tank.Faction == 1, 400);
        Assert.Equal(1, tank.Faction);
    }

    // ---- carriers

    private static Arena Sea() =>
        new(map: """{"width":40,"height":40,"terrain":[""" + string.Join(",", Enumerable.Repeat("\"" + new string('~', 40) + "\"", 40)) + "]}");

    [Fact]
    public void A_carrier_launches_its_wing_one_at_a_time_and_keeps_it_full()
    {
        var a = Sea();
        var nest = a.Unit("nest", 2, 20.5, 20.5);
        int Wing() => a.M.Units.Units.Count(u => u.CarrierId == nest.Id && u.Hp.Raw > 0);
        a.Run(nest.Ability.RebuildTicks * 2 + 2);
        Assert.Equal(2, Wing());
        a.Run(nest.Ability.RebuildTicks * 6);
        Assert.Equal(nest.Ability.Wing, Wing());
        var drone = a.M.Units.Units.First(u => u.CarrierId == nest.Id);
        Assert.Equal("nest-drone", drone.TypeId);
        Assert.Equal(MoveDomain.Air, drone.Domain);
    }

    // ---- repair (docs/factions/repair.md)

    private static Unit Hurt(Unit u) { u.Hp = u.MaxHp / Fix64.FromInt(2); return u; }

    [Fact]
    public void The_weaver_heals_infantry_around_it_or_mends_one_vehicle_not_both()
    {
        var a = new Arena();
        var weaver = a.Unit("weaver", 2, 20.5, 20.5);
        var man = Hurt(a.Unit("adept", 2, 22.5, 20.5));
        var tank = Hurt(a.Unit("glaive", 2, 20.5, 23.5));
        var (manHp, tankHp) = (man.Hp, tank.Hp);
        a.Run(20);
        Assert.True(man.Hp > manHp);
        Assert.Equal(tankHp, tank.Hp); // the aura is for infantry
        a.Step(new CaptureCommand(a.W.Tick, 2, new[] { weaver.Id }, tank.Id));
        manHp = man.Hp;
        a.Run(40);
        Assert.True(tank.Hp > tankHp);
        Assert.Equal(manHp, man.Hp); // busy: no aura
        a.RunUntil(() => tank.Hp == tank.MaxHp);
        man.Hp = manHp;
        a.Run(20);
        Assert.Equal(tank.MaxHp, tank.Hp);
        Assert.True(man.Hp > manHp); // and it comes back
    }

    [Fact]
    public void The_fixer_mends_one_vehicle_at_a_time_and_drives_away_from_an_enemy()
    {
        var a = new Arena();
        var fixer = a.Unit("fixer", 0, 20.5, 20.5);
        var worse = Hurt(a.Unit("lancer-mbt", 0, 22.5, 20.5));
        var better = a.Unit("lancer-mbt", 0, 20.5, 22.5);
        better.Hp = better.MaxHp * Fix64.Ratio(9, 10);
        var (w, b) = (worse.Hp, better.Hp);
        a.Run(20);
        Assert.True(worse.Hp > w);
        Assert.Equal(b, better.Hp);
        worse.Hp = better.Hp = Fix64.Zero;
        var enemy = a.Unit("conscript", 1, 27.5, 20.5);
        enemy.Hp = Fix64.FromInt(5000);
        var from = (fixer.Position - enemy.Position).Length;
        a.Run(40);
        Assert.True((fixer.Position - enemy.Position).Length > from + Fix64.FromInt(3));
    }

    [Fact]
    public void The_repair_tower_mends_or_shoots()
    {
        var a = new Arena();
        a.Building("hegemony-furnace", 1, 30, 30);
        var tower = a.Building("hegemony-repair-tower", 1, 20, 20);
        var wall = Hurt(a.Building("hegemony-bunker", 1, 23, 20));
        var hp = wall.Hp;
        var enemy = a.Unit("collector", 0, 20.5, 26.5);
        enemy.Hp = Fix64.FromInt(5000);
        bool Shot() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == tower.Id);
        a.Run(40);
        Assert.True(Shot());
        Assert.Equal(hp, wall.Hp);
        a.Step(new RepairModeCommand(a.W.Tick, 0, tower.Id, true)); // not theirs to switch
        Assert.False(tower.Repairing);
        a.Step(new RepairModeCommand(a.W.Tick, 1, tower.Id, true));
        a.Seen.Clear();
        a.Run(40);
        Assert.False(Shot());
        Assert.True(wall.Hp >= hp + Fix64.FromInt(38)); // 20 a second, the fastest there is
        a.Step(new RepairModeCommand(a.W.Tick, 1, tower.Id, false));
        a.Run(40);
        Assert.True(Shot());
    }

    [Fact]
    public void A_coastal_gun_shoots_far_past_its_own_sight_once_a_friend_sees_the_ship()
    {
        var row = "\"" + new string('.', 10) + new string('~', 54) + "\"";
        var a = new Arena(map: """{"width":64,"height":48,"terrain":[""" + string.Join(",", Enumerable.Repeat(row, 48)) + "]}");
        var gun = a.Building("hegemony-shore-gun", 1, 5, 20);
        a.Building("hegemony-furnace", 1, 5, 6);
        var ship = a.Unit("vanguard", 0, 46.5, 20.5); // about 41 away: inside 45, far out of sight
        Assert.True(gun.Sight < Fix64.FromInt(35));
        a.Run(150);
        Assert.DoesNotContain(a.Seen, e => e.Kind == SimEventKind.Shot && e.Subject == gun.Id);
        a.Unit("pike", 1, 46.5, 13.5); // sees 9
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == gun.Id), 200);
        Assert.Contains(a.Seen, e => e.Kind == SimEventKind.Shot && e.Subject == gun.Id && e.Target == ship.Id);
    }

    [Fact]
    public void Carrier_aircraft_fight_within_its_reach_and_are_lost_with_it()
    {
        var a = Sea();
        var vg = a.Unit("vanguard", 0, 10.5, 20.5);
        var near = a.Unit("gunboat", 1, 20.5, 20.5);   // within launch range 16
        var far = a.Unit("gunboat", 1, 36.5, 36.5);
        near.Hp = Fix64.FromInt(5000);
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Target == near.Id), 600);
        Assert.Contains(a.Seen, e => e.Kind == SimEventKind.Shot && e.Target == near.Id);
        Assert.Equal(far.MaxHp, far.Hp);
        vg.Hp = Fix64.Zero;
        a.Run(2);
        Assert.DoesNotContain(a.M.Units.Units, u => u.CarrierId == vg.Id && u.Hp.Raw > 0);
    }

    // ---- the rig's control states

    [Fact]
    public void A_side_holding_the_rig_takes_it_and_a_tie_freezes_the_count()
    {
        var a = new Arena();
        var rig = a.Building("neutral-oil-derrick", -1, 20, 20);
        Assert.Equal(Rts.Sim.Combat.Control.State.Neutral, Rts.Sim.Combat.Control.StateOf(rig, a.M.Units));
        var mine = Enumerable.Range(0, 2).Select(i => a.Unit("engineer", 0, 17.5, 18.5 + i)).ToArray();
        a.Run(100);
        Assert.Equal(Rts.Sim.Combat.Control.State.Occupied, Rts.Sim.Combat.Control.StateOf(rig, a.M.Units));
        var theirs = Enumerable.Range(0, 2).Select(i => a.Unit("engineer", 1, 23.5, 18.5 + i)).ToArray();
        var frozen = rig.HoldProgress;
        a.Run(200);
        Assert.Equal(Rts.Sim.Combat.Control.State.Contested, Rts.Sim.Combat.Control.StateOf(rig, a.M.Units));
        Assert.Equal(frozen, rig.HoldProgress);
        foreach (var t in theirs) t.Hp = Fix64.Zero;
        a.RunUntil(() => rig.Faction == 0, Rts.Sim.Combat.Control.HoldTicks);
        Assert.Equal(0, rig.Faction);
        Assert.Equal(Rts.Sim.Combat.Control.State.Fortified, Rts.Sim.Combat.Control.StateOf(rig, a.M.Units));
        foreach (var m in mine) m.Hp = Fix64.Zero;
        a.Run(2);
        Assert.Equal(Rts.Sim.Combat.Control.State.Held, Rts.Sim.Combat.Control.StateOf(rig, a.M.Units));
    }

    // ---- stealth and detection

    [Fact]
    public void A_cloaked_unit_is_not_shot_until_a_detector_is_near()
    {
        var a = new Arena();
        a.Building("coalition-guard-turret", 0, 20, 20);
        a.Building("coalition-reactor", 0, 6, 6);
        var op = a.Unit("operative", 2, 25.5, 20.5);
        op.Hp = Fix64.FromInt(10000);
        a.Run(60);
        Assert.DoesNotContain(a.Seen, e => e.Kind == SimEventKind.Shot && e.Target == op.Id);
        a.Unit("spotter-drone", 0, 25.5, 24.5); // detectRadius 9
        a.Run(60);
        Assert.Contains(a.Seen, e => e.Kind == SimEventKind.Shot && e.Target == op.Id);
    }

    [Fact]
    public void A_marksman_is_hidden_until_an_enemy_comes_close_or_it_fires()
    {
        var a = new Arena();
        var mm = a.Unit("marksman", 0, 20.5, 20.5);
        var foe = a.Unit("bulwark", 1, 36.8, 20.5); // out of its 16 range
        a.Run(1);
        Assert.False(Rts.Sim.Combat.Support.CanSee(1, mm, a.W.Tick - 1));
        foe.Position = new FixVec2(Fix64.FromInt(26), mm.Position.Y); // 5.5 away
        a.Run(1);
        Assert.True(Rts.Sim.Combat.Support.CanSee(1, mm, a.W.Tick - 1));
        foe.Hp = Fix64.Zero;
        a.Run(100);
        Assert.False(Rts.Sim.Combat.Support.CanSee(1, mm, a.W.Tick - 1));

        var prey = a.Unit("conscript", 1, 32.5, 20.5); // 12 away: one shot kills it and gives the shooter away
        a.RunUntil(() => prey.Hp.Raw <= 0, 200);
        Assert.Single(a.Seen, e => e.Kind == SimEventKind.Shot && e.Target == prey.Id);
        Assert.True(Rts.Sim.Combat.Support.CanSee(1, mm, a.W.Tick - 1));
    }

    [Fact]
    public void The_mindbender_hides_units_near_it_but_firing_gives_one_away()
    {
        var a = new Arena();
        var mb = a.Unit("mindbender", 2, 20.5, 20.5);
        var adept = a.Unit("adept", 2, 21.5, 20.5);
        var far = a.Unit("adept", 2, 35.5, 35.5);
        a.Run(1);
        Assert.True(mb.Cloaked);
        Assert.True(adept.Cloaked);
        Assert.False(far.Cloaked);
        var foe = a.Unit("rifleman", 1, 25.5, 20.5);
        foe.Hp = Fix64.FromInt(10000);
        a.RunUntil(() => a.Seen.Any(e => e.Kind == SimEventKind.Shot && e.Subject == adept.Id), 200);
        Assert.True(adept.RevealedUntilTick > a.W.Tick - 1);
        Assert.True(Rts.Sim.Combat.Support.CanSee(1, adept, a.W.Tick - 1));
    }
}
