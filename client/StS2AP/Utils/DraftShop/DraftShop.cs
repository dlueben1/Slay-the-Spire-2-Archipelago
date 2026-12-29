using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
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
/// Start-of-run draft shop opened between Neow and the first room in singleplayer runs when the
/// Draft Shop option is enabled.
/// </summary>
internal static class DraftShop
{
    public const int ExtraStrongTokens = 5;

    // Fallback price when Run Modifiers already account for every debuff the top boon could ask for.
    private const int TopTokens = 8;

    public const int FirstRugOffers = 2;

    private const int SmallOffers = 6;
    private const int MediumOffers = 4;
    private const int LargeOffers = 2;
    private const int StrongOffers = 2;
    private const int MediumPriceBonus = 3;
    private const int HarshPriceBonus = 5;
    private const int TopMediumPrices = 2;

    private static RunSavedData<DraftShopState> s_data = null!;

    public static void Initialize() =>
        s_data = RitsuLibFramework.GetRunSavedDataStore(ModEntry.ModId).Register(
            key: "ap_draft_shop",
            defaultFactory: () => new DraftShopState(),
            options: new RunSavedDataOptions { SchemaVersion = 1 });

    public static Player? CurrentPlayer =>
        !MultiplayerSupport.IsMultiplayerScope
        && ApSingleplayerSaves.IsHandlingSingleplayerRun
        && ArchipelagoClient.Settings != null
        && RunManager.Instance.DebugOnlyGetState() is { } run
            ? LocalContext.GetMe(run)
            : null;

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

    // Recomputed dynamically so token items received while the shop is open are spendable immediately.
    public static int AvailableTokens(Player player) => LastingTokens(StateFor(player)) + TemporaryTokens(player);

    // Temporary tokens are spent last so unspent ones carry over to future runs.
    public static int TemporaryTokens(Player player) =>
        Math.Max(0, DraftTokens.TemporaryForCurrentRun - StateFor(player).TemporarySpent);

    private static int LastingTokens(DraftShopState state) =>
        (DraftTokens.LastTokenEarningRun?.EarnedTokens ?? 0)
        + DraftTokens.Permanent
        + state.TokensFromDebuffs
        - (state.Spent - state.TemporarySpent);

    /// <summary>Syncs the slot's spent temporary token count with the current run's saved state.</summary>
    public static void SettleTemporaryTokens()
    {
        if (CurrentPlayer is { } player && s_data.TryGet((RunState)player.RunState, out DraftShopState state))
            DraftTokens.RecordSpent(state.TemporarySpent);
    }

    public static void Modify(Player player, Action<DraftShopState> change)
    {
        StateFor(player);
        s_data.Modify((RunState)player.RunState, change);
    }

    public static void Reroll(Player player) => Modify(player, state =>
    {
        state.Roll++;
        state.StrongPricePaid = false;
        FillStock(state, player);
    });

    internal static async Task AddRandomCurseToDeck(Player player, Rng rng, RelicModel? sourceRelic = null)
    {
        IEnumerable<CardModel> curses = ModelDb.CardPool<CurseCardPool>()
            .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
            .Where(card => card.CanBeGeneratedByModifiers);
        if (rng.NextItem(curses) is not { } curse)
            return;
        sourceRelic?.Flash();
        CardCmd.PreviewCardPileAdd(
            await CardPileCmd.Add(player.RunState.CreateCard(curse, player), PileType.Deck));
    }

    private static void FillStock(DraftShopState state, Player player)
    {
        // Dedicated RNG stream so stocking the shop never shifts the run's other rolls.
        var rng = new Rng(player.RunState.Rng.Seed, $"ap_draft_shop_{state.Roll}");
        state.Stock =
        [
            .. PickOffers(DraftShelf.Small, SmallOffers),
            .. PickOffers(DraftShelf.Medium, MediumOffers),
            .. PickOffers(DraftShelf.Strong, StrongOffers),
            .. PickOffers(DraftShelf.Top, 1),
            .. PickOffers(DraftShelf.Large, LargeOffers),
        ];

        List<string> mild = DraftOffers.AvailableDebuffs(player, DraftDebuffTier.Mild)
            .ToList().UnstableShuffle(rng).Select(debuff => debuff.Id.Entry).ToList();
        List<string> medium = DraftOffers.AvailableDebuffs(player, DraftDebuffTier.Medium)
            .ToList().UnstableShuffle(rng).Select(debuff => debuff.Id.Entry).ToList();
        List<string> curse = DraftOffers.AvailableDebuffs(player, DraftDebuffTier.Curse)
            .ToList().UnstableShuffle(rng).Select(debuff => debuff.Id.Entry).ToList();
        List<string> harsh = DraftOffers.AvailableDebuffs(player, DraftDebuffTier.Harsh)
            .ToList().UnstableShuffle(rng).Select(debuff => debuff.Id.Entry).ToList();

        foreach (string debuff in mild.Take(1).Concat(medium.Take(1)))
            state.Stock.Add(new DraftStockSlot { Shelf = DraftShelf.Debuff, Offer = debuff });

        // Partition mild/medium slices so the same debuff is never offered both for tokens and as a price.
        state.StrongPrices = [.. curse, .. mild.Skip(1).Take(1), .. medium.Skip(1).Take(1)];
        state.TopPrices = [.. medium.Skip(2).Take(TopMediumPrices), .. harsh.Take(1)];

        LogUtility.Info(
            $"Draft shop stock (roll {state.Roll}): "
                + string.Join(", ", state.Stock.Select(slot => slot.Param == null ? slot.Offer : $"{slot.Offer} ({slot.Param})"))
                + $"; strong boons cost one of {string.Join(", ", state.StrongPrices)}"
                + $"; the top boon costs {(state.TopPrices.Count == 0 ? $"{TopTokens} tokens" : "one of " + string.Join(", ", state.TopPrices))}");

        List<DraftStockSlot> PickOffers(DraftShelf shelf, int count)
        {
            var slots = new List<DraftStockSlot>();
            List<DraftOffer> candidates = DraftOffers.All
                .Where(offer => offer.Shelf == shelf && offer.IsUseful(player))
                .ToList()
                .UnstableShuffle(rng);
            foreach (DraftOffer offer in candidates)
            {
                if (slots.Count == count)
                    break;
                if (TryStock(offer, player, rng) is { } slot)
                    slots.Add(slot);
            }
            return slots;
        }
    }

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

    public static int Payout(ApDraftDebuff debuff) => debuff.Tier == DraftDebuffTier.Mild ? 3 : 6;

    public static int PriceBonus(DraftShelf shelf, ApDraftDebuff debuff) => (shelf, debuff.Tier) switch
    {
        (DraftShelf.Strong, DraftDebuffTier.Medium) => MediumPriceBonus,
        (DraftShelf.Top, DraftDebuffTier.Harsh) => HarshPriceBonus,
        _ => 0,
    };

    /// <summary>Token price of <paramref name="slot"/>, or null when it is paid with a debuff choice.</summary>
    public static int? TokenPrice(Player player, DraftStockSlot slot) => slot.Shelf switch
    {
        DraftShelf.Strong => DebuffPrices(player, slot).Count > 0 ? null : ExtraStrongTokens,
        DraftShelf.Top => DebuffPrices(player, slot).Count > 0 ? null : TopTokens,
        DraftShelf.Debuff => 0,
        _ => DraftOffers.Find(slot.Offer)?.TokenCost ?? 0,
    };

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

    public static async Task<bool> Buy(Player player, DraftStockSlot slot, ApDraftDebuff? debuffPaid)
    {
        if (slot.Sold)
            return false;

        if (slot.Shelf == DraftShelf.Debuff)
        {
            if (DraftOffers.FindDebuff(slot.Offer) is not { } debuff)
                return false;
            Modify(player, state => state.TokensFromDebuffs += Payout(debuff));
            MarkSold();
            await RelicCmd.Obtain(debuff.ToMutable(), player);
            return true;
        }

        if (DraftOffers.Find(slot.Offer) is not { } offer)
            return false;
        int tokenCost = TokenPrice(player, slot) ?? 0;
        if (AvailableTokens(player) < tokenCost)
            return false;

        if (offer.IsRelic && debuffPaid != null)
            await RelicCmd.Obtain(debuffPaid.ToMutable(), player);
        if (!await offer.Buy(PurchaseFor(player, slot)))
            return false;
        // Choice offers obtain their debuff after resolving so backing out costs nothing.
        if (!offer.IsRelic && debuffPaid != null)
            await RelicCmd.Obtain(debuffPaid.ToMutable(), player);

        Modify(player, state =>
        {
            int temporary = Math.Max(0, tokenCost - LastingTokens(state));
            state.Spent += tokenCost;
            state.TemporarySpent += temporary;
            state.TokensFromDebuffs += debuffPaid == null ? 0 : PriceBonus(slot.Shelf, debuffPaid);
        });
        SettleTemporaryTokens();
        MarkSold();
        return true;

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
