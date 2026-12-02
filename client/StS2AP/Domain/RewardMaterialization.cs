namespace StS2AP.Domain;

/// <summary>
/// OwnerFinal shares owner-generated models; ReplicatedCard runs native generation hooks on every
/// replica and verifies matching choices. The wire carries <c>StrategyId</c>, never the enum number.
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
        /// <summary>Reads a received strategy ID exactly. Unknown IDs, including null, give null.</summary>
        public static RewardMaterialization? FromStrategyId(string? strategyId) => strategyId switch
        {
            ReplicatedCardId => RewardMaterialization.ReplicatedCard,
            OwnerFinalId => RewardMaterialization.OwnerFinal,
            _ => null,
        };
    }
}
