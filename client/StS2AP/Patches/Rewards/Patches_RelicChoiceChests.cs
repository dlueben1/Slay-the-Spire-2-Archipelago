using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using StS2AP.Utils;

namespace StS2AP.Patches;

/// <summary>
/// Puts back the chest relics a relic choice left behind, and closes a chest's relic pick when the
/// player leaves it unfinished. The extras are added where the chest's AP Relic is paired, in
/// <see cref="Patches_InjectAPRewards"/>.
/// </summary>
public static class Patches_RelicChoiceChests
{
    /// <summary>
    /// A pick arrives here through the action queue, before the chest awards it. Prefix, so the
    /// relic list still holds the picked index.
    /// </summary>
    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnPicked))]
    public static class ReturnUnpicked
    {
        [HarmonyPrefix]
        public static void Prefix(TreasureRoomRelicSynchronizer __instance, int? index) =>
            RelicRewardChoices.OnChestPicked(__instance, index);
    }

    /// <summary>Leaving the room ends a skipped singleplayer chest without awarding anything.</summary>
    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnRoomExited))]
    public static class ReturnSkipped
    {
        [HarmonyPrefix]
        public static void Prefix(TreasureRoomRelicSynchronizer __instance) =>
            RelicRewardChoices.OnChestRoomExited(__instance);
    }

    /// <summary>
    /// Closes a singleplayer relic pick that is still open after the player leaves the room. The
    /// base game only closes it on a pick or a skip, so leaving any other way (another mod's free
    /// travel, the travel console command, an error while the relic was awarded) makes the next
    /// treasure room throw on entry. Multiplayer picks are shared, so they are left alone.
    /// </summary>
    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnRoomExited))]
    public static class CloseUnfinishedPick
    {
        [HarmonyPostfix]
        public static void Postfix(TreasureRoomRelicSynchronizer __instance)
        {
            if (MultiplayerSupport.IsRealMultiplayerRun || __instance._currentRelics is not { } relics)
                return;

            string left = relics.Count == 0 ? "none" : string.Join(", ", relics.Select(relic => relic.Id));
            LogUtility.Warn($"Left a treasure room with its relic pick still open; closing it. Relics left: {left}");
            __instance.EndRelicVoting();
        }
    }
}
