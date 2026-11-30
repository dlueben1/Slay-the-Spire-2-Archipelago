using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Rooms;

namespace StS2AP.Patches;

/// <summary>
/// With PotionSanity, a potion the game forces after combat (White Beast Statue) stays a native
/// potion. Whether that combat also gives a Potion Drop check is rolled with the normal potion
/// odds, as if nothing forced the potion, and those odds move as they would without the relic.
/// </summary>
public static class Patches_ForcedPotionRewards
{
    // The roll happens inside RewardsSet.GenerateRewardsFor, whose postfix then reads it. Every
    // replica rolls the same shared RNG for every player, so they all read the same result.
    private static readonly Dictionary<Player, bool> NaturalRolls = new();

    /// <summary>
    /// Takes the normal-odds roll made for a forced potion in the reward being built. Returns
    /// false when the player's potion was not forced.
    /// </summary>
    public static bool TryTakeNaturalRoll(Player player, out bool potionDropped)
    {
        if (!NaturalRolls.Remove(player, out potionDropped))
            return false;
        return true;
    }

    [HarmonyPatch(typeof(PotionRewardOdds), nameof(PotionRewardOdds.Roll))]
    private static class RollNormallyForForcedPotions
    {
        [HarmonyPrefix]
        private static bool Prefix(PotionRewardOdds __instance, Player player, RoomType roomType, ref bool __result)
        {
            NaturalRolls.Remove(player);
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(MultiplayerFeature.CombatRewardLocations)
                || !MultiplayerLocationChecks.TryGetCheckSettings(player, out ArchipelagoSettings settings)
                || !settings.PotionSanity
                || !Hook.ShouldForcePotionReward(player.RunState, player, roomType))
            {
                return true;
            }

            NaturalRolls[player] = RollWithoutForcing(__instance, roomType);
            __result = true;
            return false;
        }

        /// <summary>The native roll with the forcing hook left out.</summary>
        private static bool RollWithoutForcing(PotionRewardOdds odds, RoomType roomType)
        {
            float eliteBonus = roomType == RoomType.Elite ? PotionRewardOdds.eliteBonus : 0f;
            float chance = odds.CurrentValue + eliteBonus * 0.5f;
            if (odds._rng.NextFloat() < chance)
            {
                odds.OverrideCurrentValue(odds.CurrentValue - 0.1f);
                return true;
            }

            odds.OverrideCurrentValue(odds.CurrentValue + 0.1f);
            return false;
        }
    }
}
