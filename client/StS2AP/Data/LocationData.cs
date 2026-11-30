using Archipelago.MultiClient.Net;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Players;
using StS2AP.Extensions;
using StS2AP.Utils;

namespace StS2AP.Data
{
    public static class LocationData
    {
        private const long FirstCampfireBaseId = 89;
        private const int CampfiresPerAct = 2;
        internal const int MaxFloor = 49;

        /// <summary>
        /// Combines a base location ID with a one-based AP character number.
        /// </summary>
        /// <param name="locationId">The base ID of a location</param>
        /// <param name="character">The character whose AP location block should be used</param>
        /// <returns>The combined location ID.</returns>
        /// <example>If the AP character number is 1 and locationId is 88, this returns 88.</example>
        private static long CombineLocationAndCharacterIds(long locationId, CharacterModel character)
        {
            var apCharacterNumber = character.GetAPCharacterNumber();
            if (!apCharacterNumber.HasValue)
            {
                LogUtility.Error($"Got unsupported character {character.APName()}");
                return -1;
            }

            if (!ArchipelagoIdCodec.TryComposeLocationId(
                locationId,
                apCharacterNumber.Value,
                out var combinedLocationId
            ))
            {
                LogUtility.Error(
                    $"Could not compose location {locationId} for AP character #{apCharacterNumber.Value}"
                );
                return -1;
            }

            return combinedLocationId;
        }

        /// <summary>
        /// Get the "Press Start" Location for a given character.
        /// </summary>
        public static long GetPressStartLocation(CharacterModel character)
        {
            // The location ID, to be combined with the character offset
            const long _baseLocationId = 88;

            return CombineLocationAndCharacterIds(_baseLocationId, character);
        }
        
        /// <summary>
        /// Returns whether or not the character has a "Press Start" location.
        /// Uses authenticated slot membership, independent of asynchronously populated scouting data.
        /// </summary>
        public static bool DoesThisCharacterHavePressStartLocation(CharacterModel character)
        {
            // Get the location ID
            long id = GetPressStartLocation(character);

            // If the ID isn't valid, assume the location doesn't exist
            if (id == -1) return false;

            return ArchipelagoClient.SlotLocationIds.Contains(id);
        }

        private static long GetLocationForPlayer(Player player, long baseId)
        {
            long? characterNumber = player.GetAPCharacterNumber();
            if (baseId < 0 || !characterNumber.HasValue
                || !ApPlayerContextResolver.TryGetRewardSettings(player, out _)
                || !ArchipelagoIdCodec.TryComposeLocationId(baseId, characterNumber.Value, out long id))
                return -1;
            return id;
        }

        /// <summary>
        /// Whether this player's slot predates CompatFlag 4, and so uses the shared Relic 1-10
        /// checks and has no Elite Gold or Chest Gold checks.
        /// </summary>
        internal static bool UsesLegacyLocations(Player player) =>
            ApPlayerContextResolver.TryGetRewardSettings(player, out ArchipelagoSettings settings)
            && !settings.HasCompat4Locations();

        /// <summary>
        /// Relic 1-10 of a slot before CompatFlag 4, numbering chest and elite relics together.
        /// </summary>
        internal static long GetLegacyRelicLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxRelicRewards ? 26 + rewardNumber : -1);

        internal static long GetChestRelicLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxChestRelicRewards ? 160 + rewardNumber : -1);

        internal static long GetEliteRelicLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxEliteRelicRewards ? 163 + rewardNumber : -1);

        internal static long GetCardRewardLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxCardRewards ? rewardNumber : -1);

        internal static long GetRareCardRewardLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxRareCardRewards ? 94 + rewardNumber : -1);

        internal static long GetCombatGoldLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxGoldRewards ? 53 + rewardNumber : -1);

        internal static long GetBossGoldLocation(Player player, int act) =>
            GetLocationForPlayer(player, act is >= 1 and <= ArchipelagoProgress._maxBossGoldRewards ? 98 + act : -1);

        internal static long GetChestGoldLocation(Player player, int act) =>
            GetLocationForPlayer(player, act is >= 1 and <= ArchipelagoProgress._maxChestGoldRewards ? 170 + act : -1);

        internal static long GetEliteGoldLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxEliteGoldRewards ? 153 + rewardNumber : -1);

        internal static long GetPotionDropLocation(Player player, int rewardNumber) =>
            GetLocationForPlayer(player, rewardNumber is >= 1 and <= ArchipelagoProgress._maxPotionRewards ? 78 + rewardNumber : -1);

        internal static long GetShopLocation(Player player, int slot) =>
            GetLocationForPlayer(player, slot is >= 1 and <= 16 ? 36 + slot : -1);

        internal static long GetAncientLocation(Player player, int act) =>
            GetLocationForPlayer(player, act is >= 1 and <= 3 ? 150 + act : -1);

        internal static long GetFloorLocation(Player player, int floor) =>
            GetLocationForPlayer(player, floor is >= 1 and <= MaxFloor ? 100 + floor : -1);


        internal static long GetFloorLocation(CharacterModel character, int floor)
        {
            return floor is >= 1 and <= MaxFloor
                ? CombineLocationAndCharacterIds(100 + floor, character)
                : -1;
        }

        /// <summary>
        /// Returns all location IDs for Card Rewards for a given character, based on user settings.
        /// </summary>
        /// <param name="character">The character to get Card Reward locations for.</param>
        /// <returns>A list of location IDs for the specified character's Card Rewards.</returns>
        public static List<long> GetCardRewardLocations(CharacterModel character)
        {
            ArchipelagoSettings? settings = ArchipelagoClient.Settings;
            if (settings == null)
            {
                LogUtility.Error("Cannot enumerate Card Reward locations without AP slot settings.");
                return new List<long>();
            }
            // Get the number of Card Rewards based on user settings
            var numCardRewards = settings.ShouldShuffleAllCards ? ArchipelagoProgress._maxCardRewards : (ArchipelagoProgress._maxCardRewards / 2);
            return GetLocationsByPattern($"{character.APName()} Card Reward #", numCardRewards);
        }

        /// <summary>
        /// Returns all location IDs for Rare Card Rewards for a given character.
        /// </summary>
        /// <param name="character">The character to get Rare Card Reward locations for.</param>
        /// <returns>A list of location IDs for the specified character's Rare Card Rewards.</returns>
        public static List<long> GetRareCardRewardLocations(CharacterModel character)
        {
            return GetLocationsByPattern($"{character.APName()} Rare Card Reward #", ArchipelagoProgress._maxRareCardRewards);
        }

        /// <summary>
        /// Returns all location IDs for Floorsanity
        /// </summary>
        /// <param name="character">The character to get Floorsanity locations for.</param>
        /// <returns>A list of location IDs for the specified character's Floorsanity.</returns>
        public static List<long> GetFloorsanityLocations(CharacterModel character)
        {
            return Enumerable.Range(1, MaxFloor)
                .Select(floor => GetFloorLocation(character, floor))
                .Where(ArchipelagoClient.SlotLocationIds.Contains)
                .ToList();
        }

        /// <summary>
        /// Returns all location IDs for Relic Rewards for a given character.
        /// </summary>
        /// <param name="character">The character to get Relic Reward locations for.</param>
        /// <returns>A list of location IDs for the specified character's Relic Rewards.</returns>
        public static List<long> GetRelicRewardLocations(CharacterModel character)
        {
            if (ArchipelagoClient.Settings?.HasCompat4Locations() == false)
                return GetLocationsByPattern($"{character.APName()} Relic #", ArchipelagoProgress._maxRelicRewards);

            var locations = GetLocationsByPattern($"{character.APName()} Chest Relic #", ArchipelagoProgress._maxChestRelicRewards);
            locations.AddRange(GetLocationsByPattern($"{character.APName()} Elite Relic #", ArchipelagoProgress._maxEliteRelicRewards));
            return locations;
        }

        /// <summary>
        /// Returns all location IDs for Ancient Rewards for a given character.
        /// </summary>
        /// <param name="character">The character to get Ancient Reward locations for.</param>
        /// <returns>A list of location IDs for the specified character's Ancient Rewards.</returns>
        public static List<long> GetAncientRewardLocations(CharacterModel character)
        {
            ArchipelagoSettings? settings = ArchipelagoClient.Settings;
            if (settings == null)
            {
                LogUtility.Error("Cannot enumerate Ancient Reward locations without AP slot settings.");
                return new List<long>();
            }
            var start = settings.NeowSanity ? 1 : 2;
            return GetLocationsByPattern($"{character.APName()} Ancient Act #", ArchipelagoProgress._maxAncientChecks, start);
        }

        /// <summary>
        /// Returns all location IDs for Goldsanity for a given character: its Combat Gold, Elite Gold, Chest Gold and Boss Gold locations.
        /// </summary>
        /// <param name="character">The character to get Goldsanity locations for.</param>
        /// <returns>A list of location IDs for the specified character's gold rewards.</returns>
        public static List<long> GetGoldsanityLocations(CharacterModel character)
        {
            var locations = GetLocationsByPattern($"{character.APName()} Combat Gold #", ArchipelagoProgress._maxGoldRewards);
            if (ArchipelagoClient.Settings?.HasCompat4Locations() != false)
            {
                locations.AddRange(GetLocationsByPattern($"{character.APName()} Elite Gold #", ArchipelagoProgress._maxEliteGoldRewards));
                locations.AddRange(GetLocationsByPattern($"{character.APName()} Chest Gold #", ArchipelagoProgress._maxChestGoldRewards));
            }
            locations.AddRange(GetLocationsByPattern($"{character.APName()} Boss Gold #", ArchipelagoProgress._maxBossGoldRewards));
            return locations;
        }

        /// <summary>
        /// Returns all location IDs for Potionsanity for a given character.
        /// </summary>
        /// <param name="character">The character to get Potionsanity locations for.</param>
        /// <returns>A list of location IDs for the specified character's potion drops.</returns>
        public static List<long> GetPotionsanityLocations(CharacterModel character)
        {
            return GetLocationsByPattern($"{character.APName()} Potion Drop #", ArchipelagoProgress._maxPotionRewards);
        }

        /// <summary>
        /// Returns all location IDs for Campfiresanity for a given character.
        /// </summary>
        /// <param name="character">The character to get Campfiresanity locations for.</param>
        /// <returns>A list of location IDs for the specified character's campfires.</returns>
        public static List<long> GetCampfiresanityLocations(CharacterModel character)
        {
            List<long> ids = new();
            ArchipelagoSession? session = ArchipelagoClient.Session;
            if (session == null)
            {
                LogUtility.Error("Cannot enumerate Campfiresanity locations without an AP session.");
                return ids;
            }
            const int acts = 3;
            const int campfiresPerAct = 2;
            for(int a = 1; a <= acts; a++)
            {
                for(int c = 1; c <= campfiresPerAct; c++)
                {
                    try
                    {
                        var id = session.Locations.GetLocationIdFromName("Slay the Spire II", $"{character.APName()} Act {a} Campfire {c}");
                        ids.Add(id);
                    } 
                    catch 
                    {
                        LogUtility.Error($"Failed to get location ID for {character.APName()} Act {a} Campfire {c}. This location will be skipped.");
                    }
                }
            }
            return ids;
        }

        /// <summary>
        /// Resolves a Campfiresanity location without consulting a process-local AP session.
        /// Every multiplayer replica can therefore construct the same owner-specific option list.
        /// </summary>
        public static long GetCampfireLocationId(long apCharacterNumber, int act, int campfire)
        {
            if (apCharacterNumber < 1 || act is < 1 or > 3 || campfire is < 1 or > 2)
                return -1;

            long baseId = FirstCampfireBaseId
                + ((act - 1) * CampfiresPerAct)
                + (campfire - 1);
            return ArchipelagoIdCodec.TryComposeLocationId(
                baseId,
                apCharacterNumber,
                out var locationId
            ) ? locationId : -1;
        }

        public static bool IsCampfireLocationId(long locationId)
        {
            long baseId = ArchipelagoIdCodec.GetLocationIdOffset(locationId);
            return baseId is >= FirstCampfireBaseId
                and < FirstCampfireBaseId + (3 * CampfiresPerAct);
        }
        public static List<long> GetShopsanityLocations(CharacterModel character)
        {
            ArchipelagoSettings? settings = ArchipelagoClient.Settings;
            if (settings == null)
            {
                LogUtility.Error("Cannot enumerate ShopSanity locations without AP slot settings.");
                return new List<long>();
            }
            return GetLocationsByPattern(
                $"{character.APName()} Shop Slot #",
                settings.TotalShopLocations);
        }

        /// <summary>
        /// Returns a list of location IDs that match a given pattern, up to a specified count.
        /// </summary>
        /// <param name="pattern">The pattern to match location names against, where '#' will be replaced by the index.</param>
        /// <param name="count">The maximum number of locations to return.</param>
        /// <returns>A list of location IDs that match the pattern. May be empty if something went wrong.</returns>
        private static List<long> GetLocationsByPattern(string pattern, int count, int start = 1 )
        {
            List<long> ids = new();
            ArchipelagoSession? session = ArchipelagoClient.Session;
            if (session == null)
            {
                LogUtility.Error($"Cannot enumerate locations matching '{pattern}' without an AP session.");
                return ids;
            }
            for(int i = start; i <= count; i++)
            {
                string locationName = pattern.Replace("#", i.ToString());
                long id = session.Locations.GetLocationIdFromName(
                    "Slay the Spire II",
                    locationName
                );
                // GetLocationIdFromName returns -1 on no location found so handle it
                if (id < 0)
                {
                    LogUtility.Warn($"Could not resolve AP location '{locationName}'; skipping it.");
                    continue;
                }
                ids.Add(id);
            }
            return ids;
        }
    }
}
