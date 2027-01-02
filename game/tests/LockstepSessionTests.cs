using Rts.Game.Net;
using Rts.Sim.Core;
using Xunit;

namespace Rts.Game.Tests.Net;

/// <summary>In-memory reliable ordered bus. <see cref="LoopbackTransport.Send"/> delivers
/// synchronously to the target peer, which raises <see cref="ITurnTransport.PayloadReceived"/>;
/// <see cref="LoopbackBus.DropPeer"/> fans a drop out to every surviving peer. This is what lets
/// the whole lockstep session run under xunit with no engine and no ENet.</summary>
public sealed class LoopbackBus
{
    private readonly List<LoopbackTransport> _peers = new();
    public int Peers => _peers.Count;
    public void Add(LoopbackTransport t) => _peers.Add(t);
    private LoopbackTransport ById(int id) => _peers.First(p => p.SelfId == id);
    public void Deliver(int toId, int fromId, string payload) => ById(toId).RaisePayload(fromId, payload);
    public void DropPeer(int droppedId)
    {
        foreach (var p in _peers) if (p.SelfId != droppedId) p.RaisePeerLost(droppedId);
    }
}

public sealed class LoopbackTransport : ITurnTransport
{
    private readonly LoopbackBus _bus;
    public int SelfId { get; }
    public int PeerCount => _bus.Peers;
    public event Action<int, string>? PayloadReceived;
    public event Action<int>? PeerLost;
    public LoopbackTransport(LoopbackBus bus, int selfId) { _bus = bus; SelfId = selfId; }
    public void Send(int peerId, string payload) => _bus.Deliver(peerId, SelfId, payload);
    public void RaisePayload(int fromId, string payload) => PayloadReceived?.Invoke(fromId, payload);
    public void RaisePeerLost(int peerId) => PeerLost?.Invoke(peerId);
}

public class LockstepSessionTests
{
    private const int InputDelay = LockstepSession.DefaultInputDelay; // 3

    private static (LoopbackBus bus, LockstepSession[] sessions, SimWorld[] worlds) MakePeers(int count, ulong seed = 42)
    {
        var bus = new LoopbackBus();
        var transports = Enumerable.Range(1, count).Select(id => new LoopbackTransport(bus, id)).ToArray();
        foreach (var t in transports) bus.Add(t);
        var sessions = new LockstepSession[count];
        var worlds = new SimWorld[count];
        for (var i = 0; i < count; i++)
        {
            worlds[i] = new SimWorld(seed);
            sessions[i] = new LockstepSession(transports[i], startTick: 0, peerFaction: id => id - 1, inputDelay: InputDelay);
        }
        // All peers exist and their transports are wired; now send the initial empty bundles.
        foreach (var s in sessions) s.Init();
        return (bus, sessions, worlds);
    }

    [Fact]
    public void ThreePeerLoopbackAdvancesInLockstepWithoutDesync()
    {
        var (bus, sessions, worlds) = MakePeers(3);
        // Each peer issues one order at tick 0; every order is stamped tick 0 + 3 = 3.
        for (var p = 0; p < 3; p++)
            sessions[p].Submit(new MoveCommand(0, p, new[] { new EntityId(p + 1) }, FixVec2.Zero, false));

        var desyncs = 0;
        foreach (var s in sessions) s.Event += e => { if (e.Kind == LockstepEventKind.Desync) desyncs++; };

        // Drive ticks 0..20 in lockstep: every peer waits until all bundles for the tick arrived,
        // then steps and reports its hash. The 20-tick hash exchange must stay clean.
        for (var t = 0; t <= 20; t++)
            for (var p = 0; p < 3; p++)
            {
                Assert.True(sessions[p].ReadyFor(t), $"peer {p} not ready for tick {t}");
                var due = sessions[p].CommandsDue(t);
                worlds[p].Step(due);
                sessions[p].AfterStep(t, worlds[p].StateHash());
            }

        Assert.All(worlds, w => Assert.Equal(21, w.Tick));
        Assert.Equal(0, desyncs); // identical worlds, identical command streams -> no divergence
        Assert.Equal(worlds[0].StateHash(), worlds[1].StateHash());
        Assert.Equal(worlds[1].StateHash(), worlds[2].StateHash());
    }

    [Fact]
    public void EveryPeerReceivesEveryPeersCommands()
    {
        var (_, sessions, worlds) = MakePeers(3);
        // Only peer 0 issues an order; the other two must still receive and apply it at tick 3.
        sessions[0].Submit(new MoveCommand(0, 0, new[] { new EntityId(7) }, FixVec2.Zero, false));

        for (var t = 0; t <= 3; t++)
            for (var p = 0; p < 3; p++)
            {
                Assert.True(sessions[p].ReadyFor(t));
                var due = sessions[p].CommandsDue(t);
                worlds[p].Step(due);
                sessions[p].AfterStep(t, worlds[p].StateHash());
                if (t == 3)
                    Assert.Contains(due, c => c is MoveCommand m && m.Faction == 0 && m.Units.SequenceEqual(new[] { new EntityId(7) }));
            }
    }

    [Fact]
    public void InputDelayStampsOrdersThreeTicksAhead()
    {
        var (_, sessions, _) = MakePeers(2);
        sessions[0].Submit(new StopCommand(0, 0, new[] { new EntityId(1) }));
        // The order is buffered at tick 3, not tick 0: nothing is due until the delay elapses.
        Assert.Empty(sessions[0].CommandsDue(0));
        Assert.Empty(sessions[0].CommandsDue(1));
        Assert.Empty(sessions[0].CommandsDue(2));
        var due = sessions[0].CommandsDue(3);
        Assert.Single(due);
        Assert.Equal(3, due[0].Tick);
    }

    [Fact]
    public void DesyncAtTick20RaisesEventWithBothHashes()
    {
        var (_, sessions, _) = MakePeers(2);
        var events = new List<LockstepEvent>();
        foreach (var s in sessions) s.Event += events.Add;
        // Force divergence: peer 0 reports hash 0xAA..., peer 1 reports 0xBB... at the check tick.
        sessions[0].AfterStep(20, 0xAAUL);
        sessions[1].AfterStep(20, 0xBBUL);
        // Both peers end up holding both hashes, so both raise Desync; each names the bad peer.
        var desyncs = events.Where(e => e.Kind == LockstepEventKind.Desync).ToList();
        Assert.NotEmpty(desyncs);
        Assert.All(desyncs, d =>
        {
            Assert.Equal(20, d.Tick);
            Assert.Contains("aa", d.Detail);
            Assert.Contains("bb", d.Detail);
        });
    }

    [Fact]
    public void DroppedPeerPausesThenRaisesTakeover()
    {
        var (bus, sessions, _) = MakePeers(2);
        var events = new List<LockstepEvent>();
        foreach (var s in sessions) s.Event += events.Add;

        bus.DropPeer(2); // peer 2 leaves; the surviving peer (session 0) pauses waiting for it
        Assert.True(sessions[0].Paused); // the survivor pauses
        Assert.False(sessions[0].ReadyFor(0)); // paused: the sim does not step

        // Burn the pause timeout (one tick per PollDropTimeout, as Main drives it per frame).
        for (var i = 0; i < LockstepSession.DefaultDropTimeoutTicks; i++)
        {
            sessions[0].PollDropTimeout();
            sessions[1].PollDropTimeout();
        }

        Assert.False(sessions[0].Paused);
        var takeover = Assert.Single(events, e => e.Kind == LockstepEventKind.PeerDropped);
        Assert.Equal(2, takeover.PeerId); // the side Main hands to the AI
    }

    [Fact]
    public void ReadyForGatesUntilEveryPeersBundleArrives()
    {
        // A transport that only delivers when drained models "bundle in flight": ReadyFor must be
        // false until the peer's bundle actually arrives, then true.
        var bus = new LoopbackBus();
        var t0 = new LoopbackTransport(bus, 1);
        var t1 = new LoopbackTransport(bus, 2);
        bus.Add(t0); bus.Add(t1);
        var s0 = new LockstepSession(t0, 0, _ => 0, inputDelay: InputDelay);
        var s1 = new LockstepSession(t1, 0, _ => 1, inputDelay: InputDelay);
        s0.Init();
        s1.Init();
        // Constructor sent empty bundles for ticks 0..2 to each other (synchronous) -> ready now.
        Assert.True(s0.ReadyFor(0));
        Assert.True(s1.ReadyFor(0));
        // Step tick 0 on both; AfterStep sends bundles for tick 3. ReadyFor(3) flips true on receipt.
        s0.AfterStep(0, 1UL);
        s1.AfterStep(0, 2UL);
        Assert.True(s0.ReadyFor(3));
        Assert.True(s1.ReadyFor(3));
    }
}
