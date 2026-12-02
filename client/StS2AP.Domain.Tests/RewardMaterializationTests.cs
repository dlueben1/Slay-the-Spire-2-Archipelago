using StS2AP.Domain;
using Xunit;

namespace StS2AP.Domain.Tests;

public sealed class RewardMaterializationTests
{
    private static RewardMaterialization Decode(string strategy) => RewardMaterialization.Decode(strategy) switch
    {
        Ok<RewardMaterialization>(var policy) => policy,
        var error => throw new Exception($"Expected valid assignment provenance, got {error.Value}"),
    };

    [Fact]
    public void OwnerFinalAndReplicatedCardRetainDistinctProvenance()
    {
        var owner = Decode("ap_rng_owner_final_v1");
        var replicated = Decode("ap_rng_replicated_card_v1");
        Assert.Equal("ap_rng_owner_final_v1", owner.StrategyId);
        Assert.Equal("ap_rng_replicated_card_v1", replicated.StrategyId);
        Assert.NotEqual(owner, replicated);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("REPLICA_NATIVE_V1")]
    [InlineData("replica_native_v1")]
    [InlineData("replica_native_v1 ")]
    [InlineData("replica_native_v2")]
    public void MalformedStrategyIsRejectedWithoutNormalizationOrFallback(string? strategy)
    {
        var result = RewardMaterialization.Decode(strategy);
        var error = Assert.IsType<Error<UnknownMaterializationStrategy>>(result.Value);
        Assert.Equal(strategy, error.Value.WireId);
    }
}
