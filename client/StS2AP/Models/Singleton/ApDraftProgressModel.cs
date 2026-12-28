using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using StS2AP.Utils;
using STS2RitsuLib.Interop.AutoRegistration;
using STS2RitsuLib.Models;

namespace StS2AP.Models.Singleton;

/// <summary>
/// Keeps the slot's record of how far the current run got, for the next run's draft shop. It is
/// updated on every floor and after every fight, so the run does not have to end to count.
/// </summary>
[RegisterSingleton]
public sealed class ApDraftProgressModel : HookedSingletonModel
{
    public ApDraftProgressModel() : base(HookType.Run) { }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        RecordCurrentRun(roomIsDone: room.IsPreFinished);
        return Task.CompletedTask;
    }

    public override Task AfterCombatVictory(CombatRoom room)
    {
        RecordCurrentRun(roomIsDone: true);
        return Task.CompletedTask;
    }

    /// <param name="roomIsDone">Whether the fight in the current room, if any, is already won.</param>
    private static void RecordCurrentRun(bool roomIsDone)
    {
        if (ArchipelagoClient.Settings is not { DraftShop: true } || DraftShop.CurrentPlayer is not { } player)
            return;
        IRunState run = player.RunState;
        List<MapPointHistoryEntry> floors = run.MapPointHistory.SelectMany(act => act).ToList();
        List<MapPointHistoryEntry> beaten = roomIsDone ? floors : floors.SkipLast(1).ToList();
        DraftTokens.RecordProgress(
            floors.Count,
            beaten.Count(floor => floor.HasRoomOfType(RoomType.Elite)),
            beaten.Count(floor => floor.HasRoomOfType(RoomType.Boss)));
        // A run continued on another computer brings what it spent along in its save.
        DraftShop.SettleTemporaryTokens();
    }
}
