using System;
using Godot;
using Rts.Sim.Core;

namespace Rts.Game;

/// <summary>Headless check for the audio area (run: godot --path game --headless
/// res://audio/audio_selftest.tscn). Verifies the bus layout, stream generation,
/// the public API and the Master limiter under a playback-enabled burst. Exits
/// nonzero on failure. Prints AUDIO PASS only when every check holds.</summary>
public partial class AudioSelfTest : Node
{
    private enum Phase { Sync, Burst }

    private Phase _phase = Phase.Sync;
    private int _framesWaited;
    private bool _ok = true;
    private RtsAudioController? _audio;

    public override void _Ready()
    {
        _audio = new RtsAudioController();
        AddChild(_audio); // _Ready runs now: EnsureBuses + pool

        // --- sync checks ---
        foreach (var bus in new[] { "Master", "SFX", "UI", "Ambience" })
            if (AudioServer.GetBusIndex(bus) < 0)
            {
                _ok = false;
                GD.PrintErr($"missing bus {bus}");
            }

        var master = AudioServer.GetBusIndex("Master");
        var hasLimiter = false;
        for (var i = 0; i < AudioServer.GetBusEffectCount(master); i++)
            if (AudioServer.GetBusEffect(master, i) is AudioEffectHardLimiter)
            {
                hasLimiter = true;
                break;
            }
        if (!hasLimiter)
        {
            _ok = false;
            GD.PrintErr("missing Master limiter");
        }

        foreach (SfxId id in System.Enum.GetValues<SfxId>())
        {
            var wav = AudioSynth.Build(id);
            var expectedBytes = (int)(AudioSynth.ExpectedDurationSeconds(id) * AudioSynth.SampleRate) * 2;
            if (wav.Data.Length != expectedBytes)
            {
                _ok = false;
                GD.PrintErr($"{id} stream length mismatch: {wav.Data.Length} bytes, expected {expectedBytes}");
            }
        }

        // Dummy guard: on headless drivers playback is disabled but the API stays live
        var isHeadless = AudioServer.GetDriverName() is "Dummy" or "NoSound";
        if (isHeadless)
        {
            _audio.Play(SfxId.RifleShot); // must not throw
            if (_audio.PlaybackEnabled)
            {
                _ok = false;
                GD.PrintErr("playback should be disabled under Dummy/NoSound driver");
            }
        }
        else if (!_audio.PlaybackEnabled)
        {
            _ok = false;
            GD.PrintErr("playback should be enabled on a real driver");
        }

        // Volume/mute API: slider 0 mutes, slider 0.5 unmutes
        RtsAudioController.SetBusLevel(RtsAudioController.BusSfx, 0.5f);
        RtsAudioController.SetBusLevel(RtsAudioController.BusSfx, 0f);
        if (!AudioServer.IsBusMute(AudioServer.GetBusIndex(RtsAudioController.BusSfx)))
        {
            _ok = false;
            GD.PrintErr("SFX bus should be muted at slider 0");
        }
        RtsAudioController.SetBusMute(RtsAudioController.BusSfx, false);

        if (!_ok)
        {
            GD.Print("AUDIO FAIL");
            GetTree().Quit(1);
            return;
        }

        // --- burst phase: force playback and drive the mixer past the voice cap ---
        _audio.ForcePlayback();
        var events = new System.Collections.Generic.List<SimEvent>();
        for (var i = 0; i < 60; i++)
            events.Add(new SimEvent(1, SimEventKind.Death, new EntityId(1), new EntityId(2), Fix64.One, 0));
        _audio.OnSimEvents(events);
        _audio.PlayOrderAck();
        _audio.PlayAttackConfirm();
        _audio.PlayBuildingPlaced();
        _audio.PlayConstructionComplete();
        _audio.PlayUnitReady();
        _audio.PlayLowPowerAlarm();
        _phase = Phase.Burst;
    }

    public override void _Process(double delta)
    {
        if (_phase != Phase.Burst) return;
        _framesWaited++;
        if (_framesWaited < 10) return;
        var master = AudioServer.GetBusIndex("Master");
        var peak = Math.Max(
            AudioServer.GetBusPeakVolumeLeftDb(master, 0),
            AudioServer.GetBusPeakVolumeRightDb(master, 0));
        var burstOk = peak < 0f;
        GD.Print($"Master peak {peak:F2} dBFS");
        if (!burstOk)
            GD.PrintErr($"Master peak {peak:F2} dBFS >= 0 dBFS");
        GD.Print(burstOk ? "AUDIO PASS" : "AUDIO FAIL");
        GetTree().Quit(burstOk ? 0 : 1);
    }
}
