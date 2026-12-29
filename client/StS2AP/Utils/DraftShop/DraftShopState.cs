using System.Text.Json.Serialization;

namespace StS2AP.Utils;

public enum DraftShelf
{
    Small,
    Medium,
    Strong,
    Top,
    Debuff,
    Large,
}

internal sealed record DraftRunRecord(int Floor = 0, int Elites = 0, int Bosses = 0, int TemporarySpent = 0)
{
    public const int FloorsPerToken = 15;
    public const int ElitesPerToken = 2;
    public const int MaxTokens = 8;

    [JsonIgnore]
    public int EarnedTokens => Math.Min(MaxTokens, Floor / FloorsPerToken + Elites / ElitesPerToken + Bosses);
}

public sealed class DraftStockSlot
{
    public DraftShelf Shelf { get; set; }
    public string Offer { get; set; } = "";
    public string? Param { get; set; }
    public bool Sold { get; set; }
}

/// <summary>
/// Stored in the run save so quitting between Neow and the first room restores tokens, stock and
/// deck together.
/// </summary>
public sealed class DraftShopState
{
    public int Roll { get; set; }
    public int TokensFromDebuffs { get; set; }
    public int Spent { get; set; }
    public int TemporarySpent { get; set; }
    public List<DraftStockSlot> Stock { get; set; } = [];
    public List<string> StrongPrices { get; set; } = [];
    public List<string> TopPrices { get; set; } = [];
    public bool StrongPricePaid { get; set; }
}
