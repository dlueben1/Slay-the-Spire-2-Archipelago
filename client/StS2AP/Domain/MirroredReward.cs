using System.Text.Json;
using StS2AP.Models;
using StS2AP.Persistence;

namespace StS2AP.Domain;

/// <summary>Native mirrored reward shapes currently supported by the AP reward menu.
/// CONFIRM: Gold is handled separately I think
/// The numbers are multiplayer and save wire values and must not change.
/// </summary>
public enum ApMirroredRewardKind
{
    Card = 0,
    Relic = 1,
    Potion = 2,
    Ancient = 3,
    Unavailable = 4,
    Bonus = 5,
}

/// <summary>
/// The odds a card reward uses: rare, a stable act's odds, or, for a regular reward with no
/// stable act mapping, the current act's odds.
/// </summary>
public sealed record CardRecipe
{
    private CardRecipe(bool isRareReward, int? actIndex)
    {
        IsRareReward = isRareReward;
        ActIndex = actIndex;
    }

    public bool IsRareReward { get; }

    /// <summary>The mapped act, or null for rare rewards and current-act fallbacks.</summary>
    public int? ActIndex { get; }

    /// <summary>A rare reward has no act; a regular reward has a non-negative act or none.</summary>
    internal static CardRecipe? FromWire(bool isRare, int? actIndex) => (isRare, actIndex) switch
    {
        (true, null) => new CardRecipe(true, null),
        (false, >= 0) => new CardRecipe(false, actIndex),
        (false, null) => new CardRecipe(false, null),
        _ => null,
    };
}

/// <summary>Native card wrappers retain this value and replace it only on an explicit reveal transition.</summary>
public sealed class CardRewardConfiguration
{
    private CardRewardConfiguration(CardRecipe recipe, bool hasBeenRevealed, bool canReroll, RewardMaterialization policy)
    {
        Recipe = recipe;
        HasBeenRevealed = hasBeenRevealed;
        CanReroll = canReroll;
        Policy = policy;
    }

    public CardRecipe Recipe { get; }

    public bool HasBeenRevealed { get; }

    public bool CanReroll { get; }

    public RewardMaterialization Policy { get; }

    /// <summary>Reads a card reward's configuration from its wire spec, ignoring its models.</summary>
    public static CardRewardConfiguration Decode(ApMirroredRewardSpec spec)
    {
        string receipt = spec.GrantId.ToString();
        CardRecipe recipe = CardRecipe.FromWire(spec.IsRareCardReward, spec.CardRewardActIndex)
            ?? throw RewardDecode.Invalid(receipt, "had an invalid card recipe.");
        RewardMaterialization policy = RewardMaterialization.FromStrategyId(spec.MaterializationStrategyId)
            ?? throw RewardDecode.UnknownStrategy(receipt);
        if (policy != RewardMaterialization.ReplicatedCard)
            throw RewardDecode.Invalid(receipt, "had an unsupported card materialization strategy.");
        return new CardRewardConfiguration(recipe, spec.CardHasBeenRevealed, spec.CardCanReroll, policy);
    }
}

/// <summary>Receipt scope and presentation only. Network authentication stays in the caller.</summary>
public sealed class RewardOrigin(
    int apSlotId, int receivedItemIndex, ulong ownerNetId, string itemName, string senderName, string foundLocation)
{
    public int ApSlotId { get; } = apSlotId;

    public int ReceivedItemIndex { get; } = receivedItemIndex;

    public ulong OwnerNetId { get; } = ownerNetId;

    public string ItemName { get; } = itemName;

    public string SenderName { get; } = senderName;

    public string FoundLocation { get; } = foundLocation;

    public string ReceiptIdentity => $"{ApSlotId}:{ReceivedItemIndex}";

    public static RewardOrigin From(ApMirroredRewardSpec spec) => new(
        spec.ApSlotId, spec.ReceivedItemIndex, spec.OwnerNetId, spec.ItemName, spec.SenderName, spec.FoundLocation);
}

public sealed class CardRewardData
{
    internal CardRewardData(CardRewardConfiguration configuration, IReadOnlyList<string> models)
    {
        Configuration = configuration;
        Models = models;
    }

    public CardRewardConfiguration Configuration { get; }

    public IReadOnlyList<string> Models { get; }

    /// <summary>Only menu entries may defer generation. Saved assignments always contain final cards.</summary>
    public bool IsDeferred => Models.Count == 0;
}

public sealed class PotionRewardData
{
    internal PotionRewardData(RewardMaterialization policy, string model)
    {
        Policy = policy;
        Model = model;
    }

    public RewardMaterialization Policy { get; }

    public string Model { get; }
}

/// <summary>The kind of completed reward and the data needed to build it.</summary>
public union MirroredRewardShape(
    CardRewardData,
    PotionRewardData,
    MirroredRewardShape.Relic,
    MirroredRewardShape.Bonus,
    MirroredRewardShape.AncientChoice,
    MirroredRewardShape.Unavailable)
{
    public sealed record Relic(string Model);

    public sealed record Bonus(string Model);

    public sealed record AncientChoice(IReadOnlyList<string> Models);

    public sealed record Unavailable(string Reason);
}

internal static class RewardDecode
{
    public static InvalidOperationException Invalid(string receipt, string reason, Exception? inner = null) =>
        new($"AP reward {receipt} {reason}", inner);

    public static InvalidOperationException UnknownStrategy(string receipt) =>
        new($"AP reward {receipt} used an unknown materialization strategy.");

    public static IReadOnlyList<string> Freeze(IEnumerable<string> items) => Array.AsReadOnly(items.ToArray());
}

/// <summary>
/// Completed reward snapshot decoded from a wire spec. All collections are copied; no spec or
/// engine object is retained. Decoding throws <see cref="InvalidOperationException"/> naming the
/// receipt when the spec breaks the contract.
/// </summary>
public sealed class MirroredReward
{
    private MirroredReward(RewardOrigin origin, MirroredRewardShape shape)
    {
        Origin = origin;
        Shape = shape;
    }

    public RewardOrigin Origin { get; }

    public MirroredRewardShape Shape { get; }

    public bool IsRelic => Shape is MirroredRewardShape.Relic;

    public static MirroredReward Decode(ApMirroredRewardSpec spec, int ancientChoiceCount)
    {
        string[] models = ValidatedModels(spec);
        string receipt = spec.GrantId.ToString();
        return new MirroredReward(RewardOrigin.From(spec), DecodeShape(spec, models, receipt, ancientChoiceCount));
    }

    /// <summary>Restores a saved card assignment, which always holds final cards.</summary>
    public static (RewardOrigin Origin, CardRewardData Card) DecodeSavedCardAssignment(
        int itemIndex, ApCardAssignmentState assignment, ulong ownerNetId)
    {
        var spec = new ApMirroredRewardSpec
        {
            ReceivedItemIndex = itemIndex,
            OwnerNetId = ownerNetId,
            Kind = ApMirroredRewardKind.Card,
            IsRareCardReward = assignment.IsRare,
            CardRewardActIndex = assignment.RewardActIndex,
            CardHasBeenRevealed = assignment.HasBeenRevealed,
            CardCanReroll = assignment.CanReroll,
            MaterializationStrategyId = assignment.MaterializationStrategyId,
            SerializedModels = assignment.SerializedCards,
        };
        string[] models = ValidatedModels(spec);
        return (RewardOrigin.From(spec), DecodeCard(spec, models, spec.GrantId.ToString(), allowDeferred: false));
    }

    /// <summary>
    /// Checks the receipt identity and that every model is a serialized object. These are MegaCrit
    /// save-schema strings; their exact text is kept for hashing and replica comparisons.
    /// </summary>
    private static string[] ValidatedModels(ApMirroredRewardSpec? spec)
    {
        if (spec == null)
            throw new InvalidOperationException("Invalid AP reward-menu entry.");
        string receipt = spec.GrantId.ToString();
        if (spec.SerializedModels == null)
            throw RewardDecode.Invalid(receipt, "had missing serialized models.");
        foreach (string json in spec.SerializedModels)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new JsonException("Expected a serialized model object.");
            }
            catch (Exception ex) when (ex is JsonException or ArgumentNullException)
            {
                throw RewardDecode.Invalid(receipt, "had invalid model JSON.", ex);
            }
        }
        if (spec.ReceivedItemIndex < 0 || spec.ApSlotId < 0)
            throw RewardDecode.Invalid(receipt, "had an invalid receipt identity.");
        return spec.SerializedModels.ToArray();
    }

    private static CardRewardData DecodeCard(ApMirroredRewardSpec spec, string[] models, string receipt, bool allowDeferred)
    {
        // Native hooks can change option count; do not hardcode three cards.
        bool deferred = models.Length == 0;
        bool replicated = spec.MaterializationStrategyId == RewardMaterializationExtensions.ReplicatedCardId;
        if (deferred && !(allowDeferred && !spec.CardHasBeenRevealed && !spec.CardCanReroll && replicated))
            throw RewardDecode.Invalid(receipt, "had invalid deferred card choices.");
        if (!deferred && replicated && !spec.CardHasBeenRevealed)
            throw RewardDecode.Invalid(receipt, "had unrevealed replicated final cards.");
        return new CardRewardData(CardRewardConfiguration.Decode(spec), RewardDecode.Freeze(models));
    }

    private static MirroredRewardShape DecodeShape(
        ApMirroredRewardSpec spec, string[] models, string receipt, int ancientChoiceCount)
    {
        switch (spec.Kind)
        {
            case ApMirroredRewardKind.Card:
                return DecodeCard(spec, models, receipt, allowDeferred: true);

            case ApMirroredRewardKind.Potion:
                if (models.Length != 1 || spec.MaterializationStrategyId == RewardMaterializationExtensions.ReplicatedCardId)
                    throw RewardDecode.Invalid(receipt, "had an invalid potion assignment.");
                RewardMaterialization policy = RewardMaterialization.FromStrategyId(spec.MaterializationStrategyId)
                    ?? throw RewardDecode.UnknownStrategy(receipt);
                return new PotionRewardData(policy, models[0]);

            case ApMirroredRewardKind.Relic:
                return models.Length == 1
                    ? new MirroredRewardShape.Relic(models[0])
                    : throw RewardDecode.Invalid(receipt, "had an invalid Relic assignment.");

            case ApMirroredRewardKind.Bonus:
                return models.Length == 1
                    ? new MirroredRewardShape.Bonus(models[0])
                    : throw RewardDecode.Invalid(receipt, "had an invalid Bonus assignment.");

            case ApMirroredRewardKind.Ancient:
                return ancientChoiceCount > 0 && models.Length == ancientChoiceCount
                    ? new MirroredRewardShape.AncientChoice(RewardDecode.Freeze(models))
                    : throw RewardDecode.Invalid(receipt, "had an invalid Ancient assignment.");

            case ApMirroredRewardKind.Unavailable:
                return models.Length == 0 && !string.IsNullOrWhiteSpace(spec.UnavailableReason)
                    ? new MirroredRewardShape.Unavailable(spec.UnavailableReason)
                    : throw RewardDecode.Invalid(receipt, "had an invalid Unavailable assignment.");

            default:
                throw RewardDecode.Invalid(receipt, $"had an invalid Unknown({(int)spec.Kind}) assignment.");
        }
    }
}
