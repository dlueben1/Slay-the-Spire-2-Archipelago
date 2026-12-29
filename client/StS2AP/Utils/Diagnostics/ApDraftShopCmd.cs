using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Random;
using StS2AP.UI;

namespace StS2AP.Utils.Diagnostics;

/// <summary>Dev-console command for trying out the draft shop: open it anywhere and choose its stock.</summary>
public sealed class ApDraftShopCmd : AbstractConsoleCmd
{
    private static readonly string[] Actions = ["open", "tokens", "reroll", "stock", "list"];

    public override string CmdName => "ap_draft";

    public override string Args => "<open | tokens <count> | reroll | stock <offer...> | list>";

    public override string Description =>
        "Tests the draft shop: open it, set tokens, reroll it, put chosen offers in it, or list every offer.";

    public override bool IsNetworked => false;

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        if (DraftShop.CurrentPlayer is not { } player)
            return new CmdResult(false, "Start a singleplayer Archipelago run first.");
        switch (args.FirstOrDefault()?.ToLowerInvariant())
        {
            case "open":
                if (CombatManager.Instance.IsInProgress)
                    return new CmdResult(false, "The draft shop cannot open during combat.");
                TaskHelper.RunSafely(ApDraftShopScreen.Open(player));
                return new CmdResult(true, "Opened the draft shop.");
            case "tokens":
                if (args.Length < 2 || !int.TryParse(args[1], out int tokens) || tokens < 0)
                    return new CmdResult(false, $"Usage: {CmdName} tokens <count>");
                DraftShop.Modify(player, state => state.TokensFromDebuffs += tokens - DraftShop.AvailableTokens(player));
                ApDraftShopScreen.RefreshIfOpen();
                return new CmdResult(true, $"The draft shop now has {tokens} tokens to spend.");
            case "reroll":
                DraftShop.Reroll(player);
                ApDraftShopScreen.RefreshIfOpen();
                return new CmdResult(true, "Rerolled the draft shop.");
            case "stock":
                return Stock(player, args[1..]);
            case "list":
                return new CmdResult(true, ListOffers());
            default:
                return new CmdResult(false, $"Usage: {CmdName} {Args}");
        }
    }

    public override CompletionResult GetArgumentCompletions(Player? player, string[] args)
    {
        if (args.Length <= 1)
            return CompleteArgument(Actions, Array.Empty<string>(), args.FirstOrDefault() ?? "");
        return args[0].Equals("stock", StringComparison.OrdinalIgnoreCase)
            ? CompleteArgument(AllIds(), args[..^1], args[^1])
            : base.GetArgumentCompletions(player, args);
    }

    /// <summary>Replaces each named offer's shelf with the named offers, and leaves the other shelves alone.</summary>
    private CmdResult Stock(Player player, string[] ids)
    {
        if (ids.Length == 0)
            return new CmdResult(false, $"Usage: {CmdName} stock <offer...>. See '{CmdName} list'.");
        var slots = new List<DraftStockSlot>();
        foreach (string id in ids)
        {
            if (DraftOffers.Find(id.ToLowerInvariant()) is { } offer)
            {
                if (DraftShop.TryStock(offer, player, Rng.Chaotic) is not { } slot)
                    return new CmdResult(false, $"'{id}' has nothing to offer this character's deck.");
                slots.Add(slot);
            }
            else if (DraftOffers.FindDebuff(id) is { } debuff)
            {
                slots.Add(new DraftStockSlot { Shelf = DraftShelf.Debuff, Offer = debuff.Id.Entry });
            }
            else
            {
                return new CmdResult(false, $"Unknown offer '{id}'. See '{CmdName} list'.");
            }
        }
        DraftShop.Modify(player, state =>
        {
            var shelves = slots.Select(slot => slot.Shelf).ToHashSet();
            state.Stock = state.Stock.Where(slot => !shelves.Contains(slot.Shelf)).Concat(slots)
                .OrderBy(slot => slot.Shelf).ToList();
        });
        ApDraftShopScreen.RefreshIfOpen();
        return new CmdResult(true, $"Stocked {string.Join(", ", ids)}.");
    }

    private static IEnumerable<string> AllIds() =>
        DraftOffers.All.Select(offer => offer.Id).Concat(DraftOffers.AllDebuffs.Select(debuff => debuff().Id.Entry));

    private static string ListOffers() => string.Join("\n",
        DraftOffers.All.GroupBy(offer => offer.Shelf)
            .Select(shelf => $"{shelf.Key}: {string.Join(", ", shelf.Select(offer => offer.Id))}")
            .Concat(DraftOffers.AllDebuffs.Select(debuff => debuff()).GroupBy(debuff => debuff.Tier)
                .Select(tier => $"{tier.Key} debuffs: {string.Join(", ", tier.Select(debuff => debuff.Id.Entry))}")));
}
