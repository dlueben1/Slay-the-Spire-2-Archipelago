using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Random;

namespace StS2AP.Utils;

/// <summary>What an offer needs to describe itself or take effect.</summary>
/// <param name="Param">The kind that was rolled, for an offer that has one.</param>
/// <param name="Seed">Names this offer's own random stream, so its results repeat after a reload.</param>
internal sealed record DraftPurchase(Player Player, string? Param, string Seed)
{
    public Rng Rng() => new(Player.RunState.Rng.Seed, Seed);
}

/// <summary>How an offer looks on the merchant's rug and in its tooltip.</summary>
/// <param name="Description">Formatted text, which may use the game's tags such as [gold].</param>
/// <param name="ExtraTips">Tooltips shown under the offer's own, such as an enchantment's.</param>
internal sealed record DraftOfferText(
    LocString Title,
    string Description,
    Texture2D? Icon,
    Color? IconTint = null,
    IReadOnlyList<IHoverTip>? ExtraTips = null);

/// <summary>One kind of boon the draft shop can sell.</summary>
internal sealed record DraftOffer(string Id, DraftShelf Shelf, int TokenCost = 0)
{
    /// <summary>Whether the offer would do anything for this player's run.</summary>
    public Func<Player, bool> IsUseful { get; init; } = _ => true;

    /// <summary>The kinds this offer can come in, or null for an offer with only one.</summary>
    public Func<Player, IReadOnlyList<string>>? Params { get; init; }

    public required Func<DraftPurchase, DraftOfferText> Describe { get; init; }

    /// <summary>Applies the boon. Returns false when the player backed out and nothing happened.</summary>
    public required Func<DraftPurchase, Task<bool>> Buy { get; init; }

    /// <summary>
    /// Whether the boon is a relic. Its price is then paid first: relics act in the order they were
    /// obtained, and a free card must win over Full Price.
    /// </summary>
    public bool IsRelic { get; init; }

    /// <summary>Whether the offer is pictured by relic art, which fills its frame more than the other icons.</summary>
    public bool HasRelicArt { get; init; }
}
