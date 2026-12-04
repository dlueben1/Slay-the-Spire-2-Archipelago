namespace StS2AP.Data
{
    public static class ItemTable
    {
        public enum APItem
        {
            CAWCAW = 0,
            CardReward = 1,
            RareCardReward = 2,
            Relic = 3,
            ProgressiveAncient = 4,
            OneGold = 5,
            FiveGold = 6,
            ProgressiveRest = 7,
            ProgressiveSmith = 8,
            ShopCardSlot = 9,
            NeutralShopCardSlot = 10,
            ShopRelicSlot = 11,
            ShopPotionSlot = 12,
            ProgressiveShopRemove = 13,
            Unlock = 14,
            CombatGold = 15,
            EliteGold = 16,
            BossGold = 17,
            Potion = 18,
            SwarmingElites = 19,
            WearyTraveler = 20,
            Poverty = 21,
            TightBelt = 22,
            AscenderBane = 23,
            Inflation = 24,
            Scarcity = 25,
            ToughEnemies = 26,
            DeadlyEnemies = 27,
            DoubleBoss = 28,
            ProgressiveStarterCard = 29,
            ProgressiveStarterRelic = 30,
            ChestGold = 31,

            /// ── Ephemeral Buff items (universal / character-agnostic) ──────────────────
            /// These are one-time-use filler items that apply a temporary in-combat buff
            /// when received. Unlike run rewards (gold, cards, relics), buffs are never
            /// reapplied on subsequent runs. Consumption is tracked permanently in the
            /// Archipelago server's DataStorage. IDs match universal_items in items.py.
            FreeAttack = 500,
            FreePower = 501,
            FreeSkill = 502,
            Dexterity = 503,
            Strength = 504,
            Plating = 505,
            Friendship = 506,
            PostCombatCardUpgrade = 507,
            PostCombatCardRemoval = 508,
            AdditionalCardReward = 509,
            Buffer = 510,
            Vigor = 511,
            Thorns = 512,
            Artifact = 513,

            /// ── Bonus items (universal / character-agnostic) ───────────────────────────
            /// Unlike the buffs above, these are persistent loot-menu rewards that can be
            /// claimed once per run by any character, on every run. The Nth copy received
            /// unlocks the Nth entry configured in the YAML's bonus_items list.
            /// IDs match universal_bonus_items in items.py.
            BonusWaxRelic = 600,
            BonusRelic = 601,
            BonusEnchantment = 602,
            BonusEnchantedCards = 603,
            BonusMaxHp = 604,
            BonusCards = 605,

            // Universal traps; IDs match trap_item_table in the APWorld.
            WeakTrap = 700,
            FrailTrap = 701,
            VulnerableTrap = 702,
            NoDrawTrap = 703,
            TangledTrap = 704,
            VakuuTrap = 705,
            ConfusedTrap = 706,
            SlothTrap = 707,
            DazedTrap = 708,
            
            /// ── Challenge items (universal / character-agnostic) ───────────────────────
            /// Undo a challenge option; each copy is a permanent unlock for every character.
            /// IDs match challenge_item_table in items.py.
            IntentSight = 800,
            HealthSight = 801,
            PileSight = 802,
            MapSight = 803,
            CardSight = 804,
            RelicSight = 805,
        }

        public static Dictionary<int, string> Items = new Dictionary<int, string>
        {
            { 0, "CAW CAW" },
            { 1, "Card Reward" },
            { 2, "Rare Card Reward" },
            { 3, "Relic" },
            { 4, "Progressive Ancient" },
            { 5, "One Gold" },
            { 6, "Five Gold" },
            { 7, "Progressive Rest" },
            { 8, "Progressive Smith" },
            { 9, "Shop Card Slot" },
            { 10, "Shop Colorless Card Slot" },
            { 11, "Shop Relic Slot" },
            { 12, "Shop Potion Slot" },
            { 13, "Progressive Shop Remove" },
            { 14, "Unlock" },
            { 15, "Combat Gold" },
            { 16, "Elite Gold" },
            { 17, "Boss Gold" },
            { 18, "Potion" },
            { 19, "Disable Swarming Elites" },
            { 20, "Disable Weary Traveler" },
            { 21, "Disable Poverty" },
            { 22, "Disable Tight Belt" },
            { 23, "Disable Ascender's Bane" },
            { 24, "Disable Inflation" },
            { 25, "Disable Scarcity" },
            { 26, "Disable Tough Enemies" },
            { 27, "Disable Deadly Enemies" },
            { 28, "Disable Double Boss" },
            { 29, "Progressive Starter Card" },
            { 30, "Progressive Starter Relic" },
            { 31, "Chest Gold" },
            { 500, "Free Attack" },
            { 501, "Free Power" },
            { 502, "Free Skill" },
            { 503, "Dexterity" },
            { 504, "Strength" },
            { 505, "Plating" },
            { 506, "Friendship" },
            { 507, "Post-Combat Card Upgrade" },
            { 508, "Post-Combat Card Removal" },
            { 509, "Additional Card Reward" },
            { 510, "Buffer" },
            { 511, "Vigor" },
            { 512, "Thorns" },
            { 513, "Artifact" },
            { 600, "Bonus Wax Relic" },
            { 601, "Bonus Relic" },
            { 602, "Bonus Enchantment" },
            { 603, "Bonus Enchanted Cards" },
            { 604, "Bonus Max HP" },
            { 605, "Bonus Cards" },
            { 700, "Weak Trap" },
            { 701, "Frail Trap" },
            { 702, "Vulnerable Trap" },
            { 703, "No Draw Trap" },
            { 704, "Tangled Trap" },
            { 705, "Vakuu Trap" },
            { 706, "Confused Trap" },
            { 707, "Sloth Trap" },
            { 708, "Dazed Trap" },
            { 800, "Intent Sight" },
            { 801, "Health Sight" },
            { 802, "Pile Sight" },
            { 803, "Map Sight" },
            { 804, "Card Sight" },
            { 805, "Relic Sight" },
        };

        /// <summary>
        /// Maps AP Items to the amount of gold they give
        /// </summary>
        public static Dictionary<APItem, int> GoldItemAmounts = new Dictionary<APItem, int>
        {
            { APItem.OneGold, 1 },
            { APItem.FiveGold, 5 },
            { APItem.CombatGold, 15 },
            { APItem.EliteGold, 40 },
            { APItem.BossGold, 100 },
            { APItem.ChestGold, 47 },
        };

        public static bool IsUniversalTrap(long itemId) =>
            (APItem)itemId is
                APItem.WeakTrap or APItem.FrailTrap or APItem.VulnerableTrap or APItem.NoDrawTrap
                or APItem.TangledTrap or APItem.VakuuTrap or APItem.ConfusedTrap or APItem.SlothTrap
                or APItem.DazedTrap;

        /// <summary>Whether an item ID is one of the universal ephemeral combat buffs.</summary>
        public static bool IsUniversalCombatBuff(long itemId)
        {
            return (APItem)itemId switch
            {
                APItem.FreeAttack or APItem.FreePower or APItem.FreeSkill
                    or APItem.Dexterity or APItem.Strength or APItem.Plating
                    or APItem.Friendship or APItem.PostCombatCardUpgrade
                    or APItem.PostCombatCardRemoval or APItem.AdditionalCardReward
                    or APItem.Buffer or APItem.Vigor or APItem.Thorns or APItem.Artifact => true,
                _ => false,
            };
        }

        // Remove a row to enable that buff during multiplayer trials. This single list
        // controls live delivery, gold history reconstruction, and action validation.
        private static readonly HashSet<APItem> MultiplayerBuffGoldFallbacks = new()
        {
            // APItem.PostCombatCardUpgrade,
            // APItem.PostCombatCardRemoval,

            // Temporarily enabled for multiplayer trials; uncomment to restore gold fallback.
            // APItem.AdditionalCardReward,

        };

        public static bool IsMultiplayerBuffGoldFallback(long itemId) =>
            MultiplayerBuffGoldFallbacks.Contains((APItem)itemId);

        public static bool CanBePickedUp(this APItem item)
        {
            switch(item)
            {
              case APItem.CAWCAW:
                   return false;
              case APItem.CardReward:
              case APItem.RareCardReward:
              case APItem.Relic:
                    return true;
              case APItem.ProgressiveAncient:
                    // pickup is true if Anytime since Relics are in AP reward menu, false otherwise
                    return StS2AP.Utils.AncientSettingsUtility.Current.Location == AncientRelicLocation.Anytime;
              case APItem.ProgressiveRest:
              case APItem.ProgressiveSmith:
              case APItem.ShopCardSlot:
              case APItem.NeutralShopCardSlot:
              case APItem.ShopRelicSlot:
              case APItem.ShopPotionSlot:
              case APItem.ProgressiveShopRemove:
              case APItem.ProgressiveStarterCard:
              case APItem.ProgressiveStarterRelic:
                    return false;
              case APItem.Unlock:
                    return false;
              case APItem.OneGold:
              case APItem.FiveGold:
              case APItem.CombatGold:
              case APItem.EliteGold:
              case APItem.BossGold:
              case APItem.ChestGold:
                    return false;
              case APItem.Potion:
              case APItem.BonusWaxRelic:
              case APItem.BonusRelic:
              case APItem.BonusEnchantment:
              case APItem.BonusEnchantedCards:
              case APItem.BonusMaxHp:
              case APItem.BonusCards:
                    return true;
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
                    return false;
            }
            return false;
        }
    }
}
