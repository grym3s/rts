using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Rts.Game.Net;

/// <summary>Godot ENet transport + match lobby. Implements <see cref="ITurnTransport"/> so a
/// <see cref="LockstepSession"/> rides ENet RPCs with no engine knowledge in the session itself.
/// Also owns the lobby state machine: host/join, slot/faction/team/ready sync, and the
/// StartMatch broadcast that flips every peer into lockstep.</summary>
public partial class NetLobby : Node, ITurnTransport
{
    private ENetMultiplayerPeer? _peer;
    private LockstepSession? _session;
    private int _selfId = 1;
    private int _peerCount = 1;
    private bool _host;
    private bool _started;

    private readonly Dictionary<int, Slot> _slots = new();
    private string _mapId = "tri-point-skirmish";
    private ulong _seed;
    private int _inputDelay = LockstepSession.DefaultInputDelay;

    public sealed class Slot
    {
        public int PeerId;
        public string Name = "";
        public int Faction;
        public int Team;
        public bool Ready;
    }

    public int PeerCount => _peerCount;
    public int SelfId => _selfId;
    public LockstepSession? Session => _session;
    public IReadOnlyDictionary<int, Slot> Slots => _slots;

    /// <summary>Slot rows for the lobby UI as Godot dictionaries. A raw
    /// <see cref="IReadOnlyDictionary{TKey,TValue}"/> of <see cref="Slot"/> does not cross the
    /// C#/GDScript boundary (godot cannot marshal it to a Variant), so the lobby reads this
    /// godot-native Array-of-Dictionary instead.</summary>
    public Godot.Collections.Array GetSlotData()
    {
        var rows = new Godot.Collections.Array();
        foreach (var s in _slots.Values)
        {
            rows.Add(new Godot.Collections.Dictionary
            {
                ["peer_id"] = s.PeerId,
                ["name"] = s.Name,
                ["faction"] = s.Faction,
                ["team"] = s.Team,
                ["ready"] = s.Ready,
            });
        }
        return rows;
    }
    public string MapId => _mapId;
    public ulong Seed => _seed;
    public int InputDelay => _inputDelay;

    public event Action<int, string>? PayloadReceived;
    public event Action<int>? PeerLost;

    [Signal]
    public delegate void MatchStartedEventHandler();

    [Signal]
    public delegate void LobbyChangedEventHandler();

    /// <summary>Raised on a client once its ENet connection is established and its server-assigned
    /// unique id is known — the moment it can safely set its own lobby slot.</summary>
    [Signal]
    public delegate void JoinedEventHandler();

    // --- ENet host / join -------------------------------------------------------

    public void Host(int port = 7777, int maxClients = 3)
    {
        _host = true;
        _peer = new ENetMultiplayerPeer();
        var err = _peer.CreateServer(port, maxClients);
        if (err != Error.Ok) { GD.PrintErr($"NetLobby: CreateServer failed: {err}"); return; }
        Multiplayer.MultiplayerPeer = _peer;
        _selfId = 1;
        _peerCount = 1;
        _peer.PeerConnected += OnPeerConnected;
        _peer.PeerDisconnected += OnPeerDisconnected;
        GD.Print($"NetLobby: hosting on port {port}");
    }

    public void Join(string address, int port = 7777)
    {
        _host = false;
        _peer = new ENetMultiplayerPeer();
        var err = _peer.CreateClient(address, port);
        if (err != Error.Ok) { GD.PrintErr($"NetLobby: CreateClient failed: {err}"); return; }
        Multiplayer.MultiplayerPeer = _peer;
        _peer.PeerConnected += OnPeerConnected;
        _peer.PeerDisconnected += OnPeerDisconnected;
        Multiplayer.ConnectedToServer += OnConnectedToServer;
        GD.Print($"NetLobby: joining {address}:{port}");
    }

    /// <summary>ENet assigns the client its unique id on connect; cache it and tell the lobby so
    /// the client can set its own slot.</summary>
    private void OnConnectedToServer()
    {
        _selfId = Multiplayer.GetUniqueId();
        EmitSignal(SignalName.Joined);
        GD.Print($"NetLobby: connected as peer {_selfId}");
    }

    private void OnPeerConnected(long id)
    {
        _peerCount = Multiplayer.GetPeers().Length + 1;
        if (_host)
        {
            _slots[(int)id] = new Slot { PeerId = (int)id, Name = $"Player {(int)id}", Faction = (int)id - 1, Team = 0 };
            PushLobby();
        }
        EmitSignal(SignalName.LobbyChanged);
        GD.Print($"NetLobby: peer {(int)id} connected ({_peerCount} peers)");
    }

    private void OnPeerDisconnected(long id)
    {
        _peerCount = Multiplayer.GetPeers().Length + 1;
        _slots.Remove((int)id);
        PeerLost?.Invoke((int)id);
        EmitSignal(SignalName.LobbyChanged);
        GD.Print($"NetLobby: peer {(int)id} disconnected");
    }

    // --- Lobby sync (host authoritative) ----------------------------------------

    public void SetSlot(int peerId, string name, int faction, int team)
    {
        if (_host)
        {
            if (_slots.TryGetValue(peerId, out var s)) { s.Name = name; s.Faction = faction; s.Team = team; }
            else _slots[peerId] = new Slot { PeerId = peerId, Name = name, Faction = faction, Team = team };
            PushLobby();
        }
        else RpcId(1, "NetSlot", peerId, name, faction, team); // client -> host records it and re-broadcasts
        EmitSignal(SignalName.LobbyChanged);
    }

    /// <summary>Host only: a client reported its name/faction/team. Record it on the authoritative
    /// slot table and re-broadcast the full lobby so every peer's mirror agrees.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer)]
    private void NetSlot(int peerId, string name, int faction, int team)
    {
        if (!_host) return;
        if (_slots.TryGetValue(peerId, out var s)) { s.Name = name; s.Faction = faction; s.Team = team; }
        else _slots[peerId] = new Slot { PeerId = peerId, Name = name, Faction = faction, Team = team };
        PushLobby();
        EmitSignal(SignalName.LobbyChanged);
    }

    public void SetReady(bool ready)
    {
        if (_slots.TryGetValue(_selfId, out var s)) s.Ready = ready;
        if (_host) PushLobby();
        else RpcId(1, "NetReady", _selfId, ready); // client -> host records it and re-broadcasts
        EmitSignal(SignalName.LobbyChanged);
    }

    /// <summary>Host only: a client reported its ready flag. Record it on the authoritative slot
    /// table and re-broadcast the full lobby so every peer's mirror (and the Start gate) agrees.</summary>
    [Rpc(MultiplayerApi.RpcMode.AnyPeer)]
    private void NetReady(int peerId, bool ready)
    {
        if (!_host) return;
        if (_slots.TryGetValue(peerId, out var s)) s.Ready = ready;
        PushLobby();
        EmitSignal(SignalName.LobbyChanged);
    }

    public void SetMatchSettings(string mapId, ulong seed, int inputDelay)
    {
        _mapId = mapId;
        _seed = seed;
        _inputDelay = inputDelay;
        if (_host) PushLobby();
        EmitSignal(SignalName.LobbyChanged);
    }

    private void PushLobby()
    {
        var ids = _slots.Keys.ToArray();
        Rpc("NetSync", ids.Length,
            ids.Select(i => _slots[i].Name).ToArray(),
            ids.Select(i => _slots[i].Faction).ToArray(),
            ids.Select(i => _slots[i].Team).ToArray(),
            ids.Select(i => _slots[i].Ready ? 1 : 0).ToArray(),
            _mapId, _seed, _inputDelay);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer)]
    private void NetSync(int count, string[] names, int[] factions, int[] teams, int[] readies, string mapId, ulong seed, int inputDelay)
    {
        _mapId = mapId; _seed = seed; _inputDelay = inputDelay;
        _slots.Clear();
        for (var i = 0; i < count; i++)
            _slots[i + 1] = new Slot { PeerId = i + 1, Name = names[i], Faction = factions[i], Team = teams[i], Ready = readies[i] != 0 };
        _peerCount = count;
        EmitSignal(SignalName.LobbyChanged);
    }

    // --- Start match -------------------------------------------------------------

    public void StartMatch()
    {
        if (!_host) return;
        Rpc("NetStart", _mapId, _seed, _inputDelay);
        BeginMatch(_mapId, _seed, _inputDelay);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer)]
    private void NetStart(string mapId, ulong seed, int inputDelay) => BeginMatch(mapId, seed, inputDelay);

    private void BeginMatch(string mapId, ulong seed, int inputDelay)
    {
        if (_started) return;
        _started = true;
        _mapId = mapId; _seed = seed; _inputDelay = inputDelay;
        _session = new LockstepSession(this, startTick: 0,
            peerFaction: id => _slots.TryGetValue(id, out var s) ? s.Faction : id - 1,
            inputDelay: inputDelay);
        _session.Init();
        EmitSignal(SignalName.MatchStarted);
        GD.Print($"NetLobby: match started ({_peerCount} peers, seed {seed}, delay {inputDelay})");
    }

    // --- ITurnTransport ----------------------------------------------------------

    public void Send(int peerId, string payload) => RpcId(peerId, "NetPayload", _selfId, payload);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer)]
    private void NetPayload(int fromId, string payload) => PayloadReceived?.Invoke(fromId, payload);
}