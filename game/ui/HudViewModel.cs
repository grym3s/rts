using System;
using System.Collections.Generic;
using Godot;

namespace Rts.Game.Ui;

public enum HudFaction { Coalition, Hegemony, Ascendant }
public enum HudAbility { Phase, Conscript, Unload, Teleport, Superweapon, Deploy, RepairMode, Power, Sell }
public enum HudOrderKind { Move, Attack }

public sealed record HudBuildOption(string Id, string Name, string Description, int Cost, bool Available, bool LowPower = false);
public sealed record HudTrainOption(string Id, string Name, int Cost, string Description = "");
public sealed record HudQueueItem(string Name, double Progress);
public sealed record HudMapUnit(Vector2 Position, Color Color, bool Selected = false);
public sealed record HudMapCell(Vector2I Cell, Color TerrainColor, float FogAlpha = 0, bool Ore = false);
public sealed record HudAbilityState(HudAbility Ability, bool Available = true, int CooldownTicks = 0, int ChargeTicks = 0, float BlastRadius = 0, int IncomingStrikeTicks = 0, string? Label = null);

/// <summary>Read-only presentation values plus typed UI intents for the game integration layer.</summary>
public sealed class HudSnapshot
{
    public HudFaction? SelectedFaction { get; init; }
    public int Credits { get; init; }
    public int CreditDelta { get; init; }
    public int PowerSupply { get; init; }
    public int PowerDraw { get; init; }
    public IReadOnlyList<HudBuildOption> Buildings { get; init; } = Array.Empty<HudBuildOption>();
    public IReadOnlyList<HudQueueItem> Queue { get; init; } = Array.Empty<HudQueueItem>();
    public IReadOnlyList<HudTrainOption> TrainableUnits { get; init; } = Array.Empty<HudTrainOption>();
    public IReadOnlyList<HudAbilityState> Abilities { get; init; } = Array.Empty<HudAbilityState>();
    public IReadOnlyList<HudMapUnit> MapUnits { get; init; } = Array.Empty<HudMapUnit>();
    public IReadOnlyList<HudMapCell> MapCells { get; init; } = Array.Empty<HudMapCell>();
    /// <summary>Optional packed RGBA8 minimap raster (CellGrid.X * CellGrid.Y * 4) combining
    /// terrain, ore, and fog so MiniMapControl draws the map in one texture call instead of
    /// tens of thousands of DrawRect calls. Null falls back to <see cref="MapCells"/>.</summary>
    public byte[]? MinimapRgba { get; init; }
    /// <summary>Increments whenever <see cref="MinimapRgba"/> pixel content changes.</summary>
    public int MinimapVersion { get; init; }
    /// <summary>Grid the MapCells / MinimapRgba are laid out on; zero = one cell per map cell.
    /// Larger grids downsample terrain for cheap minimaps on big maps (units and camera rect stay
    /// in map units).</summary>
    public Vector2I CellGrid { get; init; } = Vector2I.Zero;
    public Vector2I MapSize { get; init; } = Vector2I.One;
    public Rect2 CameraBounds { get; init; }
    public bool FactionPickerVisible { get; init; }
    public bool ResultVisible { get; init; }
    public string ResultTitle { get; init; } = "";
    public string MatchDuration { get; init; } = "";
    public string LossSummary { get; init; } = "";
    public string TooltipTitle { get; init; } = "";
    public string TooltipBody { get; init; } = "";
    public bool PlacementValid { get; init; }
    public bool PlacementActive { get; init; }
    public Rect2 PlacementBounds { get; init; }
}

public sealed class HudViewModel
{
    public HudSnapshot Current { get; private set; } = new();
    public event Action<HudSnapshot>? Changed;
    public event Action<HudFaction>? FactionChosen;
    public event Action<string>? BuildingChosen;
    public event Action<string, int>? TrainRequested;
    public event Action<int>? QueueCancelRequested;
    public event Action<Vector2>? RallyPointRequested;
    public event Action<HudAbility>? AbilityRequested;
    public event Action<Vector2>? MinimapPanRequested;
    public event Action<Vector2, HudOrderKind>? MinimapOrderRequested;
    public event Action? PlayAgainRequested;
    public event Action? QuitRequested;

    public void Publish(HudSnapshot snapshot)
    {
        Current = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        Changed?.Invoke(Current);
    }

    public void ChooseFaction(HudFaction faction) => FactionChosen?.Invoke(faction);
    public void ChooseBuilding(string id) => BuildingChosen?.Invoke(id);
    public void RequestTrain(string unitId, int count = 1) => TrainRequested?.Invoke(unitId, Math.Max(1, count));
    public void CancelQueue(int index) => QueueCancelRequested?.Invoke(index);
    public void SetRallyPoint(Vector2 point) => RallyPointRequested?.Invoke(point);
    public void UseAbility(HudAbility ability) => AbilityRequested?.Invoke(ability);
    public void PanFromMinimap(Vector2 normalized) => MinimapPanRequested?.Invoke(normalized);
    public void OrderFromMinimap(Vector2 normalized, HudOrderKind kind) => MinimapOrderRequested?.Invoke(normalized, kind);
    public void PlayAgain() => PlayAgainRequested?.Invoke();
    public void Quit() => QuitRequested?.Invoke();
}
