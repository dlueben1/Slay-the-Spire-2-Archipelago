using System.Text.Json;
using StS2AP.Domain;
using StS2AP.Persistence;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class MirroredRewardTests
{
    private static ApMirroredRewardSpec Card() => new()
    {
        ApSlotId = 7, ReceivedItemIndex = 42, OwnerNetId = 123,
        Kind = ApMirroredRewardKind.Card, CardRewardActIndex = 1,
        CardHasBeenRevealed = true, MaterializationStrategyId = "ap_rng_replicated_card_v1",
        SerializedModels = ["{\"id\":\"CARD.A\"}", "{\"id\":\"CARD.B\"}"],
        SenderName = "sender", FoundLocation = "location",
    };

    private static CardRewardData AsCard(MirroredReward reward) =>
        reward.Shape is CardRewardData card ? card : throw new InvalidOperationException();

    [Fact]
    public void ExistingWireJsonRoundTripsWithoutDomainSerialization()
    {
        const string json = """
            {"ApSlotId":7,"ReceivedItemIndex":42,"OwnerNetId":123,
             "Kind":0,"ItemName":"cards","SenderName":"sender","FoundLocation":"location",
             "IsRareCardReward":false,"CardRewardActIndex":1,"CardCanReroll":true,
             "CardHasBeenRevealed":true,"MaterializationStrategyId":"ap_rng_replicated_card_v1",
             "SerializedModels":["{\"id\":\"CARD.A\"}","{\"id\":\"CARD.B\"}"]}
            """;
        var wire = JsonSerializer.Deserialize<ApMirroredRewardSpec>(json)!;
        string original = JsonSerializer.Serialize(wire);
        MirroredReward reward = MirroredReward.Decode(wire, 3);
        CardRewardData card = AsCard(reward);
        Assert.True(card.Configuration.HasBeenRevealed);
        Assert.True(card.Configuration.CanReroll);
        Assert.Equal(1, card.Configuration.Recipe.ActIndex);
        Assert.Equal("7:42", reward.Origin.ReceiptIdentity);
        Assert.Equal(original, JsonSerializer.Serialize(wire));
        Assert.Equal(wire.SerializedModels, card.Models);
    }

    [Fact]
    public void MutatingWireCannotChangeExecutionSnapshot()
    {
        ApMirroredRewardSpec wire = Card();
        MirroredReward reward = MirroredReward.Decode(wire, 3);
        CardRewardData card = AsCard(reward);
        string first = card.Models[0];
        wire.SerializedModels[0] = "{}";
        wire.Kind = ApMirroredRewardKind.Potion;
        wire.ReceivedItemIndex = 0;
        wire.SenderName = "changed";
        Assert.Equal(first, card.Models[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)card.Models)[0] = "mutation");
        Assert.Equal(42, reward.Origin.ReceivedItemIndex);
        Assert.Equal("sender", reward.Origin.SenderName);
        Assert.Same(card, AsCard(reward));
    }

    [Fact]
    public void SavedRevealedCardsRestoreWithoutReroll()
    {
        var saved = new ApCardAssignmentState
        {
            SerializedCards = Card().SerializedModels, CanReroll = true,
            IsRare = false, RewardActIndex = null, HasBeenRevealed = true,
            MaterializationStrategyId = "ap_rng_replicated_card_v1",
        };
        // Exercise the production save decoder with its actual snake_case JSON contract.
        string json = JsonSerializer.Serialize(saved);
        Assert.Contains("\"has_been_revealed\":true", json);
        saved = JsonSerializer.Deserialize<ApCardAssignmentState>(json)!;
        var reward = MirroredReward.DecodeSavedCardAssignment(42, saved, 123);
        CardRewardData card = reward.Card;
        Assert.Equal(42, reward.Origin.ReceivedItemIndex);
        Assert.Equal(123UL, reward.Origin.OwnerNetId);
        Assert.True(card.Configuration.HasBeenRevealed);
        Assert.True(card.Configuration.CanReroll);
        Assert.Null(card.Configuration.Recipe.ActIndex);
        Assert.Equal(saved.SerializedCards, card.Models);
        Assert.Equal("ap_rng_replicated_card_v1", card.Configuration.Policy.StrategyId);
        Assert.Equal(RewardMaterialization.ReplicatedCard, card.Configuration.Policy);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("broken")]
    [InlineData("")]
    [InlineData(null)]
    public void MalformedModelJsonIsRejectedAtTheCodec(string? json)
    {
        var spec = Card();
        spec.SerializedModels = [json!];
        Assert.Contains("7:42", Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(spec, 3)).Message);
        var saved = new ApCardAssignmentState { SerializedCards = [json!] };
        Assert.Contains("0:42", Assert.Throws<InvalidOperationException>(() =>
            MirroredReward.DecodeSavedCardAssignment(42, saved, 123)).Message);
    }

    [Fact]
    public void SavedCardDecoderPreservesValidationAndSnapshotIsolation()
    {
        var saved = new ApCardAssignmentState { SerializedCards = ["{}"],
            HasBeenRevealed = true, MaterializationStrategyId = "ap_rng_replicated_card_v1" };
        var restored = MirroredReward.DecodeSavedCardAssignment(42, saved, 123);
        saved.SerializedCards[0] = "{\"changed\":true}";
        Assert.Equal("{}", restored.Card.Models[0]);

        Assert.Throws<InvalidOperationException>(() => MirroredReward.DecodeSavedCardAssignment(-1, saved, 123));
        saved.SerializedCards.Clear();
        Assert.Throws<InvalidOperationException>(() => MirroredReward.DecodeSavedCardAssignment(42, saved, 123));
        saved.SerializedCards.Add("{}");
        saved.IsRare = true;
        saved.RewardActIndex = 1;
        Assert.Throws<InvalidOperationException>(() => MirroredReward.DecodeSavedCardAssignment(42, saved, 123));
        saved.RewardActIndex = null;
        saved.HasBeenRevealed = false;
        Assert.Throws<InvalidOperationException>(() => MirroredReward.DecodeSavedCardAssignment(42, saved, 123));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("replica_native_v1")]
    [InlineData("ap_rng_owner_final_v1")]
    public void RejectedStrategiesNameTheirReceipt(string strategy)
    {
        var spec = Card();
        spec.MaterializationStrategyId = strategy;
        Assert.Contains("7:42",
            Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(spec, 3)).Message);
    }

    [Theory]
    [InlineData(ApMirroredRewardKind.Potion, 1)]
    [InlineData(ApMirroredRewardKind.Relic, 1)]
    [InlineData(ApMirroredRewardKind.Bonus, 1)]
    [InlineData(ApMirroredRewardKind.Ancient, 3)]
    [InlineData(ApMirroredRewardKind.Unavailable, 0)]
    public void OtherRewardKindsUseTheirNativePayload(ApMirroredRewardKind kind, int count)
    {
        var spec = Card();
        spec.Kind = kind;
        spec.MaterializationStrategyId = "ap_rng_owner_final_v1";
        spec.SerializedModels = Enumerable.Repeat("{}", count).ToList();
        spec.UnavailableReason = "No valid Ancient relic choice is available for this receipt.";
        MirroredReward reward = MirroredReward.Decode(spec, 3);
        Assert.Equal(kind.ToString(), reward.Shape switch
        {
            CardRewardData => "Card",
            PotionRewardData => "Potion",
            MirroredRewardShape.Relic => "Relic",
            MirroredRewardShape.AncientChoice => "Ancient",
            MirroredRewardShape.Unavailable => "Unavailable",
            MirroredRewardShape.Bonus => "Bonus",
        });
        Assert.Equal(kind == ApMirroredRewardKind.Relic, reward.IsRelic);
    }

    [Fact]
    public void MissingEntryAndUnknownKindFailBeforeNativeExecution()
    {
        Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(null!, 3));
        var spec = Card();
        spec.Kind = (ApMirroredRewardKind)100;
        Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(spec, 3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ap_rng_owner_final_v1")]
    [InlineData("replica_native_v1")]
    public void SavedCardStrategyMustBeCurrentWithoutFallback(string? strategy)
    {
        var saved = new ApCardAssignmentState
        {
            SerializedCards = Card().SerializedModels, HasBeenRevealed = true,
            MaterializationStrategyId = strategy!,
        };
        Assert.Contains("0:42", Assert.Throws<InvalidOperationException>(() =>
            MirroredReward.DecodeSavedCardAssignment(42, saved, 123)).Message);
    }

    [Theory]
    [InlineData(ApMirroredRewardKind.Potion, 0)]
    [InlineData(ApMirroredRewardKind.Potion, 2)]
    [InlineData(ApMirroredRewardKind.Relic, 0)]
    [InlineData(ApMirroredRewardKind.Relic, 2)]
    [InlineData(ApMirroredRewardKind.Ancient, 2)]
    [InlineData(ApMirroredRewardKind.Ancient, 4)]
    [InlineData(ApMirroredRewardKind.Unavailable, 1)]
    [InlineData(ApMirroredRewardKind.Bonus, 0)]
    [InlineData(ApMirroredRewardKind.Bonus, 2)]
    public void InvalidRewardShapeIsRejectedBeforeExecution(ApMirroredRewardKind kind, int count)
    {
        var spec = Card();
        spec.Kind = kind;
        spec.MaterializationStrategyId = "ap_rng_owner_final_v1";
        spec.SerializedModels = Enumerable.Repeat("{}", count).ToList();
        spec.UnavailableReason = "No choices";
        Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(spec, 3));
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, 2, true)]
    [InlineData(false, null, true)]
    [InlineData(true, 0, false)]
    [InlineData(false, -1, false)]
    public void RecipeIsRareOrAStableActOrTheCurrentAct(bool isRare, int? act, bool valid)
    {
        var spec = Card();
        spec.IsRareCardReward = isRare;
        spec.CardRewardActIndex = act;
        if (!valid)
        {
            Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(spec, 3));
            return;
        }
        CardRecipe recipe = AsCard(MirroredReward.Decode(spec, 3)).Configuration.Recipe;
        Assert.Equal(isRare, recipe.IsRareReward);
        Assert.Equal(act, recipe.ActIndex);
    }

    [Fact]
    public void DeferredCardsCannotClaimRerollsRevealedStateOrAnotherStrategy()
    {
        static ApMirroredRewardSpec Pending()
        {
            var spec = Card();
            spec.SerializedModels = [];
            spec.CardHasBeenRevealed = false;
            return spec;
        }
        Assert.True(AsCard(MirroredReward.Decode(Pending(), 3)).IsDeferred);
        var revealed = Pending();
        revealed.CardHasBeenRevealed = true;
        var reroll = Pending();
        reroll.CardCanReroll = true;
        var ownerFinal = Pending();
        ownerFinal.MaterializationStrategyId = "ap_rng_owner_final_v1";
        foreach (var invalid in new[] { revealed, reroll, ownerFinal })
            Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(invalid, 3));
    }

    [Fact]
    public void ReplicatedStrategyRequiresRevealedFinalCardsAndCannotDescribePotions()
    {
        var unrevealed = Card();
        unrevealed.CardHasBeenRevealed = false;
        Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(unrevealed, 3));
        var potion = Card();
        potion.Kind = ApMirroredRewardKind.Potion;
        potion.SerializedModels = ["{}"];
        Assert.Throws<InvalidOperationException>(() => MirroredReward.Decode(potion, 3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("REPLICA_NATIVE_V1")]
    [InlineData("AP_RNG_REPLICATED_CARD_V1")]
    [InlineData("ap_rng_replicated_card_v1 ")]
    [InlineData("replica_native_v2")]
    public void StrategyIdsAreReadExactlyWithoutNormalizationOrFallback(string? strategy)
    {
        Assert.Null(RewardMaterialization.FromStrategyId(strategy));
        Assert.Equal(RewardMaterialization.ReplicatedCard, RewardMaterialization.FromStrategyId("ap_rng_replicated_card_v1"));
        Assert.Equal("ap_rng_owner_final_v1", RewardMaterialization.OwnerFinal.StrategyId);
    }
}
