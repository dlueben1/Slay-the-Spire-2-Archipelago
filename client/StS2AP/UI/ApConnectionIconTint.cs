using Godot;
using StS2AP.Utils;

namespace StS2AP.UI;

/// <summary>
/// Colours the AP top-bar icon by connection state: full colour when connected, pulsing amber
/// while reconnecting, and solid red once the client has stopped trying.
///
/// Only the icon is tinted, so the reward count and keybind badge stay readable. The AP logo
/// is multicoloured, and a plain Modulate multiply would turn its blue and green circles nearly
/// black, so a small shader greys the icon out first and then tints it one colour.
/// </summary>
internal sealed class ApConnectionIconTint
{
    private enum LinkStatus
    {
        Connected,
        Reconnecting,
        Disconnected,
    }

    private static readonly Color ReconnectingTint = new(1f, 0.7f, 0.2f);
    private static readonly Color DisconnectedTint = new(1f, 0.25f, 0.2f);

    // Brightness is lifted before tinting so the darker circles still read as the tint colour.
    // The pulse dims the icon by up to a third, about once every one and a half seconds.
    private const string ShaderCode = """
        shader_type canvas_item;

        uniform vec4 tint : source_color = vec4(1.0);
        uniform float pulse = 0.0;

        void fragment() {
            vec4 color = texture(TEXTURE, UV) * COLOR;
            float luminance = dot(color.rgb, vec3(0.299, 0.587, 0.114));
            float brightness = min(luminance * 1.3 + 0.25, 1.0);
            brightness *= 1.0 - pulse * 0.35 * (0.5 + 0.5 * sin(TIME * 4.0));
            COLOR = vec4(tint.rgb * brightness, color.a);
        }
        """;

    private static Shader? _shader;

    private Control? _button;
    private CanvasItem? _icon;
    private ShaderMaterial? _material;
    private LinkStatus? _shownStatus;

    /// <summary>
    /// Called every frame from the top-bar handler's visibility poll.
    /// </summary>
    public void Update(Control button)
    {
        if (!ReferenceEquals(_button, button))
        {
            // RitsuLib builds a new button for each run's top bar.
            _button = button;
            _icon = null;
            _material = null;
            _shownStatus = null;
        }

        if (_icon == null || !GodotObject.IsInstanceValid(_icon))
        {
            // RitsuLib's button names its icon TextureRect "Icon" but keeps the field private.
            _icon = button.FindChild("Icon", recursive: true, owned: false) as CanvasItem;
            _shownStatus = null;
            if (_icon == null)
                return;
        }

        LinkStatus status = CurrentStatus();
        if (status == _shownStatus)
            return;

        _shownStatus = status;
        if (status == LinkStatus.Connected)
        {
            _icon.Material = null;
            return;
        }

        _material ??= new ShaderMaterial { Shader = _shader ??= new Shader { Code = ShaderCode } };
        bool reconnecting = status == LinkStatus.Reconnecting;
        _material.SetShaderParameter("tint", reconnecting ? ReconnectingTint : DisconnectedTint);
        _material.SetShaderParameter("pulse", reconnecting ? 1f : 0f);
        _icon.Material = _material;
    }

    private static LinkStatus CurrentStatus()
    {
        if (ArchipelagoClient.IsConnected)
            return LinkStatus.Connected;

        // Between automatic retries State falls back to Disconnected while the controller
        // keeps its schedule, so the controller decides whether the client is still trying.
        // A Connected state whose socket has just closed is about to start reconnecting too.
        if (ApReconnectController.IsActive || ArchipelagoClient.State != ConnectionState.Disconnected)
            return LinkStatus.Reconnecting;

        return LinkStatus.Disconnected;
    }
}
