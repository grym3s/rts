using Rts.Sim.Capture;
using Rts.Sim.Core;
using Rts.Sim.World;
using Xunit;

namespace Rts.Tests;

/// <summary>T28 capture rules. Engineer-touch capture (consumed, instant) is plan canon
/// (road-to-skirmish-30 T28 + map `capturedBy: engineer` / `capture: engineer-or-hold`).
/// The presence-based state reading and rig hold threshold are the local provisional rules
/// recorded in sim/capture/CONTEXT.md; the Notion weighted-majority reading is a tracked
/// dependency and will re-pin these tests when it lands.</summary>
public class CaptureTests
{
    private static UnitProfile Engineer(int faction = 0)
        => new(faction, Fix64.FromInt(50), Fix64.FromInt(6), Fix64.Zero, Fix64.Zero, 0, Engineer: true);

    private static UnitProfile Rifle(int faction = 1)
        => new(faction, Fix64.FromInt(100), Fix64.FromInt(8), Fix64.Zero, Fix64.Zero, 0);

    private static FixVec2 At(int cx, int cy) => GameMap.CellCenter(cx, cy);

    private static (SimWorld w, UnitStore u, CaptureStore c) World()
    {
        var w = new SimWorld(1);
        var u = new UnitStore();
        var c = new CaptureStore();
        w.Systems.Add((_, _) => CaptureSystem.Step(c, u));
        w.Systems.Add((_, _) => u.DespawnDead());
        w.HashMixers.Add(c.Hash);
        return (w, u, c);
    }

    [Fact]
    public void EngineerTouchCapturesRadarInstantlyAndIsConsumed()
    {
        var (w, units, caps) = World();
        var radar = caps.Add(CaptureKind.Radar, At(5, 5));
        units.Spawn(w.Ids.Next(), At(6, 6), Fix64.One, Fix64.Ratio(3, 10), Engineer(0));

        w.Step(Array.Empty<Command>());

        Assert.Equal(0, radar.Owner);
        Assert.Equal(CaptureState.Held, radar.State); // owner present-then-consumed, no enemy presence
        Assert.Empty(units.Units); // engineer consumed on capture
    }

    [Fact]
    public void NonEngineerTouchNeverCapturesARadar()
    {
        var (w, units, caps) = World();
        var radar = caps.Add(CaptureKind.Radar, At(5, 5));
        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Rifle(0));

        for (var i = 0; i < 50; i++) w.Step(Array.Empty<Command>());

        Assert.Equal(-1, radar.Owner);
        Assert.Equal(CaptureState.Occupied, radar.State); // presence without ownership
    }

    [Fact]
    public void EnemyEngineerRecapturesOwnedPoint()
    {
        var (w, units, caps) = World();
        var radar = caps.Add(CaptureKind.Radar, At(5, 5));
        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Engineer(0));
        w.Step(Array.Empty<Command>()); // faction 0 takes it (engineer consumed)
        Assert.Equal(0, radar.Owner);

        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Engineer(1));
        w.Step(Array.Empty<Command>());

        Assert.Equal(1, radar.Owner);
        Assert.Empty(units.Units);
    }

    [Fact]
    public void FriendlyEngineerOnOwnedPointIsNotConsumed()
    {
        var (w, units, caps) = World();
        var radar = caps.Add(CaptureKind.Radar, At(5, 5));
        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Engineer(0));
        w.Step(Array.Empty<Command>()); // faction 0 takes it

        var eng = units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Engineer(0));
        w.Step(Array.Empty<Command>());

        Assert.Equal(0, radar.Owner);
        Assert.True(eng.Hp > Fix64.Zero); // same-owner touch does nothing
    }

    [Fact]
    public void RigHoldCapturesAfterSustainedSingleFactionPresence()
    {
        var (w, units, caps) = World();
        var rig = caps.Add(CaptureKind.Rig, At(7, 7));
        units.Spawn(w.Ids.Next(), At(7, 7), Fix64.One, Fix64.Ratio(3, 10), Rifle(0));

        for (var i = 0; i < CaptureSystem.HoldTicks - 1; i++) w.Step(Array.Empty<Command>());
        Assert.Equal(-1, rig.Owner); // not before the threshold
        w.Step(Array.Empty<Command>());
        Assert.Equal(0, rig.Owner); // captured on the threshold tick
    }

    [Fact]
    public void RigHoldProgressResetsWhenPresenceLapses()
    {
        var (w, units, caps) = World();
        var rig = caps.Add(CaptureKind.Rig, At(7, 7));
        var rifle = units.Spawn(w.Ids.Next(), At(7, 7), Fix64.One, Fix64.Ratio(3, 10), Rifle(0));

        for (var i = 0; i < CaptureSystem.HoldTicks - 1; i++) w.Step(Array.Empty<Command>());
        rifle.Position = At(20, 20); // walk out of presence
        w.Step(Array.Empty<Command>()); // lapse resets progress
        rifle.Position = At(7, 7);
        for (var i = 0; i < CaptureSystem.HoldTicks - 1; i++) w.Step(Array.Empty<Command>());
        Assert.Equal(-1, rig.Owner); // restarted from zero, so still short
        w.Step(Array.Empty<Command>());
        Assert.Equal(0, rig.Owner);
    }

    [Fact]
    public void ContestedPresenceStallsRigHold()
    {
        var (w, units, caps) = World();
        var rig = caps.Add(CaptureKind.Rig, At(7, 7));
        units.Spawn(w.Ids.Next(), At(7, 7), Fix64.One, Fix64.Ratio(3, 10), Rifle(0));
        units.Spawn(w.Ids.Next(), At(7, 7), Fix64.One, Fix64.Ratio(3, 10), Rifle(1));

        for (var i = 0; i < CaptureSystem.HoldTicks * 2; i++) w.Step(Array.Empty<Command>());

        Assert.Equal(-1, rig.Owner);
        Assert.Equal(CaptureState.Contested, rig.State);
    }

    [Fact]
    public void EngineerTouchCapturesRigInstantlyToo()
    {
        var (w, units, caps) = World();
        var rig = caps.Add(CaptureKind.Rig, At(7, 7));
        units.Spawn(w.Ids.Next(), At(7, 7), Fix64.One, Fix64.Ratio(3, 10), Engineer(2));

        w.Step(Array.Empty<Command>());

        Assert.Equal(2, rig.Owner);
        Assert.Empty(units.Units);
    }

    [Fact]
    public void StatesFollowPresence()
    {
        var (w, units, caps) = World();
        var p = caps.Add(CaptureKind.Rig, At(5, 5));
        Assert.Equal(CaptureState.Neutral, p.State); // no owner, no presence

        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Rifle(0));
        w.Step(Array.Empty<Command>());
        Assert.Equal(CaptureState.Occupied, p.State); // single non-owner presence

        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Engineer(0));
        w.Step(Array.Empty<Command>()); // engineer captures and is consumed
        Assert.Equal(0, p.Owner);
        Assert.Equal(CaptureState.Held, p.State); // single owner presence (the rifle)

        units.Spawn(w.Ids.Next(), At(5, 5), Fix64.One, Fix64.Ratio(3, 10), Rifle(1));
        w.Step(Array.Empty<Command>());
        Assert.Equal(CaptureState.Contested, p.State); // two factions present

        foreach (var u in units.Units) if (u.Faction == 0) u.Hp = Fix64.Zero;
        w.Step(Array.Empty<Command>());
        Assert.Equal(CaptureState.Occupied, p.State); // only the enemy rifle remains
    }

    [Fact]
    public void EmptyStoreMixesNothingIntoHash()
    {
        // Golden safety: scenarios without capture points keep byte-identical hashes.
        var store = new CaptureStore();
        Assert.Equal(0xdeadbeefUL, store.Hash(0xdeadbeefUL));
    }
}
