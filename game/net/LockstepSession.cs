using System;
using System.Collections.Generic;
using System.Linq;
using Rts.Sim.Core;

namespace Rts.Game.Net;

/// <summary>A reliable, ordered point-to-point channel between lockstep peers. The game wires an
/// ENet-backed implementation (NetLobby); Net.Tests wires an in-memory loopback so the whole
/// session logic runs without an engine. Payloads are JSON strings; ordering and reliability are
/// the transport's job, so the session never reorders or re-sends.</summary>
public interface ITurnTransport
{
    /// <summary>Total participants including self (host + clients).</summary>
    int PeerCount { get; }

    /// <summary>This peer's id (ENet: server = 1, clients 2+).</summary>
    int SelfId { get; }

    /// <summary>Send a reliable payload to one peer.</summary>
    void Send(int peerId, string payload);

    /// <summary>Raised when a payload arrives from <c>fromId</c>.</summary>
    event Action<int, string>? PayloadReceived;

    /// <summary>Raised when a peer drops (its id), for the disconnect / AI-takeover path.</summary>
    event Action<int>? PeerLost;
}

/// <summary>What a lockstep session reports to Main: a desync (state hashes disagree) or a peer
/// drop that has exhausted its pause timeout (Main hands that side to the AI).</summary>
public readonly record struct LockstepEvent(LockstepEventKind Kind, int Tick, int PeerId, string Detail);

public enum LockstepEventKind { Desync, PeerDropped }

/// <summary>Lockstep turn driver. Every peer stamps its orders <c>Tick + InputDelay</c>, exchanges
/// reliable per-tick command bundles, and steps a tick only once every peer's bundle for it has
/// arrived. Main keeps rendering every frame, so camera and UI stay at 60 FPS while only the sim
/// step is gated on the network. A StateHash exchange every <see cref="DesyncCheckInterval"/> ticks
/// detects divergence; a dropped peer pauses the match until <see cref="DefaultDropTimeoutTicks"/>,
/// then raises <see cref="LockstepEventKind.PeerDropped"/> so Main can hand its side to the AI.
/// Pure C# + sim types (no Godot): the ENet plumbing lives in NetLobby, the logic here is tested
/// by an in-memory loopback transport.</summary>
public sealed class LockstepSession : ITurnDriver
{
    /// <summary>Default input delay: 3 ticks = 150 ms at 20 ticks/second.</summary>
    public const int DefaultInputDelay = 3;

    /// <summary>Exchange and compare StateHash every this many ticks.</summary>
    public const int DesyncCheckInterval = 20;

    /// <summary>How long a dropped peer's side keeps waiting before Main takes it over with the AI.</summary>
    public const int DefaultDropTimeoutTicks = 200; // 10 s at 20 tps

    /// <summary>Total peers in the session (including this one), reported by the transport.</summary>
    public int PeerCount => _transport.PeerCount;

    private readonly ITurnTransport _transport;
    private readonly Func<int, int> _peerFaction;
    private readonly int _inputDelay;
    private readonly int _dropTimeoutTicks;

    /// <summary>The tick the sim is about to step (last completed + 1).</summary>
    private int _tick;

    // Local commands not yet sent, keyed by their stamped tick.
    private readonly Dictionary<int, List<Command>> _local = new();
    // Decoded bundles received from peers, keyed by tick then peer id.
    private readonly Dictionary<int, Dictionary<int, List<Command>>> _received = new();
    // Which peers' bundles for a tick have arrived (self counted when we send its bundle).
    private readonly Dictionary<int, HashSet<int>> _arrived = new();
    // Ticks whose local bundle we have already sent (idempotence).
    private readonly HashSet<int> _sent = new();
    // Hash-exchange state: tick -> peerId -> hash (self included once known).
    private readonly Dictionary<int, Dictionary<int, ulong>> _hashes = new();

    private int _droppedPeer = -1;
    private int _dropCountdown = -1;

    /// <summary>Raised for Main: desync (dump + banner) or a peer drop past its timeout (AI takeover).</summary>
    public event Action<LockstepEvent>? Event;

    public int Tick => _tick;

    /// <summary>The faction a peer id controls (lobby slot mapping). Used for AI takeover when a
    /// peer drops, and by Main to label desyncs.</summary>
    public int FactionOf(int peerId) => _peerFaction(peerId);

    /// <summary>True while the match is paused waiting for a dropped peer's timeout to expire.</summary>
    public bool Paused => _dropCountdown >= 0;

    public LockstepSession(
        ITurnTransport transport,
        int startTick,
        Func<int, int> peerFaction,
        int inputDelay = DefaultInputDelay,
        int dropTimeoutTicks = DefaultDropTimeoutTicks)
    {
        _transport = transport;
        _peerFaction = peerFaction;
        _inputDelay = inputDelay;
        _dropTimeoutTicks = dropTimeoutTicks;
        _tick = startTick;
        _transport.PayloadReceived += OnPayload;
        _transport.PeerLost += OnPeerLost;
    }

    /// <summary>Send the initial empty bundles for ticks that can never receive a new local
    /// command (ticks &lt;= startTick + inputDelay - 1). Call after all peers are constructed
    /// so every peer's transport is ready to receive.</summary>
    public void Init()
    {
        for (var t = _tick; t <= _tick + _inputDelay - 1; t++)
            SendBundle(t);
    }

    public void Submit(Command c)
    {
        var stamp = _tick + _inputDelay;
        if (!_local.TryGetValue(stamp, out var list)) _local[stamp] = list = new List<Command>();
        list.Add(c with { Tick = stamp });
    }

    public bool ReadyFor(int tick)
    {
        if (_dropCountdown >= 0) return false; // paused for a dropped peer
        return _arrived.TryGetValue(tick, out var peers) && peers.Count >= _transport.PeerCount;
    }

    public IReadOnlyList<Command> CommandsDue(int tick)
    {
        var due = new List<Command>();
        if (_local.TryGetValue(tick, out var mine)) { due.AddRange(mine); _local.Remove(tick); }
        if (_received.TryGetValue(tick, out var byPeer))
            foreach (var kv in byPeer.OrderBy(k => k.Key)) due.AddRange(kv.Value);
        _received.Remove(tick);
        _arrived.Remove(tick);
        return due;
    }

    public void AfterStep(int tick, ulong hash)
    {
        _tick = tick + 1;
        // The bundle for tick + inputDelay is now final: the last submission that could stamp it
        // happened while our tick was tick, and we have moved past that.
        SendBundle(tick + _inputDelay);
        if (tick % DesyncCheckInterval == 0) ExchangeHashes(tick, hash);
        if (_dropCountdown >= 0 && --_dropCountdown == 0) TakeOverDroppedPeer();
    }

    /// <summary>Advance the drop-timeout countdown by one sim tick while paused. Main calls this
    /// only when <see cref="Paused"/> (the sim is not stepping, so AfterStep is not running).</summary>
    public void PollDropTimeout()
    {
        if (_dropCountdown >= 0 && --_dropCountdown == 0) TakeOverDroppedPeer();
    }

    private void SendBundle(int tick)
    {
        if (tick < _tick || !_sent.Add(tick)) return;
        var payload = CommandCodec.EncodeBundle(tick, _local.TryGetValue(tick, out var l) ? l : new List<Command>());
        for (var p = 1; p <= _transport.PeerCount; p++)
            if (p != _transport.SelfId) _transport.Send(p, payload);
        MarkArrived(tick, _transport.SelfId);
    }

    private void MarkArrived(int tick, int peerId)
    {
        if (!_arrived.TryGetValue(tick, out var set)) _arrived[tick] = set = new HashSet<int>();
        set.Add(peerId);
    }

    private void OnPayload(int from, string payload)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(payload);
        var root = doc.RootElement;
        if (root.TryGetProperty("kind", out var kind) && kind.GetString() == "hash")
        {
            var tick = root.GetProperty("tick").GetInt32();
            var hash = Convert.ToUInt64(root.GetProperty("hash").GetString(), 16);
            if (!_hashes.TryGetValue(tick, out var map)) _hashes[tick] = map = new Dictionary<int, ulong>();
            map[from] = hash;
            if (map.Count >= _transport.PeerCount) EvaluateHashes(tick, map);
            return;
        }
        var (bundleTick, commands) = CommandCodec.DecodeBundle(payload, _peerFaction(from));
        if (!_received.TryGetValue(bundleTick, out var byPeer)) _received[bundleTick] = byPeer = new Dictionary<int, List<Command>>();
        byPeer[from] = commands;
        MarkArrived(bundleTick, from);
    }

    private void ExchangeHashes(int tick, ulong hash)
    {
        if (!_hashes.TryGetValue(tick, out var map)) _hashes[tick] = map = new Dictionary<int, ulong>();
        map[_transport.SelfId] = hash;
        var payload = $"{{\"kind\":\"hash\",\"tick\":{tick},\"hash\":\"{hash:x16}\"}}";
        for (var p = 1; p <= _transport.PeerCount; p++)
            if (p != _transport.SelfId) _transport.Send(p, payload);
        if (map.Count >= _transport.PeerCount) EvaluateHashes(tick, map);
    }

    private void EvaluateHashes(int tick, Dictionary<int, ulong> map)
    {
        var local = map[_transport.SelfId];
        foreach (var kv in map)
            if (kv.Key != _transport.SelfId && kv.Value != local)
            {
                var detail = string.Join(",", map.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value:x16}"));
                Event?.Invoke(new LockstepEvent(LockstepEventKind.Desync, tick, kv.Key, detail));
                return;
            }
    }

    private void OnPeerLost(int peerId)
    {
        if (_droppedPeer >= 0) return; // one drop at a time; a second waits for the first takeover
        _droppedPeer = peerId;
        _dropCountdown = _dropTimeoutTicks;
    }

    private void TakeOverDroppedPeer()
    {
        var peer = _droppedPeer;
        _droppedPeer = -1;
        _dropCountdown = -1;
        Event?.Invoke(new LockstepEvent(LockstepEventKind.PeerDropped, _tick, peer, $"peer {peer} (faction {_peerFaction(peer)}) timed out"));
    }
}
