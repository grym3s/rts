using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Sim.Capture;

/// <summary>Tick step 7 (see ../CONTEXT.md): capture check after movement, before combat, so an
/// engineer that arrives this tick captures before it can be shot. Engineer touch (T28 plan canon):
/// the first live engineer (store order) of a faction other than the owner, within PresenceRadius,
/// captures the point instantly and is consumed. Rig hold ("engineer-or-hold"): one faction alone
/// in presence for HoldTicks captures it. State is derived every step from presence — never stored
/// independently. Determinism: point list order, unit store order, fixed-point only, no RNG.</summary>
public static class CaptureSystem
{
    /// <summary>Presence radius around a point, in cells. Tuning value until the Notion
    /// map-design numbers land (see CONTEXT.md dependency).</summary>
    public static readonly Fix64 PresenceRadius = Fix64.Ratio(3, 2); // 1.5 cells, same reading as EconomySystem.FillRadius

    /// <summary>Ticks of uninterrupted single-faction presence that capture a rig (30 s at 20 tps).
    /// Provisional local rule; the Notion weighted-majority reading replaces it (see CONTEXT.md).</summary>
    public const int HoldTicks = 600;

    public static void Step(CaptureStore store, UnitStore units)
    {
        foreach (var p in store.Points)
        {
            // 1. engineer touch: instant capture, engineer consumed. A same-owner engineer does nothing.
            var touched = false;
            foreach (var u in units.Units)
            {
                if (!u.Engineer || u.Hp.Raw <= 0 || u.Faction == p.Owner) continue;
                if ((u.Position - p.Position).LengthSquared > PresenceRadius * PresenceRadius) continue;
                p.Owner = u.Faction;
                u.Hp = Fix64.Zero; // consumed by the capture; cleanup despawns it this tick
                touched = true;
                break;
            }

            // 2. presence after the touch (the consumed engineer no longer counts)
            var distinct = 0; // distinct live factions in presence, capped at 2
            var sole = -1;
            foreach (var u in units.Units)
            {
                if (u.Hp.Raw <= 0) continue;
                if ((u.Position - p.Position).LengthSquared > PresenceRadius * PresenceRadius) continue;
                if (distinct == 0) { sole = u.Faction; distinct = 1; }
                else if (u.Faction != sole && distinct < 2) distinct = 2;
            }

            // 3. rig hold-capture: one faction, alone, sustained. Any lapse resets progress.
            if (!touched && p.Kind == CaptureKind.Rig && distinct == 1 && sole != p.Owner)
            {
                if (p.HoldFaction == sole) p.HoldTicks++;
                else { p.HoldFaction = sole; p.HoldTicks = 1; }
                if (p.HoldTicks >= HoldTicks)
                {
                    p.Owner = sole;
                    p.HoldFaction = -1;
                    p.HoldTicks = 0;
                }
            }
            else
            {
                p.HoldFaction = -1;
                p.HoldTicks = 0;
            }

            // 4. state derived from presence (provisional reading — see CONTEXT.md)
            p.State = distinct switch
            {
                >= 2 => CaptureState.Contested,
                1 => sole == p.Owner ? CaptureState.Held : CaptureState.Occupied,
                _ => p.Owner >= 0 ? CaptureState.Held : CaptureState.Neutral,
            };
        }
    }
}
