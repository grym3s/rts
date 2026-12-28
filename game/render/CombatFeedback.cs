using System.Collections.Generic;
using Godot;

namespace Rts.Game;

/// <summary>Short-lived combat feedback: shot tracers with muzzle flash and hit spark,
/// procedural explosions (fireball swell → cool → shock ring), and infantry death topples.
/// Driven from the renderer's _Process; every effect has a bounded lifetime and a live cap so a
/// dense firefight cannot pile up nodes. Colors stay off the reserved team hues.</summary>
internal sealed class CombatFeedback
{
    private const double TracerLife = 0.09;
    private const double MuzzleLife = 0.06;
    private const double SparkLife = 0.16;
    private const double ExplosionLife = 1.1;
    private const double ToppleLife = 0.7;
    private const int MaxTracers = 256;
    private const int MaxExplosions = 24;
    private const int MaxTopples = 64;

    private readonly List<(Vector3 From, Vector3 To, Color Tint, double Ttl)> _tracers = new();
    private readonly List<(Vector3 At, double Ttl)> _muzzles = new();
    private readonly List<Vector3> _muzzleDirs = new();
    private readonly List<(Vector3 At, double Ttl)> _sparks = new();
    private readonly List<(Vector3 At, float Radius, double Age)> _explosions = new();
    private readonly List<(Vector3 At, float Yaw, Color Tint, double Age)> _topples = new();

    private readonly LineBatch _lines; // tracers + muzzle stubs + hit sparks, one draw call
    private readonly Batch _fireballs;
    private readonly Batch _shockRings;
    private readonly Batch _toppleGhosts;

    public CombatFeedback(Node3D parent)
    {
        _lines = new LineBatch(parent, RenderMaterials.Tinted(true));
        _fireballs = new Batch(parent, new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 10, Rings = 8 }, RenderMaterials.Tinted(true), MaxExplosions, shadows: false);
        _shockRings = new Batch(parent, new TorusMesh { InnerRadius = 0.92f, OuterRadius = 1.0f, Rings = 24, RingSegments = 6 }, RenderMaterials.Tinted(true), MaxExplosions, shadows: false);
        _toppleGhosts = new Batch(parent, new CapsuleMesh { Radius = 0.28f, Height = 1.35f }, RenderMaterials.Tinted(true), MaxTopples, shadows: false);
    }

    private int _tracerOverwrite;
    private int _muzzleOverwrite;
    private int _sparkOverwrite;
    private int _explosionOverwrite;
    private int _toppleOverwrite;

    public void Tracer(Vector3 from, Vector3 to, Color tint)
    {
        var item = (from, to, tint, TracerLife);
        if (_tracers.Count < MaxTracers) _tracers.Add(item);
        else { _tracers[_tracerOverwrite % MaxTracers] = item; _tracerOverwrite++; }
    }

    public void MuzzleFlash(Vector3 at, Vector3 dir)
    {
        var d = dir == Vector3.Zero ? Vector3.Forward : dir;
        if (_muzzles.Count < MaxTracers) { _muzzles.Add((at, MuzzleLife)); _muzzleDirs.Add(d); }
        else
        {
            var idx = _muzzleOverwrite++ % MaxTracers;
            _muzzles[idx] = (at, MuzzleLife);
            _muzzleDirs[idx] = d;
        }
    }

    public void HitSpark(Vector3 at)
    {
        var item = (at, SparkLife);
        if (_sparks.Count < 128) _sparks.Add(item);
        else { _sparks[_sparkOverwrite++ % 128] = item; }
    }

    /// <summary>White-hot core swells, cools to grey and rises; a flat shock ring runs outward.</summary>
    public void Explosion(Vector3 at, float radius)
    {
        var item = (at, Mathf.Max(0.5f, radius), 0.0);
        if (_explosions.Count < MaxExplosions) _explosions.Add(item);
        else { _explosions[_explosionOverwrite++ % MaxExplosions] = item; }
    }

    public void DeathTopple(Vector3 at, float yaw, Color tint)
    {
        var item = (at, yaw, tint, 0.0);
        if (_topples.Count < MaxTopples) _topples.Add(item);
        else { _topples[_toppleOverwrite++ % MaxTopples] = item; }
    }

    private static void SwapRemoveAt<T>(List<T> list, int index)
    {
        var last = list.Count - 1;
        if (index != last) list[index] = list[last];
        list.RemoveAt(last);
    }

    /// <summary>Advance ages, drop expired effects, redraw the live ones into the batches.</summary>
    public void Advance(double delta)
    {
        for (var i = _tracers.Count - 1; i >= 0; i--)
        {
            var t = _tracers[i];
            t.Ttl -= delta;
            if (t.Ttl <= 0) SwapRemoveAt(_tracers, i); else _tracers[i] = t;
        }
        for (var i = _muzzles.Count - 1; i >= 0; i--)
        {
            var m = _muzzles[i];
            m.Ttl -= delta;
            if (m.Ttl <= 0) { SwapRemoveAt(_muzzles, i); SwapRemoveAt(_muzzleDirs, i); }
            else _muzzles[i] = m;
        }
        for (var i = _sparks.Count - 1; i >= 0; i--)
        {
            var s = _sparks[i];
            s.Ttl -= delta;
            if (s.Ttl <= 0) SwapRemoveAt(_sparks, i); else _sparks[i] = s;
        }
        for (var i = _explosions.Count - 1; i >= 0; i--)
        {
            var e = _explosions[i];
            e.Age += delta;
            if (e.Age >= ExplosionLife) SwapRemoveAt(_explosions, i);
            else _explosions[i] = e;
        }
        for (var i = _topples.Count - 1; i >= 0; i--)
        {
            var t = _topples[i];
            t.Age += delta;
            if (t.Age >= ToppleLife) SwapRemoveAt(_topples, i);
            else _topples[i] = t;
        }

        _lines.Begin();
        foreach (var t in _tracers)
            _lines.Add(t.From, t.To, t.Tint with { A = (float)(t.Ttl / TracerLife) });
        for (var i = 0; i < _muzzles.Count; i++)
        {
            var m = _muzzles[i];
            var k = (float)(m.Ttl / MuzzleLife);
            _lines.Add(m.At, m.At + _muzzleDirs[i] * 0.35f, RenderPalette.Muzzle with { A = k });
        }
        foreach (var s in _sparks)
        {
            var k = (float)(s.Ttl / SparkLife);
            var r = 0.18f * k;
            var c = RenderPalette.Spark with { A = k };
            _lines.Add(s.At + Vector3.Right * r, s.At - Vector3.Right * r, c);
            _lines.Add(s.At + Vector3.Up * r, s.At - Vector3.Up * r, c);
        }
        _lines.End();

        _fireballs.Begin();
        _shockRings.Begin();
        foreach (var e in _explosions)
        {
            var t = (float)(e.Age / ExplosionLife);
            var swell = Mathf.Lerp(0.3f, 1.15f, Mathf.Min(1f, t * 2.6f));
            var fade = 1f - Mathf.Max(0f, (t - 0.45f) / 0.55f);
            var hot = new Color(1f, 0.95f, 0.85f).Lerp(new Color(0.45f, 0.44f, 0.44f), Mathf.Min(1f, t * 1.6f));
            var size = e.Radius * swell;
            _fireballs.Add(new Transform3D(Basis.FromScale(new Vector3(size, size * 0.85f, size)),
                e.At + Vector3.Up * (e.Radius * 0.4f + t * e.Radius)), hot with { A = fade });
            var ring = e.Radius * Mathf.Lerp(0.4f, 2.2f, Mathf.Min(1f, t * 1.8f));
            _shockRings.Add(new Transform3D(Basis.FromScale(new Vector3(ring, 0.12f, ring)), e.At + Vector3.Up * 0.05f),
                new Color(0.9f, 0.85f, 0.75f, fade * 0.7f));
        }
        _fireballs.End();
        _shockRings.End();

        _toppleGhosts.Begin();
        foreach (var topple in _topples)
        {
            var t = (float)(topple.Age / ToppleLife);
            var rot = Basis.FromEuler(new Vector3((Mathf.Pi / 2f) * Mathf.SmoothStep(0f, 1f, t * 1.4f), topple.Yaw, 0f));
            var sink = t > 0.6f ? (t - 0.6f) / 0.4f : 0f;
            _toppleGhosts.Add(new Transform3D(rot, topple.At + new Vector3(0, 0.68f - 0.45f * sink - 0.28f * t, 0)),
                topple.Tint with { A = 1f - Mathf.Max(0f, (t - 0.5f) * 2f) });
        }
        _toppleGhosts.End();
    }
}
