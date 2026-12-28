using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StS2AP.Persistence;

/// <summary>
/// The names the mod keeps its local data under in its <see cref="IApFileStore"/>. Everything
/// that belongs to one AP slot lives in that slot's folder, so forgetting a finished seed is one
/// folder delete. Pure name logic, so the tests can use it without Godot.
/// </summary>
/// <remarks>
/// The game's ModStorage takes names of at most 72 characters, folders included, so long
/// identities are shortened to hashes here. The full identity is always kept inside the file and
/// checked on every read, so a short name can never hand one slot's data to another.
/// <code>
/// connection.json                      last server, slot and password typed in
/// exports/                             recap images and run exports
/// reports/                             bug reports
/// s/&lt;slot&gt;/                            one AP slot (16-character hash of seed, team and slot)
///   slot.json                          readable identity and when it was last played
///   pending/&lt;session&gt;.json             checks not yet confirmed by that server
///   cp/&lt;character&gt;/                    singleplayer checkpoint bank
///   mp/&lt;campaign&gt;/                     multiplayer campaign bank
///   graphs/&lt;start time&gt;.json          end-of-run graph logs
///   draft.json                         what each run earned and spent in draft tokens
/// </code>
/// </remarks>
internal static class ApStorageLayout
{
    /// <summary>ModStorage's limit on a whole data name, folders included.</summary>
    internal const int MaxNameLength = 72;

    internal const string ConnectionFile = "connection.json";
    internal const string ExportsFolder = "exports";
    internal const string ReportsFolder = "reports";
    internal const string SlotsFolder = "s";
    private const string SlotInfoFileName = "slot.json";
    private const int HashLength = 16;
    private const int MaxReadableSegment = 16;

    private static readonly char[] InvalidNameChars = ['<', '>', ':', '"', '\\', '|', '?', '*'];

    private static readonly JsonSerializerOptions SlotInfoOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string Export(string fileName) => $"{ExportsFolder}/{fileName}";

    internal static string Report(string fileName) => $"{ReportsFolder}/{fileName}";

    internal static string SlotFolder(string seed, int team, int slot)
    {
        if (string.IsNullOrWhiteSpace(seed) || team < 0 || slot < 0)
            throw new InvalidDataException("Invalid AP slot identity.");
        return $"{SlotsFolder}/{Hash(FormattableString.Invariant($"{seed.Length}:{seed}|{team}|{slot}"))}";
    }

    internal static string PendingChecks(string slotFolder, string sessionKey) =>
        $"{slotFolder}/pending/{Hash(sessionKey)}.json";

    internal static string PendingChecksFolder(string slotFolder) => $"{slotFolder}/pending";

    internal static string CheckpointFolder(string slotFolder, string character) =>
        $"{slotFolder}/cp/{Segment(character)}";

    internal static string CampaignsFolder(string slotFolder) => $"{slotFolder}/mp";

    /// <summary>A campaign's folder. Campaign IDs are 32-digit GUIDs; the first 16 digits name it.</summary>
    internal static string CampaignFolder(string slotFolder, string campaignId) =>
        $"{CampaignsFolder(slotFolder)}/{CampaignFolderName(campaignId)}";

    internal static string CampaignFolderName(string campaignId) =>
        campaignId.Length > HashLength ? campaignId[..HashLength].ToLowerInvariant() : campaignId.ToLowerInvariant();

    internal static string RunGraphsFolder(string slotFolder) => $"{slotFolder}/graphs";

    internal static string DraftRuns(string slotFolder) => $"{slotFolder}/draft.json";

    /// <summary>A stored save's file name, from the SHA-256 of its contents. The full hash is kept in metadata.</summary>
    internal static string SaveFileName(string sha256) => $"run-{sha256[..HashLength].ToLowerInvariant()}.save";

    /// <summary>The folder of every slot that holds any file.</summary>
    internal static IReadOnlyList<string> ListSlotFolders(IApFileStore store) => store.List(SlotsFolder)
        .Select(name => name.Split('/'))
        .Where(parts => parts.Length > 2)
        .Select(parts => $"{parts[0]}/{parts[1]}")
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// Keeps a name readable when it is already short and safe (character IDs are upper-case
    /// words) and hashes anything else, so text from an AP server or another mod can never become
    /// a path or alias a different name.
    /// </summary>
    internal static string Segment(string value)
    {
        bool safe = value.Length is > 0 and <= MaxReadableSegment
            && char.IsAsciiLetterOrDigit(value[0])
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        return safe ? value : "h" + Hash(value)[..(HashLength - 1)];
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..HashLength];

    /// <summary>Why ModStorage would refuse <paramref name="name"/>, or null when it is fine.</summary>
    internal static string? CheckName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "the name is empty";
        if (name.Length > MaxNameLength)
            return $"the name is longer than {MaxNameLength} characters";
        foreach (string segment in name.Split('/'))
        {
            if (segment.Length == 0)
                return "the name has an empty folder";
            if (segment.StartsWith('.'))
                return "a name or folder starts with a dot";
            if (segment.EndsWith(' ') || segment.EndsWith('.'))
                return "a name or folder ends with a space or dot";
            if (segment.IndexOfAny(InvalidNameChars) >= 0 || segment.Any(char.IsControl))
                return "the name has a character file names can't hold";
        }
        return null;
    }

    /// <summary>
    /// The folder name the game's ModStorage uses for a mod: the ID lower-cased with anything but
    /// letters, digits, '-' and '_' replaced, cut to 32 characters, then '-' and the first 8 bytes
    /// of the ID's SHA-256. Older games store the data in the same place, so it is already where
    /// ModStorage looks once their branch updates.
    /// </summary>
    internal static string ModStorageFolderName(string modId)
    {
        var builder = new StringBuilder();
        foreach (char c in modId.ToLowerInvariant())
        {
            if (builder.Length == 32)
                break;
            builder.Append(c is '-' or '_' or (>= '0' and <= '9') or (>= 'a' and <= 'z') ? c : '_');
        }
        return $"{builder}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(modId)), 0, 8)}";
    }

    /// <summary>The readable description of a slot folder.</summary>
    internal sealed class SlotInfo
    {
        public string Seed { get; set; } = "";
        public int? Team { get; set; }
        public int? Slot { get; set; }
        public string? SlotName { get; set; }
        public string? Server { get; set; }
        public DateTimeOffset? LastPlayedUtc { get; set; }
    }

    internal static SlotInfo? ReadSlotInfo(IApFileStore store, string slotFolder)
    {
        try
        {
            string? json = store.ReadText($"{slotFolder}/{SlotInfoFileName}");
            return json == null ? null : JsonSerializer.Deserialize<SlotInfo>(json, SlotInfoOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Records what is known about a slot in its slot.json, keeping what earlier writes knew:
    /// null or empty values leave the stored one alone, and the later play date wins.
    /// </summary>
    internal static void NoteSlot(IApFileStore store, string seed, int team, int slot,
        string? slotName, string? server, DateTimeOffset? played)
    {
        string folder = SlotFolder(seed, team, slot);
        SlotInfo info = ReadSlotInfo(store, folder) ?? new SlotInfo();
        info.Seed = seed;
        info.Team = team;
        info.Slot = slot;
        if (!string.IsNullOrWhiteSpace(slotName))
            info.SlotName = slotName;
        if (!string.IsNullOrWhiteSpace(server))
            info.Server = server;
        if (played > (info.LastPlayedUtc ?? DateTimeOffset.MinValue))
            info.LastPlayedUtc = played;
        store.WriteText($"{folder}/{SlotInfoFileName}", JsonSerializer.Serialize(info, SlotInfoOptions));
    }

    /// <summary>What one slot folder holds, for the cleanup buttons.</summary>
    internal sealed record SlotSummary(
        string Folder,
        SlotInfo? Info,
        long Bytes,
        bool HasUnsentChecks,
        DateTimeOffset LastActivityUtc)
    {
        public string DisplayName
        {
            get
            {
                string seed = Info?.Seed is { Length: > 0 } s ? s : Folder;
                string tail = seed.Length > 6 ? "…" + seed[^6..] : seed;
                return Info?.SlotName is { Length: > 0 } name ? $"{name} (seed {tail})" : $"Seed {tail}";
            }
        }
    }

    /// <summary>
    /// Every slot, most recently played first. ModStorage reports no file sizes or times, so the
    /// sizes come from reading the files, and a slot without a recorded play date sorts as oldest.
    /// </summary>
    internal static IReadOnlyList<SlotSummary> ListSlots(IApFileStore store)
    {
        var result = new List<SlotSummary>();
        foreach (string folder in ListSlotFolders(store))
        {
            IReadOnlyList<string> files = store.List(folder);
            long bytes = files.Sum(file => (long)(store.ReadBytes(file)?.Length ?? 0));
            // An outbox file is deleted once the server has every check in it, so any file means unsent checks.
            bool unsent = files.Any(file => file.StartsWith(PendingChecksFolder(folder) + "/", StringComparison.Ordinal));
            SlotInfo? info = ReadSlotInfo(store, folder);
            result.Add(new SlotSummary(folder, info, bytes, unsent, info?.LastPlayedUtc ?? DateTimeOffset.MinValue));
        }
        return result.OrderByDescending(slot => slot.LastActivityUtc).ToArray();
    }
}
