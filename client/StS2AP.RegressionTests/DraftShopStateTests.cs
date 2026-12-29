using System.Text.Json;
using StS2AP.Utils;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class DraftShopStateTests
{
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(14, 1, 0, 0)]
    [InlineData(15, 0, 0, 1)]
    [InlineData(0, 2, 0, 1)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(31, 5, 2, 6)]
    [InlineData(60, 8, 4, DraftRunRecord.MaxTokens)]
    public void EarnedTokensCombineFloorsElitesAndBossesUpToCap(int floor, int elites, int bosses, int expected)
    {
        var record = new DraftRunRecord(floor, elites, bosses);
        Assert.Equal(expected, record.EarnedTokens);
    }

    [Fact]
    public void RunRecordRoundTripsWithoutSerializingDerivedTokenCount()
    {
        var runs = new Dictionary<long, DraftRunRecord>
        {
            [1000L] = new(Floor: 34, Elites: 3, Bosses: 2, TemporarySpent: 1),
        };
        string json = JsonSerializer.Serialize(runs);
        Assert.DoesNotContain(nameof(DraftRunRecord.EarnedTokens), json);

        var restored = JsonSerializer.Deserialize<Dictionary<long, DraftRunRecord>>(json)!;
        Assert.Equal(runs[1000L], restored[1000L]);
        Assert.Equal(5, restored[1000L].EarnedTokens);
    }
}
