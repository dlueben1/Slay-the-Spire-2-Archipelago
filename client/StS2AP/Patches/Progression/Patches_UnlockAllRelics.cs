using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;

namespace StS2AP.Patches;

/// <summary>Removes unlock filtering from the playable and shared relic pools.</summary>
[HarmonyPatch]
public static class Patches_UnlockAllRelics
{
    // Each pool overrides GetUnlockedRelics, so every override is patched.
    private static readonly Type[] Pools =
    [
        typeof(SharedRelicPool),
        typeof(IroncladRelicPool),
        typeof(SilentRelicPool),
        typeof(DefectRelicPool),
        typeof(NecrobinderRelicPool),
        typeof(RegentRelicPool),
#if STS2_AT_LEAST_0_113_0
        typeof(FoolRelicPool),
#endif
    ];

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() =>
        Pools.Select(pool => AccessTools.DeclaredMethod(pool, nameof(RelicPoolModel.GetUnlockedRelics)));

    [HarmonyPostfix]
    private static void Postfix(RelicPoolModel __instance, ref IEnumerable<RelicModel> __result) =>
        __result = __instance.AllRelics;
}
