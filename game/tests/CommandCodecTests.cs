using System.Text.Json;
using Rts.Game.Net;
using Rts.Sim.Core;
using Rts.Sim.World;
using Xunit;

namespace Rts.Game.Tests.Net;

/// <summary>Round-trip coverage for <see cref="CommandCodec"/>: every Command subclass survives
/// encode → decode → re-encode byte-identically, faction spoofs and unknown types are rejected,
/// and the bundle envelope carries its tick. Pure C# — no engine, no ENet.</summary>
public class CommandCodecTests
{
    private static readonly EntityId[] U = { new(1), new(2) };
    private static readonly FixVec2 V = new(Fix64.FromRaw(123456789L), Fix64.FromRaw(-987654321L));

    /// <summary>One instance of every Command subclass, in <see cref="CommandCodec.TypeNames"/> order.</summary>
    private static readonly Command[] All =
    {
        new MoveCommand(7, 1, U, V, true),
        new AttackMoveCommand(7, 1, U, V, false),
        new AttackCommand(7, 1, U, new EntityId(9), true),
        new StopCommand(7, 1, U),
        new SpendCommand(7, 1, 500),
        new PlaceBuildingCommand(7, 1, "coalition-reactor", V),
        new TrainCommand(7, 1, new EntityId(3), "coalition-rifleman"),
        new CancelProductionCommand(7, 1, new EntityId(3), 1),
        new DeployCommand(7, 1, new EntityId(4)),
        new RallyCommand(7, 1, new EntityId(3), V),
        new HarvestCommand(7, 1, U, 11),
        new SellCommand(7, 1, new EntityId(5)),
        new SwitchCommand(7, 1, new EntityId(5), false),
        new PhaseCommand(7, 1, U),
        new ConscriptCommand(7, 1, U),
        new CaptureCommand(7, 1, U, new EntityId(6)),
        new LoadCommand(7, 1, U, new EntityId(7)),
        new UnloadCommand(7, 1, new EntityId(7), new EntityId(8)),
        new TeleportCommand(7, 1, U, new EntityId(10)),
        new FireCommand(7, 1, new EntityId(12), V),
        new RepairModeCommand(7, 1, new EntityId(13), true),
        new RepairBuildingCommand(7, 1, new EntityId(13), false),
        new BridgeCommand(7, 1, U, 21),
        new StanceCommand(7, 1, U, UnitStance.Aggressive),
        new SpacingCommand(7, 1, U, UnitSpacing.Spread),
    };

    [Fact]
    public void CoversEveryCommandSubclass()
    {
        // A new Command subclass without a wire name fails here until TypeNames + Encode + Decode grow.
        var subclasses = typeof(Command).Assembly.GetTypes()
            .Count(t => t.IsSubclassOf(typeof(Command)) && !t.IsAbstract);
        Assert.Equal(CommandCodec.TypeNames.Length, subclasses);
        Assert.Equal(All.Length, subclasses); // the sample above covers all of them
    }

    public static IEnumerable<object[]> Samples => All.Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(Samples))]
    public void RoundTripsLosslessly(Command c)
    {
        var json = CommandCodec.Encode(c);
        var back = CommandCodec.Decode(JsonDocument.Parse(json.ToJsonString()).RootElement, c.Faction);
        // Re-encoding the decoded command reproduces the wire exactly: no field lost or reordered.
        Assert.Equal(json.ToJsonString(), CommandCodec.Encode(back).ToJsonString());
    }

    [Fact]
    public void RejectsFactionSpoof()
    {
        var el = JsonDocument.Parse(CommandCodec.Encode(new MoveCommand(7, 1, U, V, false)).ToJsonString()).RootElement;
        Assert.Throws<CommandCodecException>(() => CommandCodec.Decode(el, 2)); // sender is faction 2, command tagged 1
    }

    [Fact]
    public void RejectsUnknownType()
    {
        var el = JsonDocument.Parse("""{"type":"nope","tick":1,"faction":0}""").RootElement;
        Assert.Throws<CommandCodecException>(() => CommandCodec.Decode(el, 0));
    }

    [Fact]
    public void UnloadOmitsNullPassengerAndKeepsSetOne()
    {
        var without = CommandCodec.Encode(new UnloadCommand(7, 1, new EntityId(7))).ToJsonString();
        Assert.DoesNotContain("passenger", without);
        var with = CommandCodec.Encode(new UnloadCommand(7, 1, new EntityId(7), new EntityId(8))).ToJsonString();
        Assert.Contains("passenger", with);
        var back = (UnloadCommand)CommandCodec.Decode(JsonDocument.Parse(with).RootElement, 1);
        Assert.Equal(new EntityId(8), back.Passenger!.Value);
    }

    [Fact]
    public void BundleCarriesTickAndCommands()
    {
        var json = CommandCodec.EncodeBundle(9, new Command[] { new StopCommand(9, 1, U), new SpendCommand(9, 1, 10) });
        var (tick, commands) = CommandCodec.DecodeBundle(json, 1);
        Assert.Equal(9, tick);
        Assert.Equal(2, commands.Count);
        Assert.All(commands, c => Assert.Equal(9, c.Tick));
    }

    [Fact]
    public void BundleRejectsTickMismatch()
    {
        var json = CommandCodec.EncodeBundle(9, new[] { new StopCommand(10, 1, U) }); // envelope 9, command stamped 10
        Assert.Throws<CommandCodecException>(() => CommandCodec.DecodeBundle(json, 1));
    }
}
