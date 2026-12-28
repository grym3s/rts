using System.Collections.Generic;
using Godot;

namespace Rts.Game.Ui;

/// <summary>Reusable Control HUD. The parent binds a view model and supplies snapshots.</summary>
public partial class HudRoot : Control
{
    private HudViewModel? _model;

    private Label _economy = null!;
    private VBoxContainer _buildList = null!;
    private HFlowContainer _production = null!;
    private HBoxContainer _queueRow = null!;
    private HFlowContainer _trainRow = null!;
    private HFlowContainer _abilities = null!;
    private MiniMapControl _minimap = null!;
    private Control _faction = null!;
    private Control _result = null!;
    private Label _tooltip = null!;
    private Label _placement = null!;
    private PlacementGhostControl _placementGhost = null!;

    private readonly Color _normalEconomy = new(0.88f, 0.86f, 0.76f);
    private readonly Color _lowPowerEconomy = new(1, 0.24f, 0.18f);
    private bool _lastLowPower;
    private string _lastEconomyText = "";
    private bool _lastPlacementActive;
    private bool _lastPlacementValid;

    // Pooled / diffed UI widgets so HUD publishes never QueueFree + recreate live buttons.
    private readonly List<string> _buildIds = new();
    private readonly List<Button> _buildButtons = new();
    private readonly List<(VBoxContainer Slot, Label Name, ProgressBar Bar)> _queueSlots = new();
    private readonly List<string> _trainIds = new();
    private readonly List<Button> _trainButtons = new();
    private static readonly (HudAbility Ability, string Label)[] AbilityDefs =
    {
        (HudAbility.Phase, "Q PHASE"),
        (HudAbility.Conscript, "C CONSCRIPT"),
        (HudAbility.Unload, "U UNLOAD"),
        (HudAbility.Teleport, "T TELEPORT"),
        (HudAbility.Superweapon, "G SUPERWEAPON"),
        (HudAbility.Deploy, "E DEPLOY"),
        (HudAbility.RepairMode, "REPAIR / SHOOT"),
        (HudAbility.Power, "P SWITCH OFF"),
        (HudAbility.Sell, "DEL SELL"),
    };
    private readonly Button[] _abilityButtons = new Button[AbilityDefs.Length];

    public override void _Ready()
    {
        Theme = GD.Load<Theme>("res://ui/DustFrontTheme.tres");

        _economy = LabelAt(new Vector2(0, 10), new Vector2(430, 38), "ECONOMY");
        _economy.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        _economy.OffsetLeft = 12;
        _economy.OffsetRight = -12;
        _economy.HorizontalAlignment = HorizontalAlignment.Center;
        _economy.AddThemeColorOverride("font_color", new Color(0.94f, 0.75f, 0.34f));

        var build = Panel("BuildSidebar", new Vector2(1, 0), new Vector2(-290, 54), new Vector2(-12, 430), new Vector2(12, 12));
        build.GrowHorizontal = GrowDirection.Begin; // never off the right edge
        var buildScroll = new ScrollContainer { Name = "BuildScroll", CustomMinimumSize = new Vector2(250, 330), SizeFlagsVertical = SizeFlags.ExpandFill };
        _buildList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        buildScroll.AddChild(_buildList);
        build.AddChild(buildScroll);
        _buildList.SizeFlagsVertical = SizeFlags.ExpandFill;

        var bottom = Panel("ProductionAndAbilities", new Vector2(0.5f, 1), new Vector2(-370, -152), new Vector2(370, -12), Vector2.Zero);
        bottom.GrowHorizontal = GrowDirection.Both; // rows wrap, and the panel grows upward for them
        bottom.GrowVertical = GrowDirection.Begin;
        _production = new HFlowContainer { Name = "ProductionQueue", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _queueRow = new HBoxContainer { Name = "ActiveQueue" };
        _trainRow = new HFlowContainer { Name = "TrainableUnits", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _production.AddChild(_queueRow);
        _production.AddChild(_trainRow);
        _abilities = new HFlowContainer { Name = "Abilities", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        for (var i = 0; i < AbilityDefs.Length; i++)
        {
            var (ability, label) = AbilityDefs[i];
            var button = new Button { Text = label, CustomMinimumSize = new Vector2(118, 34), TooltipText = label };
            button.Pressed += () => _model?.UseAbility(ability);
            _abilities.AddChild(button);
            _abilityButtons[i] = button;
        }
        var stack = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        stack.AddChild(_abilities);
        stack.AddChild(_production);
        bottom.AddChild(stack);

        _minimap = new MiniMapControl { Name = "InteractiveMinimap", Position = new Vector2(14, -214), AnchorTop = 1, AnchorBottom = 1, CustomMinimumSize = new Vector2(190, 190), MouseFilter = MouseFilterEnum.Stop };
        AddChild(_minimap);
        _placementGhost = new PlacementGhostControl { Name = "PlacementGhost", AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_placementGhost);
        _placement = LabelAt(new Vector2(20, 52), new Vector2(250, 28), "PLACEMENT GHOST");
        _tooltip = LabelAt(new Vector2(20, 84), new Vector2(320, 54), "");
        _faction = Modal("FactionPicker", "SELECT FACTION");
        foreach (var faction in new[] { HudFaction.Coalition, HudFaction.Hegemony, HudFaction.Ascendant })
            AddAction(_faction, faction.ToString(), () => _model?.ChooseFaction(faction));
        _result = Modal("MatchResult", "MATCH COMPLETE");
        AddAction(_result, "PLAY AGAIN", () => _model?.PlayAgain());
        AddAction(_result, "QUIT", () => _model?.Quit());
    }

    public void Bind(HudViewModel model)
    {
        if (_model != null) _model.Changed -= Apply;
        _model = model;
        _model.Changed += Apply;
        _minimap.PanRequested = p => _model?.PanFromMinimap(p);
        _minimap.OrderRequested = p => _model?.OrderFromMinimap(p, Input.IsMouseButtonPressed(MouseButton.Right) ? HudOrderKind.Attack : HudOrderKind.Move);
        Apply(_model.Current);
    }

    public override void _ExitTree()
    {
        if (_model != null) _model.Changed -= Apply;
    }

    private void Apply(HudSnapshot data)
    {
        var lowPower = data.PowerDraw > data.PowerSupply;
        var econText = lowPower
            ? $"CREDITS  {data.Credits:N0}  {Delta(data.CreditDelta)}     POWER  {data.PowerSupply} / {data.PowerDraw}     LOW POWER"
            : $"CREDITS  {data.Credits:N0}  {Delta(data.CreditDelta)}     POWER  {data.PowerSupply} / {data.PowerDraw}";
        if (econText != _lastEconomyText)
        {
            _lastEconomyText = econText;
            _economy.Text = econText;
        }
        if (lowPower != _lastLowPower)
        {
            _lastLowPower = lowPower;
            _economy.AddThemeColorOverride("font_color", lowPower ? _lowPowerEconomy : _normalEconomy);
        }

        UpdateBuildings(data);
        UpdateProduction(data);
        UpdateAbilities(data);
        _minimap.SetSnapshot(data.MapCells, data.MapUnits, data.MapSize, data.CameraBounds, data.CellGrid,
            data.MinimapRgba, data.MinimapVersion);
        _faction.Visible = data.FactionPickerVisible;
        _result.Visible = data.ResultVisible;
        if (data.ResultVisible) SetModalTitle(_result, $"{data.ResultTitle}\n{data.MatchDuration}\n{data.LossSummary}");
        var tipText = string.IsNullOrWhiteSpace(data.TooltipTitle) ? "" : $"{data.TooltipTitle}\n{data.TooltipBody}";
        if (_tooltip.Text != tipText) _tooltip.Text = tipText;
        _tooltip.Visible = tipText.Length > 0;
        if (data.PlacementActive != _lastPlacementActive || data.PlacementValid != _lastPlacementValid)
        {
            _lastPlacementActive = data.PlacementActive;
            _lastPlacementValid = data.PlacementValid;
            _placement.Visible = data.PlacementActive;
            _placement.Text = data.PlacementActive ? (data.PlacementValid ? "● VALID PLACEMENT" : "● INVALID PLACEMENT") : "";
            _placement.AddThemeColorOverride("font_color", data.PlacementValid ? new Color(0.32f, 0.92f, 0.42f) : new Color(1, 0.25f, 0.18f));
        }
        _placementGhost.SetPlacement(data.PlacementBounds, data.PlacementValid, data.PlacementActive);
    }

    private void UpdateBuildings(HudSnapshot data)
    {
        var items = data.Buildings;
        var sameLayout = items.Count == _buildIds.Count;
        for (var i = 0; sameLayout && i < items.Count; i++)
            if (items[i].Id != _buildIds[i]) sameLayout = false;

        if (!sameLayout)
        {
            foreach (var child in _buildList.GetChildren()) child.QueueFree();
            _buildIds.Clear();
            _buildButtons.Clear();
            AddHeader(_buildList, "CONSTRUCTION");
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var id = item.Id;
                var button = new Button
                {
                    Text = $"{item.Name}  ·  {item.Cost:N0}{(item.LowPower ? "  ⚡" : "")}",
                    TooltipText = item.Description,
                    Disabled = !item.Available,
                    CustomMinimumSize = new Vector2(250, 42),
                };
                button.Pressed += () => _model?.ChooseBuilding(id);
                _buildList.AddChild(button);
                _buildIds.Add(id);
                _buildButtons.Add(button);
            }
            var deploy = new Button { Text = "DEPLOY MCV  [E]", CustomMinimumSize = new Vector2(250, 38) };
            deploy.Pressed += () => _model?.UseAbility(HudAbility.Deploy);
            _buildList.AddChild(deploy);
            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var button = _buildButtons[i];
            var text = $"{item.Name}  ·  {item.Cost:N0}{(item.LowPower ? "  ⚡" : "")}";
            if (button.Text != text) button.Text = text;
            if (button.TooltipText != item.Description) button.TooltipText = item.Description;
            var disabled = !item.Available;
            if (button.Disabled != disabled) button.Disabled = disabled;
        }
    }

    private void UpdateProduction(HudSnapshot data)
    {
        // Active queue slots: pooled and updated in place so ProgressBar updates cost nothing.
        var queue = data.Queue;
        while (_queueSlots.Count < queue.Count)
        {
            var slotIndex = _queueSlots.Count;
            var slot = new VBoxContainer { CustomMinimumSize = new Vector2(92, 46) };
            var name = new Label { ClipText = true };
            var progress = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, CustomMinimumSize = new Vector2(88, 8) };
            slot.AddChild(name);
            slot.AddChild(progress);
            slot.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) _model?.CancelQueue(slotIndex); };
            _queueRow.AddChild(slot);
            _queueSlots.Add((slot, name, progress));
        }
        for (var i = 0; i < _queueSlots.Count; i++)
        {
            var (slot, name, bar) = _queueSlots[i];
            if (i < queue.Count)
            {
                var item = queue[i];
                if (!slot.Visible) slot.Visible = true;
                if (name.Text != item.Name) name.Text = item.Name;
                bar.Value = Mathf.Clamp(item.Progress, 0, 1);
            }
            else if (slot.Visible)
            {
                slot.Visible = false;
            }
        }

        // Trainable unit buttons: rebuild only when the selected factory's roster changes.
        var units = data.TrainableUnits;
        var sameTrain = units.Count == _trainIds.Count;
        for (var i = 0; sameTrain && i < units.Count; i++)
            if (units[i].Id != _trainIds[i]) sameTrain = false;

        if (!sameTrain)
        {
            foreach (var child in _trainRow.GetChildren()) child.QueueFree();
            _trainIds.Clear();
            _trainButtons.Clear();
            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                var unitId = unit.Id;
                var costSuffix = unit.Cost > 0 ? $" · {unit.Cost:N0}" : "";
                var tip = string.IsNullOrWhiteSpace(unit.Description)
                    ? "Click to train one. Shift-click to train five."
                    : $"{unit.Description}\nClick to train one. Shift-click to train five.";
                var button = new Button
                {
                    Text = $"{unit.Name}{costSuffix}  [Shift×5]",
                    TooltipText = tip,
                    CustomMinimumSize = new Vector2(125, 40),
                };
                button.Pressed += () => _model?.RequestTrain(unitId, Input.IsKeyPressed(Key.Shift) ? 5 : 1);
                _trainRow.AddChild(button);
                _trainIds.Add(unitId);
                _trainButtons.Add(button);
            }
        }
    }

    private void UpdateAbilities(HudSnapshot data)
    {
        for (var i = 0; i < AbilityDefs.Length; i++)
        {
            var (ability, label) = AbilityDefs[i];
            HudAbilityState? state = null;
            for (var j = 0; j < data.Abilities.Count; j++)
                if (data.Abilities[j].Ability == ability) { state = data.Abilities[j]; break; }
            var detail = state == null ? "" : state.CooldownTicks > 0 ? $"  {state.CooldownTicks}" : state.ChargeTicks > 0 ? $"  CHG {state.ChargeTicks}" : "";
            if (ability == HudAbility.Superweapon && state is { IncomingStrikeTicks: > 0 }) detail += $"  IN {state.IncomingStrikeTicks}";
            if (ability == HudAbility.Superweapon && state is { BlastRadius: > 0 }) detail += $"  R{state.BlastRadius:0.#}";
            var text = (state?.Label ?? label) + detail;
            var tip = ability switch
            {
                HudAbility.Sell => "Takes the selected building down in 3 seconds and pays back half its price, less if it is damaged. This can't be undone.",
                HudAbility.Power => "A building that is off does nothing and uses no power. Press again to switch it on.",
                _ => text,
            };
            var disabled = !(state?.Available ?? true);
            var button = _abilityButtons[i];
            if (button.Text != text) button.Text = text;
            if (button.TooltipText != tip) button.TooltipText = tip;
            if (button.Disabled != disabled) button.Disabled = disabled;
        }
    }

    private static string Delta(int value) => value == 0 ? "" : value > 0 ? $"+{value:N0}" : $"{value:N0}";
    private Label LabelAt(Vector2 position, Vector2 size, string text)
    {
        var label = new Label { Text = text, Position = position, Size = size, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(label);
        return label;
    }
    private Control Panel(string name, Vector2 anchor, Vector2 min, Vector2 max, Vector2 offset)
    {
        var panel = new PanelContainer { Name = name, AnchorLeft = anchor.X, AnchorRight = anchor.X, AnchorTop = anchor.Y, AnchorBottom = anchor.Y, OffsetLeft = min.X, OffsetTop = min.Y, OffsetRight = max.X, OffsetBottom = max.Y, MouseFilter = MouseFilterEnum.Pass };
        AddChild(panel);
        return panel;
    }
    private Control Modal(string name, string title)
    {
        var panel = new PanelContainer { Name = name, AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f, OffsetLeft = -230, OffsetRight = 230, OffsetTop = -180, OffsetBottom = 180, Visible = false, ZIndex = 20 };
        var column = new VBoxContainer { Name = "Content", Alignment = BoxContainer.AlignmentMode.Center };
        column.AddChild(new Label { Name = "Title", Text = title, HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(400, 72) });
        panel.AddChild(column);
        AddChild(panel);
        return panel;
    }
    private static void AddAction(Control modal, string text, System.Action action)
    {
        var content = modal.GetNode<VBoxContainer>("Content");
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(300, 54) };
        button.Pressed += action;
        content.AddChild(button);
    }
    private static void SetModalTitle(Control modal, string title) => modal.GetNode<Label>("Content/Title").Text = title;
    private static void AddHeader(VBoxContainer parent, string text) => parent.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(240, 28) });
}

public partial class MiniMapControl : Control
{
    private IReadOnlyList<HudMapUnit> _units = System.Array.Empty<HudMapUnit>();
    private IReadOnlyList<HudMapCell> _cells = System.Array.Empty<HudMapCell>();
    private Image? _rasterImage;
    private ImageTexture? _rasterTexture;
    private Vector2I _rasterSize = Vector2I.Zero;
    private int _uploadedVersion = -1;
    private Vector2I _mapSize = Vector2I.One;
    private Vector2I _cellGrid = Vector2I.One;
    private Rect2 _camera;
    private bool _dragging;
    public System.Action<Vector2>? PanRequested { get; set; }
    public System.Action<Vector2>? OrderRequested { get; set; }

    public void SetSnapshot(IReadOnlyList<HudMapCell> cells, IReadOnlyList<HudMapUnit> units, Vector2I mapSize, Rect2 cameraBounds, Vector2I cellGrid = default, byte[]? minimapRgba = null, int minimapVersion = 0)
    {
        _cells = cells;
        _units = units;
        _mapSize = new Vector2I(Mathf.Max(1, mapSize.X), Mathf.Max(1, mapSize.Y));
        _cellGrid = cellGrid.X > 0 && cellGrid.Y > 0
            ? new Vector2I(Mathf.Max(1, cellGrid.X), Mathf.Max(1, cellGrid.Y)) : _mapSize;
        _camera = cameraBounds;

        if (minimapRgba != null && minimapRgba.Length == _cellGrid.X * _cellGrid.Y * 4)
        {
            if (_rasterImage == null || _rasterSize != _cellGrid)
            {
                _rasterSize = _cellGrid;
                _rasterImage = Image.CreateEmpty(_cellGrid.X, _cellGrid.Y, false, Image.Format.Rgba8);
                _rasterTexture = ImageTexture.CreateFromImage(_rasterImage);
                _uploadedVersion = -1;
            }
            if (_uploadedVersion != minimapVersion)
            {
                _uploadedVersion = minimapVersion;
                _rasterImage.SetData(_cellGrid.X, _cellGrid.Y, false, Image.Format.Rgba8, minimapRgba);
                _rasterTexture!.Update(_rasterImage);
            }
        }
        else if (cells.Count > 0)
        {
            _rasterTexture = null;
        }

        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.035f, 0.055f, 0.055f, 0.98f));
        if (_rasterTexture != null)
        {
            DrawTextureRect(_rasterTexture, new Rect2(Vector2.Zero, Size), false);
        }
        else if (_cells.Count > 0)
        {
            var cellSize = Size / new Vector2(_cellGrid.X, _cellGrid.Y);
            foreach (var cell in _cells)
            {
                var cellRect = new Rect2(new Vector2(cell.Cell.X, cell.Cell.Y) * cellSize, cellSize + Vector2.One);
                DrawRect(cellRect, cell.TerrainColor);
                if (cell.Ore) DrawRect(new Rect2(cellRect.Position + cellSize * 0.3f, cellSize * 0.4f), new Color(0.94f, 0.68f, 0.21f));
                if (cell.FogAlpha > 0) DrawRect(cellRect, new Color(0.015f, 0.02f, 0.025f, Mathf.Clamp(cell.FogAlpha, 0, 1)));
            }
        }
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.62f, 0.41f, 0.2f), false, 2);
        var invMapX = Size.X / _mapSize.X;
        var invMapY = Size.Y / _mapSize.Y;
        for (var i = 0; i < _units.Count; i++)
        {
            var unit = _units[i];
            var p = new Vector2(unit.Position.X * invMapX, unit.Position.Y * invMapY);
            DrawCircle(p, unit.Selected ? 4.0f : 2.5f, unit.Color);
            if (unit.Selected) DrawArc(p, 5, 0, Mathf.Tau, 16, Colors.White, 1.5f);
        }
        var mapSize = new Vector2(_mapSize.X, _mapSize.Y);
        var rect = new Rect2(_camera.Position / mapSize * Size, _camera.Size / mapSize * Size);
        DrawRect(rect, new Color(0.85f, 0.86f, 0.8f), false, 1.5f);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouse)
        {
            var point = Normalize(mouse.Position);
            if (mouse.ButtonIndex == MouseButton.Left)
            {
                _dragging = mouse.Pressed;
                if (mouse.Pressed) PanRequested?.Invoke(point);
            }
            else if (mouse.Pressed && mouse.ButtonIndex == MouseButton.Right) OrderRequested?.Invoke(point);
            AcceptEvent();
        }
        else if (@event is InputEventMouseMotion motion && _dragging)
        {
            PanRequested?.Invoke(Normalize(motion.Position));
            AcceptEvent();
        }
    }
    private Vector2 Normalize(Vector2 point) => new(Mathf.Clamp(point.X / Mathf.Max(1, Size.X), 0, 1), Mathf.Clamp(point.Y / Mathf.Max(1, Size.Y), 0, 1));
    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }
}

public partial class PlacementGhostControl : Control
{
    private Rect2 _bounds;
    private bool _valid;

    public void SetPlacement(Rect2 bounds, bool valid, bool active)
    {
        var nextVisible = active && bounds.Size.X > 0 && bounds.Size.Y > 0;
        if (!nextVisible && !Visible) return;
        if (nextVisible == Visible && _valid == valid && _bounds == bounds) return;
        _bounds = bounds;
        _valid = valid;
        Visible = nextVisible;
        if (nextVisible) QueueRedraw();
    }

    public override void _Draw()
    {
        var color = _valid ? new Color(0.22f, 0.94f, 0.4f, 0.32f) : new Color(1, 0.18f, 0.12f, 0.32f);
        DrawRect(_bounds, color);
        DrawRect(_bounds, new Color(color.R, color.G, color.B, 1), false, 2);
    }
}
