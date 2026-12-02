namespace StS2AP.Domain;

public union StarterError(StarterError.InvalidState, StarterError.InvalidTransition, StarterError.RecipeChanged)
{
    public sealed record InvalidState(string Detail);

    public sealed record InvalidTransition(string Detail);

    public sealed record RecipeChanged;

    public string Description => this switch
    {
        InvalidState state => state.Detail,
        InvalidTransition transition => transition.Detail,
        RecipeChanged => "The initialized starter recipe changed.",
    };
}

/// <summary>The numbers are multiplayer message wire values and must not change.</summary>
public enum StarterKind
{
    Card = 0,
    Relic = 1,
}

public static class StarterKindExtensions
{
    extension(StarterKind kind)
    {
        /// <summary>Exhaustive dispatch; an undefined enum value throws instead of falling through.</summary>
        public T Match<T>(Func<T> card, Func<T> relic) => kind switch
        {
            StarterKind.Card => card(),
            StarterKind.Relic => relic(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown starter kind."),
        };
    }
}

/// <summary>
/// A progressive starter's tier as saved and sent in multiplayer messages. Unsupported is a state,
/// never an applied tier of a supported starter. The numbers are wire values and must not change.
/// </summary>
public enum ProgressiveStarterTier
{
    Unsupported = -1,
    None = 0,
    Basic = 1,
    Upgraded = 2,
}

public static class ProgressiveStarterTierExtensions
{
    extension(ProgressiveStarterTier tier)
    {
        /// <summary>A tier a supported starter can have: None, Basic or Upgraded.</summary>
        public bool IsSupportedTier =>
            tier is ProgressiveStarterTier.None or ProgressiveStarterTier.Basic or ProgressiveStarterTier.Upgraded;
    }

    extension(ProgressiveStarterTier)
    {
        public static ProgressiveStarterTier FromReceivedCount(int count) => count switch
        {
            <= 0 => ProgressiveStarterTier.None,
            1 => ProgressiveStarterTier.Basic,
            _ => ProgressiveStarterTier.Upgraded,
        };
    }
}

/// <summary>
/// Why a starter is being changed. Multiplayer actions carry Initialization or LiveReceipt, and
/// those numbers are wire values that must not change; Reconciliation is singleplayer only.
/// </summary>
public enum StarterContext
{
    Initialization = 0,
    LiveReceipt = 1,
    Reconciliation = 2,
}

/// <summary>Validated identities. These describe a mapping, not proof that a game model exists.</summary>
public sealed record StarterMapping
{
    private StarterMapping(StarterKind kind, string baseId, string upgradedId)
    {
        Kind = kind;
        BaseId = baseId;
        UpgradedId = upgradedId;
    }

    public StarterKind Kind { get; }

    public string BaseId { get; }

    public string UpgradedId { get; }

    public static Result<StarterMapping, StarterError> Decode(StarterKind kind, string? baseId, string? upgradedId)
    {
        if (!Enum.IsDefined(kind))
            return new Error<StarterError>(new StarterError.InvalidState($"Unknown starter kind {(int)kind}."));
        if (string.IsNullOrWhiteSpace(baseId) || string.IsNullOrWhiteSpace(upgradedId))
            return new Error<StarterError>(new StarterError.InvalidState("A supported starter requires both model IDs."));
        return new Ok<StarterMapping>(new StarterMapping(kind, baseId, upgradedId));
    }
}

/// <summary>
/// A captured card or relic recipe; its kind is the mapping's. Exact JSON is preserved;
/// the C# engine boundary validates its schema and verifies the Orobas mapping.
/// Equality is by value, so a recipe already bound to a player can be compared with an incoming one.
/// </summary>
public sealed record CapturedStarterRecipe
{
    private CapturedStarterRecipe(StarterMapping mapping, string serializedBaseModel, string serializedUpgradeRelic)
    {
        Mapping = mapping;
        SerializedBaseModel = serializedBaseModel;
        SerializedUpgradeRelic = serializedUpgradeRelic;
    }

    public StarterMapping Mapping { get; }

    public string SerializedBaseModel { get; }

    public string SerializedUpgradeRelic { get; }

    public static Result<CapturedStarterRecipe, StarterError> Decode(StarterMapping mapping, string? baseJson, string? upgradeJson)
    {
        if (string.IsNullOrWhiteSpace(baseJson) || string.IsNullOrWhiteSpace(upgradeJson))
            return new Error<StarterError>(new StarterError.InvalidState("A captured starter requires both serialized models."));
        return new Ok<CapturedStarterRecipe>(new CapturedStarterRecipe(mapping, baseJson, upgradeJson));
    }
}

/// <summary>The starter has not been captured or decided yet.</summary>
public sealed record UninitializedStarter;

/// <summary>The character's starter has no progressive mapping.</summary>
public sealed record UnsupportedStarter;

/// <summary>A supported starter and the tier currently applied to the player.</summary>
public sealed record SupportedStarter<TRecipe>
{
    internal SupportedStarter(TRecipe recipe, ProgressiveStarterTier tier)
    {
        Recipe = recipe;
        Tier = tier;
    }

    public TRecipe Recipe { get; }

    /// <summary>None, Basic or Upgraded; never Unsupported.</summary>
    public ProgressiveStarterTier Tier { get; }

    public void Deconstruct(out TRecipe recipe, out ProgressiveStarterTier tier)
    {
        recipe = Recipe;
        tier = Tier;
    }
}

/// <summary>
/// Shared state machine: singleplayer uses a mapping; multiplayer uses a captured recipe.
/// Recipes are compared with their default equality.
/// </summary>
public union StarterState<TRecipe>(UninitializedStarter, UnsupportedStarter, SupportedStarter<TRecipe>)
{
    /// <summary>The applied tier, or Unsupported when no supported starter is bound.</summary>
    public ProgressiveStarterTier AppliedTier =>
        this is SupportedStarter<TRecipe> supported ? supported.Tier : ProgressiveStarterTier.Unsupported;
}

/// <summary>Effects describe the next command only. Planning never marks a command as applied.</summary>
public enum StarterOperation
{
    RemoveBase,
    RestoreBase,
    GrantUpgrade,
}

public static class StarterOperationExtensions
{
    extension(StarterOperation operation)
    {
        public ProgressiveStarterTier ResultTier => operation switch
        {
            StarterOperation.RemoveBase => ProgressiveStarterTier.None,
            StarterOperation.RestoreBase => ProgressiveStarterTier.Basic,
            StarterOperation.GrantUpgrade => ProgressiveStarterTier.Upgraded,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown starter operation."),
        };

        /// <summary>Exhaustive dispatch; an undefined enum value throws instead of falling through.</summary>
        public T Match<T>(Func<T> removeBase, Func<T> restoreBase, Func<T> grantUpgrade) => operation switch
        {
            StarterOperation.RemoveBase => removeBase(),
            StarterOperation.RestoreBase => restoreBase(),
            StarterOperation.GrantUpgrade => grantUpgrade(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown starter operation."),
        };
    }
}

public sealed class StarterPlan<TRecipe>
{
    internal StarterPlan(StarterState<TRecipe> state, IReadOnlyList<StarterOperation> operations)
    {
        State = state;
        Operations = operations;
    }

    public StarterState<TRecipe> State { get; }

    public IReadOnlyList<StarterOperation> Operations { get; }
}

/// <summary>Pure decoding and transition policy; no game objects, networking, or mutable save DTOs.</summary>
public static class StarterProgression
{
    private static Error<StarterError> InvalidState(string detail) => new(new StarterError.InvalidState(detail));

    private static Error<StarterError> InvalidTransition(string detail) => new(new StarterError.InvalidTransition(detail));

    private static Result<ProgressiveStarterTier, StarterError> SupportedTier(ProgressiveStarterTier tier) =>
        tier.IsSupportedTier
            ? new Ok<ProgressiveStarterTier>(tier)
            : InvalidState("Invalid supported starter tier.");

    public static Result<StarterState<StarterMapping>, StarterError> DecodeSingleplayer(
        StarterKind kind, string? baseId, string? upgradedId, ProgressiveStarterTier tier)
    {
        if (tier == ProgressiveStarterTier.Unsupported && baseId == null && upgradedId == null)
            return new Ok<StarterState<StarterMapping>>(new UnsupportedStarter());

        var mapping = StarterMapping.Decode(kind, baseId, upgradedId);
        if (mapping is Error<StarterError> mappingError)
            return mappingError;
        var applied = SupportedTier(tier);
        if (applied is Error<StarterError> tierError)
            return tierError;
        return new Ok<StarterState<StarterMapping>>(
            new SupportedStarter<StarterMapping>(mapping.ResultValue, applied.ResultValue));
    }

    public static Result<StarterState<CapturedStarterRecipe>, StarterError> DecodeMultiplayer(
        StarterKind kind, bool initialized, bool supported, string? baseId, string? upgradedId,
        string? baseJson, string? upgradeJson, ProgressiveStarterTier tier)
    {
        bool empty = baseId == null && upgradedId == null && baseJson == null && upgradeJson == null
            && tier == ProgressiveStarterTier.Unsupported;
        if (!supported && empty)
        {
            return initialized
                ? new Ok<StarterState<CapturedStarterRecipe>>(new UnsupportedStarter())
                : new Ok<StarterState<CapturedStarterRecipe>>(new UninitializedStarter());
        }
        if (!initialized || !supported)
            return InvalidState("Inconsistent starter initialization/support fields.");

        var mapping = StarterMapping.Decode(kind, baseId, upgradedId);
        if (mapping is Error<StarterError> mappingError)
            return mappingError;
        var applied = SupportedTier(tier);
        if (applied is Error<StarterError> tierError)
            return tierError;
        var recipe = CapturedStarterRecipe.Decode(mapping.ResultValue, baseJson, upgradeJson);
        if (recipe is Error<StarterError> recipeError)
            return recipeError;
        return new Ok<StarterState<CapturedStarterRecipe>>(
            new SupportedStarter<CapturedStarterRecipe>(recipe.ResultValue, applied.ResultValue));
    }

    private static readonly StarterOperation[] NoOperations = [];

    private static Result<IReadOnlyList<StarterOperation>, StarterError> Transitions(
        StarterContext context, ProgressiveStarterTier current, ProgressiveStarterTier target)
    {
        if (!Enum.IsDefined(context))
            return InvalidTransition($"Unknown starter context {(int)context}.");
        if (context == StarterContext.LiveReceipt && target == ProgressiveStarterTier.None)
            return InvalidTransition("A live receipt cannot target tier None.");

        return (current, target) switch
        {
            _ when current == target => new Ok<IReadOnlyList<StarterOperation>>(NoOperations),
            (ProgressiveStarterTier.None, ProgressiveStarterTier.Basic) =>
                new Ok<IReadOnlyList<StarterOperation>>(new[] { StarterOperation.RestoreBase }),
            (ProgressiveStarterTier.None, ProgressiveStarterTier.Upgraded) =>
                new Ok<IReadOnlyList<StarterOperation>>(new[] { StarterOperation.RestoreBase, StarterOperation.GrantUpgrade }),
            (ProgressiveStarterTier.Basic, ProgressiveStarterTier.Upgraded) =>
                new Ok<IReadOnlyList<StarterOperation>>(new[] { StarterOperation.GrantUpgrade }),
            (ProgressiveStarterTier.Basic, ProgressiveStarterTier.None) => context == StarterContext.Initialization
                ? new Ok<IReadOnlyList<StarterOperation>>(new[] { StarterOperation.RemoveBase })
                : InvalidTransition("Only initialization may remove the vanilla starter."),
            (ProgressiveStarterTier.Upgraded, ProgressiveStarterTier.None or ProgressiveStarterTier.Basic) =>
                InvalidTransition("An upgraded starter cannot be downgraded."),
            _ => InvalidState("Invalid supported starter tier."),
        };
    }

    /// <summary>
    /// An incoming recipe can initialize state, but cannot replace a recipe already bound to a player.
    /// Its applied tier is an observation at authoring time; current per-player state remains authoritative.
    /// </summary>
    public static Result<StarterPlan<TRecipe>, StarterError> Plan<TRecipe>(
        StarterState<TRecipe> current, StarterState<TRecipe> specification, StarterContext context,
        ProgressiveStarterTier target)
    {
        if (specification is UninitializedStarter)
            return InvalidState("An action requires an initialized starter specification.");

        StarterState<TRecipe> state;
        switch (current, specification)
        {
            case (UninitializedStarter, UnsupportedStarter or SupportedStarter<TRecipe>):
                state = specification;
                break;
            case (UnsupportedStarter, UnsupportedStarter):
                state = current;
                break;
            case (SupportedStarter<TRecipe> bound, SupportedStarter<TRecipe> incoming)
                when EqualityComparer<TRecipe>.Default.Equals(bound.Recipe, incoming.Recipe):
                state = current;
                break;
            default:
                return new Error<StarterError>(new StarterError.RecipeChanged());
        }

        switch (state)
        {
            case UnsupportedStarter:
                return target == ProgressiveStarterTier.Unsupported
                    ? new Ok<StarterPlan<TRecipe>>(new StarterPlan<TRecipe>(state, NoOperations))
                    : InvalidTransition("An unsupported starter cannot receive a supported tier.");
            case SupportedStarter<TRecipe> supported:
                var supportedTarget = SupportedTier(target);
                if (supportedTarget is Error<StarterError> tierError)
                    return tierError;
                var operations = Transitions(context, supported.Tier, supportedTarget.ResultValue);
                if (operations is Error<StarterError> transitionError)
                    return transitionError;
                return new Ok<StarterPlan<TRecipe>>(new StarterPlan<TRecipe>(state, operations.ResultValue));
            default:
                return InvalidState("Cannot plan an uninitialized starter.");
        }
    }

    /// <summary>Called by C# only after the corresponding game command has completed successfully.</summary>
    public static Result<StarterState<TRecipe>, StarterError> AfterApplied<TRecipe>(
        StarterState<TRecipe> state, StarterOperation operation)
    {
        if (state is not SupportedStarter<TRecipe>(var recipe, var tier))
            return InvalidState("Cannot apply a command to an unsupported/uninitialized starter.");

        return (tier, operation) switch
        {
            (ProgressiveStarterTier.Basic, StarterOperation.RemoveBase)
                or (ProgressiveStarterTier.None, StarterOperation.RestoreBase)
                or (ProgressiveStarterTier.Basic, StarterOperation.GrantUpgrade) =>
                new Ok<StarterState<TRecipe>>(new SupportedStarter<TRecipe>(recipe, operation.ResultTier)),
            _ => InvalidTransition("Starter commands completed out of order."),
        };
    }
}
