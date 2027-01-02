# game/tests — engine-free test projects

Owns: xunit projects that test `game/` code without booting Godot.

| Project | Tests |
|---|---|
| `Net.Tests.csproj` | `game/net` lockstep sources (`CommandCodec`, `ITurnDriver`, `LockstepSession`), compiled straight from `game/net` so no engine is needed. `NetLobby.cs` (ENet/Godot) is excluded. Covers codec round-trip over every command type, faction-spoof rejection, and a 2–3 peer loopback lockstep. |

These projects reference `sim/Sim.csproj` only (plus the compiled `game/net` sources), never
`Game.csproj`, so `dotnet test` runs them without the Godot runtime. The Godot-facing side
(`NetLobby`, `Main` wiring, the lobby scene) is covered by `make godot-test` and the CI godot job.