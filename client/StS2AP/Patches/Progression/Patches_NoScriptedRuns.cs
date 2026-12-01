using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace StS2AP.Patches;

/// <summary>
/// The game scripts parts of a new profile's runs to introduce the content in a set order. An AP
/// run should play like any other run, whatever the profile has done before, so these are off.
/// The first run's fixed card rewards are turned off in <see cref="Patches_DisableTutorial"/>.
/// </summary>
public static class Patches_NoScriptedRuns
{
    /// <summary>
    /// Every Standard run gives each act the first boss in its discovery order that the profile
    /// has not fought yet. On the profile's first run, Overgrowth's first fights, events and
    /// elites also come in a set order.
    /// </summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.ShouldApplyTutorialModifications))]
    private static class NoDiscoveryOrder
    {
        [HarmonyPostfix]
        private static void Postfix(ref bool __result) => __result = false;
    }

    /// <summary>
    /// In singleplayer, a run always gets an alternative act (Underdocks) until the profile has
    /// finished a run that reached it. AP unlocks Underdocks, so a new profile got it as Act 1 in
    /// every run. Treating every act as a default one makes Act 1 a random pick.
    /// </summary>
    [HarmonyPatch(typeof(ActModel), nameof(ActModel.GetRandomList))]
    private static class NoForcedNewAct
    {
        private static readonly MethodInfo IsDefaultGetter =
            AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.IsDefault));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(IsDefaultGetter))
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Call,
                        AccessTools.Method(typeof(NoForcedNewAct), nameof(TreatAsDefault)))
                        .MoveLabelsFrom(instruction);
                    continue;
                }
                yield return instruction;
            }

            if (replaced == 0)
                LogUtility.Warn("Found no new-act check in ActModel.GetRandomList.");
        }

        // Takes the act the original call would have read.
        private static bool TreatAsDefault(ActModel _) => true;
    }

    /// <summary>
    /// On the profile's first run, the first two unknown rooms are events and the third is a fight.
    /// </summary>
    [HarmonyPatch(typeof(UnknownMapPointOdds), nameof(UnknownMapPointOdds.Roll))]
    private static class NoScriptedUnknownRooms
    {
        private static readonly MethodInfo NumberOfRunsGetter =
            AccessTools.PropertyGetter(typeof(UnlockState), nameof(UnlockState.NumberOfRuns));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(NumberOfRunsGetter))
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Call,
                        AccessTools.Method(typeof(NoScriptedUnknownRooms), nameof(NotFirstRun)))
                        .MoveLabelsFrom(instruction);
                    continue;
                }
                yield return instruction;
            }

            if (replaced == 0)
                LogUtility.Warn("Found no first-run check in UnknownMapPointOdds.Roll.");
        }

        private static int NotFirstRun(UnlockState unlockState) =>
            Math.Max(1, unlockState.NumberOfRuns);
    }

    /// <summary>On the profile's first singleplayer run, the first chest always holds Gorget.</summary>
    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.TryGetRelicForTutorial))]
    private static class NoScriptedFirstChest
    {
        [HarmonyPrefix]
        private static bool Prefix(ref RelicModel? __result)
        {
            __result = null;
            return false;
        }
    }

    /// <summary>
    /// On the profile's first singleplayer run, the first unassigned map point is an event.
    /// </summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.TryGetRoomTypeForTutorial))]
    private static class NoScriptedFirstRoom
    {
        [HarmonyPrefix]
        private static bool Prefix(ref RoomType roomType, ref bool __result)
        {
            roomType = RoomType.Unassigned;
            __result = false;
            return false;
        }
    }
}
