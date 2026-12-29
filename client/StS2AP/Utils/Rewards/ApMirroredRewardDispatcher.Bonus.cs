using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace StS2AP.Utils;

/// <summary>
/// Native reward rows for bonus items. Relic bonuses (wax or not) are ordinary relic rewards; the
/// other kinds arrive as a <see cref="BonusRewardPayload"/> and get their own reward here.
/// </summary>
public static partial class ApMirroredRewardDispatcher
{
    // Loaded once per receipt, so reopening the menu offers the same card objects.
    private static readonly Dictionary<(ulong OwnerNetId, int ItemIndex), ApBonusCardReward> BonusCardRewards = new();

    private static Reward BuildBonusReward(RewardOrigin origin, string model, Player owner)
    {
        BonusRewardPayload? payload = BonusRewardPayload.TryParse(model);
        if (payload == null)
            return new ApNativeRelicReward(DeserializeRelic(model), owner, origin, ApMirroredRewardKind.Bonus);

        switch (payload.Category)
        {
            case BonusItemDefinition.MaxHpCategory:
                return new ApBonusMaxHpReward(payload.Amount, owner, origin);
            case BonusItemDefinition.EnchantmentCategory:
            {
                BonusEnchantment enchantment = BonusEnchantmentCatalog.FindByName(payload.Enchantment ?? "")
                    ?? throw new InvalidOperationException(
                        $"AP bonus {origin.ReceiptIdentity} names unknown enchantment '{payload.Enchantment}'.");
                return new ApBonusEnchantReward(enchantment, payload.Amount, owner, origin);
            }
            case BonusItemDefinition.EnchantedCardsCategory:
                return BuildBonusCardReward(payload, owner, origin, "Choose an enchanted card");
            case BonusItemDefinition.CardsCategory:
                return BuildBonusCardReward(payload, owner, origin,
                    string.IsNullOrEmpty(payload.Label) ? "Choose a card" : $"Choose a card: {payload.Label}");
            case BonusRewardPayload.UnavailableCategory:
                return new ApUnavailableBonusReward(payload.Reason ?? "", owner, origin);
            default:
                return new ApUnavailableReward(
                    $"This version of the mod does not know the bonus '{payload.Category}'.", owner, origin);
        }
    }

    private static ApBonusCardReward BuildBonusCardReward(
        BonusRewardPayload payload, Player owner, RewardOrigin origin, string description)
    {
        if (!BonusCardRewards.TryGetValue((owner.NetId, origin.ReceivedItemIndex), out ApBonusCardReward? reward))
        {
            reward = new ApBonusCardReward(LoadCards(payload.Cards ?? [], owner), owner, origin, description);
            BonusCardRewards[(owner.NetId, origin.ReceivedItemIndex)] = reward;
        }
        return reward;
    }

    /// <summary>
    /// A bonus that cannot be given. The row says so in red and its tooltip gives the reason.
    /// Clicking it shows the reason again and takes the row away for this run, so it does not sit
    /// in the menu forever.
    /// </summary>
    private sealed class ApUnavailableBonusReward : ApCustomRow
    {
        private const string TooltipTitleKey = "AP_UNAVAILABLE_BONUS_TIP_TITLE";

        private readonly string _reason;

        public override int RewardsSetIndex => 99;

        protected override IEnumerable<IHoverTip> ExtraHoverTips
        {
            get
            {
                TextUtility.RegisterLocString(TooltipTitleKey, "Can't be given", "ap");
                return [new HoverTip(new LocString("ap", TooltipTitleKey), $"{_reason}\n\nClick to remove it for this run.")];
            }
        }

        public ApUnavailableBonusReward(string reason, Player player, RewardOrigin origin)
            : base(player, $"[red]{origin.ItemName} can't be given[/red]", origin)
        {
            _reason = string.IsNullOrWhiteSpace(reason) ? "This bonus cannot be given." : reason;
        }

        public override bool CanClaim(out string reason) =>
            MultiplayerSupport.CanClaimReceivedReward(ApMirroredRewardKind.Bonus, out reason);

        public override Control CreateIcon() => new();

        protected override Task<bool> OnSelect()
        {
            if (LocalContext.IsMe(Player))
            {
                NotificationUtility.ShowRawText($"{_reason} It was removed from the Archipelago menu for this run.",
                    timeout: 6.0);
                CommitDiscreteReward(ItemIndex, ApMirroredRewardKind.Bonus, recordClaim: false);
            }
            return Task.FromResult(true);
        }
    }

    /// <summary>Gain max HP (and as much current HP), like the game's max HP relics.</summary>
    private sealed class ApBonusMaxHpReward(int amount, Player player, RewardOrigin origin)
        : ApCustomRow(player, $"Gain {amount} Max HP", origin)
    {
        public override int RewardsSetIndex => 3;

        public override bool CanClaim(out string reason) =>
            MultiplayerSupport.CanClaimReceivedReward(ApMirroredRewardKind.Bonus, out reason);

        // Strawberry's art: the game's own picture for "more max HP".
        public override Control CreateIcon() => new TextureRect
        {
            Texture = ModelDb.Relic<Strawberry>().Icon,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            AnchorRight = 1,
            AnchorBottom = 1,
        };

        protected override async Task<bool> OnSelect()
        {
            await CreatureCmd.GainMaxHp(Player.Creature, amount);
            if (LocalContext.IsMe(Player))
                CommitDiscreteReward(ItemIndex, ApMirroredRewardKind.Bonus);
            return true;
        }
    }

    /// <summary>Choose a card in the deck to enchant, on the game's own enchant screen.</summary>
    private sealed class ApBonusEnchantReward : ApCustomRow
    {
        private readonly BonusEnchantment _enchantment;
        private readonly int _amount;

        public override int RewardsSetIndex => 6;

        protected override IEnumerable<IHoverTip> ExtraHoverTips
        {
            get
            {
                EnchantmentModel preview = _enchantment.Canonical().ToMutable();
                preview.Amount = _amount;
                preview.RecalculateValues();
                return preview.HoverTips;
            }
        }

        public ApBonusEnchantReward(BonusEnchantment enchantment, int amount, Player player, RewardOrigin origin)
            : base(player, Title(enchantment, amount), origin)
        {
            _enchantment = enchantment;
            _amount = amount;
        }

        private static string Title(BonusEnchantment enchantment, int amount)
        {
            string name = enchantment.Canonical().Title.GetFormattedText();
            return amount > 1 ? $"Enchant a card: {name} {amount}" : $"Enchant a card: {name}";
        }

        public override bool CanClaim(out string reason)
        {
            if (!MultiplayerSupport.CanClaimReceivedReward(ApMirroredRewardKind.Bonus, out reason))
                return false;
            if (Player.Deck.Cards.Any(_enchantment.Canonical().CanEnchant))
                return true;
            reason = $"No card in your deck can take {_enchantment.Canonical().Title.GetFormattedText()} right now.";
            return false;
        }

        public override Control CreateIcon() => new TextureRect
        {
            Texture = _enchantment.Canonical().Icon,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            AnchorRight = 1,
            AnchorBottom = 1,
        };

        protected override async Task<bool> OnSelect()
        {
            EnchantmentModel canonical = _enchantment.Canonical();
            var prefs = new CardSelectorPrefs(CardSelectorPrefs.EnchantSelectionPrompt, 1)
            {
                Cancelable = true,
                RequireManualConfirmation = true,
            };
            CardModel? card = (await CardSelectCmd.FromDeckForEnchantment(Player, canonical, _amount, prefs))
                .FirstOrDefault();
            if (card == null)
                return false;

            CardCmd.Enchant(canonical.ToMutable(), card, _amount);
            CardCmd.Preview(card);
            if (LocalContext.IsMe(Player))
                CommitDiscreteReward(ItemIndex, ApMirroredRewardKind.Bonus);
            return true;
        }
    }

    /// <summary>A card reward whose cards were rolled (and for Enchanted Cards, enchanted) when the bonus was assigned.</summary>
    private sealed class ApBonusCardReward : CardReward, IApNativeReward
    {
        private readonly int _itemIndex;
        private readonly LocString _description;

        public override LocString Description => _description;

        public ApBonusCardReward(IReadOnlyList<CardModel> cards, Player player, RewardOrigin origin, string description)
            : base(cards, CardCreationSource.Other, player,
                new CardCreationOptions([player.Character.CardPool], CardCreationSource.Other,
                    CardRarityOddsType.RegularEncounter))
        {
            _itemIndex = origin.ReceivedItemIndex;
            _description = CreateApDescription(description, origin);
        }

        public bool CanClaim(out string reason) =>
            MultiplayerSupport.CanClaimReceivedReward(ApMirroredRewardKind.Bonus, out reason);

        protected override async Task<bool> OnSelect()
        {
            bool applied = await base.OnSelect();
            if (applied && LocalContext.IsMe(Player))
            {
                CommitDiscreteReward(_itemIndex, ApMirroredRewardKind.Bonus);
                BonusCardRewards.Remove((Player.NetId, _itemIndex));
            }
            return applied;
        }

        public override void OnSkipped() { }
    }
}
