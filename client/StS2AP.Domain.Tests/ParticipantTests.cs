using StS2AP.Domain;
using Xunit;

namespace StS2AP.Domain.Tests;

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

    private static ContributionReadiness Evaluate(ParticipantContributionInput? input) =>
        ContributionReadiness.Evaluate(9, input);

    private static string Outcome(ContributionReadiness readiness) => readiness switch
    {
        ContributionReadiness.Ready => "ready",
        ContributionReadiness.Waiting waiting => waiting.Blocker.Code,
        ContributionReadiness.Rejected rejected => rejected.Error.Code,
    };

    private static ParticipantIdentity Ready(ParticipantContributionInput input) => Evaluate(input) switch
    {
        ContributionReadiness.Ready(var participant) => participant,
        ContributionReadiness.Waiting waiting => throw new Exception(waiting.Blocker.Code),
        ContributionReadiness.Rejected rejected => throw new Exception(rejected.Error.Description),
    };

    [Fact]
    public void MissingContributionIsWaitingWhileExplicitVanillaNeedsNoApPayload()
    {
        Assert.Equal("missing-ap-contribution", Outcome(Evaluate(null)));
        var vanilla = Input() with
        {
            Participation = Identity(0, null, -1, -1),
            HasSettings = false,
            ReceiptSourceReady = false,
            RelicReceipts = null,
            ProgressiveAncients = null,
        };
        Assert.Equal(ApParticipationKind.VanillaGuest, Ready(vanilla).Kind);
    }

    [Fact]
    public void AllCombinationsOfIndependentlyArrivingPrerequisitesPreserveBlockerPriority()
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
            Assert.Equal(expected, Outcome(Evaluate(candidate)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SchemaIsCheckedEvenForAVanillaGuest(int kind)
    {
        Assert.Equal("unsupported-ap-run-schema-8",
            Outcome(Evaluate(Input() with { SchemaVersion = 8, Participation = Identity(kind, "seed", 0, 1) })));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(99)]
    public void UnknownParticipationCannotBecomeAGuest(int kind)
    {
        Assert.Equal("unsupported-ap-participation",
            Outcome(Evaluate(Input() with { Participation = Identity(kind, "seed", 0, 1) })));
    }

    [Theory]
    [InlineData("", 0, 1)]
    [InlineData(" ", 0, 1)]
    [InlineData("seed", -1, 1)]
    [InlineData("seed", 0, -1)]
    public void PresentButInvalidIdentityIsRejectedRatherThanReportedAsPreparation(string seed, int team, int slot)
    {
        Assert.Equal("invalid-ap-identity",
            Outcome(Evaluate(Input() with { Participation = Identity(1, seed, team, slot) })));
    }

    [Fact]
    public void ReceiptValidationLeavesInputUnchangedAndReevaluatesLaterMutations()
    {
        var indexes = new List<int> { 1, 4 };
        var relics = new Dictionary<long, IReadOnlyList<int>> { [1L] = indexes };
        var candidate = Input() with { RelicReceipts = relics };
        Assert.Equal("ready", Outcome(Evaluate(candidate)));
        Assert.Same(indexes, relics[1L]);
        Assert.Equal([1, 4], indexes);
        indexes[1] = 1;
        Assert.Equal("invalid-ap-history", Outcome(Evaluate(candidate)));
    }

    [Fact]
    public void ReceiptIndexesCannotBeAssignedToTwoCharacters()
    {
        var receipts = new Dictionary<long, IReadOnlyList<int>> { [1L] = [7], [2L] = [7] };
        Assert.Equal("invalid-ap-history", Outcome(Evaluate(Input() with { RelicReceipts = receipts })));
    }

    [Fact]
    public void InvalidReceiptMapsAreRejectedOnlyOnceHistoryIsPrepared()
    {
        var candidate = Input() with { RelicReceipts = null, ProgressiveAncients = null };
        Assert.Equal("ap-history-incomplete", Outcome(Evaluate(candidate with { ReceiptSourceReady = false })));
        Assert.Equal("invalid-ap-history", Outcome(Evaluate(candidate)));
        var invalidCounts = new Dictionary<long, int> { [0L] = -1 };
        Assert.Equal("invalid-ap-history", Outcome(Evaluate(Input() with { ProgressiveAncients = invalidCounts })));
    }

    [Fact]
    public void AllSavedAndCurrentParticipationCombinationsAreExplicit()
    {
        foreach (int savedKind in new[] { 0, 1 })
        foreach (int currentKind in new[] { 0, 1 })
        {
            var result = ParticipantResume.Match(9, 9, Identity(savedKind, "seed", 0, 1), Identity(currentKind, "seed", 0, 1));
            Assert.Equal(savedKind == currentKind, result.IsOk);
            switch (result)
            {
                case Ok<ParticipantIdentity>(var matched):
                    Assert.Equal(savedKind, (int)matched.Kind);
                    break;
                case Error<ParticipantResumeError>(ParticipantResumeError.ParticipationMismatch):
                    break;
                default:
                    throw new Exception($"Unexpected resume result {result.Value}");
            }
        }
    }

    [Fact]
    public void ResumeIdentityDoesNotRequireFreshLobbySettingsOrHistory()
    {
        var candidate = Input() with { HasSettings = false, ReceiptSourceReady = false };
        Assert.Equal("ap-settings-incomplete", Outcome(Evaluate(candidate)));
        Assert.True(ParticipantResume.Match(9, 9, candidate.Participation, candidate.Participation).IsOk);
        var guest = Identity(0, null, -1, -1);
        Assert.True(ParticipantResume.Match(9, 9, guest, guest).IsOk);
    }

    [Fact]
    public void ResumeRejectsUnknownSchemasKindsAndMissingOrMalformedIdentities()
    {
        var valid = Identity(1, "seed", 0, 1);
        Assert.True(ParticipantResume.Match(9, 8, valid, valid).IsError);
        foreach (var invalid in new[]
                 {
                     Identity(-1, "seed", 0, 1), Identity(2, "seed", 0, 1),
                     Identity(1, null, 0, 1), Identity(1, " ", 0, 1), Identity(1, "seed", -1, 1),
                     valid with { ApSlotId = null },
                 })
        {
            Assert.True(ParticipantResume.Match(9, 9, invalid, valid).IsError);
            Assert.True(ParticipantResume.Match(9, 9, valid, invalid).IsError);
        }
    }

    /// <summary>
    /// Replaces the former FsCheck property with a fixed grid: equal and unequal teams and slots,
    /// including the largest ID, with seeds that differ only by case.
    /// </summary>
    [Fact]
    public void OwnSlotResumeMatchesExactlyRoomTeamAndSlot()
    {
        int[] ids = [0, 1, 2, int.MaxValue];
        foreach (int teamA in ids)
        foreach (int slotA in ids)
        foreach (int teamB in ids)
        foreach (int slotB in ids)
        foreach (bool sameSeed in new[] { false, true })
        {
            string seedB = sameSeed ? "seed" : "SEED";
            var result = ParticipantResume.Match(9, 9, Identity(1, "seed", teamA, slotA), Identity(1, seedB, teamB, slotB));
            Assert.Equal(sameSeed && teamA == teamB && slotA == slotB, result.IsOk);
        }
    }
}
