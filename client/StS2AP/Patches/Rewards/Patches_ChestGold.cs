using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
#if STS2_AT_LEAST_0_113_0
using MegaCrit.Sts2.Core.Runs;
#endif
using StS2AP.Data;
using StS2AP.Extensions;

namespace StS2AP.Patches;

/// <summary>
/// With GoldSanity, an act's first treasure chest sends that act's Chest Gold check instead of
/// giving its 42-52 gold. Everything else the chest pays still happens, such as a Spoils Map's
/// gold.
/// </summary>
public static class Patches_ChestGold
{
    /// <summary>
    /// Every replica runs this for every player who opens a chest, so the decision uses only
    /// replicated settings and run state: each copy of the run skips the same gold.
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
                || !Hook.ShouldGenerateTreasure(player.RunState, player)
                || !IsFirstChestOfAct(player))
            {
                return true;
            }

            __result = OpenChestWithoutGold(__instance, player);
            return false;
        }

        /// <summary>
        /// Whether the chest being opened is in the act's first treasure room. A ? room can turn
        /// into a second chest in an act; that chest keeps its gold, because the act has only one
        /// Chest Gold check. The map history is shared run state, so every replica agrees.
        /// </summary>
        private static bool IsFirstChestOfAct(Player player)
        {
            var history = player.RunState.MapPointHistory;
            int act = player.RunState.CurrentActIndex;
            return act >= history.Count
                || history[act].Count(entry => entry.HasRoomOfType(RoomType.Treasure)) <= 1;
        }

        /// <summary>
        /// The native chest reward minus its gold. Returns the gold the chest still paid, which
        /// the treasure room shows as falling coins.
        /// </summary>
        private static async Task<int> OpenChestWithoutGold(OneOffSynchronizer synchronizer, Player player)
        {
            int act = player.RunState.CurrentActIndex + 1;
            MultiplayerLocationChecks.QueueCheck(
                player,
                $"{player.APName()} Chest Gold {act}",
                LocationData.GetChestGoldLocation(player, act)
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
