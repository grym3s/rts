using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rts.Sim.Core;
using Rts.Sim.World;

namespace Rts.Game.Net;

/// <summary>Thrown when a wire command fails to decode: unknown type, bad shape, or a faction
/// that does not match the sender (faction spoof). Never thrown for a well-formed bundle.</summary>
public sealed class CommandCodecException : System.Exception
{
    public CommandCodecException(string message) : base(message) { }
}

/// <summary>Serializes every <see cref="Command"/> subclass to the lockstep wire and back. Pure C#
/// and sim types only (no Godot), so <c>game/tests</c> exercises it without an engine. The wire
/// shape mirrors the scenario command objects (tools/sim-host HostedWorld.DecodeCommands): a
/// <c>"type"</c> tag plus <c>tick</c>/<c>faction</c> and per-type fields. Fix64 travels as its raw
/// Q32.32 long (lossless, no double round-trip); enums travel as ints; an optional Unload
/// passenger is omitted when null. <see cref="Decode"/> validates the faction on receipt so a peer
/// cannot stamp another side's orders (faction spoof).</summary>
public static class CommandCodec
{
    /// <summary>Every command type name on the wire. Kept next to the codec so the round-trip test
    /// can assert 100% coverage against <c>sim/core/Commands.cs</c>.</summary>
    public static readonly string[] TypeNames =
    {
        "move", "attack-move", "attack", "stop", "spend", "place", "train", "cancel", "deploy",
        "rally", "harvest", "sell", "switch", "phase", "conscript", "capture", "load", "unload",
        "teleport", "fire", "repair-mode", "repair-building", "bridge", "stance", "spacing",
    };

    public static JsonObject Encode(Command c)
    {
        var o = new JsonObject { ["type"] = Type(c), ["tick"] = c.Tick, ["faction"] = c.Faction };
        switch (c)
        {
            case MoveCommand m: Units(o, m.Units); Vec(o, "target", m.Target); o["queue"] = m.Queue; break;
            case AttackMoveCommand am: Units(o, am.Units); Vec(o, "target", am.Target); o["queue"] = am.Queue; break;
            case AttackCommand a: Units(o, a.Units); o["target"] = a.Target.Value; o["queue"] = a.Queue; break;
            case StopCommand s: Units(o, s.Units); break;
            case SpendCommand sp: o["amount"] = sp.Amount; break;
            case PlaceBuildingCommand pb: o["building"] = pb.BuildingId; Vec(o, "at", pb.Cell); break;
            case TrainCommand t: o["building"] = t.BuildingId.Value; o["unit"] = t.UnitId; break;
            case CancelProductionCommand cp: o["building"] = cp.BuildingId.Value; o["index"] = cp.Index; break;
            case DeployCommand d: o["unit"] = d.Unit.Value; break;
            case RallyCommand r: o["building"] = r.BuildingId.Value; Vec(o, "at", r.Target); break;
            case HarvestCommand h: Units(o, h.Units); o["vein"] = h.Vein; break;
            case SellCommand sl: o["building"] = sl.Building.Value; break;
            case SwitchCommand sw: o["building"] = sw.Building.Value; o["on"] = sw.On; break;
            case PhaseCommand p: Units(o, p.Units); break;
            case ConscriptCommand co: Units(o, co.Units); break;
            case CaptureCommand cap: Units(o, cap.Units); o["target"] = cap.Target.Value; break;
            case LoadCommand l: Units(o, l.Units); o["holder"] = l.Holder.Value; break;
            case UnloadCommand u: o["holder"] = u.Holder.Value; if (u.Passenger is { } pg) o["passenger"] = pg.Value; break;
            case TeleportCommand tp: Units(o, tp.Units); o["node"] = tp.Node.Value; break;
            case FireCommand f: o["building"] = f.Building.Value; Vec(o, "target", f.Target); break;
            case RepairModeCommand rm: o["building"] = rm.Building.Value; o["on"] = rm.On; break;
            case RepairBuildingCommand rb: o["building"] = rb.Building.Value; o["on"] = rb.On; break;
            case BridgeCommand b: Units(o, b.Units); o["bridge"] = b.Bridge; break;
            case StanceCommand st: Units(o, st.Units); o["stance"] = (int)st.Stance; break;
            case SpacingCommand sp2: Units(o, sp2.Units); o["spacing"] = (int)sp2.Spacing; break;
            default: throw new CommandCodecException($"unencoded command type '{c.GetType().Name}'");
        }
        return o;
    }

    /// <summary>Decode one command and validate its faction against the sender's. A mismatch is a
    /// spoof (a peer stamping another side's orders) and throws.</summary>
    public static Command Decode(JsonElement el, int faction)
    {
        var type = el.GetProperty("type").GetString() ?? throw new CommandCodecException("command has no type");
        var tick = el.GetProperty("tick").GetInt32();
        var fc = el.GetProperty("faction").GetInt32();
        if (fc != faction) throw new CommandCodecException($"faction spoof: command '{type}' tagged {fc}, sender is {faction}");
        EntityId Id(string name) => new(el.GetProperty(name).GetInt32());
        FixVec2 Vec(string name)
        {
            var a = el.GetProperty(name);
            return new FixVec2(Fix64.FromRaw(a[0].GetInt64()), Fix64.FromRaw(a[1].GetInt64()));
        }
        EntityId[] Uids()
        {
            var u = el.GetProperty("units");
            var list = new EntityId[u.GetArrayLength()];
            var i = 0;
            foreach (var e in u.EnumerateArray()) list[i++] = new EntityId(e.GetInt32());
            return list;
        }
        switch (type)
        {
            case "move": return new MoveCommand(tick, fc, Uids(), Vec("target"), el.GetProperty("queue").GetBoolean());
            case "attack-move": return new AttackMoveCommand(tick, fc, Uids(), Vec("target"), el.GetProperty("queue").GetBoolean());
            case "attack": return new AttackCommand(tick, fc, Uids(), Id("target"), el.GetProperty("queue").GetBoolean());
            case "stop": return new StopCommand(tick, fc, Uids());
            case "spend": return new SpendCommand(tick, fc, el.GetProperty("amount").GetInt32());
            case "place": return new PlaceBuildingCommand(tick, fc, el.GetProperty("building").GetString()!, Vec("at"));
            case "train": return new TrainCommand(tick, fc, Id("building"), el.GetProperty("unit").GetString()!);
            case "cancel": return new CancelProductionCommand(tick, fc, Id("building"), el.GetProperty("index").GetInt32());
            case "deploy": return new DeployCommand(tick, fc, Id("unit"));
            case "rally": return new RallyCommand(tick, fc, Id("building"), Vec("at"));
            case "harvest": return new HarvestCommand(tick, fc, Uids(), el.GetProperty("vein").GetInt32());
            case "sell": return new SellCommand(tick, fc, Id("building"));
            case "switch": return new SwitchCommand(tick, fc, Id("building"), el.GetProperty("on").GetBoolean());
            case "phase": return new PhaseCommand(tick, fc, Uids());
            case "conscript": return new ConscriptCommand(tick, fc, Uids());
            case "capture": return new CaptureCommand(tick, fc, Uids(), Id("target"));
            case "load": return new LoadCommand(tick, fc, Uids(), Id("holder"));
            case "unload": return new UnloadCommand(tick, fc, Id("holder"), el.TryGetProperty("passenger", out var pg) ? new EntityId(pg.GetInt32()) : null);
            case "teleport": return new TeleportCommand(tick, fc, Uids(), Id("node"));
            case "fire": return new FireCommand(tick, fc, Id("building"), Vec("target"));
            case "repair-mode": return new RepairModeCommand(tick, fc, Id("building"), el.GetProperty("on").GetBoolean());
            case "repair-building": return new RepairBuildingCommand(tick, fc, Id("building"), el.GetProperty("on").GetBoolean());
            case "bridge": return new BridgeCommand(tick, fc, Uids(), el.GetProperty("bridge").GetInt32());
            case "stance": return new StanceCommand(tick, fc, Uids(), (UnitStance)el.GetProperty("stance").GetInt32());
            case "spacing": return new SpacingCommand(tick, fc, Uids(), (UnitSpacing)el.GetProperty("spacing").GetInt32());
            default: throw new CommandCodecException($"unknown command type '{type}'");
        }
    }

    /// <summary>Encode one peer's per-tick bundle as <c>{"tick":t,"commands":[...]}</c>. The tick
    /// travels in the envelope because an empty bundle carries no commands to infer it from.</summary>
    public static string EncodeBundle(int tick, IReadOnlyList<Command> commands)
    {
        var arr = new JsonArray();
        foreach (var c in commands) arr.Add(Encode(c));
        return new JsonObject { ["tick"] = tick, ["commands"] = arr }.ToJsonString();
    }

    /// <summary>Decode a bundle, validating every command's faction against the sender and every
    /// command's stamp against the envelope tick. Returns the tick and the commands.</summary>
    public static (int Tick, List<Command> Commands) DecodeBundle(string json, int faction)
    {
        var list = new List<Command>();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tick = root.GetProperty("tick").GetInt32();
        foreach (var el in root.GetProperty("commands").EnumerateArray())
        {
            var c = Decode(el, faction);
            if (c.Tick != tick) throw new CommandCodecException($"bundle tick {tick} contains a command stamped {c.Tick}");
            list.Add(c);
        }
        return (tick, list);
    }

    private static string Type(Command c) => c switch
    {
        MoveCommand => "move",
        AttackMoveCommand => "attack-move",
        AttackCommand => "attack",
        StopCommand => "stop",
        SpendCommand => "spend",
        PlaceBuildingCommand => "place",
        TrainCommand => "train",
        CancelProductionCommand => "cancel",
        DeployCommand => "deploy",
        RallyCommand => "rally",
        HarvestCommand => "harvest",
        SellCommand => "sell",
        SwitchCommand => "switch",
        PhaseCommand => "phase",
        ConscriptCommand => "conscript",
        CaptureCommand => "capture",
        LoadCommand => "load",
        UnloadCommand => "unload",
        TeleportCommand => "teleport",
        FireCommand => "fire",
        RepairModeCommand => "repair-mode",
        RepairBuildingCommand => "repair-building",
        BridgeCommand => "bridge",
        StanceCommand => "stance",
        SpacingCommand => "spacing",
        _ => throw new CommandCodecException($"unencoded command type '{c.GetType().Name}'"),
    };

    private static void Units(JsonObject o, EntityId[] ids)
    {
        var arr = new JsonArray();
        for (var i = 0; i < ids.Length; i++) arr.Add(ids[i].Value);
        o["units"] = arr;
    }

    private static void Vec(JsonObject o, string name, FixVec2 v) =>
        o[name] = new JsonArray { v.X.Raw, v.Y.Raw };
}
