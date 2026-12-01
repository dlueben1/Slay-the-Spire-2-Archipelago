using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Timeline.Epochs;
using MegaCrit.Sts2.Core.Unlocks;

namespace StS2AP.Patches;

/// <summary>
/// Puts the events that Timeline epochs unlock (Trash Heap, Reflections and Colorful
/// Philosophers) in every run. AP blocks epochs, so without this a profile that starts on AP
/// never sees them.
/// </summary>
[HarmonyPatch(typeof(ActModel), nameof(ActModel.GenerateRooms),
#if STS2_AT_LEAST_0_113_0
    [typeof(Rng), typeof(UnlockState), typeof(bool), typeof(bool)]
#else
    [typeof(Rng), typeof(UnlockState), typeof(bool)]
#endif
)]
public static class Patches_UnlockAllEvents
{
    private static readonly Type[] EventEpochs =
        [typeof(Event1Epoch), typeof(Event2Epoch), typeof(Event3Epoch)];

    /// <summary>
    /// Replaces each <c>unlockState.IsEpochRevealed&lt;EventNEpoch&gt;()</c> check with true, so the
    /// events stay in the list the act shuffles, as they do for a profile that has the epochs.
    /// </summary>
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (IsEventEpochCheck(instruction))
            {
                replaced++;
                yield return new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(Patches_UnlockAllEvents), nameof(EventEpochRevealed)))
                    .MoveLabelsFrom(instruction);
                continue;
            }
            yield return instruction;
        }

        if (replaced != EventEpochs.Length)
            LogUtility.Warn($"Unlock all events: replaced {replaced} of {EventEpochs.Length} epoch checks in ActModel.GenerateRooms.");
    }

    private static bool IsEventEpochCheck(CodeInstruction instruction) =>
        instruction.operand is MethodInfo { Name: nameof(UnlockState.IsEpochRevealed), IsGenericMethod: true } method
        && method.DeclaringType == typeof(UnlockState)
        && EventEpochs.Contains(method.GetGenericArguments()[0]);

    // Takes the UnlockState the original call would have used.
    private static bool EventEpochRevealed(UnlockState _) => true;
}
