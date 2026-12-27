using Archipelago.MultiClient.Net.Models;
using MegaCrit.Sts2.Core.Runs;
using Newtonsoft.Json.Linq;
using StS2AP.Data;
using StS2AP.Models.Singleton;
using DataStorageScope = Archipelago.MultiClient.Net.Enums.Scope;

namespace StS2AP.Utils;

/// <summary>
/// Where draft shop tokens come from: how far an earlier run got, and Archipelago items. A Draft Token
/// counts in every run; a Temporary Draft Token is gone once a run spends it. The slot remembers both
/// each run's progress and the temporary tokens it spent, on the server, by the run's start time. A
/// checkpoint reload continues the same run, so it updates that run's record instead of adding one.
/// </summary>
internal static class DraftTokens
{
    private const string SpentKey = "StS2AP_DraftTokensSpent";
    private const string ProgressKey = "StS2AP_DraftRunProgress";

    private static Dictionary<long, int> _spentByRun = new();
    private static Dictionary<long, DraftRunProgress> _progressByRun = new();

    // Nothing the slot remembers is used before it has loaded: the server may know of spending or
    // progress that this client does not.
    private static bool _loaded;

    public static int Permanent => Received(ItemTable.APItem.DraftToken);

    /// <summary>
    /// The latest run before this one that earned any tokens, or null. Runs that earned none are
    /// passed over, so a false start does not cost the player a good run's tokens.
    /// </summary>
    public static DraftRunProgress? LastRun => _progressByRun
        .Where(run => run.Key < CurrentRun && run.Value.Tokens > 0)
        .OrderByDescending(run => run.Key)
        .Select(run => run.Value)
        .FirstOrDefault();

    /// <summary>Temporary tokens the current run may use, including any it already spent.</summary>
    public static int TemporaryForCurrentRun => !_loaded
        ? 0
        : Math.Max(0, Received(ItemTable.APItem.TemporaryDraftToken)
            - _spentByRun.Where(run => run.Key != CurrentRun).Sum(run => run.Value));

    private static long CurrentRun => RunManager.Instance._startTime;

    /// <summary>Records how many temporary tokens the current run has spent in all.</summary>
    public static void RecordSpent(int count)
    {
        // Loading the slot's record brings this back here with the number from the run's save.
        if (!_loaded || _spentByRun.GetValueOrDefault(CurrentRun) == count)
            return;
        _spentByRun[CurrentRun] = count;
        Send(SpentKey, count);
    }

    /// <summary>
    /// Records how far the current run has got. Called as it happens rather than when the run ends,
    /// so quitting or abandoning a run earns the same as dying in it.
    /// </summary>
    public static void RecordProgress(DraftRunProgress progress)
    {
        if (!_loaded)
            return;
        DraftRunProgress? known = _progressByRun.GetValueOrDefault(CurrentRun);
        DraftRunProgress best = progress.Best(known);
        if (best == known)
            return;
        _progressByRun[CurrentRun] = best;
        Send(ProgressKey, best);
    }

    public static async Task LoadFromStorageAsync()
    {
        if (ArchipelagoClient.Session is not { } session)
            return;
        try
        {
            Dictionary<long, int> spent = await Load<int>(SpentKey);
            Dictionary<long, DraftRunProgress> progress = await Load<DraftRunProgress>(ProgressKey);
            ArchipelagoClient.RunForSession(session, () =>
            {
                _spentByRun = spent;
                _progressByRun = progress;
                _loaded = true;
                // Catch up on what the current run did while disconnected.
                DraftShop.SettleTemporaryTokens();
                ApDraftProgressModel.RecordCurrentRun(roomIsDone: false);
            });
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"The slot's draft token record could not be loaded, so only Draft Token items count: {ex.Message}");
        }

        async Task<Dictionary<long, T>> Load<T>(string key)
        {
            var storage = session.DataStorage[DataStorageScope.Slot, key];
            storage.Initialize(new JObject());
            return await storage.GetAsync<Dictionary<long, T>>() ?? new();
        }
    }

    public static void ResetSlotState()
    {
        _spentByRun = new();
        _progressByRun = new();
        _loaded = false;
    }

    /// <summary>Stores the current run's entry under a key, leaving other runs' entries alone.</summary>
    private static void Send<T>(string key, T value)
    {
        // Loading the record after a reconnect sends the run's numbers again.
        if (ArchipelagoClient.Session is not { } session || !ArchipelagoClient.IsConnected)
            return;
        try
        {
            session.DataStorage[DataStorageScope.Slot, key] +=
                Operation.Update(new Dictionary<long, T> { [CurrentRun] = value });
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not record draft tokens in the slot: {ex.Message}");
        }
    }

    private static int Received(ItemTable.APItem item) =>
        ArchipelagoClient.Progress.AllReceivedItems.Count(receipt => receipt.Item.ItemId == (long)item);
}
