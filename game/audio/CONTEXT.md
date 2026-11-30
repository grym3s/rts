# game/audio — procedural RTS sound

Owns: the SFX/UI/Ambience bus layout (created at runtime over Master), a voice-capped player pool (12 SFX + 4 UI), and all game sound, synthesized in code as 16-bit `AudioStreamWAV` — no audio assets. `RtsAudioController` is the entry point: `Play(SfxId)`, `OnSimEvents(world.Events)` (Shot → rifle, Death → explosion, SuperweaponFired → warning, rate-limited), UI helpers, and `SetBusLevel`/`SetBusMute` sliders. `AudioSynth` builds the ten sounds deterministically.
Reads: `SimEvent` lists handed in by the caller. Writes: nothing outside this folder; playback only.
Headless: Dummy/NoSound drivers disable playback, API stays live; `godot --path game --headless res://audio/audio_selftest.tscn` prints `AUDIO PASS`.
Do NOT: edit `Main.cs` here (M4 wires the feed), add audio files, or play per-unit uncapped players.
