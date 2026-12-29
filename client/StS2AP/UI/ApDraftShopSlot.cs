using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using StS2AP.Utils;

namespace StS2AP.UI;

/// <summary>
/// One offer on the draft shop's rug. Replicates the hover scale, tooltip alignment and refusal
/// wiggle of vanilla merchant slots, which are hardwired to gold prices.
/// </summary>
internal sealed partial class ApDraftShopSlot : Control
{
    private const float HoverScale = 1.1f;
    private static readonly Vector2 ShadowOffset = new(6f, 8f);

    private readonly Control _art = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _price;
    private readonly TextureRect _priceIcon;
    private readonly MegaLabel _priceLabel;
    private readonly List<TextureRect> _extraPriceIcons = [];
    private IReadOnlyList<IHoverTip> _tips = [];
    private Tween? _hoverTween;
    private Tween? _wiggleTween;
    private bool _isHighlighted;
    private bool _pressed;

    internal event Action<ApDraftShopSlot>? Chosen;
    internal event Action<ApDraftShopSlot>? Highlighted;
    internal event Action<ApDraftShopSlot>? Unhighlighted;

    internal DraftStockSlot Stock { get; }

    internal ApDraftShopSlot(
        DraftStockSlot stock, Texture2D? picture, Color tint, Vector2 center, float size, float priceDrop,
        Control priceTemplate)
    {
        Stock = stock;
        Size = new Vector2(size, size);
        PivotOffset = Size / 2f;
        Position = center - PivotOffset;
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        // Scale up on focus like vanilla merchant slots instead of drawing a focus outline.
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        _art.Size = Size;
        foreach ((Color layerTint, Vector2 offset) in new[] { (new Color(0f, 0f, 0f, 0.25f), ShadowOffset), (tint, Vector2.Zero) })
        {
            _art.AddChild(new TextureRect
            {
                Texture = picture,
                SelfModulate = layerTint,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Size = new Vector2(size, size),
                Position = offset,
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }
        AddChild(_art);

        _price = (HBoxContainer)priceTemplate.Duplicate();
        _priceIcon = _price.GetChild<TextureRect>(0);
        _priceLabel = _price.GetChild<MegaLabel>(1);
        _price.Alignment = BoxContainer.AlignmentMode.Center;
        _price.SetAnchorsPreset(LayoutPreset.TopLeft);
        _price.Size = new Vector2(240f, 54f);
        _price.Position = new Vector2(size / 2f - 120f, size / 2f + priceDrop);
        ApCampaignUi.IgnoreMouse(_price);
        AddChild(_price);

        MouseEntered += Highlight;
        MouseExited += Unhighlight;
        FocusEntered += Highlight;
        FocusExited += Unhighlight;
        GuiInput += OnGuiInput;
        TreeExiting += () => NHoverTipSet.Remove(this);
    }

    internal void UpdatePriceAndTips(
        IReadOnlyList<IHoverTip> tips, Texture2D? icon, int iconCount, string amount, bool affordable)
    {
        _tips = tips;
        _priceIcon.Texture = icon;
        foreach (TextureRect extra in _extraPriceIcons)
            extra.QueueFree();
        _extraPriceIcons.Clear();
        for (int i = 1; i < iconCount; i++)
        {
            var extra = (TextureRect)_priceIcon.Duplicate();
            _price.AddChild(extra);
            _price.MoveChild(extra, i);
            _extraPriceIcons.Add(extra);
        }
        _priceLabel.Visible = amount.Length > 0;
        _priceLabel.SetTextAutoSize(amount);
        _priceLabel.Modulate = affordable ? StsColors.cream : StsColors.red;
    }

    internal void HideSold()
    {
        Unhighlight();
        Visible = false;
        FocusMode = FocusModeEnum.None;
    }

    internal void Refuse()
    {
        _wiggleTween?.Kill();
        _wiggleTween = CreateTween();
        _wiggleTween.TweenMethod(
                Callable.From<float>(progress => _art.Position = new Vector2(Mathf.Sin(progress * Mathf.Tau) * 10f, 0f)),
                0f, 2f, 0.4)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);
        SfxCmd.Play("event:/sfx/npcs/merchant/merchant_dissapointment");
    }

    private void Highlight()
    {
        if (_isHighlighted || !Visible)
            return;
        _isHighlighted = true;
        _hoverTween?.Kill();
        _hoverTween = CreateTween();
        _hoverTween.TweenProperty(this, "scale", Vector2.One * HoverScale, 0.05);
        bool onRightHalf = GlobalPosition.X > GetViewport().GetVisibleRect().Size.X * 0.5f;
        NHoverTipSet? tips = NHoverTipSet.CreateAndShow(this, _tips);
        tips?.SetAlignment(this, onRightHalf ? HoverTipAlignment.Left : HoverTipAlignment.Right);
        tips?.SetFollowOwner();
        Highlighted?.Invoke(this);
    }

    private void Unhighlight()
    {
        if (!_isHighlighted)
            return;
        _isHighlighted = false;
        _pressed = false;
        _hoverTween?.Kill();
        _hoverTween = CreateTween();
        _hoverTween.TweenProperty(this, "scale", Vector2.One, 0.5)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);
        NHoverTipSet.Remove(this);
        Unhighlighted?.Invoke(this);
    }

    // Trigger on release, matching vanilla merchant slots, so the release event cannot leak into a newly opened choice screen.
    private void OnGuiInput(InputEvent input)
    {
        bool trigger = false;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            trigger = !click.Pressed && _pressed && _isHighlighted;
            _pressed = click.Pressed;
        }
        else if (input.IsAction(MegaInput.select))
        {
            AcceptEvent();
            trigger = !input.IsPressed() && _pressed;
            _pressed = input.IsPressed();
        }
        if (trigger)
        {
            _pressed = false;
            NHoverTipSet.Remove(this);
            Chosen?.Invoke(this);
        }
    }
}
