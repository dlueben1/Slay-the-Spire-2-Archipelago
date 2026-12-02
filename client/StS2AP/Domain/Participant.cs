using System.Diagnostics.CodeAnalysis;

namespace StS2AP.Domain;

/// <summary>
/// The AP identity source for one player in an STS multiplayer run. The numbers are save and
/// lobby wire values and must not change; values read from a save or lobby may be undefined.
/// </summary>
public enum ApParticipationKind
{
    VanillaGuest = 0,
    OwnApSlot = 1,
}

public enum SlotIdentityError
{
    Incomplete,
    Invalid,
}

/// <summary>Game-independent room/team/slot value. Server-qualified ownership stays in the session type.</summary>
public sealed record ParticipantSlot
{
    private ParticipantSlot(string roomSeed, int apTeamId, int apSlotId)
    {
        RoomSeed = roomSeed;
        ApTeamId = apTeamId;
        ApSlotId = apSlotId;
    }

    public string RoomSeed { get; }

    public int ApTeamId { get; }

    public int ApSlotId { get; }

    public override string ToString() => $"{RoomSeed}/ap-team-{ApTeamId}/ap-slot-{ApSlotId}";

    /// <summary>Missing fields are Incomplete; present but blank or negative fields are Invalid.</summary>
    public static bool TryDecode(string? seed, int? team, int? slot,
        [NotNullWhen(true)] out ParticipantSlot? result, out SlotIdentityError error)
    {
        result = null;
        error = SlotIdentityError.Incomplete;
        if (seed == null || team is not { } teamId || slot is not { } slotId)
            return false;
        error = SlotIdentityError.Invalid;
        if (string.IsNullOrWhiteSpace(seed) || teamId < 0 || slotId < 0)
            return false;
        result = new ParticipantSlot(seed, teamId, slotId);
        return true;
    }
}

/// <summary>Untrusted save/lobby identity fields.</summary>
public sealed record ParticipationInput
{
    public ApParticipationKind Kind { get; set; }

    public string? RoomSeed { get; set; }

    public int? ApTeamId { get; set; }

    public int? ApSlotId { get; set; }
}

/// <summary>A participant who plays without an AP slot of their own.</summary>
public sealed record GuestParticipant;

/// <summary>A participant bound to their own AP room/team/slot.</summary>
public sealed record OwnSlotParticipant(ParticipantSlot Slot);

public union ParticipantIdentity(GuestParticipant, OwnSlotParticipant)
{
    public ApParticipationKind Kind => this switch
    {
        GuestParticipant => ApParticipationKind.VanillaGuest,
        OwnSlotParticipant => ApParticipationKind.OwnApSlot,
    };
}

/// <summary>Preparation still in progress. Codes are lobby wire values and must not change.</summary>
public enum PreparationBlocker
{
    MissingContribution,
    MissingIdentity,
    MissingSettings,
    MissingHistory,
}

public static class PreparationBlockerExtensions
{
    extension(PreparationBlocker blocker)
    {
        public string Code => blocker switch
        {
            PreparationBlocker.MissingContribution => "missing-ap-contribution",
            PreparationBlocker.MissingIdentity => "incomplete-ap-identity",
            PreparationBlocker.MissingSettings => "ap-settings-incomplete",
            PreparationBlocker.MissingHistory => "ap-history-incomplete",
            _ => throw new ArgumentOutOfRangeException(nameof(blocker), blocker, "Unknown preparation blocker."),
        };
    }
}

/// <summary>Why a contribution can never become ready. Codes are lobby wire values and must not change.</summary>
public sealed record ContributionRejection(string Code, string Description);

/// <summary>Borrowed input for synchronous validation. Collections must stay stable during Evaluate.</summary>
public sealed record ParticipantContributionInput
{
    public int SchemaVersion { get; set; }

    public ParticipationInput? Participation { get; set; }

    public bool HasSettings { get; set; }

    public bool ReceiptSourceReady { get; set; }

    /// <summary>Receipt lists are untrusted and may be null; validation rejects them.</summary>
    public IEnumerable<KeyValuePair<long, IReadOnlyList<int>>>? RelicReceipts { get; set; }

    public IReadOnlyDictionary<long, int>? ProgressiveAncients { get; set; }
}

/// <summary>A decision about the current input, not a retained contribution or a launch authorization.</summary>
public union ContributionReadiness(
    ContributionReadiness.Ready,
    ContributionReadiness.Waiting,
    ContributionReadiness.Rejected)
{
    public sealed record Ready(ParticipantIdentity Participant);

    public sealed record Waiting(PreparationBlocker Blocker);

    public sealed record Rejected(ContributionRejection Rejection);

    /// <summary>Null when ready; otherwise the text shown for the player in the lobby.</summary>
    public string? Blocker => this switch
    {
        Ready => null,
        Waiting waiting => waiting.Blocker.Code,
        Rejected rejected => $"{rejected.Rejection.Code}: {rejected.Rejection.Description}",
    };

    private static readonly ContributionRejection InvalidIdentity =
        new("invalid-ap-identity", "invalid AP room/team/slot identity");

    private static ContributionReadiness Reject(string code, string description) =>
        new Rejected(new ContributionRejection(code, description));

    private static bool HasValidReceipts(ParticipantContributionInput input)
    {
        var indexes = new HashSet<int>();
        bool valid = true;
        foreach ((long character, IReadOnlyList<int>? receipts) in input.RelicReceipts!)
        {
            if (character < 1L || receipts == null)
            {
                valid = false;
                continue;
            }
            foreach (int index in receipts)
            {
                if (index < 0 || !indexes.Add(index))
                    valid = false;
            }
        }
        foreach ((long character, int count) in input.ProgressiveAncients!)
        {
            if (character < 1L || count < 0)
                valid = false;
        }
        return valid;
    }

    /// <summary>Evaluates one current contribution, not the whole roster and not the player's Ready click.</summary>
    public static ContributionReadiness Evaluate(int expectedSchema, ParticipantContributionInput? input)
    {
        if (input == null)
            return new Waiting(PreparationBlocker.MissingContribution);
        if (input.SchemaVersion != expectedSchema)
            return Reject($"unsupported-ap-run-schema-{input.SchemaVersion}", $"unsupported AP run schema {input.SchemaVersion}");
        if (input.Participation is not { } participation)
            return new Rejected(InvalidIdentity);
        if (!Enum.IsDefined(participation.Kind))
            return Reject("unsupported-ap-participation", $"unsupported AP participation {(int)participation.Kind}");
        if (participation.Kind == ApParticipationKind.VanillaGuest)
            return new Ready(new GuestParticipant());

        if (!ParticipantSlot.TryDecode(participation.RoomSeed, participation.ApTeamId, participation.ApSlotId,
                out ParticipantSlot? slot, out SlotIdentityError error))
        {
            return error == SlotIdentityError.Incomplete
                ? new Waiting(PreparationBlocker.MissingIdentity)
                : new Rejected(InvalidIdentity);
        }
        if (!input.HasSettings)
            return new Waiting(PreparationBlocker.MissingSettings);
        if (!input.ReceiptSourceReady)
            return new Waiting(PreparationBlocker.MissingHistory);
        if (input.RelicReceipts == null || input.ProgressiveAncients == null)
            return Reject("invalid-ap-history", "Missing initial receipt collections.");
        if (!HasValidReceipts(input))
            return Reject("invalid-ap-history", "Invalid character, receipt index, duplicate receipt, or Ancient count.");
        return new Ready(new OwnSlotParticipant(slot));
    }
}

public static class ParticipantResume
{
    /// <summary>
    /// Matches a saved participant against the one this process prepared. Deliberately independent
    /// of connection status, settings readiness, and live receipt history.
    /// </summary>
    public static bool TryMatch(int expectedSchema, int savedSchema, ParticipationInput? saved, ParticipationInput? current,
        out ParticipantIdentity identity, out string failure)
    {
        string? reason = Failure(expectedSchema, savedSchema, saved, current, out ParticipantSlot? savedSlot);
        failure = reason ?? string.Empty;
        identity = reason != null ? default
            : savedSlot == null ? new GuestParticipant()
            : new OwnSlotParticipant(savedSlot);
        return reason == null;
    }

    private static string? Failure(int expectedSchema, int savedSchema, ParticipationInput? saved, ParticipationInput? current,
        out ParticipantSlot? savedSlot)
    {
        savedSlot = null;
        if (savedSchema != expectedSchema)
            return "This multiplayer save uses an unsupported schema. Start a new campaign.";
        if (saved == null)
            return "the saved AP slot identity is incomplete or invalid";
        if (current == null)
            return "the currently prepared AP slot identity is incomplete or invalid";
        if (!Enum.IsDefined(saved.Kind))
            return $"unsupported saved participation {(int)saved.Kind}";
        if (!Enum.IsDefined(current.Kind))
            return $"unsupported current participation {(int)current.Kind}";
        if (saved.Kind != current.Kind)
            return $"saved participation is {saved.Kind}, but this process entered as {current.Kind}";
        if (saved.Kind == ApParticipationKind.VanillaGuest)
            return null;

        if (!ParticipantSlot.TryDecode(saved.RoomSeed, saved.ApTeamId, saved.ApSlotId, out savedSlot, out _))
            return "the saved AP slot identity is incomplete or invalid";
        if (!ParticipantSlot.TryDecode(current.RoomSeed, current.ApTeamId, current.ApSlotId, out ParticipantSlot? currentSlot, out _))
            return "the currently prepared AP slot identity is incomplete or invalid";
        if (savedSlot != currentSlot)
            return $"saved={savedSlot}, prepared={currentSlot}";
        return null;
    }
}
