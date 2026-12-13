using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using STS2RitsuLib.Networking.ManagedActions;

namespace StS2AP.Utils;

/// <summary>Builds the AP's RitsuLib managed net actions, which travel as JSON.</summary>
internal static class ApManagedActions
{
    /// <summary>
    /// A descriptor for <paramref name="key"/> under the mod's ID. A payload that cannot be
    /// read becomes <paramref name="fallback"/>, which the executor treats as invalid;
    /// <paramref name="label"/>, when given, names the action in the warning.
    /// </summary>
    internal static RitsuLibManagedNetActionDescriptor<T> Json<T>(
        string key,
        Func<RitsuLibManagedNetActionContext<T>, Task> execute,
        GameActionType actionType,
        Func<T> fallback,
        string? label = null)
        where T : class =>
        new(
            ModuleId: ModEntry.ModId,
            ActionKey: key,
            Serialize: static message => JsonSerializer.SerializeToUtf8Bytes(message),
            Deserialize: bytes => Deserialize(bytes, fallback, label),
            Execute: execute,
            ActionType: actionType);

    private static T Deserialize<T>(ReadOnlySpan<byte> bytes, Func<T> fallback, string? label)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes) ?? fallback();
        }
        catch (JsonException ex)
        {
            if (label != null)
                LogUtility.Warn($"Could not deserialize managed {label} payload: {ex.Message}");
            return fallback();
        }
    }
}
