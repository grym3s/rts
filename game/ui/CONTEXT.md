# game/ui — RTS presentation controls

Owns: reusable Godot `Control` scene and Dust Front HUD presentation. `HudViewModel` carries display snapshots and emits player intents as C# events; it does not own simulation rules or mutate `SimWorld`.

Reads: immutable UI snapshot values supplied by the game integration layer.
Writes: typed UI intent events for faction choice, build/train/cancel/rally/ability, minimap navigation/orders, and match result actions. The integration owner validates intents and enqueues sim `Command`s.

Do NOT: reference `Main.cs`, `game/world/`, or mutate sim state. The integrating parent owns subscriptions and refresh timing.

Scenes and scripts are text-first. Root scene: `hud.tscn`; theme: `dust_front.tres`. Call `HudViewModel.Publish(snapshot)` from the integration layer, subscribe to its intent events, then bind it to `HudRoot`.

`HudBridge.cs` (GRY-906) is the game-side integration adapter: it builds `HudSnapshot`s from `SimWorld` state at 5 Hz and turns `HudRoot` intents into sim `Command`s (`HudTrainOption` displays `Name`/cost/tooltip while submitting catalog `Id`; `FactionPicker` updates `PlayerFaction`, jumps the camera to that faction's start, and notifies `Main` via `LocalFactionChanged` to sync renderer, orders, and audio; `LossSummary` reports surviving units and buildings). `HudRoot` diff-updates buttons, pooled queue slots, and abilities in place (zero per-publish `QueueFree()` churn), and `MiniMapControl` renders terrain/ore/fog via a single dirty-tracked RGBA8 `ImageTexture` (`HudSnapshot.MinimapRgba`, 2x2 grid on Tri-Point) with legacy `MapCells` fallback. It lives here but is owned by the integration wiring in `Main.cs`.

`bastion/` holds the interface a player sees (GDScript: main menu, skirmish setup, match HUD; see `bastion/CONTEXT.md`). `BastionHud.cs` connects its HUD to a match: it pushes in the sim's state and `HudBridge`'s snapshots, builds the build menu from the catalogs, and turns HUD signals into `HudViewModel` intents and `OrdersInput` calls. It may read `SimWorld`, never change it. `HudRoot` (Dust Front) now serves scripted runs and `RTS_SCENARIO` only.
