using StS2AP.Domain;
using Xunit;

namespace StS2AP.Domain.Tests;

public sealed class MirroredRewardTests
{
    private static MirroredRewardInput Input(RewardInputKind kind) => new()
    {
        Kind = kind,
        Origin = new RewardOrigin(4, 17, 42UL, "Reward", "Sender", "Location"),
        IsRare = false,
        ActIndex = 1,
        Revealed = kind == RewardInputKind.Card,
        CanReroll = false,
        Strategy = kind == RewardInputKind.Card ? "ap_rng_replicated_card_v1" : "ap_rng_owner_final_v1",
        Models = ["model"],
        UnavailableReason = "",
    };

    private static T Require<T>(Result<T, RewardDecodeError> result) => result switch
    {
        Ok<T>(var value) => value,
        var error => throw new Exception($"Expected a value, got {error.Value}"),
    };

    private static MirroredReward Decode(MirroredRewardInput input) => Require(MirroredReward.Decode(input, 3));

    private static CardRewardData Card(MirroredReward reward) => Assert.IsType<CardRewardData>(reward.Shape.Value);

    [Theory]
    [InlineData(RewardInputKind.Potion, 0)]
    [InlineData(RewardInputKind.Potion, 2)]
    [InlineData(RewardInputKind.Relic, 0)]
    [InlineData(RewardInputKind.Relic, 2)]
    [InlineData(RewardInputKind.Ancient, 2)]
    [InlineData(RewardInputKind.Ancient, 4)]
    [InlineData(RewardInputKind.Unavailable, 1)]
    [InlineData(RewardInputKind.Bonus, 0)]
    [InlineData(RewardInputKind.Bonus, 2)]
    public void InvalidRewardShapeIsRejectedBeforeExecution(RewardInputKind kind, int count)
    {
        var input = Input(kind) with { Models = Enumerable.Repeat("model", count).ToArray(), UnavailableReason = "No choices" };
        Assert.True(MirroredReward.Decode(input, 3).IsError);
    }

    [Fact]
    public void RecipeDistinguishesRareMappedActAndCurrentActFallback()
    {
        var rare = Require(CardRecipe.Decode(true, null));
        var mapped = Require(CardRecipe.Decode(false, 2));
        var current = Require(CardRecipe.Decode(false, null));
        Assert.True(rare.IsRareReward);
        Assert.False(current.IsRareReward);
        Assert.Equal(2, mapped.ActIndex);
        Assert.Null(current.ActIndex);
        Assert.True(CardRecipe.Decode(true, 0).IsError);
        Assert.True(CardRecipe.Decode(false, -1).IsError);
    }

    [Fact]
    public void SnapshotCopiesModelsAndExposesNoMutableCollections()
    {
        string?[] models = ["original"];
        var decoded = Card(Decode(Input(RewardInputKind.Card) with { Models = models }));
        models[0] = "changed";
        Assert.Equal("original", decoded.Models[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)decoded.Models)[0] = "mutation");
    }

    [Fact]
    public void MalformedNullableBoundaryValuesAreRejected()
    {
        var card = Input(RewardInputKind.Card);
        foreach (var value in new[]
                 {
                     card with { Models = null },
                     card with { Models = [null] },
                     card with { Origin = new RewardOrigin(1, -1, 0UL, "", "", "") },
                     card with { Origin = null },
                     card with { Strategy = null },
                     card with { Kind = default },
                 })
        {
            Assert.True(MirroredReward.Decode(value, 3).IsError);
            Assert.True(MirroredReward.DecodeCard(value).IsError);
        }
        Assert.True(MirroredReward.Decode(null, 3).IsError);
        Assert.True(MirroredReward.DecodeCard(null).IsError);
    }

    [Fact]
    public void CardDecoderRejectsOtherRewardKindsAndEmptyChoices()
    {
        foreach (var kind in new[]
                 {
                     RewardInputKind.Potion, RewardInputKind.Relic, RewardInputKind.Ancient,
                     RewardInputKind.Unavailable, RewardInputKind.Bonus,
                 })
            Assert.True(MirroredReward.DecodeCard(Input(kind)).IsError);
        Assert.True(MirroredReward.DecodeCard(Input(RewardInputKind.Card) with { Models = [] }).IsError);
    }

    [Fact]
    public void UnopenedMenuCardsCarryOnlyARecipeAndCannotBeSavedAsAssignments()
    {
        var pending = Input(RewardInputKind.Card) with { Models = [], Revealed = false };
        var decoded = Card(Decode(pending));
        Assert.True(decoded.IsDeferred);
        Assert.False(decoded.Configuration.HasBeenRevealed);
        Assert.True(MirroredReward.DecodeCard(pending).IsError);
    }

    [Fact]
    public void DeferredCardsCannotClaimRerollsRevealedStateOrLegacyGeneration()
    {
        var pending = Input(RewardInputKind.Card) with { Models = [], Revealed = false };
        foreach (var invalid in new[]
                 {
                     pending with { Revealed = true },
                     pending with { CanReroll = true },
                     pending with { Strategy = "replica_native_v1" },
                     pending with { Strategy = "ap_rng_owner_final_v1" },
                 })
            Assert.True(MirroredReward.Decode(invalid, 3).IsError);
    }

    [Fact]
    public void ReplicatedStrategyRequiresRevealedFinalCardsAndCannotDescribePotions()
    {
        var replicated = Input(RewardInputKind.Card) with { Revealed = false };
        Assert.True(MirroredReward.Decode(replicated, 3).IsError);
        Assert.True(MirroredReward.Decode(replicated with { Revealed = true }, 3).IsOk);
        Assert.True(MirroredReward.Decode(replicated with { Kind = RewardInputKind.Potion }, 3).IsError);
    }

    [Fact]
    public void OwnerFinalCardAssignmentsAreRejectedBeforeExecution()
    {
        var old = Input(RewardInputKind.Card) with { Strategy = "ap_rng_owner_final_v1" };
        Assert.True(MirroredReward.Decode(old, 3).IsError);
        Assert.True(MirroredReward.DecodeCard(old).IsError);
    }
}
