using System.Text.Json;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Data;
using StS2AP.Persistence;

namespace StS2AP.Utils;

/// <summary>
/// Where draft shop tokens come from: how far an earlier run got, and Archipelago items. A Draft Token
/// counts in every run; a Temporary Draft Token is gone once a run spends it. A file in the slot's
/// local folder remembers each run by its start time. A checkpoint reload continues the same run, so
/// it updates that run's record instead of adding one.
/// </summary>
internal static class DraftTokens
{
    private static Dictionary<long, DraftRunRecord> _runs = new();

    // The connected slot's file, or null before the first connection. Kept while a dropped
    // connection retries, so a run played offline still counts.
    private static string? _file;

    public static int Permanent => Received(ItemTable.APItem.DraftToken);

    /// <summary>
    /// The latest run before this one that earned any tokens, or null. Runs that earned none are
    /// passed over, so a false start does not cost the player a good run's tokens.
    /// </summary>
    public static DraftRunRecord? LastTokenEarningRun => _runs
        .Where(run => run.Key < CurrentRun && run.Value.EarnedTokens > 0)
        .OrderByDescending(run => run.Key)
        .Select(run => run.Value)
        .FirstOrDefault();

    /// <summary>Temporary tokens the current run may use, including any it already spent.</summary>
    public static int TemporaryForCurrentRun =>
        Math.Max(0, Received(ItemTable.APItem.TemporaryDraftToken)
            - _runs.Where(run => run.Key != CurrentRun).Sum(run => run.Value.TemporarySpent));

    private static long CurrentRun => RunManager.Instance._startTime;

    /// <summary>Records how many temporary tokens the current run has spent in all.</summary>
    public static void RecordSpent(int count) => Update(run => run with { TemporarySpent = count });

    /// <summary>
    /// Records how far the current run has got. Called as it happens rather than when the run ends,
    /// so quitting or abandoning a run earns the same as dying in it. Keeps the best of each number,
    /// so reloading a checkpoint never takes progress away.
    /// </summary>
    public static void RecordProgress(int floor, int elites, int bosses) => Update(run => run with
    {
        Floor = Math.Max(run.Floor, floor),
        Elites = Math.Max(run.Elites, elites),
        Bosses = Math.Max(run.Bosses, bosses),
    });

    /// <summary>Reads the slot's file. Call it once a login has confirmed the room, team and slot.</summary>
    public static void Load(string seed, int team, int slot)
    {
        string file = ApStorageLayout.DraftRuns(ApStorageLayout.SlotFolder(seed, team, slot));
        // A reconnect: what is in memory is at least as new as the file.
        if (file == _file)
            return;
        _file = file;
        _runs = new();
        try
        {
            if (ApLocalStorage.Store.ReadText(file) is { } json)
                _runs = JsonSerializer.Deserialize<Dictionary<long, DraftRunRecord>>(json) ?? new();
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"The slot's draft token record could not be read, so it starts over: {ex.Message}");
        }
    }

    public static void ResetSlotState()
    {
        _runs = new();
        _file = null;
    }

    private static void Update(Func<DraftRunRecord, DraftRunRecord> change)
    {
        if (_file == null)
            return;
        DraftRunRecord known = _runs.GetValueOrDefault(CurrentRun) ?? new();
        DraftRunRecord changed = change(known);
        if (changed == known)
            return;
        _runs[CurrentRun] = changed;
        try
        {
            ApLocalStorage.Store.WriteText(_file, JsonSerializer.Serialize(_runs));
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not record draft tokens for the slot: {ex.Message}");
        }
    }

    private static int Received(ItemTable.APItem item) =>
        ArchipelagoClient.Progress.AllReceivedItems.Count(receipt => receipt.Item.ItemId == (long)item);
}
