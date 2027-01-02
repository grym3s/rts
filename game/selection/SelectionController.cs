using System;
using System.Collections.Generic;
using System.Linq;

namespace Rts.Game;

/// <summary>Selection state + control groups (1–6). Pure of sim types: it stores EntityId values (ints)
/// and is fed positions by the owner; click vs box is decided by drag distance.</summary>
public sealed class SelectionController
{
    public const int ControlGroupCount = 6;
    private readonly HashSet<int> _selected = new();
    private readonly HashSet<int>[] _groups = Enumerable.Range(0, ControlGroupCount).Select(_ => new HashSet<int>()).ToArray();

    public IReadOnlyCollection<int> Selected => _selected;

    /// <summary>A drag counts as a box (instead of a click) past this screen distance (px).</summary>
    public const float BoxDragThreshold = 6.0f;

    /// <summary>Click on a unit: shift toggles membership; plain click selects only it.</summary>
    public void BeginClick(int unitId, bool shift)
    {
        if (shift)
        {
            if (!_selected.Remove(unitId)) _selected.Add(unitId);
            return;
        }
        _selected.Clear();
        _selected.Add(unitId);
    }

    /// <summary>Box select: replace (or shift-add) selection with every unit id in the rect.</summary>
    public void BoxSelect(IEnumerable<int> idsInRect, bool shift)
    {
        if (!shift) _selected.Clear();
        foreach (var id in idsInRect) _selected.Add(id);
    }

    public void AssignGroup(int group) => _groups[group] = new HashSet<int>(_selected);
    public IReadOnlyCollection<int> GetGroup(int group) => _groups[group];

    /// <summary>Select-all (Ctrl+A): replaces the selection with every id offered (owner filters
    /// to own movable units; buildings are skipped like box select).</summary>
    public void SelectAll(IEnumerable<int> ids)
    {
        _selected.Clear();
        foreach (var id in ids) _selected.Add(id);
    }

    /// <summary>Seconds two presses of the same group key count as one double-tap.</summary>
    public const double DoubleTapSeconds = 0.4;
    private int _lastRecallGroup = -1;
    private double _lastRecallTime = double.NegativeInfinity;

    /// <summary>Recall a control group (replace, or shift-add). Returns true when the same group
    /// was recalled again within <see cref="DoubleTapSeconds"/>: the owner focuses the camera
    /// on the group. Time is passed in so this class stays pure and headless-testable.</summary>
    public bool RecallGroup(int group, bool shift, double now)
    {
        var doubleTap = group == _lastRecallGroup && now - _lastRecallTime <= DoubleTapSeconds;
        _lastRecallGroup = group;
        _lastRecallTime = now;
        BoxSelect(_groups[group], shift);
        return doubleTap;
    }

    /// <summary>Drop ids that no longer exist (unit deaths later).</summary>
    public void Prune(Func<int, bool> stillExists) => _selected.RemoveWhere(id => !stillExists(id));
}
