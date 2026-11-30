using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Extensions;
using StS2AP.Data;
using StS2AP.Utils;

namespace StS2AP.Patches
{
    /// <summary>
    /// Patches for `AbstractRoom` and all of its derived classes.
    /// Sends Archipelago location checks when entering rooms to track floor progress.
    /// </summary>
    public static class Patches_Floorsanity
    {
        /// <summary>
        /// Sends floor checks after the shared concrete room-entry wrapper has assigned the room ID.
        /// </summary>
        [HarmonyPatch(typeof(AbstractRoom), nameof(AbstractRoom.Enter))]
        private static class OnRoomEnter
        {
            [HarmonyPostfix]
            private static void Postfix(AbstractRoom __instance, IRunState? runState)
            {
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.FloorChecks))
                    return;

                TrySendFloorChecks(__instance, runState);
            }
        }

        /// <summary>
        /// The logic to determine if we need to send a location check
        /// </summary>
        /// <param name="runState">The current state of the run</param>
        static void TrySendFloorChecks(
            AbstractRoom room,
            IRunState? runState)
        {
            if (runState == null)
            {
                LogUtility.Error("Run state is null, skipping Archipelago floor checks");
                return;
            }

            var concreteRun = runState as RunState;
            int rawFloor = runState.TotalFloor;
            int normalizedFloor = MultiplayerSupport.IsRealMultiplayerRun && concreteRun != null
                ? rawFloor + concreteRun.CurrentActIndex
                : rawFloor;
            IEnumerable<Player> players =
                concreteRun != null
                    ? concreteRun.Players
                    : GameUtility.CurrentPlayer is { } currentPlayer
                        ? new[] { currentPlayer }
                        : Array.Empty<Player>();

            bool isMultiplayerBossBoundary = MultiplayerSupport.IsRealMultiplayerRun
                && concreteRun != null
                && room.RoomType == RoomType.Boss;

            foreach (var player in players)
            {
                if (!MultiplayerLocationChecks.TryGetCheckSettings(
                        player,
                        out ArchipelagoSettings settings))
                {
                    continue;
                }

                if (settings.Floorsanity && MultiplayerLocationChecks.IsCheckWriter(player))
                {
                    // IMPORTANT: Multiplayer has one fewer physical floor in every act. Keep the
                    // APWorld's singleplayer-compatible 17/16/15 layout by offsetting later acts,
                    // then emit the missing boss-arena milestone when the boss room is entered.
                    QueueFloorChecks(player, normalizedFloor + (isMultiplayerBossBoundary ? 1 : 0));
                }

                if (isMultiplayerBossBoundary)
                {
                    int act = concreteRun!.CurrentActIndex + 1;
                    if (MultiplayerLocationChecks.TryMarkBossCompensation(player, act))
                        ApplyMultiplayerBossCompensation(player, settings, act);
                }
            }
        }

        private static void QueueFloorChecks(Player player, int floor)
        {
            int lastFloor = Math.Clamp(floor, 0, LocationData.MaxFloor);
            var ids = Enumerable.Range(1, lastFloor)
                .Select(number => LocationData.GetFloorLocation(player, number));
            LocationCheckSendResult result = GameUtility.QueueChecks(ids);
            if (result.AcceptedCount > 0)
                LogUtility.Debug($"Recorded {result.AcceptedCount} floor check(s) through floor {floor}");
        }

        private static void ApplyMultiplayerBossCompensation(
            Player player,
            ArchipelagoSettings settings,
            int act)
        {
            // IMPORTANT: The APWorld intentionally retains the singleplayer location counts.
            // Multiplayer automatically contributes missing card, combat-gold, and potion checks
            // at the Act 1/2 bosses, plus the last Elite Relic and Elite Gold (Relic 10 for older
            // slots) at the Act 3 boss, so every replica advances the same numbered cursors at
            // deterministic boundaries.
            if (act is 1 or 2)
            {
                QueueSyntheticCardCheck(player, settings);

                if (settings.GoldSanity)
                {
                    int goldNumber = MultiplayerLocationChecks.IncrementGoldRewards(player);
                    if (goldNumber <= ArchipelagoProgress._maxGoldRewards)
                    {
                        MultiplayerLocationChecks.QueueCheck(
                            player,
                            $"{player.APName()} Combat Gold {goldNumber}",
                            LocationData.GetCombatGoldLocation(player, goldNumber)
                        );
                    }
                }

                if (settings.PotionSanity)
                {
                    int potionNumber = MultiplayerLocationChecks.IncrementPotionRewards(player);
                    if (potionNumber <= ArchipelagoProgress._maxPotionRewards)
                    {
                        MultiplayerLocationChecks.QueueCheck(
                            player,
                            $"{player.APName()} Potion Drop {potionNumber}",
                            LocationData.GetPotionDropLocation(player, potionNumber)
                        );
                    }
                }

                MultiplayerLocationChecks.PublishLocalProgress(player);
                return;
            }

            if (act == 3)
            {
                // Relic attempts also authorize and bank incoming relic rewards. This is only an
                // outgoing location replacement, so send the final Act 3 check without touching
                // the relic reward counters or BankedRelicRewards.
                // Older slots number all relics together, so their last check is Relic 10.
                if (LocationData.UsesLegacyLocations(player))
                {
                    MultiplayerLocationChecks.QueueCheck(
                        player,
                        $"{player.APName()} Relic {ArchipelagoProgress._maxRelicRewards}",
                        LocationData.GetLegacyRelicLocation(player, ArchipelagoProgress._maxRelicRewards)
                    );
                    return;
                }

                MultiplayerLocationChecks.QueueCheck(
                    player,
                    $"{player.APName()} Elite Relic {ArchipelagoProgress._maxEliteRelicRewards}",
                    LocationData.GetEliteRelicLocation(player, ArchipelagoProgress._maxEliteRelicRewards)
                );

                // The last Elite Gold check sits on the same elite as the last Elite Relic. Like
                // that relic check, it is sent without advancing the Elite Gold counter.
                if (settings.GoldSanity)
                {
                    MultiplayerLocationChecks.QueueCheck(
                        player,
                        $"{player.APName()} Elite Gold {ArchipelagoProgress._maxEliteGoldRewards}",
                        LocationData.GetEliteGoldLocation(player, ArchipelagoProgress._maxEliteGoldRewards)
                    );
                }
            }
        }

        private static void QueueSyntheticCardCheck(
            Player player,
            ArchipelagoSettings settings)
        {
            int attempt = MultiplayerLocationChecks.IncrementCardRewards(player);
            if (!settings.ShouldShuffleAllCards && attempt % 2 == 0)
                attempt = MultiplayerLocationChecks.IncrementCardRewards(player);

            int rewardNumber = settings.ShouldShuffleAllCards
                ? attempt
                : (attempt + 1) / 2;
            int maximum = settings.ShouldShuffleAllCards
                ? ArchipelagoProgress._maxCardRewards
                : ArchipelagoProgress._maxCardRewards / 2;
            if (rewardNumber <= maximum)
            {
                MultiplayerLocationChecks.QueueCheck(
                    player,
                    $"{player.APName()} Card Reward {rewardNumber}",
                    LocationData.GetCardRewardLocation(player, rewardNumber)
                );
            }
        }
    }
}
