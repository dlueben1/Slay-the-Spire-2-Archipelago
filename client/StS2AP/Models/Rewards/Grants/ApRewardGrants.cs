namespace StS2AP.Models;

/// <summary>Slot-qualified receipt identity; received item indexes are only unique within an AP slot.</summary>
public readonly record struct ApGrantId(int ApSlotId, int ReceivedItemIndex)
{
    public override string ToString() => $"{ApSlotId}:{ReceivedItemIndex}";
}

/// <summary>Raw AP gold and the post-Poverty amount to grant.</summary>
public readonly record struct ArchipelagoGoldOffer(int SourceAmount, int GrantedAmount);

/// <summary>
/// Aggregate gold claim for one AP reward-menu row. Raw amounts advance in host-carried AP
/// progress while only <see cref="GrantedAmount"/> goes through MegaCrit's synchronizer;
/// <see cref="GainCount"/> fires "after gaining gold" hooks once per discrete gold item.
/// </summary>
public sealed record ApGoldClaim(
    int SourceAmount,
    int GrantedAmount,
    int RedeemedRawAfter,
    int GainCount = 0);
