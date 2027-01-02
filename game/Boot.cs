using Godot;

namespace Rts.Game;

/// <summary>First scene: the Bastion main menu for a player, straight into the match scene for
/// scripted runs (any option after `--`) and for a scenario named by RTS_SCENARIO.</summary>
public partial class Boot : Node
{
    public const string MenuScene = "res://ui/bastion/main_menu/main_menu.tscn";
    public const string MatchScene = "res://main.tscn";

    public override void _Ready()
    {
        var direct = OS.GetCmdlineUserArgs().Length > 0 || OS.GetEnvironment("RTS_SCENARIO").Length > 0;
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, direct ? MatchScene : MenuScene);
    }
}
