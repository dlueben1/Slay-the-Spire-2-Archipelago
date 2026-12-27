using System.Collections.Concurrent;
using StS2AP.Utils;

namespace StS2AP.Models
{
    
    /// <summary>
    /// The settings that a player has configured for their Archipelago Slot.
    /// 
    /// This is intended to be read-only once it's been initialized during the Archipelago connection,
    /// representing what the server-side settings are for this slot, which are configured at generation
    /// time for an Archipelago session.
    /// 
    /// For local/configurable settings, see  <seealso cref="ClientSettings"/>.
    /// </summary>
    public class ArchipelagoSettings
    {
        private static readonly StringComparer CharacterNameComparer =
            StringComparer.InvariantCultureIgnoreCase;

        private IDictionary<string, CharacterConfig> _characters =
            CreateCharacterMap();

        // TODO: update to be a set
        public int AscensionLevel { get; set; }

        /// <summary>
        /// Whether all cards should be shuffled or not - if not, only every other card will be an AP Item
        /// </summary>
        public bool ShouldShuffleAllCards { get; set; }

        public bool IsSeeded { get; set; }

        public bool NoCharactersLocked { get; set; }

        public int NumCharsGoal { get; set; }
        public int TotalCharacters { get; set; }

        /// <summary>
        /// A collection of characters that are available in the Multiworld (i.e. have checks for this Slot)
        /// 
        /// This is *not* a collection of which characters are unlocked, just which characters *can* be unlocked for this slot.
        /// Official Name -> CharacterConfig
        /// </summary>
        public IDictionary<string, CharacterConfig> Characters
        {
            get => _characters;
            set => _characters = CreateCharacterMap(value);
        }

        public bool NeowSanity { get; set; }

        /// <summary>
        /// Controls whether Progressive Ancient choices appear at the start of their act or
        /// immediately in the Archipelago reward menu.
        /// </summary>
        public AncientRelicLocation AncientRelicLocation { get; set; } = AncientRelicLocation.StartOfAct;

        /// <summary>
        /// Controls whether Ancient choices use the rolled Ancient, the appropriate act's
        /// Ancient pool, or the combined Act 2 and Act 3 Ancient pool. Neow's reward always
        /// remains in Neow's Act 1 pool.
        /// </summary>
        public AncientRelicPoolMode AncientRelicPool { get; set; } = AncientRelicPoolMode.Balanced;

        /// <summary>
        /// Number of Relic receipts that do not need an earned Elite or chest reward.
        /// </summary>
        public int RelicRewardsAvailableAnytime { get; set; } = 10;

        /// <summary>
        /// Whether opening an AP menu card reward locks the other card rewards until a card is
        /// taken or the revealed reward is discarded.
        /// </summary>
        public bool StrictCardRewards { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Intents challenge. When it is off, intents are never
        /// hidden. When it is on, <see cref="StS2AP.Utils.IntentSight"/> works out what is visible
        /// from the Intent Sight items received so far.
        /// </summary>
        public bool HiddenIntents { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Health challenge. When it is off, health is never
        /// hidden. When it is on, <see cref="StS2AP.Utils.Combat.HealthSight"/> works out what is visible
        /// from the Health Sight items received so far.
        /// </summary>
        public bool HiddenHealth { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Piles challenge. When it is on, combat piles stay
        /// hidden until <see cref="StS2AP.Utils.Combat.PileSight"/> sees a Pile Sight item.
        /// </summary>
        public bool HiddenPiles { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Map challenge. When it is on, rooms beyond the next
        /// step stay hidden until <see cref="StS2AP.Utils.MapSight"/> sees a Map Sight item.
        /// </summary>
        public bool HiddenMap { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Cards challenge. When it is on, cards look unseen
        /// until <see cref="StS2AP.Utils.Combat.CardSight"/> sees a Card Sight item.
        /// </summary>
        public bool HiddenCards { get; set; }

        /// <summary>
        /// Whether the slot enabled the Hidden Relics challenge. When it is on, relic counters,
        /// flashes and status looks stay hidden until <see cref="StS2AP.Utils.Combat.RelicSight"/>
        /// sees a Relic Sight item.
        /// </summary>
        public bool HiddenRelics { get; set; }

        /// <summary>
        /// Sight Bonuses names from the YAML (for example "PileSight"): the Sight items whose second
        /// copy adds a bonus; see <see cref="StS2AP.Utils.ChallengeSightItems"/>. Older APWorlds
        /// send no list, and their slots get every bonus.
        /// </summary>
        public HashSet<string> SightBonuses { get; set; } = new();

        /// <summary>Whether a victory releases the winning character's remaining checks.</summary>
        public bool ReleaseOnVictory { get; set; } = true;

        /// <summary>Overpowered-relic categories this slot removes from its runs.</summary>
        public OpRelicCategories RemovedOpRelics { get; set; }

        /// <summary>
        /// Whether singleplayer runs draw every act's events from one pool that ignores the
        /// game's act restrictions. See <see cref="StS2AP.Patches.Patches_EventsInAnyAct"/>.
        /// </summary>
        public bool EventsInAnyAct { get; set; }

        private Dictionary<string, List<BonusItemDefinition>> _bonusItemsByCategory =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Ordered bonus item definitions from the YAML. Order within a category is significant:
        /// the Nth received bonus item of a category unlocks the Nth definition.
        /// </summary>
        public IReadOnlyList<BonusItemDefinition> BonusItems
        {
            get;
            set
            {
                field = value ?? Array.Empty<BonusItemDefinition>();
                _bonusItemsByCategory = field
                    .GroupBy(definition => definition.Category, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            }
        } = Array.Empty<BonusItemDefinition>();

        /// <summary>Returns the ordered definitions configured for one bonus category.</summary>
        public IReadOnlyList<BonusItemDefinition> BonusItemsFor(string category) =>
            _bonusItemsByCategory.TryGetValue(category, out List<BonusItemDefinition>? definitions)
                ? definitions
                : Array.Empty<BonusItemDefinition>();

        /// <summary>
        /// Run Modifiers names from the YAML (for example "EliteStrength"). A new run adds the
        /// matching AP modifiers; see <see cref="ApRunModifiers"/>.
        /// </summary>
        public List<string> RunModifiers { get; set; } = new();

        /// <summary>
        /// Boons names from the YAML (for example "Wayfinder"): helpful modifiers that a new run
        /// adds; see <see cref="ApRunModifiers"/>.
        /// </summary>
        public List<string> Boons { get; set; } = new();

        /// <summary>Whether singleplayer runs open the draft shop after Neow; see <see cref="Utils.DraftShop"/>.</summary>
        public bool DraftShop { get; set; }

        /// <summary>Extra enemy max HP in Acts 2 and 3, in percent (0-15).</summary>
        public int EnemyHpScaling { get; set; }

        /// <summary>Extra enemy damage in Acts 2 and 3, in percent (0-15).</summary>
        public int EnemyDamageScaling { get; set; }

        /// <summary>
        /// Whether the slot's runs are Dread runs. In multiplayer, the host's value applies to
        /// the whole run. Only game versions with <see cref="GameFeatures.Dread"/> can honour it.
        /// </summary>
        public bool DreadMode { get; set; }

        /// <summary>
        /// Chance, in percent, for each shop to be a Blitz merchant. In multiplayer, the host's
        /// value applies to the whole run. See <see cref="BlitzMerchantVisits"/>.
        /// </summary>
        public int BlitzMerchantChance { get; set; }

        public bool CampfireSanity { get; set; }
        public bool GoldSanity { get; set; }
        public bool PotionSanity { get; set; }
        public bool Floorsanity { get; set; }
        public bool ProgressiveStarterCard { get; set; }
        public bool ProgressiveStarterRelic { get; set; }

        /// <summary>
        /// Looks up the slot configuration a game character plays with. Besides the slot's own
        /// characters, Defect can answer with a configuration borrowed from a slot character whose
        /// mod is not loaded; see <see cref="MissingCharacterFallback"/>.
        /// </summary>
        public bool TryGetCharacterConfig(string characterId, out CharacterConfig config)
        {
            if (Characters.TryGetValue(characterId, out CharacterConfig? configured))
            {
                config = configured;
                return true;
            }
            return MissingCharacterFallback.TryGetBorrowedConfig(this, characterId, out config);
        }

        public bool IsProgressiveStarterCardEnabled(string characterId) =>
            Floorsanity && (TryGetCharacterConfig(characterId, out var config)
                ? config.ProgressiveStarterCard ?? ProgressiveStarterCard
                : ProgressiveStarterCard);

        public bool IsProgressiveStarterRelicEnabled(string characterId) =>
            Floorsanity && (TryGetCharacterConfig(characterId, out var config)
                ? config.ProgressiveStarterRelic ?? ProgressiveStarterRelic
                : ProgressiveStarterRelic);

        #region Shop Sanity Settings

        public bool ShopSanity { get; set; }
        public int ShopCardSlots { get; set; }
        public int ShopNeutralSlots { get; set; }
        public int ShopRelicSlots { get; set; }
        public int ShopPotionSlots { get; set; }
        public bool ShopRemoveSlots { get; set; }
        public int ShopSanityCosts { get; set; }

        /// <summary>
        /// Random Shop Cards weights by kind name ("attack", "skill", "power", "common",
        /// "uncommon", "rare", "colorless"). Empty keeps the vanilla shop card layout.
        /// </summary>
        public Dictionary<string, int> ShopCardWeights { get; set; } = new();

        /// <summary>
        /// Random Shop Relics weights by kind name ("common", "uncommon", "rare", "shop", "event",
        /// "ancient"). Empty keeps the vanilla shop relic layout.
        /// </summary>
        public Dictionary<string, int> ShopRelicWeights { get; set; } = new();

        /// <summary>
        /// Random Shop Potions weights by kind name ("common", "uncommon", "rare", "otherclass",
        /// "event"). Empty keeps the vanilla shop potion layout.
        /// </summary>
        public Dictionary<string, int> ShopPotionWeights { get; set; } = new();

        /// <summary>
        /// Total number of generic Shop Slot locations generated per character. Enabling card
        /// removal adds three locations, matching its three progressive act unlock items.
        /// </summary>
        public int TotalShopLocations => ShopCardSlots
            + ShopNeutralSlots
            + ShopRelicSlots
            + ShopPotionSlots
            + (ShopRemoveSlots ? ArchipelagoProgress._maxShopRemoves : 0);

        #endregion

        #region Death Link Settings

        /// <summary>
        /// Whether this slot is participating in Death Link.
        /// </summary>
        public bool IsDeathLinkEnabled { get; set; }

        /// <summary>
        /// If this is enabled, then when a Death Link is received, a Curse card will be added to the player's deck.
        /// </summary>
        public bool EnableDeathFragments { get; set; }

        /// <summary>
        /// The percentage of max health that should be lost when a Death Link is received.
        /// Only applies if the Death Link Type is set to Damage.
        /// 
        /// Normally something like this would be a float, but based on how the YAMLs work,
        /// I think it's easier if the user types in a percentage.
        /// 
        /// This value should be between 1 and 100, inclusive.
        /// </summary>
        public int DeathLinkDamagePercent { get; set; }

        public Version APWorldVersion { get; set; } = new(0, 0, 0);

        /// <summary>
        /// The slot's APWorld CompatFlag, or 0 when the APWorld did not send one.
        /// </summary>
        public int CompatFlag { get; set; }

        /// <summary>
        /// Whether the slot has the locations CompatFlag 4 added: split Chest Relic and Elite
        /// Relic checks, bonus Elite Gold checks, and Chest Gold checks in place of chest gold.
        /// Older slots number every chest and elite relic together as Relic 1-10, and keep
        /// vanilla chest gold.
        /// </summary>
        public bool HasCompat4Locations() => CompatFlag >= 4;

        /// <summary>
        /// A copy that shares no mutable state with this one: every collection and character
        /// config is copied, so a new setting is carried over without being listed here.
        /// </summary>
        public ArchipelagoSettings Clone()
        {
            var clone = (ArchipelagoSettings)MemberwiseClone();
            clone._characters = CreateCharacterMap(
                _characters.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Clone())));
            clone.SightBonuses = new HashSet<string>(SightBonuses);
            clone.BonusItems = BonusItems.ToArray();
            clone.RunModifiers = RunModifiers.ToList();
            clone.Boons = Boons.ToList();
            clone.ShopCardWeights = new Dictionary<string, int>(ShopCardWeights);
            clone.ShopRelicWeights = new Dictionary<string, int>(ShopRelicWeights);
            clone.ShopPotionWeights = new Dictionary<string, int>(ShopPotionWeights);
            return clone;
        }

        #endregion

        private static IDictionary<string, CharacterConfig> CreateCharacterMap(
            IEnumerable<KeyValuePair<string, CharacterConfig>>? entries = null)
        {
            return entries == null
                ? new ConcurrentDictionary<string, CharacterConfig>(CharacterNameComparer)
                : new ConcurrentDictionary<string, CharacterConfig>(
                    entries,
                    CharacterNameComparer
                );
        }
    }
}
