using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Multiplayer.Game;
#if STS2_AT_LEAST_0_113_0
using MegaCrit.Sts2.Core.Runs;
#endif
using StS2AP.Data;
using StS2AP.Extensions;

namespace StS2AP.Patches;

/// <summary>
/// With GoldSanity, each of a run's first three chests with treasure sends a Chest Gold check
/// instead of giving its 42-52 gold, in order like Chest Relic: Chest Gold N is the Nth chest.
/// Later chests keep their gold. Everything else a chest pays still happens, such as a Spoils
/// Map's gold.
/// </summary>
public static class Patches_ChestGold
{
    /// <summary>
    /// Every replica runs this for every player who opens a chest and advances that player's
    /// replicated Chest Gold count, so each copy of the run skips the same gold.
    /// </summary>
    [HarmonyPatch(typeof(OneOffSynchronizer), nameof(OneOffSynchronizer.DoTreasureRoomRewards))]
    private static class ReplaceChestGold
    {
        [HarmonyPrefix]
        private static bool Prefix(OneOffSynchronizer __instance, Player player, ref Task<int> __result)
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(MultiplayerFeature.CombatRewardLocations)
                || !MultiplayerLocationChecks.TryGetCheckSettings(player, out ArchipelagoSettings settings)
                || !settings.GoldSanity
                // Slots before CompatFlag 4 have no Chest Gold checks and keep the chest's gold.
                || !settings.HasCompat4Locations()
                // An empty chest, such as one under Silver Crucible, pays nothing in vanilla either.
                || !Hook.ShouldGenerateTreasure(player.RunState, player))
            {
                return true;
            }

            int rewardNumber = MultiplayerLocationChecks.IncrementChestGoldRewards(player);
            MultiplayerLocationChecks.PublishLocalProgress(player);
            if (rewardNumber > ArchipelagoProgress._maxChestGoldRewards)
                return true;

            __result = OpenChestWithoutGold(__instance, player, rewardNumber);
            return false;
        }

        /// <summary>
        /// The native chest reward minus its gold. Returns the gold the chest still paid, which
        /// the treasure room shows as falling coins.
        /// </summary>
        private static async Task<int> OpenChestWithoutGold(
            OneOffSynchronizer synchronizer,
            Player player,
            int rewardNumber)
        {
            MultiplayerLocationChecks.QueueCheck(
                player,
                $"{player.APName()} Chest Gold {rewardNumber}",
                LocationData.GetChestGoldLocation(player, rewardNumber)
            );

#if STS2_AT_LEAST_0_113_0
            // Blitz chests pay no gold and skip Spoils Maps.
            if (player.RunState.GameMode == GameMode.Blitz)
                return 0;
#endif
            // Roll the skipped gold anyway, so the player's reward RNG stays where vanilla leaves
            // it and later rewards match an unmodded run of the same seed.
            player.PlayerRng.Rewards.NextInt(42, 53);
            return await synchronizer.TryHandleSpoilsMap(player);
        }
    }
}
