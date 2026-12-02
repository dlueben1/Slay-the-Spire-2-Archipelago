namespace StS2AP.Domain;

/// <summary>Unknown provenance for a completed card or potion assignment.</summary>
public sealed record UnknownMaterializationStrategy(string? WireId);

/// <summary>
/// OwnerFinal shares owner-generated models; ReplicatedCard runs native generation hooks on every
/// replica and verifies matching choices. Values come from <c>Decode</c>; the wire carries
/// <c>StrategyId</c>, never the enum number.
/// </summary>
public enum RewardMaterialization
{
    OwnerFinal = 1,
    ReplicatedCard = 2,
}

public static class RewardMaterializationExtensions
{
    // Multiplayer and save contract: these strings must not change.
    internal const string ReplicatedCardId = "ap_rng_replicated_card_v1";
    internal const string OwnerFinalId = "ap_rng_owner_final_v1";

    extension(RewardMaterialization policy)
    {
        public string StrategyId => policy switch
        {
            RewardMaterialization.ReplicatedCard => ReplicatedCardId,
            RewardMaterialization.OwnerFinal => OwnerFinalId,
            _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown materialization strategy."),
        };
    }

    extension(RewardMaterialization)
    {
        /// <summary>Checks the received provenance. Unknown IDs (including null) are errors.</summary>
        public static Result<RewardMaterialization, UnknownMaterializationStrategy> Decode(string? strategyId) =>
            strategyId switch
            {
                ReplicatedCardId => new Ok<RewardMaterialization>(RewardMaterialization.ReplicatedCard),
                OwnerFinalId => new Ok<RewardMaterialization>(RewardMaterialization.OwnerFinal),
                _ => new Error<UnknownMaterializationStrategy>(new UnknownMaterializationStrategy(strategyId)),
            };
    }
}
