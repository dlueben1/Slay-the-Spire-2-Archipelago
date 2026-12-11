using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace StS2AP.Persistence;

public enum ApRunGraphEventKind
{
    CheckSent,
    ItemClaimed,
    GoldClaimed,
    DeathLinkSent,
    DeathLinkReceived,
}

public enum ApRunGraphItemType
{
    Filler,
    Useful,
    Progression,
    Trap,
}

public enum ApRunOutcome
{
    Won,
    Lost,
}

/// <summary>One thing that happened on a floor of an AP run, as the end-of-run graph shows it.</summary>
public sealed class ApRunGraphEvent
{
    public ApRunGraphEventKind Kind { get; set; }
    /// <summary>The game's TotalFloor when the event happened.</summary>
    public int Floor { get; set; }
    public int ActIndex { get; set; }
    // Display text is stored resolved: Run History may show a seed we are no longer connected to.
    public string ItemName { get; set; } = "";
    public string OtherPlayer { get; set; } = "";
    /// <summary>The other player's game: the receiver's for a check sent, the finder's for an item claimed.</summary>
    public string OtherGame { get; set; } = "";
    public bool IsSelf { get; set; }
    public ApRunGraphItemType Classification { get; set; }
    public int Amount { get; set; }
    public long? LocationId { get; set; }
    /// <summary>Sent on a branch of the run that a checkpoint reload later undid.</summary>
    public bool Abandoned { get; set; }
}

/// <summary>
/// Per-run record of AP activity by floor. It lives outside the checkpointed run state so a
/// checkpoint reload cannot erase checks that really were sent.
/// </summary>
public sealed class ApRunGraphLog
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public long StartTime { get; set; }
    public string Seed { get; set; } = "";
    /// <summary>The game's own seed for the run; empty in logs from before it was recorded.</summary>
    public string RunSeed { get; set; } = "";
    public string SlotName { get; set; } = "";
    /// <summary>The AP team and slot played; null in logs from before they were recorded.</summary>
    public int? Team { get; set; }
    public int? Slot { get; set; }
    /// <summary>The game profile whose run history holds this run; null in logs from before it was recorded.</summary>
    public int? ProfileId { get; set; }
    public string Character { get; set; } = "";
    public ulong LocalNetId { get; set; }
    public int SlotChecksAtStart { get; set; }
    public int? SlotChecksAtEnd { get; set; }
    public int SlotLocationCount { get; set; }
    public ApRunOutcome? Outcome { get; set; }
    /// <summary>A multiplayer run never replaces a singleplayer one, so restarts are told apart by mode too.</summary>
    public bool IsMultiplayer { get; set; }
    /// <summary>The floor the run's recap snapshot was last taken on; null before the first one.</summary>
    public int? SavedFloor { get; set; }
    /// <summary>The highest floor any recap snapshot was taken on. A checkpoint reload can lower <see cref="SavedFloor"/>, not this.</summary>
    public int FurthestSavedFloor { get; set; }
    public List<ApRunGraphEvent> Events { get; set; } = new();

    /// <summary>The furthest floor the run is known to have reached, from its snapshots or its events.</summary>
    [JsonIgnore]
    public int FurthestFloor => Math.Max(FurthestSavedFloor, Events.Select(e => e.Floor).DefaultIfEmpty(0).Max());

    /// <summary>
    /// Marks events after the restored floor as abandoned. Events on the restored floor itself stay:
    /// the checkpoint is taken on that floor, and its checks will not be sent a second time.
    /// </summary>
    public int MarkAbandonedAfter(int completedFloors)
    {
        int marked = 0;
        foreach (var e in Events.Where(e => !e.Abandoned && e.Floor > completedFloors))
        {
            e.Abandoned = true;
            marked++;
        }
        return marked;
    }

    /// <summary>
    /// Marks every event from <paramref name="eventCount"/> on as abandoned: everything recorded
    /// after a checkpoint that held that many events was saved.
    /// </summary>
    public int MarkAbandonedFrom(int eventCount)
    {
        int marked = 0;
        foreach (var e in Events.Skip(Math.Max(0, eventCount)).Where(e => !e.Abandoned))
        {
            e.Abandoned = true;
            marked++;
        }
        return marked;
    }

    public static ApRunGraphItemType Classify(bool progression, bool useful, bool trap) =>
        progression ? ApRunGraphItemType.Progression
        : useful ? ApRunGraphItemType.Useful
        : trap ? ApRunGraphItemType.Trap
        : ApRunGraphItemType.Filler;
}

/// <summary>Stores one JSON file per run in a slot's graphs folder, named by the game's run StartTime.</summary>
internal sealed class ApRunGraphStore(IApFileStore store, string folder)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    // Export bundle identifiers, for tools that read exported runs.
    public const string ExportFormat = "sts2-ap-run";
    public const string ExportAllFormat = "sts2-ap-runs";
    public const int ExportVersion = 1;

    public string NameFor(long startTime) => $"{folder}/{startTime}.json";

    /// <summary>
    /// The run as the game last saved it, gzipped. It lets an unfinished run, which the game wrote
    /// no history for, still open a full recap. The extension keeps it out of <see cref="ListStartTimes"/>.
    /// </summary>
    public string SnapshotNameFor(long startTime) => $"{folder}/{startTime}.last";

    public bool Exists(long startTime) => store.Exists(NameFor(startTime));

    /// <summary>Start times of every logged run, newest first.</summary>
    public IReadOnlyList<long> ListStartTimes() => store.List(folder)
        .Where(name => name.EndsWith(".json", StringComparison.Ordinal))
        .Select(name => long.TryParse(Path.GetFileNameWithoutExtension(name), out long startTime) ? startTime : (long?)null)
        .OfType<long>()
        .OrderByDescending(startTime => startTime)
        .ToList();

    /// <summary>Returns null when the run has no log or the file is unreadable; <paramref name="error"/> says which.</summary>
    public ApRunGraphLog? Load(long startTime, out string? error)
    {
        error = null;
        string name = NameFor(startTime);
        try
        {
            string? json = store.ReadText(name);
            if (json == null)
                return null;
            var log = JsonSerializer.Deserialize<ApRunGraphLog>(json, Options);
            if (log == null || log.Version != ApRunGraphLog.CurrentVersion || log.StartTime != startTime)
            {
                error = $"Run graph log {name} is empty, from another run, or an unsupported version.";
                return null;
            }
            log.Events ??= new();
            return log;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            error = $"Run graph log {name} could not be read: {ex.Message}";
            return null;
        }
    }

    /// <summary>Deletes the run's graph log and snapshot. The game's own run history is left alone.</summary>
    public void Delete(long startTime)
    {
        store.Delete(NameFor(startTime));
        store.Delete(SnapshotNameFor(startTime));
    }

    public bool HasSnapshot(long startTime) => store.Exists(SnapshotNameFor(startTime));

    /// <summary>Replaces the run's snapshot with <paramref name="json"/>, the game's own JSON for its save.</summary>
    public void SaveSnapshot(long startTime, string json)
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest))
            gzip.Write(Encoding.UTF8.GetBytes(json));
        store.WriteBytes(SnapshotNameFor(startTime), compressed.ToArray());
    }

    /// <summary>The snapshot's JSON, or null when the run has none or it is unreadable; <paramref name="error"/> says which.</summary>
    public string? LoadSnapshot(long startTime, out string? error)
    {
        error = null;
        string name = SnapshotNameFor(startTime);
        try
        {
            byte[]? bytes = store.ReadBytes(name);
            if (bytes == null)
                return null;
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error = $"Run snapshot {name} could not be read: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// One run as a self-contained export: the AP log plus the game's run history JSON, kept
    /// whole so other tools can use fields the graph does not. The history is null for an
    /// unfinished run, which the game has not saved yet.
    /// </summary>
    public static JsonObject ExportBundle(ApRunGraphLog log, string? runHistoryJson) => new()
    {
        ["format"] = ExportFormat,
        ["version"] = ExportVersion,
        ["ap"] = JsonSerializer.SerializeToNode(log, Options),
        ["run"] = runHistoryJson == null ? null : JsonNode.Parse(runHistoryJson),
    };

    public static JsonObject ExportAllBundle(IEnumerable<JsonObject> runs) => new()
    {
        ["format"] = ExportAllFormat,
        ["version"] = ExportVersion,
        ["runs"] = new JsonArray(runs.Cast<JsonNode>().ToArray()),
    };

    /// <summary>Writes an export into the store's exports folder and returns its name.</summary>
    public static string WriteExport(IApFileStore store, string fileName, JsonObject bundle)
    {
        string name = ApStorageLayout.Export(fileName);
        store.WriteText(name, bundle.ToJsonString(Options));
        return name;
    }

    public void Save(ApRunGraphLog log) =>
        store.WriteText(NameFor(log.StartTime), JsonSerializer.Serialize(log, Options));
}

/// <summary>
/// Every slot's run graph logs in one store, found by the run's StartTime. Exports go to the
/// store's shared exports folder.
/// </summary>
internal sealed class ApRunGraphArchive(IApFileStore store)
{
    public IEnumerable<ApRunGraphStore> Stores => ApStorageLayout.ListSlotFolders(store)
        .Select(slot => new ApRunGraphStore(store, ApStorageLayout.RunGraphsFolder(slot)));

    /// <summary>The store holding the run's log or snapshot, or null when no slot has it.</summary>
    public ApRunGraphStore? Find(long startTime) =>
        Stores.FirstOrDefault(slot => slot.Exists(startTime) || slot.HasSnapshot(startTime));

    public bool Exists(long startTime) => Stores.Any(slot => slot.Exists(startTime));

    /// <summary>Start times of every logged run in every slot, newest first.</summary>
    public IReadOnlyList<long> ListStartTimes() => Stores
        .SelectMany(slot => slot.ListStartTimes())
        .Distinct()
        .OrderByDescending(startTime => startTime)
        .ToList();

    public ApRunGraphLog? Load(long startTime, out string? error)
    {
        error = null;
        return Find(startTime)?.Load(startTime, out error);
    }

    public string? LoadSnapshot(long startTime, out string? error)
    {
        error = null;
        return Find(startTime)?.LoadSnapshot(startTime, out error);
    }

    public void Delete(long startTime) => Find(startTime)?.Delete(startTime);

    /// <summary>Writes an export to the exports folder and returns its name.</summary>
    public string WriteExport(string fileName, JsonObject bundle) =>
        ApRunGraphStore.WriteExport(store, fileName, bundle);
}

public enum ApPastRunStatus
{
    /// <summary>The game saved a history for it: it reached a game-over screen.</summary>
    Finished,
    /// <summary>Unfinished, and the newest run of its character on the seed, so it may still be continued.</summary>
    InProgress,
    /// <summary>Unfinished and replaced by a later run, after it got far enough to be worth its own recap.</summary>
    Unfinished,
    /// <summary>Unfinished and replaced early, most often a restart to reroll rewards. Folded, not shown as a card.</summary>
    Restart,
}

/// <summary>Decides which unfinished runs get a recap card in Past AP Runs and which count as restarts.</summary>
public static class ApPastRunRules
{
    /// <summary>A replaced run that reached this floor gets its own card (user's pick, 2026-11-08).</summary>
    public const int KeepReplacedFromFloor = 5;

    /// <summary>
    /// Classifies every log. A run is replaced when a later run of the same character and mode
    /// started on the same seed; until then it is the one the checkpoints belong to.
    /// </summary>
    public static IReadOnlyDictionary<long, ApPastRunStatus> Classify(
        IEnumerable<ApRunGraphLog> logs, Func<ApRunGraphLog, bool> isFinished)
    {
        var statuses = new Dictionary<long, ApPastRunStatus>();
        foreach (var lineage in logs.GroupBy(log => (log.Seed, log.Character, log.IsMultiplayer)))
        {
            long newest = lineage.Max(log => log.StartTime);
            foreach (var log in lineage)
            {
                statuses[log.StartTime] = isFinished(log) ? ApPastRunStatus.Finished
                    : log.StartTime == newest ? ApPastRunStatus.InProgress
                    : log.FurthestFloor >= KeepReplacedFromFloor ? ApPastRunStatus.Unfinished
                    : ApPastRunStatus.Restart;
            }
        }
        return statuses;
    }
}
