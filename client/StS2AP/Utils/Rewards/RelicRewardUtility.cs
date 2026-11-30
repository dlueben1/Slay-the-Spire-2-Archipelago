using MegaCrit.Sts2.Core.Entities.Players;
using StS2AP.Data;
using StS2AP.Extensions;
using static StS2AP.Data.ItemTable;
using StS2AP.Utils.RunGraph;

namespace StS2AP.Utils
{
    /// <summary>
    /// Which numbered relic locations a natural relic reward counts toward.
    /// </summary>
    public enum RelicRewardSource
    {
        /// <summary>An opened chest with a relic.</summary>
        Chest,

        /// <summary>An Elite's relic reward. Black Star's extra relic is not counted.</summary>
        Elite,
    }

    /// <summary>
    /// Coordinates AP Relic receipts with a run's Chest Relic and Elite Relic rewards. The first
    /// configured receipts are available immediately; later receipts must be paired with an earned
    /// natural relic reward, from either source.
    /// </summary>
    public static class RelicRewardUtility
    {
        /// <summary>
        /// The anytime value that should be captured when a new run starts. A local override wins
        /// over slot data, and the result is kept within the number of Relic checks in a run.
        /// </summary>
        public static int EffectiveAvailableAnytime
        {
            get
            {
                var localSettings = ArchipelagoClient.LocalSettings.Value;
                var configuredValue = !MultiplayerSupport.UsesFrozenHostSettings
                    && localSettings.OverrideRelicRewardsAvailableAnytime
                    ? localSettings.RelicRewardsAvailableAnytime
                    : ArchipelagoClient.Settings?.RelicRewardsAvailableAnytime
                        ?? localSettings.RelicRewardsAvailableAnytime;

                return Math.Clamp(configuredValue, 0, ArchipelagoProgress._maxRelicRewards);
            }
        }

        /// <summary>
        /// Records one eligible natural relic source. Every attempt is counted, but only those
        /// within its source's locations create an AP check and a bank that can be paired with a
        /// Relic receipt. Returns the reward's number within its source, and its number among all
        /// relic rewards that earned a claim this run, which older slots use for their checks.
        /// </summary>
        public static bool RecordEligibleReward(
            Player player,
            RelicRewardSource source,
            out int rewardNumber,
            out int sharedNumber)
        {
            sharedNumber = 0;
            bool localOwner = MultiplayerLocationChecks.IsLocalProgressOwner(player);
            ApRunProgressState? replicated = null;
            if (MultiplayerSupport.IsRealMultiplayerRun
                && !localOwner
                && !MultiplayerLocationChecks.TryGetRemoteProgress(player, out replicated))
            {
                rewardNumber = int.MaxValue;
                return false;
            }

            bool usesLocalProgress = localOwner || !MultiplayerSupport.IsRealMultiplayerRun;
            if (usesLocalProgress)
            {
                rewardNumber = source == RelicRewardSource.Chest
                    ? ++ArchipelagoClient.Progress.ChestRelicRewardsAttempted
                    : ++ArchipelagoClient.Progress.EliteRelicRewardsAttempted;
            }
            else
            {
                rewardNumber = source == RelicRewardSource.Chest
                    ? ++replicated!.ChestRelicRewardsAttempted
                    : ++replicated!.EliteRelicRewardsAttempted;
            }

            int locationCount = source == RelicRewardSource.Chest
                ? ArchipelagoProgress._maxChestRelicRewards
                : ArchipelagoProgress._maxEliteRelicRewards;
            if (rewardNumber > locationCount)
            {
                MultiplayerLocationChecks.PublishLocalProgress(player);
                return false;
            }

            if (usesLocalProgress)
            {
                sharedNumber = ++ArchipelagoClient.Progress.RelicRewardsAttempted;
                ArchipelagoClient.Progress.BankedRelicRewards++;
            }
            else
            {
                sharedNumber = ++replicated!.RelicRewardsAttempted;
                replicated.BankedRelicRewards++;
            }
            if (localOwner)
                RelicCoupons.RefreshCounter(player);
            MultiplayerLocationChecks.PublishLocalProgress(player);
            return true;
        }

        /// <summary>
        /// Returns whether a gated Relic receipt is waiting for a natural relic source.
        /// </summary>
        public static bool HasWaitingReceiptForNaturalReward(Player player)
        {
            return FindWaitingReceiptIndexForNaturalReward(player).HasValue;
        }

        /// <summary>
        /// Returns the number of gated Relic receipts still waiting for a natural relic source.
        /// Used by the opt-in relic debug overlay.
        /// </summary>
        public static int CountWaitingReceiptsForNaturalReward(Player player)
        {
            var progress = ArchipelagoClient.Progress;
            return GetRelicReceipts(player)
                .Skip(GetAvailableAnytimeForRun())
                .Count(receipt =>
                    !progress.Items.IsUsed(receipt.Index)
                    && !progress.RelicChoiceAssignments.ContainsKey(receipt.Index)
                    && !RelicReceiptMultiplayer.IsReserved(player, receipt.Index)
                );
        }

        /// <summary>
        /// Returns every AP Relic receipt received for the current character, including anytime,
        /// waiting, assigned, and already-consumed receipts.
        /// </summary>
        public static int CountReceivedRelics(Player player)
        {
            return GetRelicReceipts(player).Count();
        }

        /// <summary>
        /// Returns the signed Relic Coupons counter. Negative values mean more eligible natural
        /// relic rewards are needed; positive values mean more AP Relic receipts are needed.
        /// </summary>
        public static int GetCouponBalance(Player? player)
        {
            var progress = ArchipelagoClient.Progress;
            var earnedRewards = Math.Min(
                ArchipelagoProgress._maxRelicRewards,
                progress.RelicRewardsAttempted
            );
            var relicReceipts = player == null ? 0 : CountReceivedRelics(player);

            return earnedRewards
                + progress.RelicRewardsAvailableAnytimeForRun
                - relicReceipts;
        }

        /// <summary>
        /// Pairs the newly recorded bank with the oldest waiting gated receipt. The AP item is
        /// consumed immediately because the native reward screen now owns the relic grant.
        /// Returns true if it succeeded consuming a receipt.
        /// </summary>
        public static bool TryConsumeWaitingReceiptForNaturalReward(Player player, int? frozenReceiptIndex = null)
        {
            bool localOwner = MultiplayerLocationChecks.IsLocalProgressOwner(player);
            ApRunProgressState? replicated = null;
            if (MultiplayerSupport.IsRealMultiplayerRun
                && !localOwner
                && !MultiplayerLocationChecks.TryGetRemoteProgress(player, out replicated))
            {
                return false;
            }

            int? receiptIndex = frozenReceiptIndex ?? FindWaitingReceiptIndexForNaturalReward(player);
            if (!receiptIndex.HasValue)
                return false;

            bool used = localOwner || !MultiplayerSupport.IsRealMultiplayerRun
                ? ArchipelagoClient.Progress.Items.IsUsed(receiptIndex.Value)
                : replicated!.UsedItems.Contains(receiptIndex.Value);
            if (used)
                return frozenReceiptIndex.HasValue;

            int bankedRewards = localOwner || !MultiplayerSupport.IsRealMultiplayerRun
                ? ArchipelagoClient.Progress.BankedRelicRewards
                : replicated!.BankedRelicRewards;

            if (bankedRewards <= 0)
            {
                LogUtility.Error(
                    $"Cannot pair Relic item w/ index {receiptIndex.Value} for {player.APName()}: " +
                    "no banked relic reward exists"
                );
                return false;
            }

            if (localOwner || !MultiplayerSupport.IsRealMultiplayerRun)
            {
                ArchipelagoClient.Progress.Items.MarkUsed(receiptIndex.Value);
                ArchipelagoClient.Progress.BankedRelicRewards--;
                ApRunGraphRecorder.RecordItemClaim(receiptIndex.Value);
            }
            else
            {
                replicated!.UsedItems.Add(receiptIndex.Value);
                replicated.BankedRelicRewards--;
            }
            if (localOwner)
                RelicCoupons.Activate(player);
            LogUtility.Info(
                $"Paired Relic item w/ index {receiptIndex.Value} with a natural relic reward; " +
                $"{bankedRewards - 1} banked reward(s) remain"
            );
            MultiplayerLocationChecks.PublishLocalProgress(player);
            return true;
        }

        /// <summary>
        /// Removes the bank created for the current natural reward when compatibility changes
        /// prevent suppressing the corresponding native relic.
        /// </summary>
        public static void DiscardLastBankedReward(Player player)
        {
            bool localOwner = MultiplayerLocationChecks.IsLocalProgressOwner(player);
            if (!MultiplayerSupport.IsRealMultiplayerRun || localOwner)
            {
                if (ArchipelagoClient.Progress.BankedRelicRewards > 0)
                    ArchipelagoClient.Progress.BankedRelicRewards--;
                if (localOwner)
                    RelicCoupons.RefreshCounter(player);
            }
            else if (MultiplayerLocationChecks.TryGetRemoteProgress(
                player,
                out ApRunProgressState progress)
                && progress.BankedRelicRewards > 0)
            {
                progress.BankedRelicRewards--;
            }
            MultiplayerLocationChecks.PublishLocalProgress(player);
        }

        /// <summary>
        /// Pairs older earned banks with waiting gated receipts for display in the AP reward menu.
        /// The assignment is persisted before the bank is spent, so reopening or loading cannot
        /// reroll the offered relic. The value remains a list to support multiple choices later.
        /// </summary>
        public static void ReconcileBankedRewards(Player player, IReadOnlySet<int>? approvedMenu = null)
        {
            // Multiplayer assigns only after the host has excluded receipts reserved by a chest.
            // Item callbacks still publish receipt history; opening the menu performs the pairing.
            if (MultiplayerSupport.IsRealMultiplayerRun && approvedMenu == null)
                return;
            var progress = ArchipelagoClient.Progress;
            bool changed = false;
            while (progress.BankedRelicRewards > 0)
            {
                var receipt = MultiplayerSupport.IsRealMultiplayerRun
                    ? GetRelicReceipts(player).Skip(GetAvailableAnytimeForRun()).FirstOrDefault(r =>
                        !progress.Items.IsUsed(r.Index)
                        && !progress.RelicChoiceAssignments.ContainsKey(r.Index)
                        && approvedMenu!.Contains(r.Index)
                        && RelicReceiptMultiplayer.CanUseMenu(player, r.Index))
                    : FindWaitingReceiptForNaturalReward(player);
                if (receipt == null)
                    break;

                var choices = progress.GetOrAssignRelicChoices(
                    receipt.Index,
                    player,
                    RelicSightChoices.AssignmentChoiceCount
                );
                if (choices.Count == 0)
                {
                    LogUtility.Error(
                        $"Could not pair banked relic reward with AP item w/ index {receipt.Index} " +
                        $"for {player.APName()}; " +
                        "leaving both available for retry"
                    );
                    if (changed)
                        ApRunData.PublishLocalProgress(player);
                    return;
                }

                progress.BankedRelicRewards--;
                changed = true;
                RelicCoupons.Activate(player);
                LogUtility.Info(
                    $"Assigned banked relic reward to AP item w/ index {receipt.Index}; " +
                    $"{progress.BankedRelicRewards} banked reward(s) remain"
                );
            }
            if (changed)
                ApRunData.PublishLocalProgress(player);
        }

        /// <summary>
        /// Returns whether this Relic receipt belongs in the AP reward menu. Receipts are available
        /// there when they are among the run's first X or have a persisted banked assignment.
        /// Multiplayer also advertises unassigned bank pairs; the host approves them on opening.
        /// </summary>
        public static bool IsAvailableInRewardMenu(IndexedItemInfo receipt, Player player)
        {
            var progress = ArchipelagoClient.Progress;
            if (progress.Items.IsUsed(receipt.Index)
                || receipt.Item.GetCharacterItemType() != APItem.Relic
                || receipt.Item.GetAPCharacterNumber() != player.GetAPCharacterNumber())
            {
                return false;
            }

            if (MultiplayerSupport.IsRealMultiplayerRun)
                return GetMenuReservationCandidates(player).Contains(receipt.Index)
                    && (!RelicReceiptMultiplayer.IsReserved(player, receipt.Index)
                        || RelicReceiptMultiplayer.CanUseMenu(player, receipt.Index));

            return IsAnytimeReceipt(receipt, player)
                || progress.RelicChoiceAssignments.ContainsKey(receipt.Index);
        }

        private static IndexedItemInfo? FindWaitingReceiptForNaturalReward(Player player)
        {
            var progress = ArchipelagoClient.Progress;
            return GetRelicReceipts(player)
                .Skip(GetAvailableAnytimeForRun())
                .FirstOrDefault(receipt =>
                    !progress.Items.IsUsed(receipt.Index)
                    && !progress.RelicChoiceAssignments.ContainsKey(receipt.Index)
                    && !RelicReceiptMultiplayer.IsReserved(player, receipt.Index)
                );
        }

        public static int? FindWaitingReceiptIndexForNaturalReward(Player player)
        {
            if (!MultiplayerSupport.IsRealMultiplayerRun
                || MultiplayerLocationChecks.IsLocalProgressOwner(player))
            {
                return FindWaitingReceiptForNaturalReward(player)?.Index;
            }

            if (!MultiplayerLocationChecks.TryGetRemoteProgress(
                player,
                out ApRunProgressState progress))
                return null;

            return MultiplayerLocationChecks.GetReplicatedRelicReceiptIndexes(player, progress)
                .Skip(Math.Clamp(
                    progress.RelicRewardsAvailableAnytimeForRun,
                    0,
                    ArchipelagoProgress._maxRelicRewards
                ))
                .Where(index =>
                    !progress.UsedItems.Contains(index)
                    && !progress.RelicChoiceAssignments.ContainsKey(index)
                    && !RelicReceiptMultiplayer.IsReserved(player, index))
                .Select(index => (int?)index)
                .FirstOrDefault();
        }

        public static IReadOnlyList<int> GetMenuReservationCandidates(Player player)
        {
            var progress = ArchipelagoClient.Progress;
            var receipts = GetRelicReceipts(player).ToList();
            var available = receipts.Take(GetAvailableAnytimeForRun())
                .Concat(receipts.Where(r => progress.RelicChoiceAssignments.ContainsKey(r.Index)));
            var waiting = receipts.Skip(GetAvailableAnytimeForRun()).Where(r =>
                !progress.Items.IsUsed(r.Index)
                && !progress.RelicChoiceAssignments.ContainsKey(r.Index)
                && (!RelicReceiptMultiplayer.IsReserved(player, r.Index)
                    || RelicReceiptMultiplayer.CanUseMenu(player, r.Index)))
                .Take(progress.BankedRelicRewards);
            return available.Concat(waiting).Where(r => !progress.Items.IsUsed(r.Index))
                .Select(r => r.Index).Distinct().ToList();
        }

        /// <summary>Opening order must not renumber the host's frozen chest check.</summary>
        /// <returns>
        /// The chest's number among all relic rewards that earned a claim this run, which older
        /// slots use for their checks, or 0 when this replica has no progress for the player.
        /// </returns>
        public static int RecordFrozenChestReward(Player player, int rewardNumber)
        {
            int sharedNumber = 0;
            bool local = MultiplayerLocationChecks.IsLocalProgressOwner(player);
            if (local)
            {
                var progress = ArchipelagoClient.Progress;
                int earned = NewlyEarnedChestRewards(rewardNumber, progress.ChestRelicRewardsAttempted);
                progress.BankedRelicRewards += earned;
                progress.RelicRewardsAttempted += earned;
                progress.ChestRelicRewardsAttempted = Math.Max(progress.ChestRelicRewardsAttempted, rewardNumber);
                sharedNumber = progress.RelicRewardsAttempted;
                RelicCoupons.RefreshCounter(player);
            }
            else if (MultiplayerLocationChecks.TryGetRemoteProgress(player, out var progress))
            {
                int earned = NewlyEarnedChestRewards(rewardNumber, progress.ChestRelicRewardsAttempted);
                progress.BankedRelicRewards += earned;
                progress.RelicRewardsAttempted += earned;
                progress.ChestRelicRewardsAttempted = Math.Max(progress.ChestRelicRewardsAttempted, rewardNumber);
                sharedNumber = progress.RelicRewardsAttempted;
            }
            MultiplayerLocationChecks.PublishLocalProgress(player);
            return sharedNumber;
        }

        /// <summary>
        /// The check a counted relic reward sends. CompatFlag 4 slots number chests and elites
        /// separately; older slots number every relic reward together as Relic 1-10.
        /// </summary>
        public static (long Id, string Name) GetRelicCheck(
            Player player,
            RelicRewardSource source,
            int rewardNumber,
            int sharedNumber)
        {
            if (LocationData.UsesLegacyLocations(player))
                return (LocationData.GetLegacyRelicLocation(player, sharedNumber), $"{player.APName()} Relic {sharedNumber}");

            return source == RelicRewardSource.Chest
                ? (LocationData.GetChestRelicLocation(player, rewardNumber), $"{player.APName()} Chest Relic {rewardNumber}")
                : (LocationData.GetEliteRelicLocation(player, rewardNumber), $"{player.APName()} Elite Relic {rewardNumber}");
        }

        private static int NewlyEarnedChestRewards(int rewardNumber, int chestsAlreadyCounted) =>
            Math.Max(0, Math.Min(rewardNumber, ArchipelagoProgress._maxChestRelicRewards)
                - Math.Min(chestsAlreadyCounted, ArchipelagoProgress._maxChestRelicRewards));

        private static bool IsAnytimeReceipt(IndexedItemInfo receipt, Player player)
        {
            return GetRelicReceipts(player)
                .Take(GetAvailableAnytimeForRun())
                .Any(candidate => candidate.Index == receipt.Index);
        }

        private sealed record RelicReceiptCache(
            ApReceivedItemLedger Ledger,
            long Revision,
            long? CharacterOffset,
            IReadOnlyList<IndexedItemInfo> Receipts);

        // Menu and badge checks look up the receipts once per Relic receipt, so keep the
        // filtered list until the ledger changes instead of rescanning all AP history each time.
        private static RelicReceiptCache? _relicReceipts;

        private static IReadOnlyList<IndexedItemInfo> GetRelicReceipts(Player player)
        {
            var ledger = ArchipelagoClient.Progress.Items;
            var characterOffset = player.GetAPCharacterNumber();
            if (_relicReceipts is { } cached
                && ReferenceEquals(cached.Ledger, ledger)
                && cached.Revision == ledger.Revision
                && cached.CharacterOffset == characterOffset)
            {
                return cached.Receipts;
            }

            // The ledger already lists receipts in AP item index order.
            IndexedItemInfo[] receipts = ledger.Received
                .Where(receipt =>
                    receipt.Item.GetAPCharacterNumber() == characterOffset
                    && receipt.Item.GetCharacterItemType() == APItem.Relic
                )
                .ToArray();
            _relicReceipts = new RelicReceiptCache(ledger, ledger.Revision, characterOffset, receipts);
            return receipts;
        }

        private static int GetAvailableAnytimeForRun()
        {
            return Math.Clamp(
                ArchipelagoClient.Progress.RelicRewardsAvailableAnytimeForRun,
                0,
                ArchipelagoProgress._maxRelicRewards
            );
        }
    }
}
