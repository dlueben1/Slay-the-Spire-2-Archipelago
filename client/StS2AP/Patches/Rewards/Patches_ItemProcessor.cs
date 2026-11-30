
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.Models;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Data;
using StS2AP.Utils;
using System.Collections.Concurrent;
using StS2AP.Extensions;
using StS2AP.Utils.Combat;
using static StS2AP.Data.ItemTable;

namespace StS2AP.Patches 
{

    ///<summary>
    /// This class facilitates Item Processing.
    /// In general, item processing should happen on the main godot thread, in order to avoid
    /// race conditions.  As such, any reading or writing to the ArchipelagoProgress global
    /// should happen on the main thread.
    /// </summary>
    public static class Patches_ItemProcessor {

        private static ConcurrentQueue<IndexedItemInfo> ProcessQueue { get; } = new();
        public static int LastIndexHandled { get; set; }
        // Sufficient assuming we're single threaded
        private static bool Paused { get; set; } = false;

        public static event Action<CharacterConfig>? CharacterUnlocked;
        
        /// <summary>
        /// Adds an item to the processing queue.  
        /// </summary>
        /// <param name="info"> The item to process</param>
        public static void AddToQueue(IndexedItemInfo info)
        {
            LogUtility.Debug($"Enqueuing {info.Item.ItemName}");
            ProcessQueue.Enqueue(info);
            if(!RunManager.Instance.IsInProgress) 
            {
                LogUtility.Debug($"Processing {info.Item.ItemName}, since not in game");
                // We're not in a run, so the NRun._Process function won't fire.
                // As such, send a task to the main thread to do stuff
                Callable.From(ProcessItemInQueue).CallDeferred();
            }
        }

        private static void ProcessItemInQueue()
        {
            // Don't want to block, but also don't want to be processing items while a reprocess is going on
            // When the run is finally started, this will get fired on every "tick", for some definition of tick
            if(Paused)
            {
                return;
            }

            while (ProcessQueue.TryDequeue(out var info))
            {
                // If we've already processed this, don't do it again.
                if(info.Index <= LastIndexHandled)
                {
                    return;
                }
                ProcessItem(info);
                LastIndexHandled = info.Index;
            }
        }

        public static void ClearQueue()
        {
            ProcessQueue.Clear();
            LastIndexHandled = 0;
        }
        
        /// <summary>
        /// Hooking into the _Process of NRun.  Unfortunately, I can't find a good class
        /// that is always available that also has a _Process function overridden, and 
        /// overriding Node._Process seems foolhardy.  So this will only fire in the middle
        /// of a run.
        /// </summary>
        [HarmonyPatch(typeof(NRun), nameof(NRun._Process))]
        public static class _ProcessPatch
        {
            [HarmonyPrefix]
            public static void Prefix()
            {
                ProcessItemInQueue();
                BuffUtility.ProcessMultiplayerBuffs();
            }
        }

        /// <summary>
        /// Determines what to do with an Item that we've received from Archipelago.
        /// Called by the main-thread queue drain or while rebuilding item history.
        /// </summary>
        /// <param name="indexedInfo">The AP item and its receipt index.</param>
        /// <param name="liveDelivery">Whether to dispatch live effects rather than only rebuild history.</param>
        private static void ProcessItem(IndexedItemInfo indexedInfo, bool liveDelivery = true)
        {
            // Skip Archipelago's own "Nothing" item but keep the original SDK index.
            if (ArchipelagoIdCodec.IsArchipelagoReservedId(indexedInfo.Item.ItemId))
                return;
            // AP_MP: This is the receipt-level fail-closed gate for unconverted features.
            if (MultiplayerSupport.ShouldDeferItem(indexedInfo))
            {
                MultiplayerSupport.DeferItem(indexedInfo);
                return;
            }

            var Progress = ArchipelagoClient.Progress;
            var Settings = ArchipelagoClient.Settings;
            if (Settings == null)
            {
                const string message = "Cannot process an AP item because slot settings are unavailable.";
                LogUtility.Error(message);
                throw new InvalidOperationException(message);
            }
            var item = indexedInfo.Item;
            var index = indexedInfo.Index;
            // Checkpoint loads replay the whole AP history, which was already logged as it
            // arrived, so those repeats go to the debug log only.
            string receivedMessage =
                $"Received: {item.ItemName} from {item.Player.Name} (ID: {item.ItemId} / LocID: {item.LocationId} / Index: {index})";
            if (liveDelivery)
                LogUtility.Success(receivedMessage);
            else
                LogUtility.Debug(receivedMessage);

            /// Universal items (IDs < 10000) are character-agnostic and handled separately.
            /// The 10k ID gap ensures universal IDs never collide with character-specific IDs,
            /// no matter how many characters we add in the future.
            if (ArchipelagoIdCodec.IsUniversalItemId(item.ItemId))
            {
                HandleUniversalItem(indexedInfo);
                return;
            }

            // Character-specific items use one-based 10,000-ID blocks. Decode the block-local item type.
            switch (item.GetCharacterItemType())
            {
                // Character Unlocks
                case APItem.Unlock:
                {
                    GameUtility.UnlockCharacter(item);

                    /// Fire the CharacterUnlocked event on the Godot main thread.
                    /// This allows the character select screen (if open) to immediately
                    /// refresh the appropriate button without waiting for OnSubmenuOpened.
                    var offset = item.GetAPCharacterNumber();
                    var config = Settings.Characters.Values.FirstOrDefault(
                        config => config.CharOffset == offset
                    );
                    if (config == null)
                    {
                        LogUtility.Warn($"Got Unlock for character not configured {item.ItemId}");
                        break;
                    }
                    CharacterUnlocked?.Invoke(config);

                    break;
                }
                // Progressive threshold items
                case APItem.ProgressiveSmith:
                    HandleThreshholdItem(item, Progress.ProgressiveSmiths, "Progressive Smiths");
                    PublishRestSiteProgress(liveDelivery);
                    break;
                case APItem.ProgressiveRest:
                    HandleThreshholdItem(item, Progress.ProgressiveRests, "Progressive Rests");
                    PublishRestSiteProgress(liveDelivery);
                    break;
                case APItem.ProgressiveAncient:
                {
                    HandleThreshholdItem(item, Progress.ProgressiveAncients, "Progressive Ancients");

                    // Keep receipts across future run-mode changes; menu policy controls visibility.
                    ArchipelagoClient.Progress.Items.RegisterReceived(indexedInfo);

                    if (liveDelivery
                        && MultiplayerSupport.IsRealMultiplayerRun
                        && GameUtility.CurrentPlayer is Player currentPlayer
                        && !ApRunData.PublishLocalProgress(currentPlayer))
                    {
                        MultiplayerSupport.InvalidateRunClaims(
                            "Progressive Ancient progress could not be published to the host"
                        );
                    }

                    break;
                }
                case APItem.ProgressiveStarterCard:
                {
                    HandleThreshholdItem(item, Progress.ProgressiveStarterCards, "Progressive Starter Cards");
                    Progress.ProgressiveStarterCards.TryGetValue(
                        item.GetAPCharacterNumber(),
                        out int receivedCount
                    );
                    HandleProgressiveStarterReceipt(
                        liveDelivery,
                        index,
                        item.GetAPCharacterNumber(),
                        ApProgressiveStarterActionMessage.StarterKind.Card,
                        receivedCount
                    );
                    break;
                }
                case APItem.ProgressiveStarterRelic:
                {
                    HandleThreshholdItem(item, Progress.ProgressiveStarterRelics, "Progressive Starter Relics");
                    Progress.ProgressiveStarterRelics.TryGetValue(
                        item.GetAPCharacterNumber(),
                        out int receivedCount
                    );
                    HandleProgressiveStarterReceipt(
                        liveDelivery,
                        index,
                        item.GetAPCharacterNumber(),
                        ApProgressiveStarterActionMessage.StarterKind.Relic,
                        receivedCount
                    );
                    break;
                }
                case APItem.Relic:
                {
                    // Save loading replays the whole item list, then reconciles once at the end.
                    if (!liveDelivery)
                    {
                        ArchipelagoClient.Progress.Items.RegisterReceived(indexedInfo);
                        return;
                    }

                    // Keep every receipt. Other characters and out-of-run deliveries may
                    // matter when their run starts or a checkpoint is loaded.
                    ArchipelagoClient.Progress.Items.RegisterReceived(indexedInfo);

                    var player = GameUtility.CurrentPlayer;
                    var characterOffset = player?.Character.GetAPCharacterNumber();
                    if (player == null
                        || !characterOffset.HasValue
                        || item.GetAPCharacterNumber() != characterOffset.Value)
                    {
                        return;
                    }

                    RelicCoupons.RefreshCounter(player);

                    // A receipt arriving after its Elite/chest reward belongs in the AP menu.
                    // Reconcile all pairs so checkpoint loads do not depend on callback order.
                    RelicRewardUtility.ReconcileBankedRewards(player);
                    // Even when there is no bank to reconcile, every replica needs the compact
                    // receipt index before it constructs the next natural relic reward.
                    ApRunData.PublishLocalProgress(player);
                    return;
                }
                // Gold is condensed into a single reward pool
                case APItem.OneGold:
                case APItem.FiveGold:
                case APItem.CombatGold:
                case APItem.EliteGold:
                case APItem.BossGold:
                case APItem.ChestGold:
                {
                    // Get the IDs for storing the item
                    var charOffset = item.GetAPCharacterNumber();
                    var itemId = item.GetCharacterItemType();

                    // Add the Gold to the amount we've received
                    try
                    {
                        if (!ApGrantDispatcher.AddGoldItem(charOffset, itemId))
                        {
                            LogUtility.Error(
                                $"GoldItemAmounts does not have a value for this item! "
                                    + $"({item.ItemDisplayName} from {item.Player.Name})"
                            );
                        }
                    }
                    catch
                    {
                        LogUtility.Error(
                            $"Failed to process Gold when this item was received: ({item.ItemDisplayName} from {item.Player.Name})"
                        );
                    }

                    break;
                }
                // Shop slot unlocks (cards/neutral/relic/potion) and Progressive Shop Remove.
                case APItem.ShopCardSlot:
                case APItem.NeutralShopCardSlot:
                case APItem.ShopRelicSlot:
                case APItem.ShopPotionSlot:
                case APItem.ProgressiveShopRemove:
                    {
                        // Get the IDs for storing the item
                        var itemId = item.GetCharacterItemType();
                        var playerId = item.GetAPCharacterNumber();

                        // Route to the matching per-category tracker
                        var source = itemId switch
                        {
                            APItem.ShopCardSlot => Progress.ShopCardSlotsReceived,
                            APItem.NeutralShopCardSlot => Progress.ShopNeutralSlotsReceived,
                            APItem.ShopRelicSlot => Progress.ShopRelicSlotsReceived,
                            APItem.ShopPotionSlot => Progress.ShopPotionSlotsReceived,
                            _ => Progress.ShopRemovesReceived,
                        };

                        // Increment the reward
                        try
                        {
                            var haveKey = source.TryGetValue(playerId, out int amount);
                            if (!haveKey) amount = 0;
                            source[playerId] = amount + 1;
                            LogUtility.Debug($"New Value for {itemId} is {source[playerId]}");
                        }
                        catch (KeyNotFoundException e)
                        {
                            LogUtility.Error(
                                $"Shop slot tracker does not have a value for this character! "
                                    + $"({item.ItemDisplayName} from {item.Player.Name}): {e}"
                            );
                        }
                        catch
                        {
                            LogUtility.Error($"Failed to process Shop Slot item when this item was received: ({item.ItemDisplayName} from {item.Player.Name})");
                        }

                        break;
                    }
                case APItem.SwarmingElites:
                case APItem.WearyTraveler:
                case APItem.Poverty:
                case APItem.TightBelt:
                case APItem.AscenderBane:
                case APItem.Inflation:
                case APItem.Scarcity:
                case APItem.ToughEnemies:
                case APItem.DeadlyEnemies:
                case APItem.DoubleBoss:
                    if (MultiplayerSupport.IsMultiplayerScope)
                    {
                        Progress.Items.RegisterReceived(indexedInfo);
                        if (liveDelivery && MultiplayerSupport.IsRealMultiplayerRun)
                            AscensionMultiplayer.ReceiveLiveReceipt(indexedInfo);
                        else if (liveDelivery)
                            AscensionMultiplayer.RefreshLobbyStagingForReceipt();
                        break;
                    }

                    Progress.Ascensions.ProcessAscensionLevel(
                        GameUtility.CurrentConfig,
                        item,
                        false
                    );
                    Progress.Items.RegisterConsumed(indexedInfo);
                    break;

                // Everything else ends up in the "reward pool"
                default:
                {
                        Progress.Items.RegisterReceived(indexedInfo);
                    break;
                }
            }
        }

        /// <summary>
        /// Handles universal items that do not have a character offset baked in.
        ///
        /// Universal items have no character offset, so their ItemId is cast directly to APItem
        /// without any modulo operation. In multiplayer, unsupported combat buffs contribute five raw AP
        /// gold to a cumulative total divided equally across the configured characters.
        /// </summary>
        private static void HandleUniversalItem(IndexedItemInfo receipt)
        {
            ItemInfo item = receipt.Item;
            int index = receipt.Index;
            if (MultiplayerSupport.IsMultiplayerScope
                && (ItemTable.IsMultiplayerBuffGoldFallback(item.ItemId) || BonusRewardUtility.ConvertToGold(item.ItemId)))
            {
                int addedGold = ApGrantDispatcher.AddUniversalBuffGold();
                LogUtility.Success(
                    $"Converted universal buff {item.ItemName} (index {index}) into "
                        + $"{ApGrantDispatcher.UniversalBuffGoldValue} shared AP gold; "
                        + $"added {addedGold} gold per configured character after cumulative division"
                );
                return;
            }

            // Cast ItemId directly � no modulo needed since universal items have no character offset.
            var universalId = item.GetUniversalItemId();
            switch (universalId)
            {
                case APItem.BonusWaxRelic:
                case APItem.BonusRelic:
                case APItem.BonusEnchantment:
                case APItem.BonusEnchantedCards:
                case APItem.BonusMaxHp:
                case APItem.BonusCards:
                    ArchipelagoClient.Progress.Items.RegisterReceived(receipt);
                    break;
                case APItem.IntentSight:
                    // A permanent unlock with nothing to claim. The ledger keeps the copy count.
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    IntentSight.RefreshVisibleIntents();
                    break;
                case APItem.HealthSight:
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    HealthSight.RefreshVisibleHealth();
                    AgedCheese.EnsureOwnedIfEarned(GameUtility.CurrentPlayer);
                    break;
                case APItem.PileSight:
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    PileSight.RefreshVisiblePiles();
                    ApFrozenEye.EnsureOwnedIfEarned(GameUtility.CurrentPlayer);
                    break;
                case APItem.MapSight:
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    MapSight.RefreshVisibleMap();
                    ApRouteDiagram.EnsureOwnedIfEarned(GameUtility.CurrentPlayer);
                    break;
                case APItem.CardSight:
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    CardSight.RefreshVisibleCards();
                    break;
                case APItem.RelicSight:
                    ArchipelagoClient.Progress.Items.RegisterConsumed(receipt);
                    RelicSight.RefreshVisibleRelics();
                    break;
                case APItem.WeakTrap:
                case APItem.FrailTrap:
                case APItem.VulnerableTrap:
                case APItem.NoDrawTrap:
                case APItem.TangledTrap:
                case APItem.VakuuTrap:
                case APItem.ConfusedTrap:
                case APItem.SlothTrap:
                case APItem.DazedTrap:
                    BuffUtility.EnqueueTrap(universalId, index);
                    break;
                case APItem.FreeAttack:
                case APItem.FreePower:
                case APItem.FreeSkill:
                case APItem.Dexterity:
                case APItem.Strength:
                case APItem.Plating:
                case APItem.Friendship:
                case APItem.Thorns:
                case APItem.Buffer:
                case APItem.Vigor:
                case APItem.Artifact:
                case APItem.PostCombatCardUpgrade:
                case APItem.PostCombatCardRemoval:
                case APItem.AdditionalCardReward:
                    BuffUtility.EnqueueBuff(universalId, index);
                    break;
                default:
                    LogUtility.Warn(
                        $"[ArchipelagoClient] Received unrecognized universal item ID {item.ItemId} ({item.ItemName}) � not handled."
                    );
                    break;
            }
        }

        /// <summary>
        /// Helper for handling common threshold containers
        /// </summary>
        private static void HandleThreshholdItem(
            ItemInfo item,
            Dictionary<long, int> source,
            string name
        )
        {
            // Get the IDs for storing the item
            var itemId = item.GetCharacterItemType();
            var offset = item.GetAPCharacterNumber();

            // Increment the reward
            try
            {
                var haveKey = source.TryGetValue(offset, out int amount);
                if (!haveKey)
                    amount = 0;
                source[offset] = amount + 1;
                LogUtility.Debug($"New Value for {name} is {source[offset]}");
            }
            catch (KeyNotFoundException e)
            {
                LogUtility.Error(
                    $"{name} does not have a value for this character! "
                        + $"({item.ItemDisplayName} from {item.Player.Name}): {e}"
                );
            }
            catch
            {
                LogUtility.Error(
                    $"Failed to process {name} when this item was received: ({item.ItemDisplayName} from {item.Player.Name})"
                );
            }
        }

        private static void PublishRestSiteProgress(bool liveDelivery)
        {
            if (liveDelivery
                && MultiplayerSupport.IsRealMultiplayerRun
                && GameUtility.CurrentPlayer is Player currentPlayer
                && !ApRunData.PublishLocalProgress(currentPlayer))
            {
                LogUtility.Error(
                    "Progressive Rest/Smith state could not be published to the host"
                );
            }
        }

        private static void HandleProgressiveStarterReceipt(
            bool liveDelivery,
            int receivedItemIndex,
            long characterOffset,
            ApProgressiveStarterActionMessage.StarterKind kind,
            int receivedCount)
        {
            if (MultiplayerSupport.IsMultiplayerScope)
            {
                if (liveDelivery && MultiplayerSupport.IsRealMultiplayerRun)
                {
                    ProgressiveStarterMultiplayer.ReceiveLiveReceipt(
                        receivedItemIndex,
                        characterOffset,
                        kind,
                        receivedCount
                    );
                }
                return;
            }

            ProgressiveStarterUtility.QueueReconcileCurrentPlayer();
        }

        public static void ReprocessItems()
        {
            Paused = true;
            try
            {
                ArchipelagoSession? session = ArchipelagoClient.Session;
                if (session == null)
                {
                    LogUtility.Error("Cannot reprocess AP items without an active session.");
                    return;
                }
                ClearQueue();
                for (
                    global::System.Int32 i = 0;
                    i < session.Items.AllItemsReceived.Count;
                    i++
                )
                {
                    ItemInfo info = session.Items.AllItemsReceived[i];

                    // i+1 because the index from multiclient .net is essentially 1 based, not 0
                    ProcessItem(new IndexedItemInfo(info, i + 1), false);
                    LastIndexHandled = i + 1;
                }
                LogUtility.Info($"Rebuilt AP progress from {LastIndexHandled} received item(s)");
            }
            finally
            {
                Paused = false;
            }
        }

        /// <summary>
        /// Applies items deferred by the multiplayer feature gates when the user
        /// backs out and starts singleplayer in the same AP session.
        /// </summary>
        public static void ProcessDeferredItemsForSingleplayer()
        {
            foreach (IndexedItemInfo item in MultiplayerSupport.TakeDeferredItemsForSingleplayer())
            {
                LogUtility.Info(
                    $"Processing previously deferred AP item {item.Index} for singleplayer"
                );
                ProcessItem(item);
            }
        }

    }
}
