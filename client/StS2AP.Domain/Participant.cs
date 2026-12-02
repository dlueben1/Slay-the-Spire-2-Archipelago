namespace StS2AP.Domain;

/// <summary>The numbers are save and lobby wire values and must not change.</summary>
public enum ParticipantKind
{
    VanillaGuest = 0,
    OwnApSlot = 1,
}

public static class ParticipantKindExtensions
{
    extension(ParticipantKind kind)
    {
        public int WireValue => (int)kind;
    }

    extension(ParticipantKind)
    {
        /// <summary>Unknown values are returned as the error.</summary>
        public static Result<ParticipantKind, int> Decode(int value) => value switch
        {
            0 => new Ok<ParticipantKind>(ParticipantKind.VanillaGuest),
            1 => new Ok<ParticipantKind>(ParticipantKind.OwnApSlot),
            _ => new Error<int>(value),
        };
    }
}

public enum SlotIdentityError
{
    Incomplete,
    Invalid,
}

/// <summary>Game-independent room/team/slot value. Server-qualified ownership stays in the C# session type.</summary>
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

    public static Result<ParticipantSlot, SlotIdentityError> Decode(string? seed, int? team, int? slot)
    {
        if (seed == null || team is not { } teamId || slot is not { } slotId)
            return new Error<SlotIdentityError>(SlotIdentityError.Incomplete);
        if (string.IsNullOrWhiteSpace(seed) || teamId < 0 || slotId < 0)
            return new Error<SlotIdentityError>(SlotIdentityError.Invalid);
        return new Ok<ParticipantSlot>(new ParticipantSlot(seed, teamId, slotId));
    }
}

/// <summary>Untrusted save/lobby fields. A missing contribution is represented by missing input, not a guest.</summary>
public sealed record ParticipationInput
{
    public int Kind { get; set; }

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
    public ParticipantKind Kind => this switch
    {
        GuestParticipant => ParticipantKind.VanillaGuest,
        OwnSlotParticipant => ParticipantKind.OwnApSlot,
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

/// <summary>A contribution that can never become ready. Codes are lobby wire values and must not change.</summary>
public union ContributionError(
    ContributionError.UnsupportedSchema,
    ContributionError.UnsupportedParticipation,
    ContributionError.InvalidIdentity,
    ContributionError.InvalidReceipts)
{
    public sealed record UnsupportedSchema(int Version);

    public sealed record UnsupportedParticipation(int Kind);

    public sealed record InvalidIdentity;

    public sealed record InvalidReceipts(string Reason);

    public string Code => this switch
    {
        UnsupportedSchema schema => $"unsupported-ap-run-schema-{schema.Version}",
        UnsupportedParticipation => "unsupported-ap-participation",
        InvalidIdentity => "invalid-ap-identity",
        InvalidReceipts => "invalid-ap-history",
    };

    public string Description => this switch
    {
        UnsupportedSchema schema => $"unsupported AP run schema {schema.Version}",
        UnsupportedParticipation participation => $"unsupported AP participation {participation.Kind}",
        InvalidIdentity => "invalid AP room/team/slot identity",
        InvalidReceipts receipts => receipts.Reason,
    };
}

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

    public sealed record Rejected(ContributionError Error);

    private static ContributionReadiness Reject(ContributionError error) => new Rejected(error);

    private static ContributionError? InvalidReceipts(ParticipantContributionInput input)
    {
        if (input.RelicReceipts == null || input.ProgressiveAncients == null)
            return new ContributionError.InvalidReceipts("Missing initial receipt collections.");

        var indexes = new HashSet<int>();
        bool valid = true;
        foreach ((long character, IReadOnlyList<int>? receipts) in input.RelicReceipts)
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
        foreach ((long character, int count) in input.ProgressiveAncients)
        {
            if (character < 1L || count < 0)
                valid = false;
        }
        if (valid)
            return null;
        return new ContributionError.InvalidReceipts("Invalid character, receipt index, duplicate receipt, or Ancient count.");
    }

    /// <summary>Evaluates one current contribution, not the whole roster and not the player's Ready click.</summary>
    public static ContributionReadiness Evaluate(int expectedSchema, ParticipantContributionInput? input)
    {
        if (input == null)
            return new Waiting(PreparationBlocker.MissingContribution);
        if (input.SchemaVersion != expectedSchema)
            return Reject(new ContributionError.UnsupportedSchema(input.SchemaVersion));
        if (input.Participation is not { } participation)
            return Reject(new ContributionError.InvalidIdentity());

        switch (ParticipantKind.Decode(participation.Kind))
        {
            case Error<int>(var kind):
                return Reject(new ContributionError.UnsupportedParticipation(kind));
            case Ok<ParticipantKind>(ParticipantKind.VanillaGuest):
                return new Ready(new GuestParticipant());
        }

        switch (ParticipantSlot.Decode(participation.RoomSeed, participation.ApTeamId, participation.ApSlotId))
        {
            case Error<SlotIdentityError>(SlotIdentityError.Incomplete):
                return new Waiting(PreparationBlocker.MissingIdentity);
            case Error<SlotIdentityError>:
                return Reject(new ContributionError.InvalidIdentity());
            case Ok<ParticipantSlot>(var slot):
                if (!input.HasSettings)
                    return new Waiting(PreparationBlocker.MissingSettings);
                if (!input.ReceiptSourceReady)
                    return new Waiting(PreparationBlocker.MissingHistory);
                if (InvalidReceipts(input) is { } error)
                    return Reject(error);
                return new Ready(new OwnSlotParticipant(slot));
            default:
                throw new InvalidOperationException("Slot decoding returned no result.");
        }
    }
}

public union ParticipantResumeError(
    ParticipantResumeError.UnsupportedSchema,
    ParticipantResumeError.UnsupportedSavedParticipation,
    ParticipantResumeError.UnsupportedCurrentParticipation,
    ParticipantResumeError.ParticipationMismatch,
    ParticipantResumeError.InvalidSavedIdentity,
    ParticipantResumeError.InvalidCurrentIdentity,
    ParticipantResumeError.SlotMismatch)
{
    public sealed record UnsupportedSchema(int Version);

    public sealed record UnsupportedSavedParticipation(int Kind);

    public sealed record UnsupportedCurrentParticipation(int Kind);

    public sealed record ParticipationMismatch(ParticipantKind Saved, ParticipantKind Current);

    public sealed record InvalidSavedIdentity(SlotIdentityError Error);

    public sealed record InvalidCurrentIdentity(SlotIdentityError Error);

    public sealed record SlotMismatch(ParticipantSlot Saved, ParticipantSlot Current);

    public string Description => this switch
    {
        UnsupportedSchema => "This multiplayer save uses an unsupported schema. Start a new campaign.",
        UnsupportedSavedParticipation saved => $"unsupported saved participation {saved.Kind}",
        UnsupportedCurrentParticipation current => $"unsupported current participation {current.Kind}",
        ParticipationMismatch mismatch =>
            $"saved participation is {mismatch.Saved}, but this process entered as {mismatch.Current}",
        InvalidSavedIdentity => "the saved AP slot identity is incomplete or invalid",
        InvalidCurrentIdentity => "the currently prepared AP slot identity is incomplete or invalid",
        SlotMismatch mismatch => $"saved={mismatch.Saved}, prepared={mismatch.Current}",
    };
}

public static class ParticipantResume
{
    private static Error<ParticipantResumeError> Fail(ParticipantResumeError error) => new(error);

    /// <summary>Deliberately independent of connection status, settings readiness, and live receipt history.</summary>
    public static Result<ParticipantIdentity, ParticipantResumeError> Match(
        int expectedSchema, int savedSchema, ParticipationInput? saved, ParticipationInput? current)
    {
        if (savedSchema != expectedSchema)
            return Fail(new ParticipantResumeError.UnsupportedSchema(savedSchema));
        if (saved == null)
            return Fail(new ParticipantResumeError.InvalidSavedIdentity(SlotIdentityError.Incomplete));
        if (current == null)
            return Fail(new ParticipantResumeError.InvalidCurrentIdentity(SlotIdentityError.Incomplete));

        var savedKind = ParticipantKind.Decode(saved.Kind);
        if (savedKind is Error<int>(var unknownSaved))
            return Fail(new ParticipantResumeError.UnsupportedSavedParticipation(unknownSaved));
        var currentKind = ParticipantKind.Decode(current.Kind);
        if (currentKind is Error<int>(var unknownCurrent))
            return Fail(new ParticipantResumeError.UnsupportedCurrentParticipation(unknownCurrent));

        if (savedKind.ResultValue != currentKind.ResultValue)
            return Fail(new ParticipantResumeError.ParticipationMismatch(savedKind.ResultValue, currentKind.ResultValue));
        if (savedKind.ResultValue == ParticipantKind.VanillaGuest)
            return new Ok<ParticipantIdentity>(new GuestParticipant());

        var savedSlot = ParticipantSlot.Decode(saved.RoomSeed, saved.ApTeamId, saved.ApSlotId);
        if (savedSlot is Error<SlotIdentityError>(var savedError))
            return Fail(new ParticipantResumeError.InvalidSavedIdentity(savedError));
        var currentSlot = ParticipantSlot.Decode(current.RoomSeed, current.ApTeamId, current.ApSlotId);
        if (currentSlot is Error<SlotIdentityError>(var currentError))
            return Fail(new ParticipantResumeError.InvalidCurrentIdentity(currentError));

        if (savedSlot.ResultValue != currentSlot.ResultValue)
            return Fail(new ParticipantResumeError.SlotMismatch(savedSlot.ResultValue, currentSlot.ResultValue));
        return new Ok<ParticipantIdentity>(new OwnSlotParticipant(savedSlot.ResultValue));
    }
}
