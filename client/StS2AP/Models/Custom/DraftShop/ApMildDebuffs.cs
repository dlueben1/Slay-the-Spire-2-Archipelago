using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Rooms;
using StS2AP.Utils;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

/// <summary>One random curse when taken, which is what the Blitz merchant asks for its best offers.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftCursedDeal : ApDraftDebuff
{
    protected override string ArtName => "cursed_pearl";
    public override DraftDebuffTier Tier => DraftDebuffTier.Curse;

    public override Task AfterObtained() => GainRandomCurse("ap_draft_cursed_deal");
}

/// <summary>Draw one fewer card on the first turn of each combat, as the Slow Start run modifier does.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftSlowStart : ApDraftDebuff
{
    protected override string ArtName => "oversized_watch";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;
    public override string RunModifierName => "SlowStart";

    public override decimal ModifyHandDraw(Player player, decimal count) =>
        IsFirstTurnOf(player) ? Math.Max(0m, count - 1) : count;
}

/// <summary>Lose 10% of max HP (rounded up) when taken, the same share as the Frail Start run modifier.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFrailStart : ApDraftDebuff
{
    private const decimal MaxHpShareLost = 0.10m;

    protected override string ArtName => "medicinal_pouch";
    public override DraftDebuffTier Tier => DraftDebuffTier.Mild;
    public override string RunModifierName => "FrailStart";

    public override Task AfterObtained() =>
        GameApiCompat.LoseMaxHp(Owner.Creature, Math.Ceiling(Owner.Creature.MaxHp * MaxHpShareLost));
}

/// <summary>Start each combat with 1, 2 or 3 Dazed in the discard pile, by act.</summary>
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

/// <summary>The first cards played each combat are Exhausted: one, or two from Act 3. Powers do not count.</summary>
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

    public override bool ShowCounter => IsCounting && CardsLeft > 0;

    public override int DisplayAmount => IsCanonical ? 0 : CardsLeft;

    // The game settles where a card goes before it takes effect. A card with nowhere to go, such as
    // a duplicate that vanishes after play, is left alone.
    public override CardLocation ModifyCardPlayResultLocation(
        CardModel card, bool isAutoPlay, ResourceInfo resources, CardLocation cardLocation)
    {
        if (Eats(card) && CardsLeft > 0 && cardLocation.pileType != PileType.None)
            cardLocation.pileType = PileType.Exhaust;
        return cardLocation;
    }

    // Counted before the card takes effect, so a card it plays in turn does not get eaten as well.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        if (cardPlay.IsFirstInSeries && Eats(cardPlay.Card) && CardsLeft > 0)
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

    private bool Eats(CardModel card) => card.Owner == Owner && card.Type != CardType.Power;
}
