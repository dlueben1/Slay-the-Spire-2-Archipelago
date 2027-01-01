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
/// One thing on the draft shop's rug: its picture with a price under it. It behaves like the
/// merchant's own wares, which cannot be used here because they are tied to gold prices: it grows
/// when pointed at, shows its tooltip and wiggles when it cannot be bought.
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
    private bool _pointedAt;
    private bool _pressed;

    /// <summary>The player bought this with the mouse, keyboard or controller.</summary>
    internal event Action<ApDraftShopSlot>? Chosen;

    internal event Action<ApDraftShopSlot>? PointedAt;

    internal event Action<ApDraftShopSlot>? PointedAway;

    internal DraftStockSlot Stock { get; }

    /// <param name="priceDrop">How far below the center the price starts.</param>
    /// <param name="priceTemplate">A price tag from the merchant's own shelves, for its look.</param>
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
        // The slot grows when focused, like the merchant's, instead of drawing a box.
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());

        _art.Size = Size;
        _art.AddChild(Picture(picture, new Color(0f, 0f, 0f, 0.25f), size, ShadowOffset));
        _art.AddChild(Picture(picture, tint, size, Vector2.Zero));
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

        MouseEntered += PointAt;
        MouseExited += PointAway;
        FocusEntered += PointAt;
        FocusExited += PointAway;
        GuiInput += OnGuiInput;
        TreeExiting += () => NHoverTipSet.Remove(this);
    }

    /// <summary>Sets the tooltip and the price: one icon or several, and a number unless it is empty.</summary>
    internal void UpdatePriceAndTips(
        IReadOnlyList<IHoverTip> tips, Texture2D? icon, int icons, string amount, bool affordable)
    {
        _tips = tips;
        _priceIcon.Texture = icon;
        foreach (TextureRect extra in _extraPriceIcons)
            extra.QueueFree();
        _extraPriceIcons.Clear();
        for (int i = 1; i < icons; i++)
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

    /// <summary>Takes the slot off the rug.</summary>
    internal void HideSold()
    {
        PointAway();
        Visible = false;
        FocusMode = FocusModeEnum.None;
    }

    /// <summary>The merchant's own refusal: a wiggle and a disappointed sound.</summary>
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

    private void PointAt()
    {
        if (_pointedAt || !Visible)
            return;
        _pointedAt = true;
        _hoverTween?.Kill();
        _hoverTween = CreateTween();
        _hoverTween.TweenProperty(this, "scale", Vector2.One * HoverScale, 0.05);
        ShowTips();
        PointedAt?.Invoke(this);
    }

    private void PointAway()
    {
        if (!_pointedAt)
            return;
        _pointedAt = false;
        _pressed = false;
        _hoverTween?.Kill();
        _hoverTween = CreateTween();
        _hoverTween.TweenProperty(this, "scale", Vector2.One, 0.5)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);
        NHoverTipSet.Remove(this);
        PointedAway?.Invoke(this);
    }

    private void ShowTips()
    {
        bool onRightHalf = GlobalPosition.X > GetViewport().GetVisibleRect().Size.X * 0.5f;
        NHoverTipSet? tips = NHoverTipSet.CreateAndShow(this, _tips);
        tips?.SetAlignment(this, onRightHalf ? HoverTipAlignment.Left : HoverTipAlignment.Right);
        tips?.SetFollowOwner();
    }

    // Acts on release, as the merchant's wares do, so the release cannot reach a screen this opens.
    private void OnGuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            if (!click.Pressed && _pressed && _pointedAt)
                Choose();
            _pressed = click.Pressed;
        }
        else if (input.IsAction(MegaInput.select))
        {
            AcceptEvent();
            if (!input.IsPressed() && _pressed)
                Choose();
            _pressed = input.IsPressed();
        }
    }

    private void Choose()
    {
        _pressed = false;
        NHoverTipSet.Remove(this);
        Chosen?.Invoke(this);
    }

    private static TextureRect Picture(Texture2D? texture, Color tint, float size, Vector2 offset) => new()
    {
        Texture = texture,
        SelfModulate = tint,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        Size = new Vector2(size, size),
        Position = offset,
        MouseFilter = MouseFilterEnum.Ignore,
    };
}
