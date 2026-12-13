using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.PotionPools;

namespace StS2AP.Patches;

/// <summary>Removes unlock filtering from the playable and shared potion pools.</summary>
[HarmonyPatch]
public static class Patches_UnlockAllPotions
{
    // Each pool overrides GetUnlockedPotions, so every override is patched.
    private static readonly Type[] Pools =
    [
        typeof(SharedPotionPool),
        typeof(IroncladPotionPool),
        typeof(SilentPotionPool),
        typeof(DefectPotionPool),
        typeof(NecrobinderPotionPool),
        typeof(RegentPotionPool),
#if STS2_AT_LEAST_0_113_0
        typeof(FoolPotionPool),
#endif
    ];

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() =>
        Pools.Select(pool => AccessTools.DeclaredMethod(pool, nameof(PotionPoolModel.GetUnlockedPotions)));

    [HarmonyPostfix]
    private static void Postfix(PotionPoolModel __instance, ref IEnumerable<PotionModel> __result) =>
        __result = __instance.AllPotions;
}
