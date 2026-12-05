using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Unlocks;
using StS2AP.Utils;

namespace StS2AP.Patches;

/// <summary>
/// AP character locks control run selection, not Kaleidoscope's other-character choices.
/// Replace only this relic's pool lookup and retain its native generation and reward lifecycle.
/// </summary>
[HarmonyPatch]
public static class Patches_Kaleidoscope
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() =>
    [
        CharacterCardPoolLookup.AsyncBody(
            AccessTools.Method(typeof(Kaleidoscope), nameof(Kaleidoscope.AfterObtained)), "Kaleidoscope's AfterObtained"),
    ];

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) =>
        CharacterCardPoolLookup.Replace(instructions, __originalMethod, typeof(Kaleidoscope),
            AccessTools.Method(typeof(Patches_Kaleidoscope), nameof(GetCardPools)));

    private static IEnumerable<CardPoolModel> GetCardPools(UnlockState unlockState, Kaleidoscope relic)
    {
        var player = relic.Owner;
        if (!CrossCharacterCardPoolUtility.TryGetPools(player, out var pools))
            return unlockState.CharacterCardPools;

        LogUtility.Info($"Kaleidoscope: using {pools.Count} owner-scoped character card pools for player {player.NetId}");
        return pools;
    }
}
