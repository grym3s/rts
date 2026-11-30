using System.Collections.Generic;
using Godot;

namespace Rts.Game;

/// <summary>HUD-space 1-frame order acknowledgement pings (move green dot, attack-move orange
/// dot, attack red ring, stop white ring). A ping shows on exactly one drawn frame, then clears.
/// Created by OrdersInput; Main.cs does not wire it.</summary>
public partial class OrderFeedback : Control
{
    private readonly List<(Vector2 At, OrderPingKind Kind)> _pings = new();
    private bool _drawn;

    public OrderFeedback() => MouseFilter = MouseFilterEnum.Ignore;

    public void ShowPing(Vector2 screen, OrderPingKind kind)
    {
        _pings.Add((screen, kind));
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        // _Process runs before the frame's draw: clearing here means each ping lived one frame.
        if (_drawn && _pings.Count > 0)
        {
            _pings.Clear();
            QueueRedraw();
        }
        _drawn = false;
    }

    public override void _Draw()
    {
        foreach (var (at, kind) in _pings)
        {
            var (color, ring) = kind switch
            {
                OrderPingKind.Move => (new Color(0.25f, 0.95f, 0.35f), false),
                OrderPingKind.AttackMove => (new Color(1.0f, 0.55f, 0.1f), false),
                OrderPingKind.Attack => (new Color(1.0f, 0.25f, 0.25f), true),
                _ => (new Color(1f, 1f, 1f), true), // Stop
            };
            if (ring)
                DrawArc(at, 10.0f, 0.0f, Mathf.Tau, 32, color, 2.0f, true);
            else
            {
                DrawCircle(at, 4.0f, color);
                DrawArc(at, 9.0f, 0.0f, Mathf.Tau, 32, color, 1.5f, true);
            }
        }
        _drawn = true;
    }
}
