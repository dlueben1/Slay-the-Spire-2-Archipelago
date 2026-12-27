using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using StS2AP.Patches;
using StS2AP.Utils;
using PageButtons = StS2AP.Patches.Patches_ShopPages.SpawnApPage;

namespace StS2AP.UI;

/// <summary>
/// The draft shop's screen (see <see cref="DraftShop"/>). It is the game's own merchant screen, with
/// its rug, hand, speech bubble and back arrow, emptied of the merchant's wares and laid out with
/// the shop's (<see cref="ApDraftShopSlot"/>). It sits inside an overlay screen, so the card and
/// relic choices an offer opens appear above it, and it comes back when they close.
/// More wares wait on a second rug beside the first, reached with the page buttons that Shop Sanity
/// uses (<see cref="Patches_ShopPages"/>).
/// </summary>
public sealed partial class ApDraftShopScreen : Control, IOverlayScreen
{
    private const string MerchantScenePath = "res://scenes/merchant/merchant_inventory.tscn";
    private const string TokenIconPath = "res://images/ui/game_over_screen/badge_tablet.png";
    private const string DebuffIconPath = "res://images/ui/game_over_screen/badge_curses.png";

    // How long the rug takes to roll up when the shop closes.
    private const float CloseSeconds = 0.5f;

    // How long the other rug takes to slide in, as in a shop with Shop Sanity.
    private const float SlideSeconds = 0.4f;

    // Places on a rug, from its top left corner. The first rug has offers for tokens in the top row,
    // and below them the debuffs that pay tokens, then the boons that cost a debuff. The second rug
    // only takes tokens, with its cheap offers in the top row.
    private const float TopRowY = 225f;
    private const float BottomRowY = 610f;
    private static readonly float[] TokenOfferXs = [330f, 680f, 1030f, 1380f];
    private static readonly float[] DebuffXs = [285f, 525f];
    private static readonly float[] StrongXs = [810f, 1070f];
    private const float TopBoonX = 1370f;

    // The Blitz icons leave some room around their picture, and relic art does not.
    private const float IconSize = 200f;
    private const float RelicSize = 140f;
    private const float TopBoonScale = 1.25f;

    // From a row's middle down to its prices, whatever the size of the picture above.
    private const float PriceDrop = 102f;

    private static ApDraftShopScreen? s_open;

    private readonly TaskCompletionSource<bool> _closed = new();
    private readonly List<ApDraftShopSlot>[] _pages = [[], []];
    private readonly List<MegaRichTextLabel> _tokenCounts = [];
    private Player _player = null!;
    private NMerchantInventory _merchant = null!;
    private Control _priceTemplate = null!;
    private Control _secondRug = null!;
    private Control _nextPageButton = null!;
    private Control _previousPageButton = null!;
    private Tween? _slideTween;
    private float _firstRugX;
    private int _page;
    private bool _pageButtonsPlaced;
    private ApDraftShopSlot? _lastPointedAt;
    private bool _busy;

    public NetScreenType ScreenType => NetScreenType.Rewards;

    // The merchant screen darkens the room by itself.
    public bool UseSharedBackstop => false;

    public Control? DefaultFocusedControl =>
        _lastPointedAt is { Visible: true } last ? last : _pages[_page].FirstOrDefault(slot => slot.Visible);

    /// <summary>
    /// Opens the shop and finishes when it closes: true when the player left it, false when it
    /// closed with the run.
    /// </summary>
    internal static Task<bool> Open(Player player)
    {
        if (s_open != null && IsInstanceValid(s_open))
            return s_open._closed.Task;
        if (NOverlayStack.Instance is not { } overlays)
            return Task.FromResult(true);
        var screen = new ApDraftShopScreen { Name = "ApDraftShopScreen", _player = player };
        // Set before the screen joins the tree, where it would keep its empty size instead.
        screen.SetAnchorsPreset(LayoutPreset.FullRect);
        screen.MouseFilter = MouseFilterEnum.Ignore;
        screen._merchant = ResourceLoader.Load<PackedScene>(MerchantScenePath)
            .Instantiate<NMerchantInventory>(PackedScene.GenEditState.Disabled);
        screen.ClearMerchantWares();
        screen.AddChild(screen._merchant);
        screen.TreeExiting += () =>
        {
            if (s_open == screen)
                s_open = null;
            // Has no effect after the player left; otherwise the run is closing under the shop.
            screen._closed.TrySetResult(false);
        };
        s_open = screen;
        overlays.Push(screen);
        return screen._closed.Task;
    }

    /// <summary>Lays the shop out again if it is open, after the test command changed it.</summary>
    internal static void RefreshIfOpen()
    {
        if (s_open != null && IsInstanceValid(s_open) && !s_open._busy)
            s_open.LayOutWares();
    }

    public void AfterOverlayOpened()
    {
        // The merchant screen switches itself off while it is not the game's current screen, and
        // here that is this overlay. The overlay switches it on and off instead.
        ActiveScreenContext.Instance.Updated -= _merchant.OnActiveScreenUpdated;
        _merchant.Initialize(new MerchantInventory(_player), MerchantDialogueSet.CreateFromLocStrings(TalkLines()));
        AddSecondRug();
        LayOutWares();
        // In braces so that it returns nothing: Godot logs an error for a handler that returns a task.
        _merchant.Connect(
            NMerchantInventory.SignalName.InventoryClosed, Callable.From(() => { TaskHelper.RunSafely(Leave()); }));
        _merchant.Open();
    }

    public void AfterOverlayClosed() => QueueFree();

    public void AfterOverlayShown()
    {
        Visible = true;
        if (_merchant.IsOpen)
            _merchant._backButton.Enable();
        SyncPageButtons();
        DefaultFocusedControl?.TryGrabFocus();
    }

    public void AfterOverlayHidden()
    {
        Visible = false;
        // The arrows answer to their keys even when they cannot be seen.
        _merchant._backButton.Disable();
        SyncPageButtons();
    }

    /// <summary>
    /// Takes the merchant's own shelves off the rug, keeping one price tag as the model for ours. It
    /// has to happen before the screen joins the tree: the screen then finds no shelves, as in the
    /// game's special shops that leave some out, and never sets up wares it would miss later.
    /// </summary>
    private void ClearMerchantWares()
    {
        var rug = _merchant.GetNode<Control>("SlotsContainer");
        Node relicSlot = rug.GetNode("Relics").GetChild(0);
        _priceTemplate = relicSlot.GetNode<Control>("Cost");
        relicSlot.RemoveChild(_priceTemplate);
        TreeExiting += _priceTemplate.QueueFree;

        // Freed at once: a shelf that is only taken off the rug outside the tree can still be looked
        // up by its unique name, so the screen would find it after all.
        foreach (Node shelf in rug.GetChildren())
            shelf.Free();
    }

    /// <summary>
    /// Lays a second, empty rug to the right of the first, one screen away. It hangs from the first,
    /// so both roll out, slide and roll up together.
    /// </summary>
    private void AddSecondRug()
    {
        Control firstRug = _merchant._slotsContainer;
        _firstRugX = firstRug.Position.X;
        _secondRug = (Control)firstRug.Duplicate();
        firstRug.AddChild(_secondRug);
        _secondRug.Position = new Vector2(_merchant.Size.X, 0f);
        foreach (Control rug in new[] { firstRug, _secondRug })
        {
            MegaRichTextLabel count = CreateTokenCount();
            _tokenCounts.Add(count);
            rug.AddChild(count);
            rug.AddChild(CreateTokenHelp(count));
        }

        _nextPageButton = PageButtons.BuildNavButton(
            _merchant, "More >", Patches_ShopPages.NextPageHotkeys, () => ShowPage(1));
        _previousPageButton = PageButtons.BuildNavButton(
            _merchant, "< Back", Patches_ShopPages.PreviousPageHotkeys, () => ShowPage(0));
        foreach (Control button in new[] { _nextPageButton, _previousPageButton })
        {
            // Not red like the arrow that leaves the shop.
            if (button is NBackButton arrow)
                PageButtons.TintShopNavBackground(arrow);
            AddChild(button);
            button.Visible = false;
        }
        if (_nextPageButton is NBackButton next)
            PageButtons.FlipButtonArtwork(next);
        TaskHelper.RunSafely(PlacePageButtons());
    }

    private async Task PlacePageButtons()
    {
        await PageButtons.PositionEdgeButtonsDeferred(_merchant, this, _nextPageButton, _previousPageButton);
        if (!IsInstanceValid(this) || !IsInsideTree())
            return;
        _pageButtonsPlaced = true;
        SyncPageButtons();
    }

    private void ShowPage(int page)
    {
        if (page == _page || _busy || !_merchant.IsOpen)
            return;
        _page = page;
        _lastPointedAt = null;
        _merchant.MerchantHand.StopPointing(0f);
        _slideTween?.Kill();
        _slideTween = CreateTween();
        _slideTween.TweenProperty(
                _merchant._slotsContainer, "position:x", _firstRugX - page * _merchant.Size.X, SlideSeconds)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        SyncPageButtons();
        DefaultFocusedControl?.TryGrabFocus();
    }

    /// <summary>Shows the button to the other rug, or neither while the shop is covered or closing.</summary>
    private void SyncPageButtons()
    {
        // Placing a button parks it off screen, and it only slides in when it is turned on after that.
        if (!_pageButtonsPlaced)
            return;
        bool usable = Visible && _merchant.IsOpen && _pages[1].Count > 0;
        SyncPageButton(_nextPageButton, usable && _page == 0);
        SyncPageButton(_previousPageButton, usable && _page == 1);

        static void SyncPageButton(Control button, bool show)
        {
            if (show)
                Patches_ShopPages.EnableNavButton(button);
            else
                Patches_ShopPages.DisableAndHideNavButton(button);
        }
    }

    private void LayOutWares()
    {
        foreach (List<ApDraftShopSlot> page in _pages)
        {
            foreach (ApDraftShopSlot slot in page)
                slot.QueueFree();
            page.Clear();
        }
        _lastPointedAt = null;

        List<DraftStockSlot> stock = DraftShop.StateFor(_player).Stock;
        List<DraftStockSlot> small = On(DraftShelf.Small), medium = On(DraftShelf.Medium);
        const int first = DraftShop.FirstRugOffers;
        LayOutRow(0, small.Take(first).Concat(medium.Take(first)), TokenOfferXs, TopRowY);
        LayOutRow(0, On(DraftShelf.Debuff), DebuffXs, BottomRowY);
        LayOutRow(0, On(DraftShelf.Strong), StrongXs, BottomRowY);
        LayOutRow(0, On(DraftShelf.Top), [TopBoonX], BottomRowY, TopBoonScale);
        LayOutRow(1, small.Skip(first), TokenOfferXs, TopRowY);
        LayOutRow(1, medium.Skip(first).Concat(On(DraftShelf.Large)), TokenOfferXs, BottomRowY);
        RefreshPrices();
        SyncPageButtons();

        List<DraftStockSlot> On(DraftShelf shelf) => stock.Where(slot => slot.Shelf == shelf).ToList();
    }

    private void LayOutRow(int page, IEnumerable<DraftStockSlot> stock, float[] xs, float y, float scale = 1f)
    {
        // The test command can stock more than the rug has room for.
        foreach ((DraftStockSlot ware, float x) in stock.Zip(xs))
        {
            DraftOfferText text = TextFor(ware);
            // A bigger picture is raised a little to stay clear of its price.
            float raise = 60f * (scale - 1f);
            bool isRelic = ware.Shelf == DraftShelf.Debuff || DraftOffers.Find(ware.Offer) is { HasRelicArt: true };
            var slot = new ApDraftShopSlot(
                ware, text.Icon, text.IconTint ?? Colors.White, new Vector2(x, y - raise),
                (isRelic ? RelicSize : IconSize) * scale, PriceDrop + raise, _priceTemplate);
            slot.Chosen += chosen => TaskHelper.RunSafely(Choose(chosen));
            slot.PointedAt += target =>
            {
                _lastPointedAt = target;
                _merchant.MerchantHand.PointAtTarget(target, new Vector2(-30f, target.Size.Y * 0.4f));
            };
            slot.PointedAway += _ => _merchant.MerchantHand.StopPointing(2f);
            _pages[page].Add(slot);
            (page == 0 ? _merchant._slotsContainer : _secondRug).AddChild(slot);
        }
    }

    private void RefreshPrices()
    {
        int tokens = DraftShop.Tokens(_player);
        int temporary = DraftShop.TemporaryTokens(_player);
        LocString count = ShopString(temporary > 0 ? "tokensWithTemporary" : "tokens");
        count.Add("Tokens", tokens);
        count.Add("Temporary", temporary);
        foreach (MegaRichTextLabel label in _tokenCounts)
            label.Text = $"[center]{count.GetFormattedText()}[/center]";

        foreach (ApDraftShopSlot slot in _pages.SelectMany(page => page))
        {
            if (slot.Stock.Sold)
            {
                slot.Remove();
                continue;
            }
            DraftOfferText text = TextFor(slot.Stock);
            var tips = new List<IHoverTip> { new HoverTip(text.Title, text.Description) };
            tips.AddRange(text.ExtraTips ?? []);

            if (slot.Stock.Shelf == DraftShelf.Debuff)
            {
                int payout = DraftShop.Payout(DraftOffers.FindDebuff(slot.Stock.Offer)!);
                tips.Add(PriceTip("payout", ("Tokens", payout)));
                slot.Show(tips, Icon(TokenIconPath), 1, $"+{payout}", affordable: true);
            }
            else if (DraftShop.TokenPrice(_player, slot.Stock) is int price)
            {
                slot.Show(tips, Icon(TokenIconPath), 1, price.ToString(), affordable: price <= tokens);
            }
            else
            {
                bool top = slot.Stock.Shelf == DraftShelf.Top;
                int choices = DraftShop.DebuffPrices(_player, slot.Stock).Count;
                tips.Add(top
                    ? PriceTip("price.top", ("Choices", choices))
                    : PriceTip("price.strong", ("Choices", choices), ("Tokens", DraftShop.ExtraStrongTokens)));
                slot.Show(tips, Icon(DebuffIconPath), top ? 2 : 1, "", affordable: true);
            }
        }
        foreach (List<ApDraftShopSlot> page in _pages)
            LinkFocus(page);
    }

    /// <summary>Joins each row's ends for keyboard and controller, and each slot to the nearest in the other row.</summary>
    private static void LinkFocus(List<ApDraftShopSlot> page)
    {
        List<List<ApDraftShopSlot>> rows = page
            .Where(slot => slot.Visible)
            .GroupBy(slot => slot.Position.Y + slot.Size.Y / 2f < (TopRowY + BottomRowY) / 2f)
            .OrderByDescending(row => row.Key)
            .Select(row => row.OrderBy(slot => slot.Position.X).ToList())
            .ToList();
        foreach (List<ApDraftShopSlot> row in rows)
        {
            List<ApDraftShopSlot> other = rows.Find(candidate => candidate != row) ?? row;
            for (int i = 0; i < row.Count; i++)
            {
                ApDraftShopSlot slot = row[i];
                ApDraftShopSlot across = other == row ? slot : other.MinBy(candidate => Math.Abs(CenterX(candidate) - CenterX(slot)))!;
                slot.FocusNeighborLeft = row[(i + row.Count - 1) % row.Count].GetPath();
                slot.FocusNeighborRight = row[(i + 1) % row.Count].GetPath();
                slot.FocusNeighborTop = (row == rows[0] ? slot : across).GetPath();
                slot.FocusNeighborBottom = (row == rows[0] ? across : slot).GetPath();
            }
        }

        static float CenterX(ApDraftShopSlot slot) => slot.Position.X + slot.Size.X / 2f;
    }

    private async Task Choose(ApDraftShopSlot slot)
    {
        if (_busy || !_merchant.IsOpen || slot.Stock.Sold)
            return;
        int? tokens = DraftShop.TokenPrice(_player, slot.Stock);
        if (tokens > DraftShop.Tokens(_player))
        {
            slot.Refuse();
            _merchant._merchantDialogue.ShowForPurchaseAttempt(PurchaseStatus.FailureGold);
            return;
        }

        _busy = true;
        bool bought = false;
        bool tookDebuff = slot.Stock.Shelf == DraftShelf.Debuff;
        try
        {
            ApDraftDebuff? debuff = null;
            if (tokens == null)
            {
                debuff = await ChooseDebuff(DraftShop.DebuffPrices(_player, slot.Stock), slot.Stock.Shelf);
                if (debuff == null)
                    return;
                tookDebuff = true;
            }
            bought = await DraftShop.Buy(_player, slot.Stock, debuff);
        }
        catch (OperationCanceledException)
        {
            // The run closed while a choice was open.
        }
        catch (Exception ex)
        {
            LogUtility.Error($"Draft shop purchase of {slot.Stock.Offer} failed: {ex}");
        }
        finally
        {
            _busy = false;
            if (IsInstanceValid(this) && IsInsideTree())
                AfterPurchase(bought, tookDebuff);
        }
    }

    private void AfterPurchase(bool bought, bool tookDebuff)
    {
        RefreshPrices();
        DefaultFocusedControl?.TryGrabFocus();
        if (!bought)
            return;
        SfxCmd.Play("event:/sfx/npcs/merchant/merchant_thank_yous");
        // The merchant screen's line for a refused item stands in for "you took a debuff".
        _merchant._merchantDialogue.ShowForPurchaseAttempt(
            tookDebuff ? PurchaseStatus.FailureForbidden : PurchaseStatus.Success);
    }

    /// <summary>
    /// The game's own relic choice, with each debuff's name and the tokens it pays under it. Null when
    /// the player skips it.
    /// </summary>
    private async Task<ApDraftDebuff?> ChooseDebuff(IReadOnlyList<ApDraftDebuff> debuffs, DraftShelf shelf)
    {
        List<RelicModel> relics = debuffs.Select(debuff =>
        {
            RelicModel relic = debuff.ToMutable();
            relic.Owner = _player;
            return relic;
        }).ToList();
        if (NChooseARelicSelection.ShowScreen(relics) is not { } selection)
            return null;
        selection._banner.label.SetTextAutoSize(ShopString("chooseDebuff").GetFormattedText());
        foreach (NRelicBasicHolder holder in selection._relicRow.GetChildren().OfType<NRelicBasicHolder>())
        {
            ApDraftDebuff? debuff = debuffs.FirstOrDefault(debuff => debuff.Id == holder._model.Id);
            holder.AddChild(NameUnder(holder, debuff == null ? 0 : DraftShop.PriceBonus(shelf, debuff)));
        }
        RelicModel? chosen = (await selection.RelicsSelected()).FirstOrDefault();
        return debuffs.FirstOrDefault(debuff => debuff.Id == chosen?.Id);
    }

    // The holders are drawn at twice their size, so everything here is half of what shows.
    private MegaLabel NameUnder(NRelicBasicHolder holder, int bonusTokens)
    {
        var name = (MegaLabel)_priceTemplate.GetChild(1).Duplicate();
        name.AutoSizeEnabled = false;
        name.Text = holder._model.Title.GetFormattedText();
        if (bonusTokens > 0)
        {
            LocString bonus = ShopString("priceBonus");
            bonus.Add("Tokens", bonusTokens);
            name.Text += "\n" + bonus.GetFormattedText();
        }
        name.AddThemeFontSizeOverride("font_size", 14);
        name.AddThemeConstantOverride("outline_size", 6);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        name.Size = new Vector2(92f, 60f);
        name.VerticalAlignment = VerticalAlignment.Top;
        name.Position = new Vector2((holder.Size.X - name.Size.X) / 2f, holder.Size.Y + 2f);
        name.MouseFilter = MouseFilterEnum.Ignore;
        return name;
    }

    /// <summary>Closes the shop once the rug has rolled up.</summary>
    private async Task Leave()
    {
        LogUtility.Info($"Left the draft shop with {DraftShop.Tokens(_player)} tokens");
        DraftShop.SettleTemporaryTokens();
        SyncPageButtons();
        await Cmd.Wait(CloseSeconds);
        if (!IsInstanceValid(this) || !IsInsideTree())
            return;
        // The merchant screen made itself what shakes; give that back to the room behind it.
        if (NEventRoom.Instance?._eventContainer is { } room)
            NGame.Instance?.SetScreenShakeTarget(room);
        else
            NGame.Instance?.ClearScreenShakeTarget();
        NOverlayStack.Instance?.Remove(this);
        _closed.TrySetResult(true);
    }

    private DraftOfferText TextFor(DraftStockSlot slot) =>
        slot.Shelf == DraftShelf.Debuff
            ? DraftOffers.DescribeRelic(
                DraftOffers.FindDebuff(slot.Offer) ?? throw new InvalidOperationException($"Unknown debuff '{slot.Offer}'."), _player)
            : (DraftOffers.Find(slot.Offer) ?? throw new InvalidOperationException($"Unknown draft offer '{slot.Offer}'."))
                .Describe(DraftShop.PurchaseFor(_player, slot));

    /// <summary>The line at the bottom of the rug, styled like the Blitz merchant's.</summary>
    private static MegaRichTextLabel CreateTokenCount()
    {
        var label = new MegaRichTextLabel
        {
            BbcodeEnabled = true,
            AutoSizeEnabled = false,
            Position = new Vector2(151f, 876f),
            Size = new Vector2(1400f, 44f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        OverlayUi.ApplyKreon(label, "normal_font", "Draft shop");
        label.AddThemeFontSizeOverride("normal_font_size", 32);
        label.AddThemeColorOverride("default_color", StsColors.cream);
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.5f));
        label.AddThemeConstantOverride("outline_size", 12);
        return label;
    }

    /// <summary>Explains where tokens come from when the mouse is over the token count.</summary>
    private static Control CreateTokenHelp(Control count)
    {
        // The count is centered in a much wider label, so only its middle answers.
        var area = new Control { Size = new Vector2(420f, count.Size.Y), MouseFilter = MouseFilterEnum.Stop };
        area.Position = count.Position + new Vector2((count.Size.X - area.Size.X) / 2f, 0f);
        area.MouseEntered += () =>
        {
            DraftRunProgress last = DraftTokens.LastRun ?? new DraftRunProgress(0, 0, 0);
            LocString description = ShopString(last.Tokens > 0 ? "help.lastRun" : "help.noRun");
            foreach ((string name, int value) in new[]
                {
                    ("Earned", last.Tokens), ("Floor", last.Floor), ("Elites", last.Elites), ("Bosses", last.Bosses),
                    ("FloorsPerToken", DraftRunProgress.FloorsPerToken), ("ElitesPerToken", DraftRunProgress.ElitesPerToken),
                    ("MaxTokens", DraftRunProgress.MaxTokens),
                })
                description.Add(name, value);
            NHoverTipSet.CreateAndShow(area, [new HoverTip(ShopString("help.title"), description)])
                ?.SetAlignment(area, HoverTipAlignment.Right);
        };
        area.MouseExited += () => NHoverTipSet.Remove(area);
        area.TreeExiting += () => NHoverTipSet.Remove(area);
        return area;
    }

    private static IHoverTip PriceTip(string key, params (string Name, int Value)[] numbers)
    {
        LocString title = ShopString($"{key}.title"), description = ShopString($"{key}.description");
        foreach ((string name, int value) in numbers)
        {
            title.Add(name, value);
            description.Add(name, value);
        }
        return new HoverTip(title, description);
    }

    // The merchant's lines, grouped by the middle word of their key as the game does.
    private static IEnumerable<LocString> TalkLines() =>
        LocManager.Instance.GetTable("gameplay_ui").GetLocStringsWithPrefix("AP_DRAFT_SHOP.talk.");

    private static LocString ShopString(string key) => new("gameplay_ui", $"AP_DRAFT_SHOP.{key}");

    private static Texture2D? Icon(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse) : null;
}
