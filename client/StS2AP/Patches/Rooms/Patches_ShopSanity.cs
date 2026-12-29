using System.Reflection;
using System.Runtime.CompilerServices;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Models;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
#if STS2_AT_LEAST_0_113_0
using MegaCrit.Sts2.Core.Multiplayer.Game;
#endif
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Extensions;
using StS2AP.Data;
using StS2AP.Utils;

namespace StS2AP.Patches
{
    public static class Patches_ShopSanity
    {
        /// <summary>Total card slots per shop visit</summary>
        private const int CardSlotMax = 5;

        /// <summary>Total colorless/neutral card slots per shop visit</summary>
        private const int NeutralSlotMax = 2;

        /// <summary>Total relic slots per shop visit</summary>
        private const int RelicSlotMax = 3;

        /// <summary>Total potion slots per shop visit</summary>
        private const int PotionSlotMax = 3;

        private static int SlotCeilingForAct(int act) => act switch
        {
            1 => 5,
            2 => 10,
            _ => 16,
        };

        // This is the one intentional reflection boundary left in shop handling. The CLR clone
        // preserves already-rolled entries without advancing the player's shop RNG a second time.
        private static readonly MethodInfo MemberwiseCloneMethod =
            AccessTools.Method(typeof(object), "MemberwiseClone");

        private static readonly ConditionalWeakTable<MerchantInventory, MerchantInventory> ApInventories = new();
        private static readonly ConditionalWeakTable<MerchantEntry, ShopCheckTarget> ApCheckTargets = new();

        /// <summary>
        /// Creates free server hints for the AP checks that are actually stocked on this visit's
        /// shop page.
        /// </summary>
        private static void HintApInventory(MerchantInventory apInventory)
        {
            var session = ArchipelagoClient.Session;
            if (session == null || !ArchipelagoClient.IsConnected)
                return;

            long[] locationIds = apInventory.AllEntries
                .Select(entry => TryGetApLocationId(entry, out long locationId) ? locationId : -1)
                .Where(locationId => locationId != -1)
                .Distinct()
                .ToArray();

            if (locationIds.Length == 0)
            {
                return;
            }

            try
            {
                session.Hints.CreateHints(HintStatus.Unspecified, locationIds);
                LogUtility.Info($"ShopSanity: automatically hinted {locationIds.Length} stocked shop check(s).");
            }
            catch (Exception ex)
            {
                // Hinting is QoL only. A transient AP/socket failure must not block shop entry.
                LogUtility.Error($"ShopSanity: failed to automatically hint stocked shop checks; continuing without hints. {ex}");
            }
        }

        /// <summary>The "Shop Slot N" checks this player can still buy in this act, in order.</summary>
        private static Queue<ShopCheckTarget> GetOpenShopChecks(Player player, ArchipelagoSettings settings, int act)
        {
            var open = new Queue<ShopCheckTarget>();
            int ceiling = Math.Min(SlotCeilingForAct(act), settings.TotalShopLocations);
            for (int slot = 1; slot <= ceiling; slot++)
            {
                string checkName = $"{player.APName()} Shop Slot {slot}";

                // ShopSlotsChecked records a purchase at once, which CheckedLocations may not yet.
                bool boughtThisSession = ArchipelagoClient.Progress.ShopSlotsChecked.GetValueOrDefault(checkName);

                try
                {
                    long locationId = LocationData.GetShopLocation(player, slot);
                    if (!boughtThisSession
                        && ArchipelagoClient.SlotLocationIds.Contains(locationId)
                        && !ArchipelagoClient.CheckedLocations.Contains(locationId))
                    {
                        open.Enqueue(new ShopCheckTarget(locationId, checkName));
                    }
                }
                catch
                {
                    LogUtility.Error($"ShopSanity: failed to resolve location id for {checkName}, skipped.");
                }
            }
            return open;
        }

        /// <summary>The scouted item at a check: its name, recipient and classification.</summary>
        private static (string itemName, string playerName, ApItemClassification classification) ResolveApItem(
            ShopCheckTarget target)
        {
            if (ArchipelagoClient.ScoutedLocations.TryGetValue(
                    target.LocationId,
                    out ScoutedItemInfo? info)
                && info != null)
            {
                var classification =
                    info.Trap() ? ApItemClassification.Trap :
                    info.Advancement() ? ApItemClassification.Progression :
                    info.Useful() ? ApItemClassification.Useful :
                    ApItemClassification.Filler;
                return (info.ItemName, info.Player.Alias, classification);
            }

            LogUtility.Warn(
                $"ShopSanity: no scouted info for location {target.LocationId} "
                    + $"({target.LocationName}), showing as generic Filler."
            );
            return (target.LocationName, "???", ApItemClassification.Filler);
        }

        /// <summary>
        /// Prices an AP check by its item's classification, the same in every slot: the game's
        /// price for a rare, uncommon or common card (traps count as common), varied by 5% as
        /// cards are, then reduced per the ShopSanityCosts option (options.py: 0 = fixed 15g,
        /// 1 = 20%, 2 = 50%, 3 = full price). A card slot the shop put on sale does not discount
        /// its check.
        ///
        /// The variation comes from a throwaway RNG seeded with the location, so a check costs
        /// the same every visit. It must not use the player's shop RNG: AP pages are built only
        /// on their owner's machine, so a draw there would leave the other peers' copies of it
        /// behind and change that player's later shop stock and Blitz merchant offers.
        /// </summary>
        private static void PriceCheck(
            MerchantEntry entry,
            ApItemClassification classification,
            long locationId,
            ArchipelagoSettings settings)
        {
            int baseline = classification switch
            {
                ApItemClassification.Progression => 150,
                ApItemClassification.Useful => 75,
                _ => 50,
            };
            float variation = new MegaCrit.Sts2.Core.Random.Rng(unchecked((uint)locationId)).NextFloat(0.95f, 1.05f);
            int fullPrice = Mathf.RoundToInt(baseline * variation);
            entry._cost = settings.ShopSanityCosts switch
            {
                0 => 15,
                1 => Math.Max(1, (int)Math.Round(fullPrice * 0.20f)),
                2 => Math.Max(1, (int)Math.Round(fullPrice * 0.50f)),
                _ => fullPrice,
            };
        }

        #region Slot Population

        private readonly record struct ShopSlotCounts(int Cards, int Neutral, int Relics, int Potions);

        private sealed record ShopCheckTarget(long LocationId, string LocationName);

        /// <summary>Vanilla slots on sale: those the options didn't shuffle, plus those received.</summary>
        private static ShopSlotCounts GetUnlockedSlots(ArchipelagoSettings settings, long characterId)
        {
            var progress = ArchipelagoClient.Progress;
            int Unlocked(int maximum, int shuffled, Dictionary<long, int> received) => Math.Min(
                maximum - Math.Min(shuffled, maximum) + received.GetValueOrDefault(characterId),
                maximum);

            return new ShopSlotCounts(
                Unlocked(CardSlotMax, settings.ShopCardSlots, progress.ShopCardSlotsReceived),
                Unlocked(NeutralSlotMax, settings.ShopNeutralSlots, progress.ShopNeutralSlotsReceived),
                Unlocked(RelicSlotMax, settings.ShopRelicSlots, progress.ShopRelicSlotsReceived),
                Unlocked(PotionSlotMax, settings.ShopPotionSlots, progress.ShopPotionSlotsReceived));
        }

        /// <summary>
        /// The configured category counts reserve AP-page positions. Card-removal sanity's checks
        /// have no position of their own, so they borrow unused ones: cards first, then
        /// colorless, relics and potions.
        /// </summary>
        private static ShopSlotCounts GetApSlotCounts(ArchipelagoSettings settings)
        {
            int overflow = settings.ShopRemoveSlots ? ArchipelagoProgress._maxShopRemoves : 0;
            int Reserve(int configured, int maximum)
            {
                int count = Math.Clamp(configured, 0, maximum);
                int borrowed = Math.Min(maximum - count, overflow);
                overflow -= borrowed;
                return count + borrowed;
            }

            int cards = Reserve(settings.ShopCardSlots, CardSlotMax);
            int neutral = Reserve(settings.ShopNeutralSlots, NeutralSlotMax);
            int relics = Reserve(settings.ShopRelicSlots, RelicSlotMax);
            int potions = Reserve(settings.ShopPotionSlots, PotionSlotMax);
            return new ShopSlotCounts(cards, neutral, relics, potions);
        }

        internal static bool TryGetApInventory(MerchantInventory vanillaInventory, out MerchantInventory apInventory)
            => ApInventories.TryGetValue(vanillaInventory, out apInventory!);

        /// <summary>
        /// Gives a merchant inventory with no stock of its own, such as a Blitz merchant's, the
        /// AP page a normal shop would have on this visit. AP slots are clones of a normal shop's
        /// rolled stock, so this rolls one just for them; nothing else of it is shown.
        /// Call it for every player on every peer, whether or not that player has Shop Sanity:
        /// the roll uses the player's shop RNG and takes relics from the run's shared relic bag,
        /// so a roll made on only one peer would leave the peers' runs out of step.
        /// </summary>
        internal static bool AttachApInventory(Player player, MerchantInventory host)
        {
            // PopulateApShopSlots builds the AP inventory in its postfix on this call, for the
            // local player with Shop Sanity only.
            MerchantInventory stock = MerchantInventory.CreateForNormalMerchant(player);
            if (!ApInventories.TryGetValue(stock, out MerchantInventory? apInventory))
                return false;

            ApInventories.Remove(stock);
            ApInventories.AddOrUpdate(host, apInventory);
            return true;
        }

        private static MerchantInventory CreateApInventory(
            Player player,
            MerchantInventory vanillaInventory,
            ArchipelagoSettings settings,
            int act,
            ShopSlotCounts slots)
        {
            var apInventory = new MerchantInventory(player);
            Queue<ShopCheckTarget> checks = GetOpenShopChecks(player, settings, act);

            // Mirrors each vanilla entry. The first `count` hold a check while any remain.
            void Fill<T>(IReadOnlyList<T> vanillaEntries, List<T> apEntries, int count) where T : MerchantEntry
            {
                for (int i = 0; i < vanillaEntries.Count; i++)
                {
                    T entry = CloneEntry(vanillaEntries[i], vanillaInventory);
                    if (i < count && checks.TryDequeue(out ShopCheckTarget? target))
                        StockCheck(entry, target, settings);
                    else
                        ClearEntry(entry);
                    apEntries.Add(entry);
                }
            }

            Fill(vanillaInventory.CharacterCardEntries, apInventory._characterCardEntries, slots.Cards);
            Fill(vanillaInventory.ColorlessCardEntries, apInventory._colorlessCardEntries, slots.Neutral);
            Fill(vanillaInventory.RelicEntries, apInventory._relicEntries, slots.Relics);
            Fill(vanillaInventory.PotionEntries, apInventory._potionEntries, slots.Potions);

            // Initialize the cloned scene's removal node, then keep it permanently empty/hidden.
            MerchantCardRemovalEntry sourceRemovalEntry = vanillaInventory.CardRemovalEntry
                ?? throw new InvalidOperationException("Normal merchant inventory had no card-removal entry.");
            MerchantCardRemovalEntry removalEntry = CloneEntry(sourceRemovalEntry, vanillaInventory);
            removalEntry.SetUsed();
            apInventory.CardRemovalEntry = removalEntry;

            return apInventory;
        }

        /// <summary>Puts the AP stand-in for a check's item into the entry, and prices it.</summary>
        private static void StockCheck(MerchantEntry entry, ShopCheckTarget target, ArchipelagoSettings settings)
        {
            var (itemName, playerName, classification) = ResolveApItem(target);
            switch (entry)
            {
                case MerchantCardEntry card:
                    card.CreationResult = new CardCreationResult(ApItemCardModelBase.CreateForSlot(
                        itemName, playerName, classification, target.LocationId));
                    break;
                case MerchantRelicEntry relic:
                    relic.Model = ApItemRelicModel.CreateForSlot(
                        itemName, playerName, classification, target.LocationId);
                    break;
                case MerchantPotionEntry potion:
                    potion.Model = ApItemPotionModel.CreateForSlot(
                        itemName, playerName, classification, target.LocationId);
                    break;
            }
            ApCheckTargets.Add(entry, target);
            PriceCheck(entry, classification, target.LocationId, settings);
        }

        /// <summary>
        /// Clone the already-rolled entry so the AP page gets independent state without rolling
        /// another shop and advancing the player's shop RNG.
        /// </summary>
        private static T CloneEntry<T>(T source, MerchantInventory vanillaInventory) where T : MerchantEntry
        {
            var clone = (T)MemberwiseCloneMethod.Invoke(source, null)!;
            clone.PurchaseCompleted -= vanillaInventory.UpdateEntries;
            return clone;
        }

        /// <summary>Empties the leading slots, leaving <paramref name="unlocked"/> stocked.</summary>
        private static void GateVanillaCategory<T>(IReadOnlyList<T> entries, int unlocked)
            where T : MerchantEntry
        {
            int lockedCount = Math.Clamp(entries.Count - unlocked, 0, entries.Count);
            for (int i = 0; i < lockedCount; i++)
                ClearEntry(entries[i]);
        }

        #endregion

        /// <summary>
        /// After a normal merchant's inventory is rolled, builds an independent AP inventory
        /// and applies received slot unlocks only to the vanilla inventory.
        /// </summary>
        [HarmonyPatch(typeof(MerchantInventory), nameof(MerchantInventory.CreateForNormalMerchant))]
        public static class PopulateApShopSlots
        {
            [HarmonyPostfix]
            public static void Postfix(Player player, MerchantInventory __result)
            {
                if (!MultiplayerSupport.ShouldApplyLocalShopUnlocks(player))
                    return;

                // In multiplayer these are the settings frozen into the run for this player.
                if (!ApPlayerContextResolver.TryGetRewardSettings(player, out ArchipelagoSettings settings))
                {
                    if (MultiplayerSupport.IsRealMultiplayerRun)
                    {
                        LogUtility.Error(
                            $"ShopSanity: no AP shop settings for local player {player.NetId}; "
                                + "leaving this shop visit untouched."
                        );
                    }
                    return;
                }

                if (!settings.ShopSanity)
                {
                    return;
                }

                long? charId = player.GetAPCharacterNumber();
                if (!charId.HasValue)
                {
                    LogUtility.Error(
                        "ShopSanity: couldn't resolve the local player's character ID, "
                            + "leaving this shop visit untouched."
                    );
                    return;
                }

                int act = Math.Min(player.RunState.CurrentActIndex + 1, 3);
                bool showApChecks = MultiplayerSupport.ShouldShowLocalShopChecks(player);
                ShopSlotCounts vanillaSlots = GetUnlockedSlots(settings, charId.Value);
                ShopSlotCounts apSlots = showApChecks ? GetApSlotCounts(settings) : default;

                LogUtility.Info(
                    $"ShopSanity: player={player.NetId} act={act} checks={showApChecks} "
                    + $"vanilla(card={vanillaSlots.Cards}/{CardSlotMax}, neutral={vanillaSlots.Neutral}/{NeutralSlotMax}, relic={vanillaSlots.Relics}/{RelicSlotMax}, potion={vanillaSlots.Potions}/{PotionSlotMax}) "
                    + $"ap(card={apSlots.Cards}, neutral={apSlots.Neutral}, relic={apSlots.Relics}, potion={apSlots.Potions})");

                try
                {
                    MerchantInventory? apInventory = showApChecks
                        ? CreateApInventory(player, __result, settings, act, apSlots)
                        : null;

                    GateVanillaCategory(__result.CharacterCardEntries, vanillaSlots.Cards);
                    GateVanillaCategory(__result.ColorlessCardEntries, vanillaSlots.Neutral);
                    GateVanillaCategory(__result.RelicEntries, vanillaSlots.Relics);
                    GateVanillaCategory(__result.PotionEntries, vanillaSlots.Potions);

                    if (apInventory != null)
                    {
                        ApInventories.AddOrUpdate(__result, apInventory);
                        // showApChecks already restricts this inventory to the local AP check
                        // writer. Hint through that player's connection, never a remote replica.
                        HintApInventory(apInventory);
                    }
                }
                catch (Exception ex)
                {
                    LogUtility.Error(
                        $"ShopSanity: failed to prepare the local shop; leaving this visit "
                            + $"untouched. {ex}"
                    );
                    return;
                }

                if (settings.ShopRemoveSlots)
                {
                    int? removeLevel = ArchipelagoClient.Progress.MaxShopRemoveLevel(charId.Value);
                    bool removeUnlocked = (removeLevel ?? 0) >= act;
                    LogUtility.Info($"ShopSanity: card removal unlocked={removeUnlocked} (level={removeLevel}, act={act})");
                    if (!removeUnlocked)
                    {
                        __result.CardRemovalEntry?.SetUsed();
                    }
                }
            }
        }

        #region Purchase Interception

        /// <summary>Determines whether a merchant entry is one of our AP fakes and if so returns its backing location ID.</summary>
        internal static bool TryGetApLocationId(MerchantEntry entry, out long locationId)
        {
            long? id = entry switch
            {
                MerchantCardEntry { CreationResult.originalCard: ApItemCardModelBase apCard } => apCard.ApLocationId,
                MerchantRelicEntry { Model: ApItemRelicModel apRelic } => apRelic.ApLocationId,
                MerchantPotionEntry { Model: ApItemPotionModel apPotion } => apPotion.ApLocationId,
                _ => null,
            };
            locationId = id ?? -1;
            return id.HasValue;
        }

        private static void ClearEntry(MerchantEntry entry)
        {
            switch (entry)
            {
                case MerchantCardEntry card:
                    card.CreationResult = null;
                    break;
                case MerchantRelicEntry relic:
                    relic.Model = null;
                    break;
                case MerchantPotionEntry potion:
                    potion.Model = null;
                    break;
            }
        }

        internal static bool IsApSlot(MerchantEntry entry) => TryGetApLocationId(entry, out _);

        /// <summary>
        /// Validates the local shop check before gold is committed. Concurrent purchases from
        /// another connection to the same slot are left to AP's location deduplication.
        /// </summary>
        private static bool CanPurchaseMultiplayerCheck(
            Player player,
            ShopCheckTarget target)
        {
            if (!MultiplayerLocationChecks.IsCheckWriter(player))
            {
                LogUtility.Error(
                    $"ShopSanity: player {player.NetId} is not the local AP check writer."
                );
                return false;
            }
            if (ArchipelagoClient.CheckedLocations.Contains(target.LocationId))
            {
                LogUtility.Warn(
                    $"ShopSanity: backing location {target.LocationId} was already checked; "
                        + "rejecting the stale purchase."
                );
                return false;
            }

            return true;
        }

        private static bool SendShopCheck(
            Player player,
            ShopCheckTarget target)
        {
            if (!MultiplayerSupport.IsRealMultiplayerRun)
            {
                return GameUtility.QueueCheck(target.LocationId).WasRecorded;
            }

            return MultiplayerLocationChecks.QueueCheck(player, target.LocationName, target.LocationId);
        }

        /// <summary>
        /// Intercepts every card/relic/potion purchase attempt. AP-fake entries
        /// are redirected into DoApPurchase() (sends the location check instead
        /// of granting a real item) everything else falls through to vanilla
        /// </summary>
        [HarmonyPatch(typeof(MerchantEntry), GameApiCompat.MerchantEntryPurchaseMethod)]
        public static class InterceptApPurchase
        {
            [HarmonyPrefix]
            public static bool Prefix(MerchantEntry __instance, bool ignoreCost, ref Task<bool> __result)
            {
                // AP shop entries are local-only; their concrete gold loss is synchronized below.
                if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.Shops))
                    return true;

                if (!TryGetApLocationId(__instance, out long locationId))
                {
                    return true; // Not an AP slot run vanilla purchase logic untouched.
                }

                if (!ApCheckTargets.TryGetValue(__instance, out ShopCheckTarget? target))
                {
                    LogUtility.Error(
                        $"ShopSanity: AP entry for location {locationId} has no bound check "
                            + "identity; rejecting the purchase."
                    );
                    __instance.InvokePurchaseFailed(PurchaseStatus.FailureOutOfStock);
                    __result = Task.FromResult(false);
                    return false;
                }

                __result = DoApPurchase(__instance, target, ignoreCost);
                return false;
            }

            private static async Task<bool> DoApPurchase(
                MerchantEntry entry,
                ShopCheckTarget target,
                bool ignoreCost)
            {
                if (!entry.IsStocked)
                {
                    entry.InvokePurchaseFailed(PurchaseStatus.FailureOutOfStock);
                    return false;
                }
                if (!entry.EnoughGold && !ignoreCost)
                {
                    entry.InvokePurchaseFailed(PurchaseStatus.FailureGold);
                    return false;
                }

                Player player = entry._player;

                if (MultiplayerSupport.IsRealMultiplayerRun
                    && !CanPurchaseMultiplayerCheck(player, target))
                {
                    entry.InvokePurchaseFailed(PurchaseStatus.FailureOutOfStock);
                    return false;
                }

                int goldSpent = 0;
                if (!ignoreCost)
                {
                    goldSpent = entry.Cost;
                    await PlayerCmd.LoseGold(goldSpent, player, GoldLossType.Spent);
                    if (MultiplayerSupport.IsRealMultiplayerRun)
                        RunManager.Instance.RewardSynchronizer.SyncLocalGoldLost(goldSpent);
                }

                LogUtility.Info($"ShopSanity: sending check for location {target.LocationId}");
                if (SendShopCheck(player, target))
                    ArchipelagoClient.Progress.ShopSlotsChecked[target.LocationName] = true;
                else
                    LogUtility.Error($"ShopSanity: could not record purchased location {target.LocationId}");

                // AP checks are single-use even when The Courier would refill vanilla entries.
                ClearEntry(entry);

                await Hook.AfterItemPurchased(player.RunState, player, entry, goldSpent);
                entry.InvokePurchaseCompleted(entry);
                return true;
            }
        }

#if STS2_AT_LEAST_0_113_0
        /// <summary>
        /// From 0.113 a clicked slot goes to the MerchantSynchronizer, which sends the entry's ID to
        /// the other players and buys the entry with that ID from the owner's synchronized
        /// inventory. The AP page's entries are clones that exist only on their owner's machine
        /// and share their IDs with the vanilla entries they were cloned from, so that path would
        /// buy the vanilla item instead, on every machine. Buy AP entries directly;
        /// InterceptApPurchase sends the check and synchronizes the gold spent.
        /// </summary>
        [HarmonyPatch(typeof(MerchantSynchronizer), nameof(MerchantSynchronizer.PurchaseLocalEntry))]
        public static class KeepApPurchasesLocal
        {
            [HarmonyPrefix]
            public static bool Prefix(MerchantEntry entry, ref Task<bool> __result)
            {
                if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.Shops)
                    || !IsApSlot(entry))
                {
                    return true;
                }

                __result = entry.OnTryPurchaseUnsynchronized(null);
                return false;
            }
        }
#endif

        #endregion

        #region Post-Purchase Visual Fixes

        /// <summary>Skips the vanilla fly-to-deck animation for AP card fakes and cleans up the now-orphaned card node</summary>
        [HarmonyPatch(typeof(NMerchantCard), nameof(NMerchantCard.OnSuccessfulPurchase))]
        public static class CardVisualFix
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantCard __instance)
            {
                if (__instance._cardNode is not NCard cardNode || cardNode.Model is not ApItemCardModelBase)
                {
                    return true;
                }
                cardNode.QueueFree();
                __instance._cardNode = null;
                __instance.Entry.OnMerchantInventoryUpdated();
                return false;
            }
        }

        /// <summary>Skips the vanilla fly-to-inventory animation for AP relic fakes</summary>
        [HarmonyPatch(typeof(NMerchantRelic), nameof(NMerchantRelic.OnSuccessfulPurchase))]
        public static class RelicVisualFix
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantRelic __instance)
            {
                if (__instance._relic is not ApItemRelicModel)
                {
                    return true;
                }

                __instance.Entry.OnMerchantInventoryUpdated();
                __instance._relic = null;
                return false;
            }
        }

        /// <summary>Skips the vanilla fly-to-inventory animation for AP potion</summary>
        [HarmonyPatch(typeof(NMerchantPotion), nameof(NMerchantPotion.OnSuccessfulPurchase))]
        public static class PotionVisualFix
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantPotion __instance)
            {
                if (__instance._potion is not ApItemPotionModel)
                {
                    return true;
                }

                __instance.Entry.OnMerchantInventoryUpdated();
                __instance._potion = null;
                return false;
            }
        }

        [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.Pool), MethodType.Getter)]
        public static class ApRelicPoolFix
        {
            [HarmonyPrefix]
            public static bool Prefix(RelicModel __instance, ref RelicPoolModel __result)
            {
                if (__instance is not ApItemRelicModel)
                {
                    return true;
                }
                __result = ModelDb.AllRelicPools.First();
                return false;
            }
        }

        [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.Pool), MethodType.Getter)]
        public static class ApPotionPoolFix
        {
            [HarmonyPrefix]
            public static bool Prefix(PotionModel __instance, ref PotionPoolModel __result)
            {
                if (__instance is not ApItemPotionModel)
                {
                    return true;
                }
                __result = ModelDb.AllPotionPools.First();
                return false;
            }
        }

        /// <summary>Overwrites the potion icon TextureRect with the AP logo whenever an AP potion fake reloads</summary>
        [HarmonyPatch(typeof(NPotion), nameof(NPotion.Reload))]
        public static class PotionIconOverride
        {
            private static Texture2D? _apLogoTexture;
            private const string ApLogoImportedPath = "res://.godot/imported/APIcon.png-b030ed7a050dcd9ae78eaea3be50ed9f.ctex";

            [HarmonyPostfix]
            public static void Postfix(NPotion __instance)
            {
                if (!__instance.IsNodeReady() || __instance._model is not ApItemPotionModel)
                {
                    return;
                }

                _apLogoTexture ??= ResourceLoader.Load<Texture2D>(ApLogoImportedPath, null, ResourceLoader.CacheMode.Reuse);
                if (_apLogoTexture == null)
                {
                    LogUtility.Error("ShopSanity: AP logo texture failed to load, check the import path.");
                    return;
                }

                __instance.Image.Texture = _apLogoTexture;
                __instance.Outline.Texture = null;
            }
        }

        #region Tooltip Text Fix
        // The game reads relic and potion text from loc tables by model ID, so point it at the
        // AP entries and fill in this slot's item.
        [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.Description), MethodType.Getter)]
        public static class ApRelicDescriptionFix
        {
            [HarmonyPrefix]
            public static bool Prefix(RelicModel __instance, ref LocString __result)
            {
                if (__instance is not ApItemRelicModel apRelic)
                {
                    return true;
                }
                __result = BuildApLocString("relics", $"{__instance.Id.Entry}.description", apRelic.ApItemName, apRelic.ApPlayerName, apRelic.ApClassification);
                return false;
            }
        }

        [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.Title), MethodType.Getter)]
        public static class ApPotionTitleFix
        {
            [HarmonyPrefix]
            public static bool Prefix(PotionModel __instance, ref LocString __result)
            {
                if (__instance is not ApItemPotionModel apPotion)
                {
                    return true;
                }
                __result = BuildApLocString("potions", $"{__instance.Id.Entry}.title", apPotion.ApItemName, apPotion.ApPlayerName, apPotion.ApClassification);
                return false;
            }
        }

        [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.Description), MethodType.Getter)]
        public static class ApPotionDescriptionFix
        {
            [HarmonyPrefix]
            public static bool Prefix(PotionModel __instance, ref LocString __result)
            {
                if (__instance is not ApItemPotionModel apPotion)
                {
                    return true;
                }
                __result = BuildApLocString("potions", $"{__instance.Id.Entry}.description", apPotion.ApItemName, apPotion.ApPlayerName, apPotion.ApClassification);
                return false;
            }
        }

        /// <summary>
        /// Builds a LocString against a real game loc table (e.g. "relics"/"potions"),
        /// populated with the same item_name/player_name/classification tokens
        /// ApItemRelicModel/ApItemPotionModel's ExtraHoverTips already use
        /// </summary>
        private static LocString BuildApLocString(string table, string key, string itemName, string playerName, ApItemClassification classification)
        {
            var locString = new LocString(table, key);
            locString.Add("item_name", itemName);
            locString.Add("player_name", playerName);
            locString.Add("classification", classification.ShortLabel());
            return locString;
        }

        #endregion

        #endregion
    }
}
