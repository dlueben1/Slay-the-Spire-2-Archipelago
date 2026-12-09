using System.Diagnostics.CodeAnalysis;
using Godot;

namespace StS2AP.UI;

/// <summary>Shared plumbing for the overlays that build their nodes by hand.</summary>
internal static class OverlayUi
{
    /// <summary>The scene tree's root window, which the overlays attach to.</summary>
    /// <param name="what">Names the overlay in the error when there is no root yet.</param>
    internal static bool TryGetSceneRoot(string what, [NotNullWhen(true)] out Window? root)
    {
        root = (Engine.GetMainLoop() as SceneTree)?.Root;
        if (root == null)
            LogUtility.Error($"Failed to get the scene root - cannot inject {what}");
        return root != null;
    }

    private const string KreonRegularPath = "res://fonts/kreon_regular.ttf";

    /// <summary>Sets a control's font to Kreon, so its text matches the rest of the game's UI.</summary>
    /// <param name="themeName">The control's font theme item: "font", or "normal_font" for rich text.</param>
    /// <param name="owner">Names the overlay in the warning if the font is missing.</param>
    internal static void ApplyKreon(Control control, string themeName, string owner)
    {
        try
        {
            var font = GD.Load<Font>(KreonRegularPath);
            if (font != null)
                control.AddThemeFontOverride(themeName, font);
            else
                LogUtility.Warn($"[{owner}] Could not load font: {KreonRegularPath}");
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"[{owner}] Failed to load font: {ex.Message}");
        }
    }
}
