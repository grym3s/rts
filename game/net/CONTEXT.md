# game/net — lockstep multiplayer networking

Owns: the multiplayer seam between `game/Main.cs` and the network. Everything here turns the
deterministic sim into a shared match: serializing commands, gating each tick on every peer,
detecting desync, and hosting/joining a lobby over ENet.

## Files

| File | Role |
|---|---|
| `CommandCodec.cs` | Serializes 100% of the `Command` subclasses in `sim/core/Commands.cs` to a JSON wire and back. Fix64 travels as its raw Q32.32 long (lossless); enums as ints; an optional `Unload` passenger is omitted when null. `Decode` validates the sender's faction, so a peer cannot stamp another side's orders (faction spoof). Pure C# + sim types — no Godot. |
| `ITurnDriver.cs` | The seam `Main` steps through. `Submit` / `ReadyFor` / `CommandsDue` / `AfterStep`. `LocalTurnDriver` is the single-player implementation (a drained outbox — exactly what Main did before this seam). |
| `LockstepSession.cs` | The multiplayer `ITurnDriver`. Stamps orders `Tick + InputDelay` (default 3 ticks = 150 ms), exchanges reliable per-tick bundles over an `ITurnTransport`, and steps a tick only once every peer's bundle for it has arrived. A `StateHash` exchange every 20 ticks raises `Desync`; a dropped peer pauses the match until a timeout, then raises `PeerDropped` so Main hands its side to the AI. Pure C# — the ENet plumbing is `NetLobby`. |
| `NetLobby.cs` | Godot side: `ENetMultiplayerPeer` host/join, lobby sync (map, seed, slots, factions, teams, rules, ready flags), `StartMatch` broadcast, and the `ITurnTransport` that rides ENet RPCs into `LockstepSession`. |

## Rules

- `sim/` stays network-free: nothing here changes the sim, it only moves commands across peers.
- The transport is an interface (`ITurnTransport`), so `game/tests` drives a whole lockstep match
  over an in-memory loopback with no engine and no ENet. ENet is plumbing, not logic.
- Peer turn gating keeps the sim deterministic; `Main` keeps rendering every frame, so camera and
  UI stay at 60 FPS while only the sim step waits on the network.

## Tests

`game/tests/Net.Tests.csproj` compiles `CommandCodec.cs`, `ITurnDriver.cs` and `LockstepSession.cs`
straight from this folder (excluding the Godot-dependent `NetLobby.cs`) and exercises them with
xunit: codec round-trip over every command type, faction-spoof rejection, and a 2–3 peer loopback
lockstep (advance, command delivery, input-delay stamping, desync at tick 20, drop → AI takeover).