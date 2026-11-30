# game/ui — RTS presentation controls

Owns: reusable Godot `Control` scene and Dust Front HUD presentation. `HudViewModel` carries display snapshots and emits player intents as C# events; it does not own simulation rules or mutate `SimWorld`.

Reads: immutable UI snapshot values supplied by the game integration layer.
Writes: typed UI intent events for faction choice, build/train/cancel/rally/ability, minimap navigation/orders, and match result actions. The integration owner validates intents and enqueues sim `Command`s.

Do NOT: reference `Main.cs`, `game/world/`, or mutate sim state. The integrating parent owns subscriptions and refresh timing.

Scenes and scripts are text-first. Root scene: `hud.tscn`; theme: `dust_front.tres`. Call `HudViewModel.Publish(snapshot)` from the integration layer, subscribe to its intent events, then bind it to `HudRoot`.
