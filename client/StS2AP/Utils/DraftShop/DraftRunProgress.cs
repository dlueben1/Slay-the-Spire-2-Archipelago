namespace StS2AP.Utils;

/// <summary>How far a run got, which decides the draft tokens it earns for the next run.</summary>
internal sealed record DraftRunProgress(int Floor, int Elites, int Bosses)
{
    public const int FloorsPerToken = 15;
    public const int ElitesPerToken = 2;
    public const int MaxTokens = 8;

    [Newtonsoft.Json.JsonIgnore]
    public int Tokens => Math.Min(MaxTokens, Floor / FloorsPerToken + Elites / ElitesPerToken + Bosses);

    /// <summary>The best of both, so reloading a checkpoint never takes progress away.</summary>
    public DraftRunProgress Best(DraftRunProgress? other) => other == null
        ? this
        : new(Math.Max(Floor, other.Floor), Math.Max(Elites, other.Elites), Math.Max(Bosses, other.Bosses));
}
