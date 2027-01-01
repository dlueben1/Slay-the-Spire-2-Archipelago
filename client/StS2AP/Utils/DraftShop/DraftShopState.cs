namespace StS2AP.Utils;

/// <summary>The part of the draft shop an offer is sold in, which also decides how it is paid for.</summary>
public enum DraftShelf
{
    /// <summary>Cheap one-time offers, for tokens.</summary>
    Small,

    /// <summary>Better one-time offers, for tokens.</summary>
    Medium,

    /// <summary>The first costs a curse or a debuff, any after that cost tokens.</summary>
    Strong,

    /// <summary>One offer that costs a medium or a harsh debuff.</summary>
    Top,

    /// <summary>A debuff that pays tokens.</summary>
    Debuff,

    /// <summary>The dearest offers for tokens, sold only on the second rug.</summary>
    Large,
}

/// <summary>One thing on sale. Its price and effect come from the offer it names.</summary>
public sealed class DraftStockSlot
{
    public DraftShelf Shelf { get; set; }

    /// <summary>A <see cref="DraftOffer"/> ID, or a debuff relic's ID on the debuff shelf.</summary>
    public string Offer { get; set; } = "";

    /// <summary>What was rolled for an offer that comes in several kinds, such as which enchantment.</summary>
    public string? Param { get; set; }

    public bool Sold { get; set; }
}

/// <summary>
/// The draft shop of one run, stored in the run save. The game saves when Neow finishes and again on
/// the next room, so quitting in between brings back the tokens, the stock and the deck together.
/// </summary>
public sealed class DraftShopState
{
    /// <summary>Which roll of the stock this is. Only the test command goes past the first.</summary>
    public int Roll { get; set; }

    /// <summary>Tokens gained in the shop itself, by taking debuffs.</summary>
    public int TokensFromDebuffs { get; set; }

    public int Spent { get; set; }

    /// <summary>How many of the spent tokens were temporary ones, which no later run gets back.</summary>
    public int TemporarySpent { get; set; }

    public List<DraftStockSlot> Stock { get; set; } = [];

    /// <summary>The debuffs the first strong boon can be paid with, by relic ID.</summary>
    public List<string> StrongPrices { get; set; } = [];

    /// <summary>The debuffs the top boon can be paid with, by relic ID.</summary>
    public List<string> TopPrices { get; set; } = [];

    /// <summary>Whether the first strong boon was bought, so the next one costs tokens.</summary>
    public bool StrongPricePaid { get; set; }
}
