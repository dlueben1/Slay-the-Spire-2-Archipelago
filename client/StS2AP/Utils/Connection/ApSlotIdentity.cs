using System.Diagnostics.CodeAnalysis;
using StS2AP.Domain;

namespace StS2AP.Utils;

/// <summary>
/// The room/team/slot identity frozen into a multiplayer run. Server address is deliberately
/// excluded: external effects and reconnects use the stronger ApSessionIdentity instead.
/// </summary>
internal sealed record ApSlotIdentity
{
    private ParticipantSlot Value { get; }
    public string RoomSeed => Value.RoomSeed;
    public int ApTeamId => Value.ApTeamId;
    public int ApSlotId => Value.ApSlotId;

    private ApSlotIdentity(ParticipantSlot value)
    {
        Value = value;
    }

    public static ApSlotIdentity Create(string roomSeed, int apTeamId, int apSlotId)
    {
        return ParticipantSlot.TryDecode(roomSeed, apTeamId, apSlotId, out ParticipantSlot? slot, out _)
            ? new ApSlotIdentity(slot)
            : throw new ArgumentException("The AP room/team/slot identity is incomplete or invalid.");
    }

    /// <summary>Decodes the nullable identity fields at the saved-run boundary.</summary>
    public static bool TryCreate(string? roomSeed, int? apTeamId, int? apSlotId,
        [NotNullWhen(true)] out ApSlotIdentity? identity)
    {
        bool valid = ParticipantSlot.TryDecode(roomSeed, apTeamId, apSlotId, out ParticipantSlot? slot, out _);
        identity = valid ? new ApSlotIdentity(slot!) : null;
        return valid;
    }

    public override string ToString() => Value.ToString();
}
