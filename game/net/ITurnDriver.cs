using System;
using System.Collections.Generic;
using System.Linq;
using Rts.Sim.Core;

namespace Rts.Game.Net;

/// <summary>The seam between Main's fixed-step loop and whoever decides which commands a tick
/// applies. Single-player uses <see cref="LocalTurnDriver"/> (step whenever the accumulator says
/// so); multiplayer uses <see cref="LockstepSession"/>, which gates each tick on every peer's
/// command bundle arriving. Main owns the world and renders every frame either way; only the sim
/// step is gated, so camera and UI stay smooth at 60 FPS while the sim waits on the network.</summary>
public interface ITurnDriver
{
    /// <summary>Queue a local player's command. The driver owns stamping: LocalTurnDriver keeps the
    /// producer's tick; LockstepSession re-stamps to Tick + InputDelay.</summary>
    void Submit(Command c);

    /// <summary>True when the tick about to run has every command it needs. Always true locally.</summary>
    bool ReadyFor(int tick);

    /// <summary>Drain and return the commands due at <paramref name="tick"/> (empty when none).
    /// Called once per step, immediately before <c>SimWorld.Step</c>.</summary>
    IReadOnlyList<Command> CommandsDue(int tick);

    /// <summary>Called after a step completes with the tick that just ran and its state hash, for
    /// the desync check. <paramref name="tick"/> is the completed tick (pre-increment).</summary>
    void AfterStep(int tick, ulong hash);
}

/// <summary>The single-player driver: collects commands and hands them to the next step. This is
/// exactly what Main did before the ITurnDriver seam existed — a List&lt;Command&gt; outbox drained
/// each step — so single-player behaviour is unchanged.</summary>
public sealed class LocalTurnDriver : ITurnDriver
{
    private readonly List<Command> _outbox = new();

    public void Submit(Command c) => _outbox.Add(c);

    public bool ReadyFor(int tick) => true;

    public IReadOnlyList<Command> CommandsDue(int tick)
    {
        if (_outbox.Count == 0) return Array.Empty<Command>();
        var due = _outbox.ToList();
        _outbox.Clear();
        return due;
    }

    public void AfterStep(int tick, ulong hash) { }
}
