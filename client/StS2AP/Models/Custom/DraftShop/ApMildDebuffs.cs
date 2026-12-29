using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using StS2AP.Utils;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftCursedDeal : ApDraftDebuff
{
    protected override string ArtName => "cursed_pearl";
    public override DraftDebuffTier Tier => DraftDebuffTier.Curse;

    public override Task AfterObtained() =>
        DraftShop.AddRandomCurseToDeck(Owner, new Rng(Owner.RunState.Rng.Seed, "ap_draft_cursed_deal"), this);
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftSlowStart : ApDraftDebuff
{
    protected override string ArtName => "oversized_watch";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;
    public override Type RunModifierType => typeof(ApSlowStart);

    public override decimal ModifyHandDraw(Player player, decimal count) =>
        IsFirstTurnOf(player) ? Math.Max(0m, count - 1) : count;
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFrailStart : ApDraftDebuff
{
    private const decimal MaxHpShareLost = 0.10m;

    protected override string ArtName => "medicinal_pouch";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;
    public override Type RunModifierType => typeof(ApFrailStart);

    public override Task AfterObtained() =>
        GameApiCompat.LoseMaxHp(Owner.Creature, Math.Ceiling(Owner.Creature.MaxHp * MaxHpShareLost));
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftLitteredDeck : ApDraftDebuff
{
    protected override string ArtName => "collectors_deckbox";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;

    public override async Task BeforeHandDraw(Player player, PlayerChoiceContext choiceContext, ICombatState combatState)
    {
        if (!IsFirstTurnOf(player))
            return;
        Flash();
        await CardPileCmd.AddToCombatAndPreview<Dazed>(Owner.Creature, PileType.Discard, ByAct(1, 2, 3), null);
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftHunger : ApDraftDebuff
{
    private int _cardsEaten;

    protected override string ArtName => "nectar_tea";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;

    private int CardsEaten
    {
        get => _cardsEaten;
        set
        {
            AssertMutable();
            _cardsEaten = value;
            InvokeDisplayAmountChanged();
        }
    }

    private int CardsLeft => Math.Max(0, ByAct(1, 1, 2) - CardsEaten);

    public override bool ShowCounter => !IsCanonical && CombatManager.Instance.IsInProgress && CardsLeft > 0;

    public override int DisplayAmount => IsCanonical ? 0 : CardsLeft;

    // The game settles destination before card effects run; leave transient cards (PileType.None) alone.
    public override CardLocation ModifyCardPlayResultLocation(
        CardModel card, bool isAutoPlay, ResourceInfo resources, CardLocation cardLocation)
    {
        if (card.Owner == Owner && card.Type != CardType.Power && CardsLeft > 0 && cardLocation.pileType != PileType.None)
            cardLocation.pileType = PileType.Exhaust;
        return cardLocation;
    }

    // Increment before the card resolves so nested plays triggered by it are not also exhausted.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        if (cardPlay.IsFirstInSeries && cardPlay.Card.Owner == Owner && cardPlay.Card.Type != CardType.Power && CardsLeft > 0)
        {
            Flash();
            CardsEaten++;
        }
        return Task.CompletedTask;
    }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        CardsEaten = 0;
        return Task.CompletedTask;
    }
}
