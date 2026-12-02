using System.Text.Json;
using StS2AP.Domain;
using StS2AP.Persistence;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class ProgressiveStarterTests
{
    private static ApProgressiveStarterKindState Recipe(int tier = 1) => new()
    {
        Initialized = true,
        Supported = true,
        BaseId = "CARD.STARTER",
        UpgradedId = "CARD.ANCIENT",
        SerializedBaseModel = "{\"id\":\"CARD.STARTER\",\"upgrades\":1}",
        SerializedUpgradeRelic = "{\"id\":\"RELIC.ARCHAIC_TOOTH\"}",
        AppliedTier = (ProgressiveStarterTier)tier,
    };

    private static StarterState<CapturedStarterRecipe> Captured(int tier) =>
        StarterProgression.FromSaved(Recipe(tier), StarterKind.Card);

    private static StarterState<StarterMapping> Mapping(int tier) =>
        StarterProgression.DecodeSingleplayer(StarterKind.Card, "CARD.STARTER", "CARD.ANCIENT",
            (ProgressiveStarterTier)tier);

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(0, 1, "RestoreBase")]
    [InlineData(0, 2, "RestoreBase,GrantUpgrade")]
    [InlineData(1, 0, "RemoveBase")]
    [InlineData(1, 1, "")]
    [InlineData(1, 2, "GrantUpgrade")]
    [InlineData(2, 0, null)]
    [InlineData(2, 1, null)]
    [InlineData(2, 2, "")]
    public void SingleplayerAndMultiplayerShareTheCompleteInitializationTransitionTable(
        int from, int to, string? expected)
    {
        var target = (ProgressiveStarterTier)to;
        if (expected == null)
        {
            Assert.Throws<InvalidOperationException>(() =>
                StarterProgression.Plan(Mapping(from), Mapping(from), StarterContext.Initialization, target));
            Assert.Throws<InvalidOperationException>(() =>
                StarterProgression.Plan(Captured(from), Captured(from), StarterContext.Initialization, target));
            return;
        }
        var single = StarterProgression.Plan(Mapping(from), Mapping(from), StarterContext.Initialization, target);
        var multi = StarterProgression.Plan(Captured(from), Captured(from), StarterContext.Initialization, target);
        Assert.Equal(expected, string.Join(",", single.Operations));
        Assert.Equal(expected, string.Join(",", multi.Operations));
        var singleState = single.State;
        var multiState = multi.State;
        foreach (var operation in single.Operations)
            singleState = StarterProgression.AfterApplied(singleState, operation);
        foreach (var operation in multi.Operations)
            multiState = StarterProgression.AfterApplied(multiState, operation);
        Assert.Equal(to, (int)singleState.AppliedTier);
        Assert.Equal(to, (int)multiState.AppliedTier);
    }

    [Fact]
    public void DowngradeIsOnlyAllowedAtInitialization()
    {
        foreach (var context in new[] { StarterContext.Reconciliation, StarterContext.LiveReceipt })
        {
            Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(Mapping(1), Mapping(1), context, ProgressiveStarterTier.None));
            Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(Captured(1), Captured(1), context, ProgressiveStarterTier.None));
        }
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(Captured(0), Captured(0), StarterContext.LiveReceipt, ProgressiveStarterTier.None));
        Assert.Empty(
            StarterProgression.Plan(Mapping(0), Mapping(0), StarterContext.Reconciliation, ProgressiveStarterTier.None).Operations);
    }

    [Fact]
    public void NewMultiplayerPlayerAdoptsRecipeThenRemovesVanillaStarter()
    {
        var empty = StarterProgression.FromSaved(new(), StarterKind.Card);
        var supplied = Captured(1);
        var plan = StarterProgression.Plan(empty, supplied, StarterContext.Initialization, ProgressiveStarterTier.None);
        Assert.Equal(supplied, plan.State);
        Assert.Equal(new[] { StarterOperation.RemoveBase }, plan.Operations);
        Assert.False(StarterProgression.ToSaved(empty).Initialized);
        Assert.Equal(1, (int)supplied.AppliedTier); // Planning has no side effects.
    }

    [Fact]
    public void RepeatedReconciliationUsesCurrentTierNotStaleAuthoredTier()
    {
        var stale = Captured(1);
        var current = Captured(0);
        var plan = StarterProgression.Plan(current, stale, StarterContext.LiveReceipt, ProgressiveStarterTier.Upgraded);
        Assert.Equal(new[] { StarterOperation.RestoreBase, StarterOperation.GrantUpgrade }, plan.Operations);
        foreach (var operation in plan.Operations)
            current = StarterProgression.AfterApplied(current, operation);
        Assert.Empty(
            StarterProgression.Plan(current, stale, StarterContext.LiveReceipt, ProgressiveStarterTier.Upgraded).Operations);
    }

    [Fact]
    public void AFailedSecondCommandLeavesOnlyTheSuccessfulBaseRestorationApplied()
    {
        var original = Captured(0);
        var plan = StarterProgression.Plan(original, original, StarterContext.LiveReceipt, ProgressiveStarterTier.Upgraded);
        var current = StarterProgression.AfterApplied(original, plan.Operations[0]);
        // The executor does not acknowledge GrantUpgrade if its game command fails.
        Assert.Equal(0, (int)original.AppliedTier);
        Assert.Equal(1, (int)current.AppliedTier);
        Assert.Equal(ProgressiveStarterTier.Basic, StarterProgression.ToSaved(current).AppliedTier);
        Assert.Throws<InvalidOperationException>(() => StarterProgression.AfterApplied(original, StarterOperation.GrantUpgrade));
    }

    [Fact]
    public void RecipeIsBoundToThePlayerAndExactCapturedPayload()
    {
        var original = Captured(1);
        var changed = Recipe();
        changed.SerializedBaseModel = "{ \"id\":\"CARD.STARTER\",\"upgrades\":1}";
        var error = Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(
            original, StarterProgression.FromSaved(changed, StarterKind.Card), StarterContext.LiveReceipt,
            ProgressiveStarterTier.Upgraded));
        Assert.Contains("recipe changed", error.Message);
        var relic = StarterProgression.FromSaved(Recipe(), StarterKind.Relic);
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(original, relic, StarterContext.LiveReceipt, ProgressiveStarterTier.Upgraded));
        Assert.Equal(StarterKind.Relic, Assert.IsType<SupportedStarter<CapturedStarterRecipe>>(relic.Value).Recipe.Mapping.Kind);
    }

    [Fact]
    public void UnsupportedAndUninitializedAreDistinctAndCannotCarryRecipes()
    {
        var empty = StarterProgression.FromSaved(new(), StarterKind.Card);
        var unsupported = StarterProgression.FromSaved(new() { Initialized = true }, StarterKind.Card);
        Assert.NotEqual(empty, unsupported);
        Assert.Throws<InvalidOperationException>(() => StarterProgression.ReceivedTarget(empty, 2));
        Assert.Equal(ProgressiveStarterTier.Unsupported, StarterProgression.ReceivedTarget(unsupported, 2));
        Assert.Equal(ProgressiveStarterTier.Upgraded, StarterProgression.ReceivedTarget(Captured(0), 2));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(empty, empty, StarterContext.Initialization, ProgressiveStarterTier.Unsupported));
        Assert.Empty(
            StarterProgression.Plan(empty, unsupported, StarterContext.Initialization, ProgressiveStarterTier.Unsupported).Operations);
        Assert.Empty(
            StarterProgression.Plan(unsupported, unsupported, StarterContext.LiveReceipt, ProgressiveStarterTier.Unsupported).Operations);
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(unsupported, unsupported, StarterContext.Initialization, ProgressiveStarterTier.None));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(unsupported, Captured(1), StarterContext.Initialization, ProgressiveStarterTier.Basic));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(
            new() { Initialized = true, BaseId = "unexpected" }, StarterKind.Card));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(
            new() { Supported = true }, StarterKind.Card));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(99)]
    public void SupportedStatesAndTargetsRejectInvalidTiers(int tier)
    {
        Assert.Throws<InvalidOperationException>(() => Captured(tier));
        Assert.Throws<InvalidOperationException>(() => Mapping(tier));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(Captured(1), Captured(1), StarterContext.Initialization, (ProgressiveStarterTier)tier));
    }

    [Fact]
    public void AllRequiredRecipeFieldsAreValidated()
    {
        foreach (string property in new[] { "BaseId", "UpgradedId", "SerializedBaseModel", "SerializedUpgradeRelic" })
        foreach (string? missing in new[] { null, "", " " })
        {
            var dto = Recipe();
            typeof(ApProgressiveStarterKindState).GetProperty(property)!.SetValue(dto, missing);
            Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(dto, StarterKind.Card));
        }
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(null!, StarterKind.Card));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("1")]
    [InlineData("{")]
    public void CapturedPayloadsMustBeJsonObjects(string invalid)
    {
        var dto = Recipe();
        dto.SerializedBaseModel = invalid;
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(dto, StarterKind.Card));
        dto = Recipe();
        dto.SerializedUpgradeRelic = invalid;
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(dto, StarterKind.Card));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(20, 2)]
    public void ReceivedCountIsBoundedIndependentlyOfAppliedState(int count, int expected) =>
        Assert.Equal(expected, (int)ProgressiveStarterTier.FromReceivedCount(count));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SavedRecipeRoundTripRetainsExactIdentityPayloadAndAppliedTier(int tier)
    {
        var dto = Recipe(tier);
        string saved = JsonSerializer.Serialize(dto);
        var restored = StarterProgression.FromSaved(JsonSerializer.Deserialize<ApProgressiveStarterKindState>(saved)!, StarterKind.Card);
        Assert.Equal(saved, JsonSerializer.Serialize(StarterProgression.ToSaved(restored)));
        dto.BaseId = "changed after decoding";
        Assert.Equal("CARD.STARTER", StarterProgression.ToSaved(restored).BaseId);
        Assert.Empty(
            StarterProgression.Plan(restored, restored, StarterContext.Reconciliation, (ProgressiveStarterTier)tier).Operations);
    }

    [Fact]
    public void SingleplayerAbsentMappingRemainsUnsupportedAndPartialMappingIsRejected()
    {
        var unsupported = StarterProgression.DecodeSingleplayer(StarterKind.Relic, null, null, ProgressiveStarterTier.Unsupported);
        Assert.True(unsupported is UnsupportedStarter);
        Assert.Throws<InvalidOperationException>(() => StarterProgression.DecodeSingleplayer(
            StarterKind.Relic, "RELIC.STARTER", null, ProgressiveStarterTier.Basic));
    }

    [Fact]
    public void UnknownWireKindOrReasonCannotFallThroughToRelicOrInitialization()
    {
        Assert.Throws<InvalidOperationException>(() => StarterProgression.FromSaved(Recipe(), (StarterKind)99));
        Assert.Throws<InvalidOperationException>(() => StarterProgression.Plan(Captured(0), Captured(0), (StarterContext)99, ProgressiveStarterTier.Basic));
    }
}
