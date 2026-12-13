using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Unlocks;
using StS2AP.Utils;

namespace StS2AP.Patches;

/// <summary>
/// AP character locks must not restrict Splash's other-character attack choices.
/// Keep its native pool exclusion, combat RNG, upgrades, and card-selection lifecycle.
/// </summary>
[HarmonyPatch]
public static class Patches_Splash
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() =>
    [
        CharacterCardPoolLookup.AsyncBody(
            AccessTools.DeclaredMethod(typeof(Splash), nameof(Splash.OnPlay)), "Splash's OnPlay"),
    ];

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(
        IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) =>
        CharacterCardPoolLookup.Replace(instructions, __originalMethod, typeof(Splash),
            AccessTools.Method(typeof(Patches_Splash), nameof(GetCardPools)));

    private static IEnumerable<CardPoolModel> GetCardPools(UnlockState unlockState, Splash card) =>
        CrossCharacterCardPoolUtility.TryGetPools(card.Owner, out var pools)
            ? pools
            : unlockState.CharacterCardPools;
}
