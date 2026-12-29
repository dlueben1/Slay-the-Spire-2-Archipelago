using Newtonsoft.Json.Linq;
using StS2AP.Models;

namespace StS2AP.Utils;

/// <summary>
/// Turns a login's slot_data into <see cref="ArchipelagoSettings"/>. Its keys are the contract
/// with the APWorld. The parts that need no game types are in <see cref="ApSlotData"/>.
/// </summary>
internal static class ApSlotSettingsReader
{
    /// <summary>
    /// Reads the APWorld's version, which the slot must have, and its optional CompatFlag.
    /// </summary>
    internal static bool TryReadCompatibility(
        IReadOnlyDictionary<string, object> slotData,
        out Version apWorldVersion,
        out int? compatFlag,
        out string error
    )
    {
        apWorldVersion = new Version(0, 0, 0);
        compatFlag = null;
        error = string.Empty;

        if (!slotData.TryGetValue("mod_compat_version", out object? versionValue)
            || !Version.TryParse(
                Convert.ToString(versionValue)?.TrimStart('v', 'V'),
                out Version? parsedVersion
            )
            || parsedVersion == null)
        {
            error = "The APWorld did not provide a valid semantic version.";
            return false;
        }
        apWorldVersion = parsedVersion;

        if (!slotData.TryGetValue("CompatFlag", out object? compatValue))
        {
            LogUtility.Warn(
                "APWorld omitted CompatFlag; treating the connection as unverified."
            );
            return true;
        }

        try
        {
            compatFlag = Convert.ToInt32(compatValue);
            if (compatFlag < 1)
                throw new InvalidDataException("CompatFlag must be a positive integer.");
            return true;
        }
        catch (Exception ex)
        {
            LogUtility.Warn(
                $"APWorld supplied an invalid CompatFlag ('{Convert.ToString(compatValue)}'): "
                    + $"{ex.Message} Treating the connection as unverified."
            );
            compatFlag = null;
            return true;
        }
    }

    /// <summary>Builds the slot's settings. Throws when the slot cannot be played.</summary>
    internal static ArchipelagoSettings Read(Dictionary<string, object> slotData, Version apWorldVersion)
    {
        if (slotData == null || slotData.Count == 0)
        {
            LogUtility.Error("No slot data found for this player!");
            throw new InvalidDataException("No slot data found for this player!");
        }
        slotData = ApSlotData.Normalize(slotData);
        JArray playerCharacters = ApSlotData.ReadCharacters(slotData);
        ArchipelagoSettings settings = new()
        {
            APWorldVersion = apWorldVersion,
        };

        // Apply all found settings. A key the slot leaves out keeps the setting's default.
        void ReadBool(string key, Action<bool> apply)
        {
            if (slotData.TryGetValue(key, out object? value))
                apply(Convert.ToBoolean(value));
        }
        void ReadInt(string key, Action<int> apply)
        {
            if (slotData.TryGetValue(key, out object? value))
                apply(Convert.ToInt32(value));
        }

        Dictionary<string, int> ReadShopWeights(string key, string optionName)
        {
            Dictionary<string, int> weights = ApSlotData.ReadWeights(slotData, key);
            if (weights.Count > 0)
                LogUtility.Info($"SLOT - {optionName}: {string.Join(", ", weights.Select(pair => $"{pair.Key}={pair.Value}"))}");
            return weights;
        }

        ReadBool("seeded", value => settings.IsSeeded = value);
        ReadBool("death_link", value => settings.IsDeathLinkEnabled = value);
        ReadBool("shuffle_all_cards", value => settings.ShouldShuffleAllCards = value);
        // Older APWorlds omit this key; their slots keep free card reward browsing.
        ReadBool("strict_card_rewards", value => settings.StrictCardRewards = value);
        // Older APWorlds omit these keys, so nothing is hidden on their slots. The values are
        // Sight copies in the pool, and 0 turns the challenge off.
        ReadInt("hidden_intents", value => settings.HiddenIntents = value > 0);
        ReadInt("hidden_health", value => settings.HiddenHealth = value > 0);
        ReadInt("hidden_piles", value => settings.HiddenPiles = value > 0);
        ReadInt("hidden_map", value => settings.HiddenMap = value > 0);
        ReadInt("hidden_cards", value => settings.HiddenCards = value > 0);
        ReadInt("hidden_relics", value => settings.HiddenRelics = value > 0);
        if (ApSlotData.ReadStringList(slotData, "sight_bonuses") is { } sightBonuses)
        {
            settings.SightBonuses = sightBonuses.ToHashSet();
            LogUtility.Info($"SLOT - Sight Bonuses: [{string.Join(",", settings.SightBonuses)}]");
        }
        else
        {
            // APWorlds from before Sight Bonuses omit the key (newer ones always send it, empty
            // when every bonus is turned off). Their slots get every bonus, so a second copy
            // already in their pool is no longer a dead item.
            settings.SightBonuses = ChallengeSightItems.AllBonusNames.ToHashSet();
        }
        ReadInt("lock_characters", value => settings.NoCharactersLocked = value == 0);
        ReadInt("enable_death_fragments", value => settings.EnableDeathFragments = value == 1);
        ReadInt("death_link_damage_percent", value => settings.DeathLinkDamagePercent = value);
        ReadInt("num_chars_goal", value => settings.NumCharsGoal = value);

        settings.TotalCharacters = playerCharacters.Count;
        // Slot data from Archipelago.MultiClient.Net is deserialized via Newtonsoft.Json,
        // so each entry arrives as a JObject, NOT a Dictionary<string, object>.
        foreach (JObject characterData in playerCharacters.OfType<JObject>())
        {
            CharacterConfig? config = CharacterConfig.fromJObject(characterData, settings.APWorldVersion);
            if (config != null)
                settings.Characters.Add(config.OfficialName, config);
        }

        ReadInt("neow_sanity", value => settings.NeowSanity = value != 0);

        ReadInt("ancient_relic_location", value => settings.AncientRelicLocation = (AncientRelicLocation)value);
        ReadInt("ancient_relic_pool", value => settings.AncientRelicPool = (AncientRelicPoolMode)value);
        ReadInt("relic_rewards_available_anytime", value => settings.RelicRewardsAvailableAnytime = value);
        ReadBool("release_on_victory", value => settings.ReleaseOnVictory = value);
        // Older APWorlds omit this key; their slots keep every relic.
        if (ApSlotData.ReadStringList(slotData, "remove_op_relics") is { } categoryNames)
        {
            settings.RemovedOpRelics = OpRelicCategoryNames.Parse(
                categoryNames,
                unknown => LogUtility.Warn($"SLOT - Ignoring unknown remove_op_relics category '{unknown}'")
            );
            LogUtility.Info($"SLOT - Removed overpowered relic categories: {settings.RemovedOpRelics}");
        }

        // Older APWorlds omit this key; their slots keep events in their usual acts.
        ReadBool("events_in_any_act", value => settings.EventsInAnyAct = value);
        // Older APWorlds omit this key; their slots have no draft shop.
        ReadBool("draft_shop", value => settings.DraftShop = value);

        if (slotData.TryGetValue("bonus_items", out object? bonusItemsValue))
        {
            settings.BonusItems = BonusItemDefinition.ParseAll(bonusItemsValue);
            LogUtility.Info($"SLOT - Bonus Items configured: {settings.BonusItems.Count}");
        }

        if (ApSlotData.ReadStringList(slotData, "run_modifiers") is { } runModifiers)
        {
            settings.RunModifiers = runModifiers;
            LogUtility.Info($"SLOT - Run Modifiers: [{string.Join(",", settings.RunModifiers)}]");
        }
        if (ApSlotData.ReadStringList(slotData, "boons") is { } boons)
        {
            settings.Boons = boons;
            LogUtility.Info($"SLOT - Boons: [{string.Join(",", settings.Boons)}]");
        }
        ReadInt("enemy_hp_scaling", value => settings.EnemyHpScaling = value);
        ReadInt("enemy_damage_scaling", value => settings.EnemyDamageScaling = value);
        // Older APWorlds omit this key; their slots play standard runs.
        ReadInt("dread_mode", value => settings.DreadMode = value != 0);
        ReadInt("blitz_merchant_chance", value => settings.BlitzMerchantChance = value);

        ReadInt("campfire_sanity", value => settings.CampfireSanity = value != 0);
        ReadInt("gold_sanity", value => settings.GoldSanity = value != 0);
        ReadInt("potion_sanity", value => settings.PotionSanity = value != 0);
        ReadInt("include_floor_checks", value => settings.Floorsanity = value != 0);
        ReadInt("progressive_starter_card", value => settings.ProgressiveStarterCard = value != 0);
        ReadInt("progressive_starter_relic", value => settings.ProgressiveStarterRelic = value != 0);
        ReadInt("shop_sanity", value => settings.ShopSanity = value != 0);

        if (slotData.GetValueOrDefault("shop_sanity_options") is JObject shopOptions)
        {
            void ReadShopInt(string key, Action<int> apply)
            {
                if (shopOptions.TryGetValue(key, out JToken? token))
                    apply(Convert.ToInt32(token));
            }

            ReadShopInt("card_slots", value => settings.ShopCardSlots = value);
            ReadShopInt("neutral_slots", value => settings.ShopNeutralSlots = value);
            ReadShopInt("relic_slots", value => settings.ShopRelicSlots = value);
            ReadShopInt("potion_slots", value => settings.ShopPotionSlots = value);
            ReadShopInt("costs", value => settings.ShopSanityCosts = value);
            if (shopOptions.TryGetValue("card_remove", out JToken? cardRemove))
                settings.ShopRemoveSlots = Convert.ToBoolean(cardRemove);
        }
        else if (settings.ShopSanity)
        {
            LogUtility.Warn("ShopSanity is enabled but 'shop_sanity_options' was missing or not the expected object shape — all shop slots will read as unlocked.");
        }
        settings.ShopCardWeights = ReadShopWeights("shop_card_weights", "Random Shop Cards");
        settings.ShopRelicWeights = ReadShopWeights("shop_relic_weights", "Random Shop Relics");
        settings.ShopPotionWeights = ReadShopWeights("shop_potion_weights", "Random Shop Potions");

        return settings;
    }
}
