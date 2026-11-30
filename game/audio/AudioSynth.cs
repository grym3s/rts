using System;
using Godot;

namespace Rts.Game;

/// <summary>The ten procedural game sounds. Names are the stable API callers use.</summary>
public enum SfxId
{
    OrderAck,             // selection or order acknowledgement click
    AttackConfirm,        // attack order confirmed
    RifleShot,            // rifle unit fires
    CannonFire,           // heavy cannon / shell fires
    Explosion,            // vehicle or building destroyed
    BuildingPlaced,       // structure deployed
    ConstructionComplete, // build queue item finished
    UnitReady,            // unit produced
    LowPowerAlarm,        // power deficit pulse
    SuperweaponWarning,   // superweapon launch warning
}

/// <summary>Generates every game sound in code; no audio assets. Each builder returns
/// mono float samples; Build wraps the result as a 16-bit AudioStreamWav.</summary>
public static class AudioSynth
{
    public const int SampleRate = 22050;

    /// <summary>Intended cue duration per sound, in seconds. The self-test checks the
    /// generated stream length against this table.</summary>
    public static double ExpectedDurationSeconds(SfxId id) => id switch
    {
        SfxId.OrderAck => (double)(int)(0.045 * SampleRate) / SampleRate,
        SfxId.AttackConfirm => (double)((int)(0.06 * SampleRate) + (int)(0.05 * SampleRate) + (int)(0.09 * SampleRate)) / SampleRate,
        SfxId.RifleShot => (double)(int)(0.09 * SampleRate) / SampleRate,
        SfxId.CannonFire => (double)(int)(0.30 * SampleRate) / SampleRate,
        SfxId.Explosion => (double)(int)(1.3 * SampleRate) / SampleRate,
        SfxId.BuildingPlaced => (double)((int)(0.16 * SampleRate) + (int)(0.05 * SampleRate)) / SampleRate,
        SfxId.ConstructionComplete => (double)((int)(0.16 * SampleRate) + (int)(0.02 * SampleRate) + (int)(0.30 * SampleRate)) / SampleRate,
        SfxId.UnitReady => (double)(int)(0.09 * SampleRate) / SampleRate,
        SfxId.LowPowerAlarm => (double)((int)(0.13 * SampleRate) + (int)(0.12 * SampleRate) + (int)(0.13 * SampleRate)) / SampleRate,
        SfxId.SuperweaponWarning => (double)(int)(1.6 * SampleRate) / SampleRate,
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    public static AudioStreamWav Build(SfxId id)
    {
        var s = id switch
        {
            SfxId.OrderAck => Tone(1250, 0.045, 90),
            SfxId.AttackConfirm => Seq(Tone(740, 0.06, 55), Silence(0.05), Tone(1110, 0.09, 45)),
            SfxId.RifleShot => Rifle(),
            SfxId.CannonFire => Cannon(),
            SfxId.Explosion => Explosion(),
            SfxId.BuildingPlaced => Seq(Tone(95, 0.16, 26), NoiseBurst(0.05, 4000, 11)),
            SfxId.ConstructionComplete => Seq(Tone(659, 0.16, 9), Silence(0.02), Tone(988, 0.30, 7)),
            SfxId.UnitReady => Tone(880, 0.09, 30),
            SfxId.LowPowerAlarm => Seq(Beep(466), Silence(0.12), Beep(466)),
            SfxId.SuperweaponWarning => Siren(),
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };
        Normalize(s, 0.85f);
        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            Data = ToBytes(s),
        };
    }

    // --- builders ---

    private static float[] Rifle()
    {
        var s = NoiseBurst(0.09, 5500, 7, decay: 45);
        AddAt(s, Tone(140, 0.06, 60), 0);
        return s;
    }

    private static float[] Cannon()
    {
        var n = (int)(0.30 * SampleRate);
        var s = new float[n];
        double phase = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (double)i / SampleRate;
            var f = 90 * Math.Exp(-9 * t) + 38; // pitch drops as the blast dies
            phase += 2 * Math.PI * f / SampleRate;
            s[i] = (float)(Math.Sin(phase) * Math.Exp(-7 * t));
        }
        AddAt(s, NoiseBurst(0.10, 1800, 21, decay: 40), 0);
        return s;
    }

    private static float[] Explosion()
    {
        var s = Noise(1.3, 33);
        var y = 0.0;
        for (var i = 0; i < s.Length; i++)
        {
            var t = (double)i / SampleRate;
            var a = Math.Min(1.0, (800 * Math.Exp(-2.2 * t) + 90) / (SampleRate / 2.0)); // falling cutoff
            y += a * (s[i] - y);
            s[i] = (float)(y * Math.Exp(-2.6 * t));
        }
        AddAt(s, Tone(42, 0.9, 4.5), 0); // sub rumble
        return s;
    }

    private static float[] Siren()
    {
        var n = (int)(1.6 * SampleRate);
        var s = new float[n];
        double phase = 0;
        for (var i = 0; i < n; i++)
        {
            var t = (double)i / SampleRate;
            var f = 320 + 260 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * 1.6 * t)); // two rising sweeps
            phase += 2 * Math.PI * f / SampleRate;
            var env = Math.Min(1.0, t / 0.05) * Math.Min(1.0, (1.6 - t) / 0.2);
            s[i] = (float)(Math.Sin(phase) * env);
        }
        return s;
    }

    private static float[] Beep(double freq, double seconds = 0.13)
    {
        var n = (int)(seconds * SampleRate);
        var s = new float[n];
        var w = 2 * Math.PI * freq / SampleRate;
        for (var i = 0; i < n; i++)
        {
            var t = (double)i / SampleRate;
            var env = Math.Min(1.0, t / 0.005) * Math.Min(1.0, (seconds - t) / 0.01);
            s[i] = (float)(Math.Sin(w * i) * env);
        }
        return s;
    }

    // --- primitives ---

    private static float[] Tone(double freq, double seconds, double decay)
    {
        var n = (int)(seconds * SampleRate);
        var s = new float[n];
        var w = 2 * Math.PI * freq / SampleRate;
        for (var i = 0; i < n; i++)
            s[i] = (float)(Math.Sin(w * i) * Math.Exp(-decay * i / SampleRate));
        return s;
    }

    private static float[] Noise(double seconds, uint seed)
    {
        var n = (int)(seconds * SampleRate);
        var s = new float[n];
        var rng = seed;
        for (var i = 0; i < n; i++)
        {
            rng = rng * 1664525u + 1013904223u; // deterministic LCG: same bytes every run
            s[i] = (float)(rng >> 8) / 8388608.0f - 1.0f;
        }
        return s;
    }

    private static float[] NoiseBurst(double seconds, double cutoffHz, uint seed, double decay = 30)
    {
        var s = Noise(seconds, seed);
        var y = 0.0;
        var a = Math.Min(1.0, cutoffHz / (SampleRate / 2.0));
        for (var i = 0; i < s.Length; i++)
        {
            y += a * (s[i] - y); // one-pole lowpass
            s[i] = (float)(y * Math.Exp(-decay * i / SampleRate));
        }
        return s;
    }

    private static float[] Silence(double seconds) => new float[(int)(seconds * SampleRate)];

    private static float[] Seq(params float[][] parts)
    {
        var total = 0;
        foreach (var p in parts) total += p.Length;
        var s = new float[total];
        var at = 0;
        foreach (var p in parts)
        {
            Array.Copy(p, 0, s, at, p.Length);
            at += p.Length;
        }
        return s;
    }

    private static void AddAt(float[] dst, float[] src, int at)
    {
        for (var i = 0; i < src.Length && at + i < dst.Length; i++)
            dst[at + i] += src[i];
    }

    private static void Normalize(float[] s, float peak)
    {
        var max = 0f;
        foreach (var v in s) max = Math.Max(max, Math.Abs(v));
        if (max <= 1e-6f) return;
        var g = peak / max;
        for (var i = 0; i < s.Length; i++) s[i] *= g;
    }

    private static byte[] ToBytes(float[] s)
    {
        var b = new byte[s.Length * 2];
        for (var i = 0; i < s.Length; i++)
        {
            var v = (short)(Math.Clamp(s[i], -1f, 1f) * short.MaxValue);
            b[2 * i] = (byte)(v & 0xFF);
            b[2 * i + 1] = (byte)((v >> 8) & 0xFF);
        }
        return b;
    }
}
