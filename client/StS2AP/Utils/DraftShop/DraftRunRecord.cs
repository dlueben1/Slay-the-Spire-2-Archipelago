using System.Text.Json.Serialization;

namespace StS2AP.Utils;

/// <summary>
/// What a slot remembers about one run: how far it got, which decides the draft tokens it earns for
/// the next run, and the temporary tokens it spent.
/// </summary>
internal sealed record DraftRunRecord(int Floor = 0, int Elites = 0, int Bosses = 0, int TemporarySpent = 0)
{
    public const int FloorsPerToken = 15;
    public const int ElitesPerToken = 2;
    public const int MaxTokens = 8;

    [JsonIgnore]
    public int EarnedTokens => Math.Min(MaxTokens, Floor / FloorsPerToken + Elites / ElitesPerToken + Bosses);
}
