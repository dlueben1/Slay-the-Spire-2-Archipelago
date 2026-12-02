using StS2AP.Domain;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class ParticipantInteropTests
{
    [Theory]
    [InlineData(ApParticipationKind.VanillaGuest, 0)]
    [InlineData(ApParticipationKind.OwnApSlot, 1)]
    public void ParticipationKindsKeepTheirWireNumbers(ApParticipationKind kind, int wire)
    {
        Assert.Equal(wire, (int)kind);
    }

    [Fact]
    public void CSharpNullAndMissingNullableIdsAreWaitingInsteadOfImplicitVanilla()
    {
        Assert.Equal("missing-ap-contribution", Blocker(ContributionReadiness.Evaluate(9, null)));
        var input = new ParticipantContributionInput
        {
            SchemaVersion = 9,
            Participation = new ParticipationInput { Kind = ApParticipationKind.OwnApSlot, RoomSeed = "seed", ApTeamId = 0 },
            HasSettings = true, ReceiptSourceReady = true,
            RelicReceipts = new Dictionary<long, IReadOnlyList<int>>(),
            ProgressiveAncients = new Dictionary<long, int>(),
        };
        Assert.Equal("incomplete-ap-identity", Blocker(ContributionReadiness.Evaluate(9, input)));
        input.Participation.ApSlotId = 1;
        Assert.Null(Blocker(ContributionReadiness.Evaluate(9, input)));
    }

    [Fact]
    public void ReadyIdentityDoesNotRetainMutableCSharpInputObjects()
    {
        var identity = new ParticipationInput
        {
            Kind = ApParticipationKind.OwnApSlot, RoomSeed = "seed", ApTeamId = 0, ApSlotId = 1,
        };
        var input = new ParticipantContributionInput
        {
            SchemaVersion = 9, Participation = identity,
            HasSettings = true, ReceiptSourceReady = true,
            RelicReceipts = new Dictionary<long, IReadOnlyList<int>>(),
            ProgressiveAncients = new Dictionary<long, int>(),
        };
        var ready = ContributionReadiness.Evaluate(9, input) switch
        {
            ContributionReadiness.Ready(var participant) => participant,
            ContributionReadiness.Waiting => throw new Exception("Waiting"),
            ContributionReadiness.Rejected => throw new Exception("Rejected"),
        };
        identity.Kind = ApParticipationKind.VanillaGuest;
        identity.RoomSeed = "different";
        input.HasSettings = false;
        input.ReceiptSourceReady = false;

        var own = Assert.IsType<OwnSlotParticipant>(ready.Value);
        Assert.Equal("seed", own.Slot.RoomSeed);
        identity.Kind = ApParticipationKind.OwnApSlot;
        Assert.Equal("ap-settings-incomplete", Blocker(ContributionReadiness.Evaluate(9, input)));
    }

    private static string? Blocker(ContributionReadiness readiness) => readiness switch
    {
        ContributionReadiness.Ready => null,
        ContributionReadiness.Waiting waiting => waiting.Blocker.Code,
        ContributionReadiness.Rejected rejected => rejected.Error.Code,
    };
}
