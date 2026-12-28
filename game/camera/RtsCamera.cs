using Godot;

namespace Rts.Game;

/// <summary>High-angle 3D RTS camera. Map north is -Z; the camera keeps a fixed battlefield pitch.
/// Pans with WASD/arrows and screen edges, clamps to the loaded map bounds, and zooms smoothly
/// with the wheel anchored to the ground point under the cursor.</summary>
public partial class RtsCamera : Camera3D
{
    private const float PitchDegrees = 52.0f;
    private const float DefaultDistance = 92.0f;
    private const float MinDistance = 18.0f;
    private const float MaxDistance = 112.0f;
    private const float ZoomStep = 1.12f;
    private const float PanSpeed = 40.0f;
    private const float PanResponse = 22.0f;
    private const float Edge = 8.0f;
    // Exponential zoom damping (never linear): fraction of the remaining gap closed per second.
    private const float ZoomResponse = 14.0f;

    private Vector3 _target;
    private Vector3 _panVelocity;
    private Vector2 _mapSize = new(48, 32);
    private float _distance = DefaultDistance;
    private float _targetDistance = DefaultDistance;
    private Vector2 _zoomAnchorScreen;
    private bool _zoomAnchored;

    public void Configure(Vector3 target, Vector2 mapSize)
    {
        _target = new Vector3(target.X, 0, target.Z);
        _panVelocity = Vector3.Zero;
        _mapSize = mapSize;
        Projection = ProjectionType.Perspective;
        Fov = 45.0f;
        Near = 0.05f;
        Far = 300.0f;
        _distance = DefaultDistance;
        _targetDistance = DefaultDistance;
        _zoomAnchored = false;
        PlaceCamera();
    }

    /// <summary>Recentres the camera rig on a world point (used by scripted shots).</summary>
    public void FocusOn(Vector3 world)
    {
        _target = new Vector3(world.X, 0, world.Z);
        _panVelocity = Vector3.Zero;
        ClampTarget();
        PlaceCamera();
    }

    /// <summary>Instantly recentres on a world point (minimap clicks, group double-tap focus).</summary>
    public void JumpTo(Vector3 world) => FocusOn(world);

    /// <summary>Sets the orbit distance (clamped to zoom limits); used by the shot choreography.
    /// Instant: it cancels any in-flight smooth zoom.</summary>
    public float FocusDistance
    {
        get => _distance;
        set
        {
            _distance = Mathf.Clamp(value, MinDistance, MaxDistance);
            _targetDistance = _distance;
            _zoomAnchored = false;
            PlaceCamera();
        }
    }

    /// <summary>Returns the world position where a screen ray meets the simulation ground plane (y=0).</summary>
    public Vector3? GroundPointAt(Vector2 screen) => PlanePointAt(screen, 0f);

    /// <summary>Returns the world position where a screen ray meets the horizontal plane y = planeY.</summary>
    public Vector3? PlanePointAt(Vector2 screen, float planeY)
    {
        var origin = ProjectRayOrigin(screen);
        var direction = ProjectRayNormal(screen);
        if (Mathf.Abs(direction.Y) < 0.0001f) return null;
        var distance = (planeY - origin.Y) / direction.Y;
        return distance < 0 ? null : origin + direction * distance;
    }

    public override void _Process(double delta)
    {
        var dt = Mathf.Min((float)delta, 0.1f);
        var direction = Vector2.Zero;
        // Ctrl+A is select-all (game/orders); skip pan-A while Ctrl is held.
        if (Input.IsKeyPressed(Key.Left) || (Input.IsKeyPressed(Key.A) && !Input.IsKeyPressed(Key.Ctrl))) direction.X -= 1;
        if (Input.IsKeyPressed(Key.Right) || Input.IsKeyPressed(Key.D)) direction.X += 1;
        if (Input.IsKeyPressed(Key.Up) || Input.IsKeyPressed(Key.W)) direction.Y -= 1;
        if (Input.IsKeyPressed(Key.Down) || Input.IsKeyPressed(Key.S)) direction.Y += 1;

        var viewport = GetViewport().GetVisibleRect().Size;
        var mouse = GetViewport().GetMousePosition();
        if (mouse.X < Edge) direction.X -= 1;
        else if (mouse.X > viewport.X - Edge) direction.X += 1;
        if (mouse.Y < Edge) direction.Y -= 1;
        else if (mouse.Y > viewport.Y - Edge) direction.Y += 1;

        var moved = false;
        var scale = _distance / DefaultDistance;
        var desiredVelocity = direction != Vector2.Zero
            ? new Vector3(direction.X, 0, direction.Y).Normalized() * (PanSpeed * scale)
            : Vector3.Zero;
        var panAlpha = 1f - Mathf.Exp(-PanResponse * dt);
        _panVelocity = _panVelocity.Lerp(desiredVelocity, panAlpha);
        if (_panVelocity.LengthSquared() < 0.0025f && direction == Vector2.Zero)
            _panVelocity = Vector3.Zero;

        if (_panVelocity != Vector3.Zero)
        {
            _target += _panVelocity * dt;
            ClampTarget();
            moved = true;
        }

        // Smooth zoom: close the gap exponentially (framerate-independent); keep anchor pinned.
        if (!Mathf.IsEqualApprox(_distance, _targetDistance))
        {
            var anchorBefore = _zoomAnchored ? GroundPointAt(_zoomAnchorScreen) : null;
            var gap = _targetDistance - _distance;
            var step = gap * (1f - Mathf.Exp(-ZoomResponse * dt));
            if (Mathf.Abs(gap - step) < 0.05f) step = gap; // settle exactly
            _distance += step;
            PlaceCamera();
            if (anchorBefore is { } before && GroundPointAt(_zoomAnchorScreen) is { } after)
            {
                _target += new Vector3(before.X - after.X, 0, before.Z - after.Z);
                ClampTarget();
            }
            moved = true;
        }
        else
        {
            _zoomAnchored = false;
        }

        if (moved) PlaceCamera();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true } button) return;
        var factor = button.ButtonIndex switch
        {
            MouseButton.WheelUp => 1.0f / ZoomStep,
            MouseButton.WheelDown => ZoomStep,
            _ => 1.0f,
        };
        if (Mathf.IsEqualApprox(factor, 1.0f)) return;

        if (GroundPointAt(button.Position) is { })
        {
            _zoomAnchorScreen = button.Position;
            _zoomAnchored = true;
        }
        _targetDistance = Mathf.Clamp(_targetDistance * factor, MinDistance, MaxDistance);
    }

    private void PlaceCamera()
    {
        var pitch = Mathf.DegToRad(PitchDegrees);
        var offset = new Vector3(0, Mathf.Sin(pitch), Mathf.Cos(pitch)) * _distance;
        GlobalPosition = _target + offset;
        LookAt(_target, Vector3.Up);
    }

    private void ClampTarget()
    {
        _target.X = Mathf.Clamp(_target.X, -2, _mapSize.X + 2);
        _target.Z = Mathf.Clamp(_target.Z, -2, _mapSize.Y + 2);
    }
}
