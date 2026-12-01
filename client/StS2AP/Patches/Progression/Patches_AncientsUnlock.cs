using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace StS2AP.Patches
{
    /// <summary>
    /// Forces all ancients to always appear at the start of a run
    /// Two patches are required(because the game has 2 checks):
    /// 1. SetStartedWithNeowFlag (RunManager) the real gate.
    ///    Normally sets StartedWithNeow = IsEpochRevealed(NeowEpoch), which is always false(because of Patches_PreventEpochTriggers.cs)
    ///    This controls whether the starting map point is Ancient or Monster, and whether the game navigates to the ancient room on act start
    ///    We force it to be always true.
    /// 2. GetUnlockedAncients (each act) the pool gate
    ///    Normally removes Neow from the pool if NeowEpoch is not revealed
    ///    causingRoomSet.Ancient to be null (empty pool passed to rng.NextItem)
    ///    We return AllAncients directly which bypasses the epoch check, note:requires more testing but I don't have the time sorry
    /// </summary>

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.SetStartedWithNeowFlag))]
    public static class Patches_AncientsUnlock_Flag
    {
        [HarmonyPrefix]
        static bool AlwaysStartWithNeow(RunManager __instance)
        {
            // Run routing is shared, so every replica applies the same AP decision even when
            // this process's local player is a Vanilla Guest.
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return true;

            if (__instance.State is RunState runState)
            {
                runState.ExtraFields.StartedWithNeow = true;
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(Overgrowth), nameof(Overgrowth.GetUnlockedAncients))]
    public static class Patches_AncientsUnlock_Overgrowth
    {
        [HarmonyPostfix]
        static void UnlockAllAncients(ref IEnumerable<AncientEventModel> __result, Overgrowth __instance)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return;
            __result = __instance.AllAncients;
        }
    }

    [HarmonyPatch(typeof(Hive), nameof(Hive.GetUnlockedAncients))]
    public static class Patches_AncientsUnlock_Hive
    {
        [HarmonyPostfix]
        static void UnlockAllAncients(ref IEnumerable<AncientEventModel> __result, Hive __instance)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return;
            __result = __instance.AllAncients;
        }
    }

    [HarmonyPatch(typeof(Glory), nameof(Glory.GetUnlockedAncients))]
    public static class Patches_AncientsUnlock_Glory
    {
        [HarmonyPostfix]
        static void UnlockAllAncients(ref IEnumerable<AncientEventModel> __result, Glory __instance)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return;
            __result = __instance.AllAncients;
        }
    }

    /// <summary>
    /// The Ancients any later act can draw from. The game leaves out Darv until the profile
    /// reveals the Darv epoch, which AP blocks.
    /// </summary>
    [HarmonyPatch(typeof(UnlockState), nameof(UnlockState.SharedAncients), MethodType.Getter)]
    public static class Patches_AncientsUnlock_Shared
    {
        [HarmonyPostfix]
        static void UnlockAllSharedAncients(ref IEnumerable<AncientEventModel> __result)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return;
            __result = ModelDb.AllSharedAncients;
        }
    }

    [HarmonyPatch(typeof(Underdocks), nameof(Underdocks.GetUnlockedAncients))]
    public static class Patches_AncientsUnlock_Underdocks
    {
        [HarmonyPostfix]
        static void UnlockAllAncients(ref IEnumerable<AncientEventModel> __result, Underdocks __instance)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                    MultiplayerFeature.Ancients
                ))
                return;
            __result = __instance.AllAncients;
        }
    }
}
