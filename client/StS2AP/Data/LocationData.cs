using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Players;
using StS2AP.Extensions;
using StS2AP.Utils;

namespace StS2AP.Data
{
    public static class LocationData
    {
        // The first base ID of each location block, before the character offset. They match
        // world/spire2/locations.py. Location N of a block is its first ID plus N - 1.
        private const long FirstCardRewardBaseId = 1;
        private const long FirstLegacyRelicBaseId = 27;
        private const long FirstShopBaseId = 37;
        private const long FirstCombatGoldBaseId = 54;
        private const long FirstPotionDropBaseId = 79;
        private const long PressStartBaseId = 88;
        private const long FirstCampfireBaseId = 89;
        private const long FirstRareCardRewardBaseId = 95;
        private const long FirstBossGoldBaseId = 99;
        private const long FirstFloorBaseId = 101;
        private const long FirstAncientBaseId = 151;
        private const long FirstEliteGoldBaseId = 154;
        private const long FirstChestRelicBaseId = 161;
        private const long FirstEliteRelicBaseId = 164;
        private const long FirstChestGoldBaseId = 171;

        private const int CampfiresPerAct = 2;
        private const int MaxShopSlots = 16;
        private const int MaxAncientActs = 3;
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
            return CombineLocationAndCharacterIds(PressStartBaseId, character);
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
        /// Location N of the block starting at <paramref name="firstBaseId"/> for this player's
        /// character, or -1 when N is outside 1 to <paramref name="count"/>.
        /// </summary>
        private static long GetNumberedLocation(Player player, long firstBaseId, int number, int count) =>
            GetLocationForPlayer(player, number >= 1 && number <= count ? firstBaseId + number - 1 : -1);

        /// <summary>
        /// Relic 1-10 of a slot before CompatFlag 4, numbering chest and elite relics together.
        /// </summary>
        internal static long GetLegacyRelicLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstLegacyRelicBaseId, rewardNumber, ArchipelagoProgress._maxRelicRewards);

        internal static long GetChestRelicLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstChestRelicBaseId, rewardNumber, ArchipelagoProgress._maxChestRelicRewards);

        internal static long GetEliteRelicLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstEliteRelicBaseId, rewardNumber, ArchipelagoProgress._maxEliteRelicRewards);

        internal static long GetCardRewardLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstCardRewardBaseId, rewardNumber, ArchipelagoProgress._maxCardRewards);

        internal static long GetRareCardRewardLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstRareCardRewardBaseId, rewardNumber, ArchipelagoProgress._maxRareCardRewards);

        internal static long GetCombatGoldLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstCombatGoldBaseId, rewardNumber, ArchipelagoProgress._maxGoldRewards);

        internal static long GetBossGoldLocation(Player player, int act) =>
            GetNumberedLocation(player, FirstBossGoldBaseId, act, ArchipelagoProgress._maxBossGoldRewards);

        internal static long GetChestGoldLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstChestGoldBaseId, rewardNumber, ArchipelagoProgress._maxChestGoldRewards);

        internal static long GetEliteGoldLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstEliteGoldBaseId, rewardNumber, ArchipelagoProgress._maxEliteGoldRewards);

        internal static long GetPotionDropLocation(Player player, int rewardNumber) =>
            GetNumberedLocation(player, FirstPotionDropBaseId, rewardNumber, ArchipelagoProgress._maxPotionRewards);

        internal static long GetShopLocation(Player player, int slot) =>
            GetNumberedLocation(player, FirstShopBaseId, slot, MaxShopSlots);

        internal static long GetAncientLocation(Player player, int act) =>
            GetNumberedLocation(player, FirstAncientBaseId, act, MaxAncientActs);

        internal static long GetFloorLocation(Player player, int floor) =>
            GetNumberedLocation(player, FirstFloorBaseId, floor, MaxFloor);


        internal static long GetFloorLocation(CharacterModel character, int floor)
        {
            return floor is >= 1 and <= MaxFloor
                ? CombineLocationAndCharacterIds(FirstFloorBaseId + floor - 1, character)
                : -1;
        }

        /// <summary>
        /// This character's locations among <paramref name="count"/> consecutive base IDs, keeping
        /// only those the slot has. Slot membership decides which exist, so the character-select
        /// tracker needs no location names and follows the slot's options and APWorld version.
        /// </summary>
        private static IEnumerable<long> GetSlotLocations(CharacterModel character, long firstBaseId, int count)
        {
            return Enumerable.Range(0, count)
                .Select(index => CombineLocationAndCharacterIds(firstBaseId + index, character))
                .Where(ArchipelagoClient.SlotLocationIds.Contains);
        }

        /// <summary>The character's Card Reward locations in the slot.</summary>
        public static List<long> GetCardRewardLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstCardRewardBaseId, ArchipelagoProgress._maxCardRewards).ToList();

        /// <summary>The character's Rare Card Reward locations in the slot.</summary>
        public static List<long> GetRareCardRewardLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstRareCardRewardBaseId, ArchipelagoProgress._maxRareCardRewards).ToList();

        /// <summary>The character's Reached Floor locations in the slot.</summary>
        public static List<long> GetFloorsanityLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstFloorBaseId, MaxFloor).ToList();

        /// <summary>
        /// The character's relic locations in the slot: Chest Relic and Elite Relic, or Relic 1-10
        /// for a slot before CompatFlag 4.
        /// </summary>
        public static List<long> GetRelicRewardLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstLegacyRelicBaseId, ArchipelagoProgress._maxRelicRewards)
                .Concat(GetSlotLocations(character, FirstChestRelicBaseId, ArchipelagoProgress._maxChestRelicRewards))
                .Concat(GetSlotLocations(character, FirstEliteRelicBaseId, ArchipelagoProgress._maxEliteRelicRewards))
                .ToList();

        /// <summary>The character's Ancient locations in the slot.</summary>
        public static List<long> GetAncientRewardLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstAncientBaseId, MaxAncientActs).ToList();

        /// <summary>
        /// The character's Gold Sanity locations in the slot: Combat, Elite, Chest and Boss Gold.
        /// A slot before CompatFlag 4 has only Combat and Boss Gold.
        /// </summary>
        public static List<long> GetGoldsanityLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstCombatGoldBaseId, ArchipelagoProgress._maxGoldRewards)
                .Concat(GetSlotLocations(character, FirstEliteGoldBaseId, ArchipelagoProgress._maxEliteGoldRewards))
                .Concat(GetSlotLocations(character, FirstChestGoldBaseId, ArchipelagoProgress._maxChestGoldRewards))
                .Concat(GetSlotLocations(character, FirstBossGoldBaseId, ArchipelagoProgress._maxBossGoldRewards))
                .ToList();

        /// <summary>The character's Potion Drop locations in the slot.</summary>
        public static List<long> GetPotionsanityLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstPotionDropBaseId, ArchipelagoProgress._maxPotionRewards).ToList();

        /// <summary>The character's campfire locations in the slot.</summary>
        public static List<long> GetCampfiresanityLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstCampfireBaseId, 3 * CampfiresPerAct).ToList();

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

        /// <summary>The character's Shop Slot locations in the slot.</summary>
        public static List<long> GetShopsanityLocations(CharacterModel character) =>
            GetSlotLocations(character, FirstShopBaseId, MaxShopSlots).ToList();
    }
}
