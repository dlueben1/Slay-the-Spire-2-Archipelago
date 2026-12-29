using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace StS2AP.Utils;

internal sealed record DraftPurchase(Player Player, string? Param, string Seed)
{
    public Rng Rng() => new(Player.RunState.Rng.Seed, Seed);
}

internal sealed record DraftOfferText(
    LocString Title,
    string Description,
    Texture2D? Icon,
    Color? IconTint = null,
    IReadOnlyList<IHoverTip>? ExtraTips = null);

internal sealed record DraftOffer(string Id, DraftShelf Shelf, int TokenCost = 0)
{
    public Func<Player, bool> IsUseful { get; init; } = _ => true;
    public Func<Player, IReadOnlyList<string>>? Params { get; init; }
    public required Func<DraftPurchase, DraftOfferText> Describe { get; init; }
    public required Func<DraftPurchase, Task<bool>> Buy { get; init; }

    // Relic boons obtain their debuff price first so free-card modifiers run after Full Price.
    public bool IsRelic { get; init; }

    // Relic art fills its frame more tightly than Blitz icons and is drawn at a smaller size.
    public bool HasRelicArt { get; init; }
}

internal static class DraftOffers
{
    private const int GoldGained = 30;
    private const int ShadyDealGold = 150;
    private const int MaxHpGained = 6;
    private const int CratePotions = 3;
    private const int CardChoices = 3;

    private const string Colorless = "Colorless";
    private static readonly string[] CardThemes =
        [nameof(CardType.Attack), nameof(CardType.Skill), nameof(CardType.Power), Colorless];
    private static readonly string[] BasicTags = [nameof(CardTag.Strike), nameof(CardTag.Defend)];

    public static readonly IReadOnlyList<DraftOffer> All =
    [
        // Small
        new("potion", DraftShelf.Small, 1)
        {
            Describe = _ => Text("potion", BlitzIcon("potions")),
            Buy = async purchase =>
            {
                await RewardsCmd.OfferCustom(
                    purchase.Player, [new PotionReward(purchase.Player).SetRng(purchase.Rng())]);
                return true;
            },
        },
        new("gold", DraftShelf.Small, 1)
        {
            HasRelicArt = true,
            Describe = _ => Text("gold", RelicArt("old_coin"), ("Gold", GoldGained)),
            Buy = async purchase =>
            {
                await PlayerCmd.GainGold(GoldGained, purchase.Player);
                return true;
            },
        },
        new("random_upgrade", DraftShelf.Small, 1)
        {
            IsUseful = player => Upgradable(player).Any(),
            Describe = _ => Text("random_upgrade", BlitzIcon("random_upgrades")),
            Buy = purchase =>
            {
                List<CardModel> cards = Upgradable(purchase.Player).ToList();
                if (cards.Count == 0)
                    return Task.FromResult(false);
                CardCmd.Upgrade(purchase.Rng().NextItem(cards)!);
                return Task.FromResult(true);
            },
        },
        new("max_hp", DraftShelf.Small, 1)
        {
            HasRelicArt = true,
            Describe = _ => Text("max_hp", RelicArt("strawberry"), ("MaxHp", MaxHpGained)),
            Buy = async purchase =>
            {
                await CreatureCmd.GainMaxHp(purchase.Player.Creature, MaxHpGained);
                return true;
            },
        },
        new("potion_slot", DraftShelf.Small, 1)
        {
            HasRelicArt = true,
            Describe = _ => Text("potion_slot", RelicArt("potion_belt")),
            Buy = async purchase =>
            {
                await PlayerCmd.GainMaxPotionCount(1, purchase.Player);
                return true;
            },
        },
        new("lucky_swap", DraftShelf.Small, 1)
        {
            HasRelicArt = true,
            IsUseful = player => player.Deck.Cards.Any(card => card.IsBasicStrikeOrDefend && card.IsTransformable),
            Describe = _ => Text("lucky_swap", RelicArt("new_leaf")),
            Buy = async purchase =>
            {
                List<CardModel> cards = purchase.Player.Deck.Cards
                    .Where(card => card.IsBasicStrikeOrDefend && card.IsTransformable)
                    .ToList();
                if (cards.Count == 0)
                    return false;
                Rng rng = purchase.Rng();
                await CardCmd.TransformToRandom(rng.NextItem(cards)!, rng);
                return true;
            },
        },
        new("common_cards", DraftShelf.Small, 1)
        {
            Describe = _ => Text("common_cards", BlitzIcon("two_packs"), ("Cards", CardChoices)),
            Buy = purchase => OfferCards(purchase, CardsOf(purchase, CardRarity.Common), upgraded: false),
        },
        new("mystery_card", DraftShelf.Small, 1)
        {
            Describe = _ => Text("mystery_card", BlitzIcon("prismatic_card_reward")),
            Buy = async purchase =>
            {
                CardCreationOptions options = CardsOf(purchase, CardRarity.Rare).WithRngOverride(purchase.Rng());
                CardModel card = CardFactory.CreateForReward(purchase.Player, 1, options).First().Card;
                CardCmd.PreviewCardPileAdd(await CardPileCmd.Add(card, PileType.Deck));
                return true;
            },
        },
        new("shady_deal", DraftShelf.Small, 1)
        {
            HasRelicArt = true,
            Describe = _ => Text("shady_deal", RelicArt("cursed_pearl"), ("Gold", ShadyDealGold)),
            Buy = async purchase =>
            {
                await DraftShop.AddRandomCurseToDeck(purchase.Player, purchase.Rng());
                await PlayerCmd.GainGold(ShadyDealGold, purchase.Player);
                return true;
            },
        },

        // Medium
        new("removal", DraftShelf.Medium, 3)
        {
            IsUseful = player => Removable(player).Any(),
            Describe = _ => Text("removal", BlitzIcon("card_removal")),
            Buy = purchase => RemoveCards(purchase.Player, 1),
        },
        new("card_reward", DraftShelf.Medium, 2)
        {
            Params = _ => CardThemes,
            Describe = purchase => Text(
                $"card_reward_{purchase.Param}",
                BlitzIcon(purchase.Param == Colorless ? "colorless_card_reward" : "card_rewards"),
                ("Cards", CardChoices)),
            Buy = purchase =>
            {
                CardCreationOptions options = purchase.Param == Colorless
                    ? new([ModelDb.CardPool<ColorlessCardPool>()], CardCreationSource.Other, CardRarityOddsType.Uniform)
                    : new(
                        [purchase.Player.Character.CardPool],
                        CardCreationSource.Other,
                        CardRarityOddsType.RegularEncounter,
                        card => card.Type == Enum.Parse<CardType>(purchase.Param!));
                return OfferCards(purchase, options, upgraded: false);
            },
        },
        new("common_relic", DraftShelf.Medium, 3)
        {
            Describe = _ => Text("common_relic", BlitzIcon("relic")),
            Buy = purchase => ObtainFromPool(purchase.Player, RelicRarity.Common),
        },
        Enchantment("enchantment", DraftShelf.Medium, 2, BonusEnchantmentCatalog.Common),
        Relic<ApDraftBorrowedAnvil>("borrowed_anvil", DraftShelf.Medium, 2, player =>
            ArchipelagoClient.Settings is { CampfireSanity: true } settings
            && settings.TryGetCharacterConfig(player.Character.Id.Entry, out CharacterConfig? config)
            && (ArchipelagoClient.Progress.MaxSmithLevel(config.CharOffset) ?? 0) < 3),
        new("upgrade", DraftShelf.Medium, 2)
        {
            IsUseful = player => Upgradable(player).Any(),
            Describe = _ => Text("upgrade", BlitzIcon("card_upgrade")),
            Buy = async purchase =>
            {
                var prefs = new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, 1) { Cancelable = true };
                CardModel? card = (await CardSelectCmd.FromDeckForUpgrade(purchase.Player, prefs)).FirstOrDefault();
                if (card == null)
                    return false;
                CardCmd.Upgrade(card);
                return true;
            },
        },
        new("transform", DraftShelf.Medium, 2)
        {
            IsUseful = player => player.Deck.Cards.Any(card => card.IsTransformable),
            Describe = _ => Text("transform", BlitzIcon("card_transform")),
            Buy = async purchase =>
            {
                var prefs = new CardSelectorPrefs(CardSelectorPrefs.TransformSelectionPrompt, 1) { Cancelable = true };
                CardModel? card = (await CardSelectCmd.FromDeckForTransformation(purchase.Player, prefs)).FirstOrDefault();
                if (card == null)
                    return false;
                await CardCmd.TransformToRandom(card, purchase.Rng());
                return true;
            },
        },
        new("potion_crate", DraftShelf.Medium, 2)
        {
            HasRelicArt = true,
            Describe = _ => Text("potion_crate", RelicArt("cauldron"), ("Potions", CratePotions)),
            Buy = async purchase =>
            {
                Rng rng = purchase.Rng();
                await RewardsCmd.OfferCustom(purchase.Player, Enumerable.Range(0, CratePotions)
                    .Select(_ => (Reward)new PotionReward(purchase.Player).SetRng(rng)).ToList());
                return true;
            },
        },

        // Large
        new("uncommon_relic", DraftShelf.Large, 4)
        {
            Describe = _ => Text("uncommon_relic", BlitzIcon("relic")),
            Buy = purchase => ObtainFromPool(purchase.Player, RelicRarity.Uncommon),
        },
        new("two_common_relics", DraftShelf.Large, 5)
        {
            Describe = _ => Text("two_common_relics", BlitzIcon("two_relics")),
            Buy = purchase => ObtainFromPool(purchase.Player, RelicRarity.Common, RelicRarity.Common),
        },
        new("rare_cards", DraftShelf.Large, 4)
        {
            Describe = _ => Text("rare_cards", BlitzIcon("rare_card_reward"), ("Cards", CardChoices)),
            Buy = purchase => OfferCards(purchase, CardsOf(purchase, CardRarity.Rare), upgraded: false),
        },
        new("clean_slate", DraftShelf.Large, 5)
        {
            IsUseful = player => Removable(player).Count() >= 2,
            Describe = _ => Text("clean_slate", BlitzIcon("card_removal")),
            Buy = purchase => RemoveCards(purchase.Player, 2),
        },
        new("basic_training", DraftShelf.Large, 5)
        {
            HasRelicArt = true,
            Params = player => BasicTags
                .Where(tag => Upgradable(player).Any(card => card.IsBasicStrikeOrDefend && card.Tags.Contains(Enum.Parse<CardTag>(tag))))
                .ToList(),
            Describe = purchase => Text($"basic_training_{purchase.Param}", RelicArt("whetstone")),
            Buy = purchase =>
            {
                CardTag tag = Enum.Parse<CardTag>(purchase.Param!);
                List<CardModel> cards = Upgradable(purchase.Player)
                    .Where(card => card.IsBasicStrikeOrDefend && card.Tags.Contains(tag))
                    .ToList();
                foreach (CardModel card in cards)
                    CardCmd.Upgrade(card);
                return Task.FromResult(cards.Count > 0);
            },
        },

        // Strong
        new("rare_relic", DraftShelf.Strong)
        {
            Describe = _ => Text("rare_relic", BlitzIcon("relic")),
            Buy = purchase => ObtainFromPool(purchase.Player, RelicRarity.Rare),
        },
        new("two_uncommon_relics", DraftShelf.Strong)
        {
            Describe = _ => Text("two_uncommon_relics", BlitzIcon("two_relics")),
            Buy = purchase => ObtainFromPool(purchase.Player, RelicRarity.Uncommon, RelicRarity.Uncommon),
        },
        Relic<ApSecondWind>("second_wind", DraftShelf.Strong),
        Relic<ApDraftRelicChoice>("relic_choice", DraftShelf.Strong, isUseful: player => !ApRelicChoice.AppliesTo(player)),
        Relic<ApDraftEndlessUpgrades>("endless_upgrades", DraftShelf.Strong,
            isUseful: player => !player.RunState.Modifiers.Any(modifier => modifier is ApEndlessUpgrades)),
        Relic<ApWayfinder>("wayfinder", DraftShelf.Strong),
        Relic<ApRecklessSmithing>("reckless_smithing", DraftShelf.Strong),
        new("upgraded_rare_card", DraftShelf.Strong)
        {
            Describe = _ => Text("upgraded_rare_card", BlitzIcon("upgraded_rare_card_reward"), ("Cards", CardChoices)),
            Buy = purchase => OfferCards(purchase, CardsOf(purchase, CardRarity.Rare), upgraded: true),
        },
        new("deck_overhaul", DraftShelf.Strong)
        {
            IsUseful = player => Removable(player).Count() >= 2,
            Describe = _ => Text("deck_overhaul", BlitzIcon("card_transform")),
            Buy = async purchase =>
            {
                if (!await RemoveCards(purchase.Player, 2))
                    return false;
                // Removals are already committed, so the upgrade step is non-cancelable.
                int upgrades = Math.Min(2, Upgradable(purchase.Player).Count());
                if (upgrades > 0)
                {
                    var prefs = new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, upgrades)
                    {
                        Cancelable = false,
                        RequireManualConfirmation = true,
                    };
                    foreach (CardModel card in (await CardSelectCmd.FromDeckForUpgrade(purchase.Player, prefs)).ToList())
                        CardCmd.Upgrade(card);
                }
                return true;
            },
        },
        new("borrowed_starter", DraftShelf.Strong)
        {
            HasRelicArt = true,
            // Vanilla characters only; modded starter relics often depend on character-specific mechanics.
            Params = player => ModelDb.AllCharacters
                .Where(character => character.IsPlayable
                    && character.Id != player.Character.Id
                    && character.GetType().Assembly == typeof(CharacterModel).Assembly)
                .SelectMany(character => character.StartingRelics)
                .Where(relic => relic.Rarity == RelicRarity.Starter && player.GetRelicById(relic.Id) == null)
                .Select(relic => relic.Id.ToString())
                .ToList(),
            Describe = purchase => DescribeRelic(
                ModelDb.AllRelics.First(relic => relic.Id.ToString() == purchase.Param),
                purchase.Player,
                "borrowed_starter"),
            Buy = async purchase =>
            {
                RelicModel canonical = ModelDb.AllRelics.First(relic => relic.Id.ToString() == purchase.Param);
                await RelicCmd.Obtain(canonical.ToMutable(), purchase.Player);
                return true;
            },
        },
        Enchantment("rare_enchantment", DraftShelf.Strong, 0, BonusEnchantmentCatalog.Rare),

        // Top
        Relic<ApDraftWellspring>("wellspring", DraftShelf.Top),
        Relic<ApDraftOpenHand>("open_hand", DraftShelf.Top),
        Relic<ApDraftFirstOnTheHouse>("first_on_the_house", DraftShelf.Top),
        new("ancient_relic", DraftShelf.Top)
        {
            Describe = _ => Text(
                "ancient_relic", BlitzIcon("full_heal_and_max_hp"), ("Relics", AncientRelicPool.ChoiceCount)),
            Buy = async purchase =>
            {
                IReadOnlyList<RelicModel> choices = AncientRelicPool.CreateChoices(purchase.Player, purchase.Seed);
                if (choices.Count == 0)
                    return false;
                foreach (RelicModel relic in choices)
                    relic.Owner = purchase.Player;
                if (await RelicSelectCmd.FromChooseARelicScreen(purchase.Player, choices) is not { } chosen)
                    return false;
                await RelicCmd.Obtain(chosen, purchase.Player);
                return true;
            },
        },
        new("upgraded_starter", DraftShelf.Top)
        {
            HasRelicArt = true,
            IsUseful = player => UpgradedStarter(player) != null,
            Describe = purchase => DescribeRelic(
                UpgradedStarter(purchase.Player)?.Upgraded ?? ModelDb.Relic<Circlet>(), purchase.Player,
                "upgraded_starter"),
            Buy = async purchase =>
            {
                if (UpgradedStarter(purchase.Player) is not { } starter)
                    return false;
                await RelicCmd.Replace(starter.Owned, starter.Upgraded.ToMutable());
                return true;
            },
        },
    ];

    public static readonly IReadOnlyList<Func<ApDraftDebuff>> AllDebuffs =
    [
        ModelDb.Relic<ApDraftCursedDeal>,
        ModelDb.Relic<ApDraftSlowStart>,
        ModelDb.Relic<ApDraftFrailStart>,
        ModelDb.Relic<ApDraftLitteredDeck>,
        ModelDb.Relic<ApDraftHunger>,
        ModelDb.Relic<ApDraftShrinkingRests>,
        ModelDb.Relic<ApDraftMountingCurses>,
        ModelDb.Relic<ApDraftRisingStrength>,
        ModelDb.Relic<ApDraftGrip>,
        ModelDb.Relic<ApDraftOverexertion>,
        ModelDb.Relic<ApDraftRattled>,
        ModelDb.Relic<ApDraftSlimPickings>,
        ModelDb.Relic<ApDraftMessyShuffle>,
        ModelDb.Relic<ApDraftOffBalance>,
        ModelDb.Relic<ApDraftFullPrice>,
        ModelDb.Relic<ApDraftDelayedGratification>,
    ];

    public static DraftOffer? Find(string id) => All.FirstOrDefault(offer => offer.Id == id);

    public static ApDraftDebuff? FindDebuff(string id) =>
        AllDebuffs.Select(debuff => debuff())
            .FirstOrDefault(debuff => string.Equals(debuff.Id.Entry, id, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<ApDraftDebuff> AvailableDebuffs(Player player, DraftDebuffTier tier) =>
        AllDebuffs
            .Select(debuff => debuff())
            .Where(debuff => debuff.Tier == tier
                && player.GetRelicById(debuff.Id) == null
                && (debuff.RunModifierType == null
                    || player.RunState.Modifiers.All(modifier => modifier.GetType() != debuff.RunModifierType)));

    /// <summary>
    /// Reads draft relic localization directly so shop offers remain legible under Hidden Relics;
    /// base-game relics respect whatever that challenge displays.
    /// </summary>
    public static DraftOfferText DescribeRelic(RelicModel canonical, Player player, string? note = null)
    {
        RelicModel relic = canonical.ToMutable();
        relic.Owner = player;
        bool isOurs = relic is IApTintedRelic;
        LocString title = isOurs ? new LocString("relics", relic.Id.Entry + ".title") : relic.Title;
        LocString description = isOurs
            ? new LocString("relics", relic.Id.Entry + ".description")
            : relic.DynamicDescription;
        string prefix = note == null ? "" : OfferString(note, "note").GetFormattedText() + "\n";
        return new(
            title,
            prefix + description.GetFormattedText(),
            relic.BigIcon,
            (relic as IApTintedRelic)?.IconTint,
            // Skip index 0, which repeats the relic's primary tooltip.
            isOurs ? null : relic.HoverTips.Skip(1).ToList());
    }

    internal static Texture2D? LoadIcon(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse) : null;

    private static DraftOfferText Text(string id, Texture2D? icon, params (string Name, int Value)[] numbers)
    {
        LocString description = OfferString(id, "description");
        foreach ((string name, int value) in numbers)
            description.Add(name, value);
        return new(OfferString(id, "title"), description.GetFormattedText(), icon);
    }

    private static LocString OfferString(string id, string part) =>
        new("gameplay_ui", $"AP_DRAFT_OFFER_{id.ToUpperInvariant()}.{part}");

    private static DraftOffer Relic<T>(string id, DraftShelf shelf, int tokenCost = 0, Func<Player, bool>? isUseful = null)
        where T : RelicModel => new(id, shelf, tokenCost)
    {
        IsRelic = true,
        HasRelicArt = true,
        IsUseful = player => player.GetRelic<T>() == null && (isUseful?.Invoke(player) ?? true),
        Describe = purchase => DescribeRelic(ModelDb.Relic<T>(), purchase.Player),
        Buy = async purchase =>
        {
            await RelicCmd.Obtain(ModelDb.Relic<T>().ToMutable(), purchase.Player);
            return true;
        },
    };

    private static DraftOffer Enchantment(string id, DraftShelf shelf, int tokenCost, string tier) => new(id, shelf, tokenCost)
    {
        Params = player => BonusEnchantmentCatalog.All
            .Where(entry => entry.Tier == tier && player.Deck.Cards.Any(entry.Canonical().CanEnchant))
            .Select(entry => entry.Name)
            .ToList(),
        Describe = purchase =>
        {
            BonusEnchantment entry = BonusEnchantmentCatalog.FindByName(purchase.Param ?? "")
                ?? throw new InvalidOperationException($"The draft shop does not know the enchantment '{purchase.Param}'.");
            EnchantmentModel model = entry.Canonical().ToMutable();
            model.Amount = entry.Amount;
            model.RecalculateValues();
            LocString description = OfferString("enchantment", "description");
            description.Add("Enchantment", model.Title);
            return new(
                model.Title,
                description.GetFormattedText(),
                BlitzIcon(tier == BonusEnchantmentCatalog.Rare ? "glam" : "card_enchant"),
                ExtraTips: model.HoverTips.ToList());
        },
        Buy = async purchase =>
        {
            BonusEnchantment entry = BonusEnchantmentCatalog.FindByName(purchase.Param ?? "")
                ?? throw new InvalidOperationException($"The draft shop does not know the enchantment '{purchase.Param}'.");
            var prefs = new CardSelectorPrefs(CardSelectorPrefs.EnchantSelectionPrompt, 1) { Cancelable = true };
            CardModel? card = (await CardSelectCmd.FromDeckForEnchantment(
                purchase.Player, entry.Canonical(), entry.Amount, prefs)).FirstOrDefault();
            if (card == null)
                return false;
            CardCmd.Enchant(entry.Canonical().ToMutable(), card, entry.Amount);
            CardCmd.Preview(card);
            return true;
        },
    };

    private static IEnumerable<CardModel> Upgradable(Player player) =>
        player.Deck.Cards.Where(card => card.IsUpgradable);

    private static IEnumerable<CardModel> Removable(Player player) =>
        player.Deck.Cards.Where(card => card.IsRemovable);

    private static async Task<bool> RemoveCards(Player player, int count)
    {
        var prefs = new CardSelectorPrefs(CardSelectorPrefs.RemoveSelectionPrompt, count)
        {
            Cancelable = true,
            RequireManualConfirmation = true,
        };
        List<CardModel> cards = (await CardSelectCmd.FromDeckForRemoval(player, prefs)).ToList();
        foreach (CardModel card in cards)
            await CardPileCmd.RemoveFromDeck(card);
        return cards.Count > 0;
    }

    private static CardCreationOptions CardsOf(DraftPurchase purchase, CardRarity rarity) => new(
        [purchase.Player.Character.CardPool],
        CardCreationSource.Other,
        CardRarityOddsType.Uniform,
        card => card.Rarity == rarity);

    private static async Task<bool> OfferCards(DraftPurchase purchase, CardCreationOptions options, bool upgraded)
    {
        var reward = new CardReward(options.WithRngOverride(purchase.Rng()), CardChoices, purchase.Player);
        if (upgraded)
        {
            reward.AfterGenerated += () =>
            {
                foreach (CardModel card in reward.Cards.Where(card => !card.IsUpgraded && card.IsUpgradable))
                    CardCmd.Upgrade(card);
            };
        }
        await RewardsCmd.OfferCustom(purchase.Player, [reward]);
        return true;
    }

    private static async Task<bool> ObtainFromPool(Player player, params RelicRarity[] rarities)
    {
        foreach (RelicRarity rarity in rarities)
            await RelicCmd.Obtain(RelicFactory.PullNextRelicFromFront(player, rarity, _ => true).ToMutable(), player);
        return true;
    }

    // Left alone when Progressive Starter Relic owns the slot's starter relic progression.
    private static (RelicModel Owned, RelicModel Upgraded)? UpgradedStarter(Player player)
    {
        if (ArchipelagoClient.Settings?.IsProgressiveStarterRelicEnabled(player.Character.Id.Entry) == true)
            return null;
        var starterIds = player.Character.StartingRelics.Select(relic => relic.Id).ToHashSet();
        if (player.Relics.FirstOrDefault(relic => starterIds.Contains(relic.Id)) is not { } owned)
            return null;
        RelicModel upgraded = ModelDb.Relic<TouchOfOrobas>().GetUpgradedStarterRelic(owned);
        // TouchOfOrobas returns Circlet when a starter relic has no upgraded counterpart.
        return upgraded is Circlet ? null : (owned, upgraded.CanonicalInstance);
    }

    // Blitz merchant icons exist only on the beta game branch; LoadIcon returns null when absent.
    private static Texture2D? BlitzIcon(string name) =>
        LoadIcon(ImageHelper.GetImagePath($"packed/blitz/entry_{name}.png"));

    private static Texture2D? RelicArt(string name) => LoadIcon(ImageHelper.GetImagePath($"relics/{name}.png"));
}
