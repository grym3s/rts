using System;
using System.Collections.Generic;
using Godot;
using Rts.Sim.Core;

namespace Rts.Game;

/// <summary>Audio area entry point. Add as a child of Main; M4 wiring feeds it
/// SimWorld.Events and UI events. Owns the bus layout, a voice-capped player pool
/// and the procedural streams. Never touches sim state.</summary>
public partial class RtsAudioController : Node
{
    public const string BusSfx = "SFX";
    public const string BusUi = "UI";
    public const string BusAmbience = "Ambience";

    private const int SfxVoices = 12;      // 30v30 battles stay capped; excess plays drop
    private const int UiVoices = 4;
    private const int MaxShotsPerBatch = 3; // rate-limit Shot events per tick batch

    private readonly AudioStreamPlayer[] _sfx = new AudioStreamPlayer[SfxVoices];
    private readonly AudioStreamPlayer[] _ui = new AudioStreamPlayer[UiVoices];
    private readonly Dictionary<SfxId, AudioStreamWav> _streams = new();
    private readonly Random _rng = new();
    private int _sfxAt;
    private int _uiAt;
    private bool _playbackEnabled = true;

    public bool PlaybackEnabled => _playbackEnabled;

    /// <summary>Test hook: force playback on even under a Dummy/NoSound driver so the
    /// mixer path can be exercised headless.</summary>
    public void ForcePlayback() => _playbackEnabled = true;

    /// <summary>Stop every pooled voice. Used by the self-test before exit so no
    /// playback objects outlive the run.</summary>
    public void StopAll()
    {
        foreach (var p in _sfx) p.Stop();
        foreach (var p in _ui) p.Stop();
    }

    public override void _Ready()
    {
        EnsureBuses();
        // Headless guard: Dummy/NoSound drivers produce no output; keep the API
        // callable, skip synthesis and playback so smoke runs stay cheap and silent.
        if (AudioServer.GetDriverName() is "Dummy" or "NoSound")
        {
            _playbackEnabled = false;
            GD.Print($"audio: {AudioServer.GetDriverName()} driver, playback disabled (API active)");
        }
        for (var i = 0; i < SfxVoices; i++) _sfx[i] = MakePlayer(BusSfx);
        for (var i = 0; i < UiVoices; i++) _ui[i] = MakePlayer(BusUi);
    }

    /// <summary>Creates the SFX / UI / Ambience buses (each sending to Master) once.
    /// Safe to call from anywhere, any time.</summary>
    public static void EnsureBuses()
    {
        AddBusIfMissing(BusSfx);
        AddBusIfMissing(BusUi);
        AddBusIfMissing(BusAmbience);
        AddMasterLimiter();
    }

    // Hard limiter on Master: keeps the default/full-volume mix below full scale even
    // with overlapping SFX and UI voices. The voice cap stays as the polyphony guard.
    private static void AddMasterLimiter()
    {
        var master = AudioServer.GetBusIndex("Master");
        for (var i = 0; i < AudioServer.GetBusEffectCount(master); i++)
            if (AudioServer.GetBusEffect(master, i) is AudioEffectHardLimiter) return;
        AudioServer.AddBusEffect(master, new AudioEffectHardLimiter { CeilingDb = -0.3f });
    }

    private static void AddBusIfMissing(string name)
    {
        if (AudioServer.GetBusIndex(name) >= 0) return;
        var idx = AudioServer.BusCount;
        AudioServer.AddBus(idx);
        AudioServer.SetBusName(idx, name);
        AudioServer.SetBusSend(idx, "Master"); // new buses already send to Master; be explicit
    }

    /// <summary>Settings slider 0..1 → bus gain. Squared for even travel; mute at 0
    /// instead of -inf dB.</summary>
    public static void SetBusLevel(string bus, float slider01)
    {
        var idx = AudioServer.GetBusIndex(bus);
        if (idx < 0)
        {
            GD.PushError($"no audio bus {bus}");
            return;
        }
        var gain = Mathf.Clamp(slider01, 0f, 1f);
        AudioServer.SetBusMute(idx, gain <= 0f);
        if (gain > 0f) AudioServer.SetBusVolumeLinear(idx, gain * gain);
    }

    public static void SetBusMute(string bus, bool muted)
    {
        var idx = AudioServer.GetBusIndex(bus);
        if (idx < 0)
        {
            GD.PushError($"no audio bus {bus}");
            return;
        }
        AudioServer.SetBusMute(idx, muted);
    }

    /// <summary>Play one game sound on a free pooled voice. gain 0..1 scales the
    /// voice; combat sounds get pitch jitter so rapid repeats do not machine-gun.</summary>
    public void Play(SfxId id, float gain = 1f)
    {
        if (!_playbackEnabled) return;
        var ui = BusFor(id) == BusUi;
        var player = ui ? Next(_ui, ref _uiAt) : Next(_sfx, ref _sfxAt);
        player.Stream = Stream(id);
        player.VolumeLinear = Mathf.Clamp(gain, 0f, 1f);
        player.PitchScale = Jitter(id);
        player.Play();
    }

    /// <summary>Feed one tick of sim events (call after each SimWorld.Step with
    /// world.Events). Maps sim happenings to game sounds.</summary>
    public void OnSimEvents(IReadOnlyList<SimEvent> events)
    {
        var shots = 0;
        foreach (var e in events)
        {
            switch (e.Kind)
            {
                case SimEventKind.Shot:
                    if (shots++ < MaxShotsPerBatch) Play(SfxId.RifleShot, 0.7f);
                    break;
                case SimEventKind.Death:
                    Play(SfxId.Explosion, 0.5f);
                    break;
                case SimEventKind.SuperweaponFired:
                    Play(SfxId.SuperweaponWarning);
                    break;
            }
        }
    }

    // --- UI event API for M4 wiring ---

    public void PlayOrderAck() => Play(SfxId.OrderAck);
    public void PlayAttackConfirm() => Play(SfxId.AttackConfirm);
    public void PlayBuildingPlaced() => Play(SfxId.BuildingPlaced);
    public void PlayConstructionComplete() => Play(SfxId.ConstructionComplete);
    public void PlayUnitReady() => Play(SfxId.UnitReady);
    public void PlayLowPowerAlarm() => Play(SfxId.LowPowerAlarm, 0.8f);

    private AudioStreamWav Stream(SfxId id)
    {
        if (!_streams.TryGetValue(id, out var wav))
            _streams[id] = wav = AudioSynth.Build(id);
        return wav;
    }

    private AudioStreamPlayer MakePlayer(string bus)
    {
        var p = new AudioStreamPlayer { Bus = bus };
        AddChild(p);
        return p;
    }

    private static AudioStreamPlayer Next(AudioStreamPlayer[] pool, ref int at)
    {
        var p = pool[at];
        at = (at + 1) % pool.Length;
        return p;
    }

    private static string BusFor(SfxId id) =>
        id is SfxId.OrderAck or SfxId.AttackConfirm or SfxId.UnitReady
            or SfxId.ConstructionComplete or SfxId.LowPowerAlarm or SfxId.SuperweaponWarning
            ? BusUi : BusSfx;

    private float Jitter(SfxId id) =>
        id is SfxId.RifleShot or SfxId.CannonFire or SfxId.Explosion
            ? 0.94f + (float)_rng.NextDouble() * 0.12f
            : 1f;
}
