using StS2AP.Domain;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class ParticipantTests
{
    private static ParticipationInput Identity(int kind, string? seed, int? team, int? slot) =>
        new() { Kind = (ApParticipationKind)kind, RoomSeed = seed, ApTeamId = team, ApSlotId = slot };

    private static ParticipantContributionInput Input() => new()
    {
        SchemaVersion = 9,
        Participation = Identity(1, "seed", 0, 1),
        HasSettings = true,
        ReceiptSourceReady = true,
        RelicReceipts = new Dictionary<long, IReadOnlyList<int>>(),
        ProgressiveAncients = new Dictionary<long, int>(),
    };

    private static string Outcome(ParticipantContributionInput? input) =>
        ContributionReadiness.Evaluate(9, input) switch
        {
            ContributionReadiness.Ready => "ready",
            ContributionReadiness.Waiting waiting => waiting.Blocker.Code,
            ContributionReadiness.Rejected rejected => rejected.Rejection.Code,
        };

    private static bool Resumes(ParticipationInput? saved, ParticipationInput? current, int savedSchema = 9) =>
        ParticipantResume.TryMatch(9, savedSchema, saved, current, out _, out _);

    [Theory]
    [InlineData(ApParticipationKind.VanillaGuest, 0)]
    [InlineData(ApParticipationKind.OwnApSlot, 1)]
    public void ParticipationKindsKeepTheirWireNumbers(ApParticipationKind kind, int wire) =>
        Assert.Equal(wire, (int)kind);

    [Fact]
    public void MissingContributionIsWaitingWhileExplicitVanillaNeedsNoApPayload()
    {
        Assert.Equal("missing-ap-contribution", Outcome(null));
        var vanilla = Input() with
        {
            Participation = Identity(0, null, null, null),
            HasSettings = false,
            ReceiptSourceReady = false,
            RelicReceipts = null,
            ProgressiveAncients = null,
        };
        Assert.Equal("ready", Outcome(vanilla));
    }

    [Fact]
    public void IndependentlyArrivingPrerequisitesKeepBlockerPriority()
    {
        foreach (bool hasIdentity in new[] { false, true })
        foreach (bool hasSettings in new[] { false, true })
        foreach (bool hasHistory in new[] { false, true })
        {
            var candidate = Input() with
            {
                Participation = Identity(1, hasIdentity ? "seed" : null, 0, 1),
                HasSettings = hasSettings,
                ReceiptSourceReady = hasHistory,
            };
            string expected =
                !hasIdentity ? "incomplete-ap-identity"
                : !hasSettings ? "ap-settings-incomplete"
                : !hasHistory ? "ap-history-incomplete"
                : "ready";
            Assert.Equal(expected, Outcome(candidate));
        }
    }

    [Theory]
    [InlineData(8, 1, "seed", 0, 1, "unsupported-ap-run-schema-8")]
    [InlineData(8, 0, "seed", 0, 1, "unsupported-ap-run-schema-8")]
    [InlineData(9, -1, "seed", 0, 1, "unsupported-ap-participation")]
    [InlineData(9, 2, "seed", 0, 1, "unsupported-ap-participation")]
    [InlineData(9, 1, " ", 0, 1, "invalid-ap-identity")]
    [InlineData(9, 1, "seed", -1, 1, "invalid-ap-identity")]
    [InlineData(9, 1, "seed", 0, -1, "invalid-ap-identity")]
    public void BadSchemasKindsAndIdentitiesAreRejected(int schema, int kind, string seed, int team, int slot, string code)
    {
        Assert.Equal(code, Outcome(Input() with { SchemaVersion = schema, Participation = Identity(kind, seed, team, slot) }));
    }

    [Fact]
    public void ReceiptHistoryIsValidatedOnlyOnceItIsPrepared()
    {
        var missing = Input() with { RelicReceipts = null, ProgressiveAncients = null };
        Assert.Equal("ap-history-incomplete", Outcome(missing with { ReceiptSourceReady = false }));
        Assert.Equal("invalid-ap-history", Outcome(missing));

        var shared = new Dictionary<long, IReadOnlyList<int>> { [1L] = [7], [2L] = [7] };
        Assert.Equal("invalid-ap-history", Outcome(Input() with { RelicReceipts = shared }));
        var negative = new Dictionary<long, int> { [0L] = -1 };
        Assert.Equal("invalid-ap-history", Outcome(Input() with { ProgressiveAncients = negative }));
    }

    [Fact]
    public void ResumeMatchesKindRoomTeamAndSlotExactly()
    {
        var own = Identity(1, "seed", 0, 1);
        var guest = Identity(0, null, null, null);
        Assert.True(ParticipantResume.TryMatch(9, 9, own, own, out ParticipantIdentity matched, out _));
        Assert.Equal(ApParticipationKind.OwnApSlot, matched.Kind);
        Assert.True(Resumes(guest, guest));
        Assert.False(Resumes(guest, own));
        Assert.False(Resumes(own, guest));
        Assert.False(Resumes(own, own, savedSchema: 8));
        Assert.False(Resumes(own, Identity(1, "SEED", 0, 1)));
        Assert.False(Resumes(own, Identity(1, "seed", 1, 1)));
        Assert.False(Resumes(own, Identity(1, "seed", 0, 2)));
        foreach (var invalid in new[]
                 {
                     Identity(2, "seed", 0, 1), Identity(1, null, 0, 1), Identity(1, " ", 0, 1),
                     Identity(1, "seed", -1, 1), own with { ApSlotId = null },
                 })
        {
            Assert.False(Resumes(invalid, own));
            Assert.False(Resumes(own, invalid));
        }
    }

    [Fact]
    public void ResumeIgnoresLobbySettingsAndHistory()
    {
        var candidate = Input() with { HasSettings = false, ReceiptSourceReady = false };
        Assert.Equal("ap-settings-incomplete", Outcome(candidate));
        Assert.True(Resumes(candidate.Participation, candidate.Participation));
    }
}
