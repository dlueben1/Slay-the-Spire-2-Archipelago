using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Persistence;
using STS2RitsuLib;
using STS2RitsuLib.RunData;

namespace StS2AP.Utils;

/// <summary>
/// The draft shop: once per run, between Neow and the first room, the player spends draft tokens on
/// boons and can take on debuffs for better ones. The tokens come from an earlier run's progress and
/// from items (<see cref="DraftTokens"/>). Turned on by the Draft Shop option. Singleplayer only.
/// </summary>
internal static class DraftShop
{
    public const int ExtraStrongTokens = 5;

    // What the top boon costs a player whose settings already have every debuff it could cost.
    private const int TopTokens = 8;

    // The first rug takes this many of the small and of the medium offers; the rest are on the second.
    public const int FirstRugOffers = 2;

    private const int SmallOffers = 6;
    private const int MediumOffers = 4;
    private const int LargeOffers = 2;
    private const int StrongOffers = 2;
    // A strong boon costs a curse, a mild debuff, or a medium one that pays these tokens on top. The
    // top boon costs one of two medium debuffs, or a harsh one that pays these.
    private const int MediumPriceBonus = 3;
    private const int HarshPriceBonus = 5;
    private const int TopMediumPrices = 2;

    private static RunSavedData<DraftShopState> s_data = null!;

    /// <summary>Registers the run-save entry. Call it while the mod registers its data.</summary>
    public static void Initialize() =>
        s_data = RitsuLibFramework.GetRunSavedDataStore(ModEntry.ModId).Register(
            key: "ap_draft_shop",
            defaultFactory: () => new DraftShopState(),
            options: new RunSavedDataOptions { SchemaVersion = 1 });

    /// <summary>The player of the current singleplayer AP run, or null when there is none.</summary>
    public static Player? CurrentPlayer =>
        !MultiplayerSupport.IsMultiplayerScope
        && ApSingleplayerSaves.IsHandlingSingleplayerRun
        && ArchipelagoClient.Settings != null
        && RunManager.Instance.DebugOnlyGetState() is { } run
            ? LocalContext.GetMe(run)
            : null;

    /// <summary>
    /// Whether leaving this room should open the shop first: the Ancient at the start of Act 1 has
    /// finished, and something is still for sale.
    /// </summary>
    public static bool OpensOnLeaving(out Player player)
    {
        player = CurrentPlayer!;
        return player != null
            && ArchipelagoClient.Settings is { DraftShop: true }
            && player.RunState.CurrentActIndex == 0
            && player.RunState.CurrentRoom is EventRoom { CanonicalEvent: AncientEventModel }
            && (player.RunState.GameMode == GameMode.Standard || DreadRuns.IsDreadRun(player.RunState))
            && StateFor(player).Stock.Any(slot => !slot.Sold);
    }

    /// <summary>The run's shop, stocked the first time it is asked for.</summary>
    public static DraftShopState StateFor(Player player)
    {
        var run = (RunState)player.RunState;
        if (s_data.TryGet(run, out DraftShopState state))
            return state;
        state = new DraftShopState();
        FillStock(state, player);
        s_data.Set(run, state);
        return state;
    }

    /// <summary>
    /// The tokens the player can spend now. Worked out each time, so an item that arrives before the
    /// player leaves the shop still counts.
    /// </summary>
    public static int AvailableTokens(Player player) => LastingTokens(StateFor(player)) + TemporaryTokens(player);

    /// <summary>How many of <see cref="AvailableTokens"/> are temporary. They are spent last, and kept for a later run if not.</summary>
    public static int TemporaryTokens(Player player) =>
        Math.Max(0, DraftTokens.TemporaryForCurrentRun - StateFor(player).TemporarySpent);

    private static int LastingTokens(DraftShopState state) =>
        (DraftTokens.LastTokenEarningRun?.EarnedTokens ?? 0) + DraftTokens.Permanent + state.Earned - (state.Spent - state.TemporarySpent);

    /// <summary>
    /// Brings the slot's record of spent temporary tokens in line with this run: after leaving the
    /// shop, or after reloading to before a purchase.
    /// </summary>
    public static void SettleTemporaryTokens()
    {
        if (CurrentPlayer is { } player && s_data.TryGet((RunState)player.RunState, out DraftShopState state))
            DraftTokens.RecordSpent(state.TemporarySpent);
    }

    /// <summary>Changes the shop and saves the change.</summary>
    public static void Modify(Player player, Action<DraftShopState> change)
    {
        StateFor(player);
        s_data.Modify((RunState)player.RunState, change);
    }

    /// <summary>For the test command: a new stock with nothing sold.</summary>
    public static void Reroll(Player player) => Modify(player, state =>
    {
        state.Roll++;
        state.StrongPricePaid = false;
        FillStock(state, player);
    });

    public static async Task AddRandomCurse(Player player, Rng rng)
    {
        IEnumerable<CardModel> curses = ModelDb.CardPool<CurseCardPool>()
            .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
            .Where(card => card.CanBeGeneratedByModifiers);
        if (rng.NextItem(curses) is { } curse)
        {
            CardCmd.PreviewCardPileAdd(
                await CardPileCmd.Add(player.RunState.CreateCard(curse, player), PileType.Deck));
        }
    }

    private static void FillStock(DraftShopState state, Player player)
    {
        // The shop has its own random stream, so it never changes the run's other rolls.
        var rng = new Rng(player.RunState.Rng.Seed, $"ap_draft_shop_{state.Roll}");
        state.Stock =
        [
            .. PickOffers(DraftShelf.Small, SmallOffers),
            .. PickOffers(DraftShelf.Medium, MediumOffers),
            .. PickOffers(DraftShelf.Strong, StrongOffers),
            .. PickOffers(DraftShelf.Top, 1),
            .. PickOffers(DraftShelf.Large, LargeOffers),
        ];

        List<string> mild = PickDebuffs(DraftDebuffTier.Mild);
        List<string> medium = PickDebuffs(DraftDebuffTier.Medium);
        foreach (string debuff in mild.Take(1).Concat(medium.Take(1)))
            state.Stock.Add(new DraftStockSlot { Shelf = DraftShelf.Debuff, Offer = debuff });
        // The same debuff is never both a price and a way to earn tokens.
        state.StrongPrices =
            [.. PickDebuffs(DraftDebuffTier.Curse), .. mild.Skip(1).Take(1), .. medium.Skip(1).Take(1)];
        state.TopPrices =
            [.. medium.Skip(2).Take(TopMediumPrices), .. PickDebuffs(DraftDebuffTier.Harsh).Take(1)];

        LogUtility.Info(
            $"Draft shop stock (roll {state.Roll}): "
                + string.Join(", ", state.Stock.Select(slot => slot.Param == null ? slot.Offer : $"{slot.Offer} ({slot.Param})"))
                + $"; strong boons cost one of {string.Join(", ", state.StrongPrices)}"
                + $"; the top boon costs {(state.TopPrices.Count == 0 ? $"{TopTokens} tokens" : "one of " + string.Join(", ", state.TopPrices))}");

        List<DraftStockSlot> PickOffers(DraftShelf shelf, int count)
        {
            var slots = new List<DraftStockSlot>();
            foreach (DraftOffer offer in Shuffled(DraftOffers.All.Where(offer => offer.Shelf == shelf && offer.IsUseful(player))))
            {
                if (slots.Count == count)
                    break;
                if (TryStock(offer, player, rng) is { } slot)
                    slots.Add(slot);
            }
            return slots;
        }

        List<string> PickDebuffs(DraftDebuffTier tier) =>
            Shuffled(DraftOffers.AvailableDebuffs(player, tier)).Select(debuff => debuff.Id.Entry).ToList();

        List<T> Shuffled<T>(IEnumerable<T> items)
        {
            List<T> left = items.ToList(), order = [];
            while (left.Count > 0)
            {
                int index = rng.NextInt(left.Count);
                order.Add(left[index]);
                left.RemoveAt(index);
            }
            return order;
        }
    }

    /// <summary>Puts an offer on a slot, or returns null when none of its kinds fits this player.</summary>
    public static DraftStockSlot? TryStock(DraftOffer offer, Player player, Rng rng)
    {
        string? param = null;
        if (offer.Params != null)
        {
            IReadOnlyList<string> kinds = offer.Params(player);
            if (kinds.Count == 0)
                return null;
            param = kinds[rng.NextInt(kinds.Count)];
        }
        return new DraftStockSlot { Shelf = offer.Shelf, Offer = offer.Id, Param = param };
    }

    public static DraftPurchase PurchaseFor(Player player, DraftStockSlot slot) =>
        new(player, slot.Param, $"ap_draft_shop_{StateFor(player).Roll}_{slot.Offer}");

    /// <summary>What a debuff pays when it is taken for tokens.</summary>
    public static int Payout(ApDraftDebuff debuff) => debuff.Tier == DraftDebuffTier.Mild ? 3 : 6;

    /// <summary>The tokens a boon comes with when it is paid for with a harsher debuff than it has to be.</summary>
    public static int PriceBonus(DraftShelf shelf, ApDraftDebuff debuff) => (shelf, debuff.Tier) switch
    {
        (DraftShelf.Strong, DraftDebuffTier.Medium) => MediumPriceBonus,
        (DraftShelf.Top, DraftDebuffTier.Harsh) => HarshPriceBonus,
        _ => 0,
    };

    /// <summary>
    /// What a slot costs in tokens right now, or null when it costs a debuff instead. Strong and top
    /// boons cost tokens when there is no debuff left to ask for.
    /// </summary>
    public static int? TokenPrice(Player player, DraftStockSlot slot) => slot.Shelf switch
    {
        DraftShelf.Strong => DebuffPrices(player, slot).Count > 0 ? null : ExtraStrongTokens,
        DraftShelf.Top => DebuffPrices(player, slot).Count > 0 ? null : TopTokens,
        DraftShelf.Debuff => 0,
        _ => DraftOffers.Find(slot.Offer)?.TokenCost ?? 0,
    };

    /// <summary>The debuffs a slot can be paid with. Empty when it costs tokens.</summary>
    public static IReadOnlyList<ApDraftDebuff> DebuffPrices(Player player, DraftStockSlot slot)
    {
        DraftShopState state = StateFor(player);
        return slot.Shelf switch
        {
            DraftShelf.Strong when !state.StrongPricePaid => NotYetTaken(state.StrongPrices),
            DraftShelf.Top => NotYetTaken(state.TopPrices),
            _ => [],
        };

        List<ApDraftDebuff> NotYetTaken(List<string> debuffs) => debuffs
            .Select(DraftOffers.FindDebuff)
            .OfType<ApDraftDebuff>()
            .Where(debuff => player.GetRelicById(debuff.Id) == null)
            .ToList();
    }

    /// <summary>
    /// Buys a slot. <paramref name="debuffPaid"/> is the debuff the player picked for a boon that
    /// costs one. Returns false, with nothing spent, when the player backed out of the boon's own
    /// choice.
    /// </summary>
    public static async Task<bool> Buy(Player player, DraftStockSlot slot, ApDraftDebuff? debuffPaid)
    {
        if (slot.Sold)
            return false;

        if (slot.Shelf == DraftShelf.Debuff)
        {
            if (DraftOffers.FindDebuff(slot.Offer) is not { } debuff)
                return false;
            Modify(player, state => state.Earned += Payout(debuff));
            MarkSold();
            await RelicCmd.Obtain(debuff.ToMutable(), player);
            return true;
        }

        if (DraftOffers.Find(slot.Offer) is not { } offer)
            return false;
        int tokenCost = TokenPrice(player, slot) ?? 0;
        if (AvailableTokens(player) < tokenCost)
            return false;

        if (offer.IsRelic)
            await TakeDebuff();
        if (!await offer.Buy(PurchaseFor(player, slot)))
            return false;
        // Paid last, so backing out costs nothing and the debuff cannot spoil what it paid for.
        if (!offer.IsRelic)
            await TakeDebuff();

        Modify(player, state =>
        {
            int temporary = Math.Max(0, tokenCost - LastingTokens(state));
            state.Spent += tokenCost;
            state.TemporarySpent += temporary;
            state.Earned += debuffPaid == null ? 0 : PriceBonus(slot.Shelf, debuffPaid);
        });
        SettleTemporaryTokens();
        MarkSold();
        return true;

        Task TakeDebuff() => debuffPaid == null ? Task.CompletedTask : RelicCmd.Obtain(debuffPaid.ToMutable(), player);

        void MarkSold()
        {
            Modify(player, state =>
            {
                slot.Sold = true;
                if (slot.Shelf == DraftShelf.Strong)
                    state.StrongPricePaid = true;
            });
            LogUtility.Info(
                $"Draft shop: took {slot.Offer}{(debuffPaid == null ? "" : $" for {debuffPaid.Id.Entry}")}, "
                    + $"{AvailableTokens(player)} tokens left");
        }
    }
}
