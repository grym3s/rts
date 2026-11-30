using Godot;
using Rts.Sim.Core;

namespace Rts.Game;

/// <summary>Headless check for the audio area (run: godot --path game --headless
/// res://audio/audio_selftest.tscn). Verifies the bus layout, stream generation and
/// the public API without audio hardware. Prints AUDIO PASS on success.</summary>
public partial class AudioSelfTest : Node
{
    public override void _Ready()
    {
        var ok = true;
        var audio = new RtsAudioController();
        AddChild(audio); // _Ready runs now: EnsureBuses + pool

        foreach (var bus in new[] { "Master", "SFX", "UI", "Ambience" })
            if (AudioServer.GetBusIndex(bus) < 0)
            {
                ok = false;
                GD.PrintErr($"missing bus {bus}");
            }

        foreach (SfxId id in System.Enum.GetValues<SfxId>())
        {
            var wav = AudioSynth.Build(id);
            if (wav.Data.Length < wav.MixRate / 20) // at least 50 ms of audio
            {
                ok = false;
                GD.PrintErr($"{id} stream too short: {wav.Data.Length} bytes");
            }
            audio.Play(id); // must not throw on Dummy/NoSound drivers
        }

        // Sim-event path: a Shot batch beyond the cap plus a superweapon launch.
        var events = new System.Collections.Generic.List<SimEvent>();
        for (var i = 0; i < 10; i++)
            events.Add(new SimEvent(1, SimEventKind.Shot, new EntityId(1), new EntityId(2), Fix64.One, 0));
        events.Add(new SimEvent(1, SimEventKind.SuperweaponFired, new EntityId(3), EntityId.None, Fix64.One, 0));
        audio.OnSimEvents(events);

        // Volume/mute API must not throw and must mute at zero.
        RtsAudioController.SetBusLevel(RtsAudioController.BusSfx, 0.5f);
        RtsAudioController.SetBusLevel(RtsAudioController.BusSfx, 0f);
        ok &= AudioServer.IsBusMute(AudioServer.GetBusIndex(RtsAudioController.BusSfx));
        RtsAudioController.SetBusMute(RtsAudioController.BusSfx, false);
        RtsAudioController.SetBusLevel("NoSuchBus", 0.5f); // push_error path, no crash

        GD.Print(ok ? "AUDIO PASS" : "AUDIO FAIL");
        GetTree().Quit();
    }
}
