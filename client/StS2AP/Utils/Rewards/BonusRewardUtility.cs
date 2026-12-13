using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Data;

namespace StS2AP.Utils;

internal static class BonusRewardUtility
{
    private static readonly IReadOnlyDictionary<ItemTable.APItem, string> Categories =
        new Dictionary<ItemTable.APItem, string>
        {
            [ItemTable.APItem.BonusWaxRelic] = BonusItemDefinition.WaxRelicCategory,
            [ItemTable.APItem.BonusRelic] = BonusItemDefinition.RelicCategory,
            [ItemTable.APItem.BonusEnchantment] = BonusItemDefinition.EnchantmentCategory,
            [ItemTable.APItem.BonusEnchantedCards] = BonusItemDefinition.EnchantedCardsCategory,
            [ItemTable.APItem.BonusMaxHp] = BonusItemDefinition.MaxHpCategory,
            [ItemTable.APItem.BonusCards] = BonusItemDefinition.CardsCategory,
        };

    private const int EnchantedCardCount = 3;

    /// <summary>Whether this universal item is a bonus item claimed from the AP reward menu.</summary>
    public static bool IsBonusItem(ItemTable.APItem item) => Categories.ContainsKey(item);

    public static bool IsBonusItem(long itemId) =>
        ArchipelagoIdCodec.IsUniversalItemId(itemId) && IsBonusItem((ItemTable.APItem)itemId);

    /// <summary>In multiplayer, bonus items arrive as gold unless the experimental Bonus Items feature is on.</summary>
    public static bool ConvertToGold(long itemId) =>
        IsBonusItem(itemId)
        && MultiplayerSupport.IsMultiplayerScope
        && !MultiplayerSupport.ShouldRunReplicatedConstruction(MultiplayerFeature.BonusItems);

    /// <summary>
    /// The saved JSON of the reward this receipt was assigned: a serialized relic for the relic
    /// kinds, a <see cref="BonusRewardPayload"/> for the rest. It is assigned once and then reused.
    /// When the bonus cannot be given, this is an unavailable payload that tells the player why.
    /// That one is not saved, so every menu tries again: a mod installed later can still fix it.
    /// </summary>
    public static string GetOrAssign(IndexedItemInfo receipt, Player player)
    {
        var progress = ArchipelagoClient.Progress;
        if (progress.BonusRelicAssignments.TryGetValue(receipt.Index, out string? saved))
            return saved;

        try
        {
            string assignment = Assign(receipt, player, out string category, out int ordinal);
            progress.BonusRelicAssignments[receipt.Index] = assignment;
            LogUtility.Info(
                $"Assigned bonus {category} #{ordinal}: player={player.NetId}, receipt={receipt.Index}, {assignment}");
            return assignment;
        }
        catch (BonusUnavailableException ex)
        {
            LogUtility.Warn($"Bonus receipt {receipt.Index} ({receipt.Item.ItemName}) cannot be given: {ex.Message}");
            return BonusRewardPayload.Unavailable(ex.Message).ToJson();
        }
        catch (Exception ex)
        {
            LogUtility.Error($"Assigning bonus receipt {receipt.Index} ({receipt.Item.ItemName}) failed: {ex}");
            return BonusRewardPayload.Unavailable(
                "Something went wrong while choosing this bonus. Please report it with your log file.").ToJson();
        }
    }

    private static string Assign(IndexedItemInfo receipt, Player player, out string category, out int ordinal)
    {
        if (!Categories.TryGetValue(receipt.Item.GetUniversalItemId(), out string? known))
            throw new BonusUnavailableException($"This version of the mod does not know {receipt.Item.ItemName}.");
        category = known;
        if (!ApPlayerContextResolver.TryGetRewardSettings(player, out var settings))
            throw new BonusUnavailableException("This slot's Bonus Items settings could not be read.");
        // The Nth copy of a category unlocks the Nth YAML entry of that category.
        ordinal = ArchipelagoClient.Progress.AllReceivedItems.Count(other =>
            other.Index < receipt.Index && other.Item.ItemId == receipt.Item.ItemId);
        var definitions = settings.BonusItemsFor(category);
        if (ordinal >= definitions.Count)
            throw new BonusUnavailableException(
                $"This is {receipt.Item.ItemName} number {ordinal + 1}, but this slot's YAML lists only "
                + $"{definitions.Count} {category} {(definitions.Count == 1 ? "entry" : "entries")}.");

        BonusItemDefinition definition = definitions[ordinal];
        return category switch
        {
            BonusItemDefinition.WaxRelicCategory => AssignRelic(definition, player, ordinal, category, isWax: true),
            BonusItemDefinition.RelicCategory => AssignRelic(definition, player, ordinal, category, isWax: false),
            BonusItemDefinition.EnchantmentCategory => AssignEnchantment(definition, player, ordinal).ToJson(),
            BonusItemDefinition.EnchantedCardsCategory => AssignEnchantedCards(definition, player, ordinal).ToJson(),
            BonusItemDefinition.MaxHpCategory => AssignMaxHp(definition).ToJson(),
            BonusItemDefinition.CardsCategory => AssignCards(definition, player, ordinal).ToJson(),
            _ => throw new BonusUnavailableException($"This version of the mod does not know {receipt.Item.ItemName}."),
        };
    }

    /// <summary>A bonus that cannot be given. The message is shown to the player as it is.</summary>
    private sealed class BonusUnavailableException(string message) : Exception(message);

    private static string Pools(BonusItemDefinition definition) => string.Join(", ", definition.Pools);

    /// <summary>
    /// A named relic is always given if it can be set up for this player, even where the game would
    /// not offer it (late in Act 3, or in Blitz): the player asked for that relic. From Pools, relics
    /// the run allows come first, and the others are only used when no allowed one is left.
    /// </summary>
    private static string AssignRelic(
        BonusItemDefinition definition, Player player, int ordinal, string category, bool isWax)
    {
        string SelectionKey(string id) => BonusRewardSelectionKey.Create(
            player.RunState.Rng.StringSeed, ordinal, id, PlayerSlotIndex(player), category);

        IEnumerable<RelicModel> candidates;
        if (definition.HasExplicitValue)
        {
            RelicModel named = BonusRelicResolver.FindRelicByJsonId(definition.Value)
                ?? throw new BonusUnavailableException(
                    $"There is no relic called '{definition.Value}'. Check the spelling in the YAML, "
                    + "or whether the mod that adds it is installed.");
            if (isWax && BonusRelicResolver.HasPickupEffect(named))
                throw new BonusUnavailableException(
                    $"{named.Title.GetFormattedText()} has an upon-pickup effect, so it can't be a wax relic.");
            candidates = [named];
        }
        else
        {
            candidates = BonusRelicResolver.BuildPoolCandidates(definition.Pools, rejectPickupEffectRelics: isWax)
                .Where(relic => relic.Pool == player.Character.RelicPool
                    || !ModelDb.CharacterRelicPools.Contains(relic.Pool))
                .OrderBy(relic => !relic.IsAllowed(player.RunState))
                .ThenBy(relic => SelectionKey(relic.Id.ToString()), StringComparer.Ordinal);
        }

        // The first candidate that can be set up for this player.
        string? setupFailure = null;
        foreach (RelicModel candidate in candidates)
        {
            RelicModel mutable = candidate.ToMutable();
            if (!BonusRelicResolver.TrySetUpForPlayer(mutable, player, SelectionKey, out string failure))
            {
                setupFailure ??= failure;
                continue;
            }
            mutable.IsWax = isWax;
            return JsonSerializer.Serialize(mutable.ToSerializable(), SerializationUtility.CombinedOptions);
        }

        if (definition.HasExplicitValue && setupFailure != null)
            throw new BonusUnavailableException(setupFailure);
        throw new BonusUnavailableException(
            $"No relic from the pools {Pools(definition)} can be given to {player.Character.Title.GetFormattedText()}.");
    }

    /// <summary>
    /// Picks the enchantment once. From Pools, it skips any that no card in the deck can take right
    /// now, so a Sharp is not handed to a deck without Attacks.
    /// </summary>
    private static BonusRewardPayload AssignEnchantment(BonusItemDefinition definition, Player player, int ordinal)
    {
        IReadOnlyList<BonusEnchantment> candidates = EnchantmentCandidates(definition);
        BonusEnchantment? chosen = candidates
            .OrderBy(entry => !player.Deck.Cards.Any(entry.Canonical().CanEnchant))
            .ThenBy(entry => BonusRewardSelectionKey.Create(
                player.RunState.Rng.StringSeed, ordinal, entry.Name, PlayerSlotIndex(player),
                BonusItemDefinition.EnchantmentCategory), StringComparer.Ordinal)
            .First();
        return new BonusRewardPayload
        {
            Category = BonusItemDefinition.EnchantmentCategory,
            Enchantment = chosen.Name,
            Amount = chosen.Amount,
        };
    }

    /// <summary>The enchantments an entry can give here; never empty.</summary>
    private static IReadOnlyList<BonusEnchantment> EnchantmentCandidates(BonusItemDefinition definition)
    {
        IReadOnlyList<BonusEnchantment> candidates = BonusEnchantmentCatalog.Candidates(definition);
        if (candidates.Count > 0)
            return candidates;
        throw new BonusUnavailableException(definition.HasExplicitValue
            ? $"There is no bonus enchantment called '{definition.Value}'. Check the spelling in the YAML."
            : MultiplayerSupport.IsMultiplayerScope
                ? $"No enchantment from the pools {Pools(definition)} can be given in multiplayer."
                : $"No enchantment from the pools {Pools(definition)} can be given.");
    }

    /// <summary>
    /// Rolls three cards from the character's pool and enchants each with a different enchantment
    /// from the entry where it can. With a named Value, only cards that can take it are offered.
    /// </summary>
    private static BonusRewardPayload AssignEnchantedCards(BonusItemDefinition definition, Player player, int ordinal)
    {
        IReadOnlyList<BonusEnchantment> candidates = EnchantmentCandidates(definition);

        Rng rng = CreateRng(player, ordinal, BonusItemDefinition.EnchantedCardsCategory);
        Func<CardModel, bool>? filter = candidates.Count == 1 ? candidates[0].Canonical().CanEnchant : null;
        // The game throws when it runs out of cards for a reward, so ask for no more than exist. A
        // small modded card pool can have fewer than three cards that take a named enchantment.
        int available = player.Character.CardPool
            .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
            .Count(card => card.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare
                && (filter == null || filter(card)));
        if (available == 0)
            throw new BonusUnavailableException(
                $"No {player.Character.Title.GetFormattedText()} card can take "
                + $"{candidates[0].Canonical().Title.GetFormattedText()}.");
        CardCreationOptions options = new CardCreationOptions(
                [player.Character.CardPool], CardCreationSource.Other, CardRarityOddsType.RegularEncounter, filter)
            .WithFlags(CardCreationFlags.IsCardReward)
            .WithRngOverride(rng);
        List<CardModel> cards = CardFactory.CreateForReward(player, Math.Min(EnchantedCardCount, available), options)
            .Select(result => result.Card)
            .ToList();

        var used = new HashSet<string>();
        foreach (CardModel card in cards)
        {
            List<BonusEnchantment> fitting = candidates.Where(entry => entry.Canonical().CanEnchant(card)).ToList();
            List<BonusEnchantment> fresh = fitting.Where(entry => !used.Contains(entry.Name)).ToList();
            List<BonusEnchantment> pool = fresh.Count > 0 ? fresh : fitting;
            if (pool.Count == 0)
                continue;
            BonusEnchantment chosen = pool[rng.NextInt(pool.Count)];
            used.Add(chosen.Name);
            CardCmd.Enchant(chosen.Canonical().ToMutable(), card, chosen.Amount);
        }

        return new BonusRewardPayload
        {
            Category = BonusItemDefinition.EnchantedCardsCategory,
            Cards = SerializeAndRelease(cards, player),
        };
    }

    /// <summary>Rolls the cards of a CARDS bonus from its pools, or offers the one card it names.</summary>
    private static BonusRewardPayload AssignCards(BonusItemDefinition definition, Player player, int ordinal)
    {
        Rng rng = CreateRng(player, ordinal, BonusItemDefinition.CardsCategory);
        List<CardModel> cards = BonusCardPools.Roll(definition, player, rng);
        if (cards.Count == 0)
            throw new BonusUnavailableException(definition.HasExplicitValue
                ? $"There is no card called '{definition.Value}' that bonus items can give. Check the spelling in the YAML."
                : $"No card could be found for the pools {Pools(definition)}.");
        return new BonusRewardPayload
        {
            Category = BonusItemDefinition.CardsCategory,
            Cards = SerializeAndRelease(cards, player),
            Label = BonusCardPools.Label(definition),
        };
    }

    private static List<string> SerializeAndRelease(List<CardModel> cards, Player player)
    {
        List<string> serialized = cards
            .Select(card => JsonSerializer.Serialize(card.ToSerializable(), SerializationUtility.CombinedOptions))
            .ToList();
        // The reward loads its own copies from this payload, as multiplayer replicas do, so these
        // generated originals must not stay registered in the run.
        if (player.RunState is RunState runState)
        {
            foreach (CardModel card in cards)
                runState.RemoveCard(card);
        }
        return serialized;
    }

    private static BonusRewardPayload AssignMaxHp(BonusItemDefinition definition)
    {
        if (!int.TryParse(definition.Value, out int amount) || amount <= 0)
            throw new BonusUnavailableException(
                $"A MAX_HP bonus needs a positive number, and this one has '{definition.Value}'.");
        return new BonusRewardPayload
        {
            Category = BonusItemDefinition.MaxHpCategory,
            Amount = amount,
        };
    }

    private static int? PlayerSlotIndex(Player player) =>
        MultiplayerSupport.IsRealMultiplayerRun ? player.RunState.GetPlayerSlotIndex(player) : null;

    private static Rng CreateRng(Player player, int ordinal, string category)
    {
        string material = BonusRewardSelectionKey.Create(
            player.RunState.Rng.StringSeed, ordinal, "rng", PlayerSlotIndex(player), category);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        // The main build takes a 32-bit seed and the beta build a wider one; both accept this.
        return new Rng(BinaryPrimitives.ReadUInt32LittleEndian(digest));
    }
}
