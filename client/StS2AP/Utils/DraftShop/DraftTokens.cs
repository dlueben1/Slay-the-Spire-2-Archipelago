using System.Text.Json;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Data;
using StS2AP.Persistence;

namespace StS2AP.Utils;

/// <summary>
/// Tracks per-run progress and spent temporary tokens in the slot's local <c>draft.json</c>, keyed
/// by run start time so checkpoint reloads update the same run entry instead of adding a new one.
/// </summary>
internal static class DraftTokens
{
    private static Dictionary<long, DraftRunRecord> _runs = new();

    // Retained across temporary disconnects so offline progress still records to the slot's file.
    private static string? _file;

    public static int Permanent =>
        ArchipelagoClient.Progress.AllReceivedItems.Count(receipt => receipt.Item.ItemId == (long)ItemTable.APItem.DraftToken);

    // Skips 0-token runs so an immediate restart does not overwrite a prior run's earned tokens.
    public static DraftRunRecord? LastTokenEarningRun => _runs
        .Where(run => run.Key < CurrentRunStartTime && run.Value.EarnedTokens > 0)
        .OrderByDescending(run => run.Key)
        .Select(run => run.Value)
        .FirstOrDefault();

    public static int TemporaryForCurrentRun =>
        Math.Max(0,
            ArchipelagoClient.Progress.AllReceivedItems.Count(receipt => receipt.Item.ItemId == (long)ItemTable.APItem.TemporaryDraftToken)
            - _runs.Where(run => run.Key != CurrentRunStartTime).Sum(run => run.Value.TemporarySpent));

    private static long CurrentRunStartTime => RunManager.Instance._startTime;

    public static void RecordSpent(int count) => Update(run => run with { TemporarySpent = count });

    // Recorded incrementally and monotonically so abandoning a run or reloading an earlier checkpoint
    // never loses earned tokens.
    public static void RecordProgress(int floor, int elites, int bosses) => Update(run => run with
    {
        Floor = Math.Max(run.Floor, floor),
        Elites = Math.Max(run.Elites, elites),
        Bosses = Math.Max(run.Bosses, bosses),
    });

    public static void Load(string seed, int team, int slot)
    {
        string file = ApStorageLayout.DraftRuns(ApStorageLayout.SlotFolder(seed, team, slot));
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
        DraftRunRecord known = _runs.GetValueOrDefault(CurrentRunStartTime) ?? new();
        DraftRunRecord changed = change(known);
        if (changed == known)
            return;
        _runs[CurrentRunStartTime] = changed;
        try
        {
            ApLocalStorage.Store.WriteText(_file, JsonSerializer.Serialize(_runs));
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not record draft tokens for the slot: {ex.Message}");
        }
    }
}
