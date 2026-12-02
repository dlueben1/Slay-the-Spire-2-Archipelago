namespace StS2AP.Domain;

/// <summary>A reward that breaks the structural contract.</summary>
public sealed record InvalidReward(string Reason);

/// <summary>Structural contract failures. Native model JSON is interpreted by the C# codec.</summary>
public union RewardDecodeError(InvalidReward, UnknownMaterializationStrategy);

/// <summary>A rare card reward.</summary>
public sealed record RareCardRecipe;

/// <summary>A regular card reward using a stable act's odds.</summary>
public sealed record ActCardRecipe
{
    internal ActCardRecipe(int act) => Act = act;

    public int Act { get; }
}

/// <summary>Fallback for a regular AP card reward that cannot be mapped to a stable act.</summary>
public sealed record CurrentActCardRecipe;

/// <summary>Regular rewards may deliberately use current-act odds when no stable act mapping exists.</summary>
public union CardRecipe(RareCardRecipe, ActCardRecipe, CurrentActCardRecipe)
{
    public bool IsRareReward => this is RareCardRecipe;

    public int? ActIndex => this is ActCardRecipe mapped ? mapped.Act : null;

    public static Result<CardRecipe, RewardDecodeError> Decode(bool isRare, int? actIndex) => (isRare, actIndex) switch
    {
        (true, null) => new Ok<CardRecipe>(new RareCardRecipe()),
        (false, int act) when act >= 0 => new Ok<CardRecipe>(new ActCardRecipe(act)),
        (false, null) => new Ok<CardRecipe>(new CurrentActCardRecipe()),
        _ => RewardDecode.Invalid("had an invalid card recipe."),
    };
}

public enum CardRevealState
{
    Unrevealed,
    Revealed,
}

internal static class RewardDecode
{
    public static IReadOnlyList<T> Freeze<T>(IEnumerable<T> items) => Array.AsReadOnly(items.ToArray());

    public static Error<RewardDecodeError> Invalid(string reason) => new(new InvalidReward(reason));
}

/// <summary>Native card wrappers retain this value and replace it only on an explicit reveal transition.</summary>
public sealed class CardRewardConfiguration
{
    private CardRewardConfiguration(CardRecipe recipe, CardRevealState reveal, bool canReroll, RewardMaterialization policy)
    {
        Recipe = recipe;
        Reveal = reveal;
        CanReroll = canReroll;
        Policy = policy;
    }

    public CardRecipe Recipe { get; }

    public CardRevealState Reveal { get; }

    public bool HasBeenRevealed => Reveal == CardRevealState.Revealed;

    public bool CanReroll { get; }

    public RewardMaterialization Policy { get; }

    public static Result<CardRewardConfiguration, RewardDecodeError> Decode(
        bool isRare, int? actIndex, bool revealed, bool canReroll, string? strategy)
    {
        var recipe = CardRecipe.Decode(isRare, actIndex);
        if (recipe is Error<RewardDecodeError> recipeError)
            return recipeError;

        var policy = RewardMaterialization.Decode(strategy);
        if (policy is Error<UnknownMaterializationStrategy>(var unknown))
            return new Error<RewardDecodeError>(unknown);

        if (policy.ResultValue != RewardMaterialization.ReplicatedCard)
            return RewardDecode.Invalid("had an unsupported card materialization strategy.");

        return new Ok<CardRewardConfiguration>(new CardRewardConfiguration(
            recipe.ResultValue,
            revealed ? CardRevealState.Revealed : CardRevealState.Unrevealed,
            canReroll,
            policy.ResultValue));
    }
}

/// <summary>Receipt scope and presentation only. Network authentication stays in C#.</summary>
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
/// Flat fields exist only at the decoder boundary, mirroring the explicit C# wire DTO.
/// Decoding copies what it keeps, so later changes to an input do not affect a decoded reward.
/// </summary>
public sealed record MirroredRewardInput
{
    public ApMirroredRewardKind Kind { get; set; }

    public RewardOrigin? Origin { get; set; }

    public bool IsRare { get; set; }

    public int? ActIndex { get; set; }

    public bool Revealed { get; set; }

    public bool CanReroll { get; set; }

    public string? Strategy { get; set; }

    public string?[]? Models { get; set; }

    public string? UnavailableReason { get; set; }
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

/// <summary>Completed reward snapshot. All collections are copied; no DTO or engine object is retained.</summary>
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

    /// <summary>Returns why the input is malformed, or null when its common fields are valid.</summary>
    private static string? InvalidInputReason(MirroredRewardInput? input)
    {
        if (input?.Origin == null) return "had no reward origin.";
        if (!Enum.IsDefined(input.Kind)) return $"had an invalid Unknown({(int)input.Kind}) assignment.";
        if (input.Origin.ReceivedItemIndex < 0 || input.Origin.ApSlotId < 0) return "had an invalid receipt identity.";
        if (input.Models == null || input.Models.Any(string.IsNullOrWhiteSpace)) return "had missing serialized models.";
        return null;
    }

    /// <summary>Models of an input that passed <see cref="InvalidInputReason"/>.</summary>
    private static string[] ValidModels(MirroredRewardInput input) => input.Models!.Select(model => model!).ToArray();

    private static Result<CardRewardData, RewardDecodeError> DecodeCardData(MirroredRewardInput input, bool allowDeferred)
    {
        string[] models = ValidModels(input);
        // Native hooks can change option count; do not hardcode three cards.
        bool deferred = models.Length == 0;
        bool replicated = input.Strategy == RewardMaterializationExtensions.ReplicatedCardId;
        if (deferred && !(allowDeferred && !input.Revealed && !input.CanReroll && replicated))
            return RewardDecode.Invalid("had invalid deferred card choices.");
        if (!deferred && replicated && !input.Revealed)
            return RewardDecode.Invalid("had unrevealed replicated final cards.");

        var configuration = CardRewardConfiguration.Decode(
            input.IsRare, input.ActIndex, input.Revealed, input.CanReroll, input.Strategy);
        if (configuration is Error<RewardDecodeError> error)
            return error;
        return new Ok<CardRewardData>(new CardRewardData(configuration.ResultValue, RewardDecode.Freeze(models)));
    }

    /// <summary>Shares the completed-card validation but exposes only card data to saved-card callers.</summary>
    public static Result<CardRewardData, RewardDecodeError> DecodeCard(MirroredRewardInput? input)
    {
        if (InvalidInputReason(input) is { } reason)
            return RewardDecode.Invalid(reason);
        if (input!.Kind != ApMirroredRewardKind.Card)
            return RewardDecode.Invalid("expected a saved card assignment.");
        return DecodeCardData(input, allowDeferred: false);
    }

    public static Result<MirroredReward, RewardDecodeError> Decode(MirroredRewardInput? input, int ancientChoiceCount)
    {
        if (InvalidInputReason(input) is { } reason)
            return RewardDecode.Invalid(reason);

        var shape = DecodeShape(input!, ancientChoiceCount);
        if (shape is Error<RewardDecodeError> error)
            return error;
        return new Ok<MirroredReward>(new MirroredReward(input!.Origin!, shape.ResultValue));
    }

    private static Result<MirroredRewardShape, RewardDecodeError> DecodeShape(MirroredRewardInput input, int ancientChoiceCount)
    {
        string[] models = ValidModels(input);
        switch (input.Kind)
        {
            case ApMirroredRewardKind.Card:
                var card = DecodeCardData(input, allowDeferred: true);
                if (card is Error<RewardDecodeError> cardError)
                    return cardError;
                return new Ok<MirroredRewardShape>(card.ResultValue);

            case ApMirroredRewardKind.Potion:
                if (models.Length != 1 || input.Strategy == RewardMaterializationExtensions.ReplicatedCardId)
                    return RewardDecode.Invalid("had an invalid potion assignment.");
                var policy = RewardMaterialization.Decode(input.Strategy);
                if (policy is Error<UnknownMaterializationStrategy>(var unknown))
                    return new Error<RewardDecodeError>(unknown);
                return new Ok<MirroredRewardShape>(new PotionRewardData(policy.ResultValue, models[0]));

            case ApMirroredRewardKind.Relic:
                return models.Length == 1
                    ? new Ok<MirroredRewardShape>(new MirroredRewardShape.Relic(models[0]))
                    : RewardDecode.Invalid("had an invalid Relic assignment.");

            case ApMirroredRewardKind.Bonus:
                return models.Length == 1
                    ? new Ok<MirroredRewardShape>(new MirroredRewardShape.Bonus(models[0]))
                    : RewardDecode.Invalid("had an invalid Bonus assignment.");

            case ApMirroredRewardKind.Ancient:
                return ancientChoiceCount > 0 && models.Length == ancientChoiceCount
                    ? new Ok<MirroredRewardShape>(new MirroredRewardShape.AncientChoice(RewardDecode.Freeze(models)))
                    : RewardDecode.Invalid("had an invalid Ancient assignment.");

            case ApMirroredRewardKind.Unavailable:
                return models.Length == 0 && !string.IsNullOrWhiteSpace(input.UnavailableReason)
                    ? new Ok<MirroredRewardShape>(new MirroredRewardShape.Unavailable(input.UnavailableReason))
                    : RewardDecode.Invalid("had an invalid Unavailable assignment.");

            default:
                return RewardDecode.Invalid($"had an invalid Unknown({(int)input.Kind}) assignment.");
        }
    }
}
