namespace StS2AP.Models;

/// <summary>
/// Immutable AP reward-menu snapshot so every multiplayer replica builds the same ordered
/// native RewardsSet before MegaCrit synchronizes selections.
/// </summary>
public sealed class ApRewardMenuSpec
{
    public Guid RunId { get; set; }
    public Guid MenuId { get; set; } = Guid.NewGuid();
    public int ApSlotId { get; set; }
    public ulong OwnerNetId { get; set; }
    public ApMenuGoldSpec? Gold { get; set; }
    // Replicas need the owner's setting so every peer builds matching picker alternative indexes.
    public bool StrictCardRewards { get; set; }
    public List<ApMirroredRewardSpec> Rewards { get; set; } = new();
}

public sealed class ApMenuGoldSpec
{
    public int SourceAmount { get; set; }
    public int GrantedAmount { get; set; }
    public int RedeemedRawAfter { get; set; }
    public int GainCount { get; set; }

    public ApGoldClaim ToClaim() => new(SourceAmount, GrantedAmount, RedeemedRawAfter, GainCount);
}

/// <summary>
/// Owner-authored reward specification sent through RitsuLib Sidecar before a native reward
/// flow starts. Model payloads use MegaCrit save-schema JSON to preserve mutable state.
/// </summary>
public sealed class ApMirroredRewardSpec
{
    public int ApSlotId { get; set; }
    public int ReceivedItemIndex { get; set; }

    // Preserved across active-run rejoin; durable receipt identity remains GrantId.
    public ulong OwnerNetId { get; set; }

    public ApMirroredRewardKind Kind { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string FoundLocation { get; set; } = string.Empty;
    public string UnavailableReason { get; set; } = string.Empty;
    public bool IsRareCardReward { get; set; }
    public int? CardRewardActIndex { get; set; }
    // CONFIRM: future reroll support as I don't think driftwood works for AP card rewards
    public bool CardCanReroll { get; set; }

    // Once revealed, generation effects are fixed; later Egg relics only refresh upgrades.
    public bool CardHasBeenRevealed { get; set; }

    // Versioned contract distinguishing owner-final models from replica-native generation.
    public string MaterializationStrategyId { get; set; } = string.Empty;

    // CONFIRM: the datatype of serialized models, why string?
    public List<string> SerializedModels { get; set; } = new();

    public ApGrantId GrantId => new(ApSlotId, ReceivedItemIndex);
}
