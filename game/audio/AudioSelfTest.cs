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
    private enum Phase { Sync, Burst, Done }

    private const int BurstFrames = 45;     // ~0.75 s at 60 fps
    private const float MinAudibleDb = -60f; // below this the burst is silent, not merely quiet

    private Phase _phase = Phase.Sync;
    private int _framesWaited;
    private int _doneFrames;
    private int _exitCode;
    private float _maxPeak = -100f;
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

        foreach (var id in System.Enum.GetValues<SfxId>())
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
            _audio.StopAll();
            _audio.Free();
            _audio = null;
            GetTree().Quit(1);
            return;
        }

        // --- burst phase: restore full levels, force playback, drive the mixer past the voice cap ---
        foreach (var bus in new[] { "Master", RtsAudioController.BusSfx, RtsAudioController.BusUi, RtsAudioController.BusAmbience })
        {
            RtsAudioController.SetBusLevel(bus, 1f);
            RtsAudioController.SetBusMute(bus, false);
        }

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
        if (_phase == Phase.Done)
        {
            _doneFrames++;
            if (_doneFrames < 5) return; // let the audio server release playback objects
            _audio?.Free();
            _audio = null;
            GetTree().Quit(_exitCode);
            return;
        }
        if (_phase != Phase.Burst) return;

        _framesWaited++;
        var master = AudioServer.GetBusIndex("Master");
        var peak = Math.Max(
            AudioServer.GetBusPeakVolumeLeftDb(master, 0),
            AudioServer.GetBusPeakVolumeRightDb(master, 0));
        _maxPeak = Math.Max(_maxPeak, peak);
        if (_framesWaited < BurstFrames) return;

        var audible = _maxPeak > MinAudibleDb;
        var clipped = _maxPeak >= 0f;
        var burstOk = audible && !clipped;
        GD.Print($"Master peak {_maxPeak:F2} dBFS over {BurstFrames} frames");
        if (!audible)
            GD.PrintErr($"burst produced no audible output (peak {_maxPeak:F2} dBFS)");
        if (clipped)
            GD.PrintErr($"Master peak {_maxPeak:F2} dBFS >= 0 dBFS");
        GD.Print(burstOk ? "AUDIO PASS" : "AUDIO FAIL");
        _audio?.StopAll();
        _exitCode = burstOk ? 0 : 1;
        _phase = Phase.Done;
    }
}
