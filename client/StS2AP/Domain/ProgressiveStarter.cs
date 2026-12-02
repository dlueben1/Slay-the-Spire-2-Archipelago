using System.Text.Json;
using StS2AP.Persistence;

namespace StS2AP.Domain;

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

    internal static StarterMapping Decode(StarterKind kind, string? baseId, string? upgradedId)
    {
        if (!Enum.IsDefined(kind))
            throw StarterProgression.Invalid($"Unknown starter kind {(int)kind}.");
        if (string.IsNullOrWhiteSpace(baseId) || string.IsNullOrWhiteSpace(upgradedId))
            throw StarterProgression.Invalid("A supported starter requires both model IDs.");
        return new StarterMapping(kind, baseId, upgradedId);
    }
}

/// <summary>
/// A captured card or relic recipe; its kind is the mapping's. Exact JSON is preserved; the engine
/// code validates its schema and verifies the Orobas mapping. Equality is by value, so a recipe
/// already bound to a player can be compared with an incoming one.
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

    internal static CapturedStarterRecipe Decode(StarterMapping mapping, string? baseJson, string? upgradeJson)
    {
        if (string.IsNullOrWhiteSpace(baseJson) || string.IsNullOrWhiteSpace(upgradeJson))
            throw StarterProgression.Invalid("A captured starter requires both serialized models.");
        return new CapturedStarterRecipe(mapping, baseJson, upgradeJson);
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

/// <summary>
/// Decoding and transition policy; no game objects or networking. Invalid saved state, messages
/// and transitions throw <see cref="InvalidOperationException"/>.
/// </summary>
public static class StarterProgression
{
    internal static InvalidOperationException Invalid(string detail) => new($"Invalid progressive starter: {detail}");

    private static ProgressiveStarterTier SupportedTier(ProgressiveStarterTier tier) =>
        tier.IsSupportedTier ? tier : throw Invalid("Invalid supported starter tier.");

    public static StarterState<StarterMapping> DecodeSingleplayer(
        StarterKind kind, string? baseId, string? upgradedId, ProgressiveStarterTier tier)
    {
        if (tier == ProgressiveStarterTier.Unsupported && baseId == null && upgradedId == null)
            return new UnsupportedStarter();
        StarterMapping mapping = StarterMapping.Decode(kind, baseId, upgradedId);
        return new SupportedStarter<StarterMapping>(mapping, SupportedTier(tier));
    }

    /// <summary>Reads one player's saved or sent multiplayer starter state.</summary>
    public static StarterState<CapturedStarterRecipe> FromSaved(ApProgressiveStarterKindState saved, StarterKind kind)
    {
        if (saved == null)
            throw new InvalidOperationException("Missing progressive starter state.");
        bool empty = saved.BaseId == null && saved.UpgradedId == null && saved.SerializedBaseModel == null
            && saved.SerializedUpgradeRelic == null && saved.AppliedTier == ProgressiveStarterTier.Unsupported;
        if (!saved.Supported && empty)
            return saved.Initialized ? new UnsupportedStarter() : new UninitializedStarter();
        if (!saved.Initialized || !saved.Supported)
            throw Invalid("Inconsistent starter initialization/support fields.");

        StarterMapping mapping = StarterMapping.Decode(kind, saved.BaseId, saved.UpgradedId);
        ProgressiveStarterTier tier = SupportedTier(saved.AppliedTier);
        CapturedStarterRecipe recipe = CapturedStarterRecipe.Decode(
            mapping, saved.SerializedBaseModel, saved.SerializedUpgradeRelic);
        // Schema interpretation and real model validation remain in the engine code.
        ValidateJsonObject(recipe.SerializedBaseModel);
        ValidateJsonObject(recipe.SerializedUpgradeRelic);
        return new SupportedStarter<CapturedStarterRecipe>(recipe, tier);
    }

    public static ApProgressiveStarterKindState ToSaved(StarterState<CapturedStarterRecipe> state) => state switch
    {
        UninitializedStarter => new ApProgressiveStarterKindState(),
        UnsupportedStarter => new ApProgressiveStarterKindState { Initialized = true },
        SupportedStarter<CapturedStarterRecipe>(var recipe, var tier) => new ApProgressiveStarterKindState
        {
            Initialized = true,
            Supported = true,
            BaseId = recipe.Mapping.BaseId,
            UpgradedId = recipe.Mapping.UpgradedId,
            SerializedBaseModel = recipe.SerializedBaseModel,
            SerializedUpgradeRelic = recipe.SerializedUpgradeRelic,
            AppliedTier = tier,
        },
        _ => throw new InvalidOperationException("Missing progressive starter state."),
    };

    /// <summary>The tier a captured starter should reach after <paramref name="count"/> receipts.</summary>
    public static ProgressiveStarterTier ReceivedTarget(StarterState<CapturedStarterRecipe> state, int count) =>
        state switch
        {
            UnsupportedStarter => ProgressiveStarterTier.Unsupported,
            SupportedStarter<CapturedStarterRecipe> => ProgressiveStarterTier.FromReceivedCount(count),
            _ => throw new InvalidOperationException("A starter target requires a captured specification."),
        };

    private static void ValidateJsonObject(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected a serialized model object.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Invalid progressive starter model JSON.", ex);
        }
    }

    private static readonly StarterOperation[] NoOperations = [];

    private static IReadOnlyList<StarterOperation> Transitions(
        StarterContext context, ProgressiveStarterTier current, ProgressiveStarterTier target)
    {
        if (!Enum.IsDefined(context))
            throw Invalid($"Unknown starter context {(int)context}.");
        if (context == StarterContext.LiveReceipt && target == ProgressiveStarterTier.None)
            throw Invalid("A live receipt cannot target tier None.");

        return (current, target) switch
        {
            _ when current == target => NoOperations,
            (ProgressiveStarterTier.None, ProgressiveStarterTier.Basic) => [StarterOperation.RestoreBase],
            (ProgressiveStarterTier.None, ProgressiveStarterTier.Upgraded) =>
                [StarterOperation.RestoreBase, StarterOperation.GrantUpgrade],
            (ProgressiveStarterTier.Basic, ProgressiveStarterTier.Upgraded) => [StarterOperation.GrantUpgrade],
            (ProgressiveStarterTier.Basic, ProgressiveStarterTier.None) => context == StarterContext.Initialization
                ? [StarterOperation.RemoveBase]
                : throw Invalid("Only initialization may remove the vanilla starter."),
            (ProgressiveStarterTier.Upgraded, ProgressiveStarterTier.None or ProgressiveStarterTier.Basic) =>
                throw Invalid("An upgraded starter cannot be downgraded."),
            _ => throw Invalid("Invalid supported starter tier."),
        };
    }

    /// <summary>
    /// An incoming recipe can initialize state, but cannot replace a recipe already bound to a player.
    /// Its applied tier is an observation at authoring time; current per-player state remains authoritative.
    /// </summary>
    public static StarterPlan<TRecipe> Plan<TRecipe>(
        StarterState<TRecipe> current, StarterState<TRecipe> specification, StarterContext context,
        ProgressiveStarterTier target)
    {
        if (specification is UninitializedStarter)
            throw Invalid("An action requires an initialized starter specification.");

        StarterState<TRecipe> state = (current, specification) switch
        {
            (UninitializedStarter, UnsupportedStarter or SupportedStarter<TRecipe>) => specification,
            (UnsupportedStarter, UnsupportedStarter) => current,
            (SupportedStarter<TRecipe> bound, SupportedStarter<TRecipe> incoming)
                when EqualityComparer<TRecipe>.Default.Equals(bound.Recipe, incoming.Recipe) => current,
            _ => throw Invalid("The initialized starter recipe changed."),
        };

        return state switch
        {
            UnsupportedStarter => target == ProgressiveStarterTier.Unsupported
                ? new StarterPlan<TRecipe>(state, NoOperations)
                : throw Invalid("An unsupported starter cannot receive a supported tier."),
            SupportedStarter<TRecipe> supported =>
                new StarterPlan<TRecipe>(state, Transitions(context, supported.Tier, SupportedTier(target))),
            _ => throw Invalid("Cannot plan an uninitialized starter."),
        };
    }

    /// <summary>Called only after the corresponding game command has completed successfully.</summary>
    public static StarterState<TRecipe> AfterApplied<TRecipe>(StarterState<TRecipe> state, StarterOperation operation)
    {
        if (state is not SupportedStarter<TRecipe>(var recipe, var tier))
            throw Invalid("Cannot apply a command to an unsupported/uninitialized starter.");

        return (tier, operation) switch
        {
            (ProgressiveStarterTier.Basic, StarterOperation.RemoveBase)
                or (ProgressiveStarterTier.None, StarterOperation.RestoreBase)
                or (ProgressiveStarterTier.Basic, StarterOperation.GrantUpgrade) =>
                new SupportedStarter<TRecipe>(recipe, operation.ResultTier),
            _ => throw Invalid("Starter commands completed out of order."),
        };
    }
}
