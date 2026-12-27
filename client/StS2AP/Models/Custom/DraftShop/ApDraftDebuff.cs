using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;

namespace StS2AP.Models;

/// <summary>How much a draft debuff hurts, which decides what it pays for in the draft shop.</summary>
public enum DraftDebuffTier
{
    /// <summary>A single curse, always one of the prices of a strong boon and never sold for tokens.</summary>
    Curse,

    /// <summary>About as bad as a curse. The price of a strong boon, or taken for tokens.</summary>
    Mild,

    /// <summary>The price of the top boon, or taken for more tokens. Pays extra when it buys a strong boon.</summary>
    Medium,

    /// <summary>A way to pay for the top boon that also pays a lot of tokens.</summary>
    Harsh,
}

/// <summary>
/// A drawback the player accepts in the draft shop, or starts every run with through the Run
/// Modifiers option. It lasts for the rest of the run.
/// </summary>
public abstract class ApDraftDebuff : ApDraftRelic
{
    public sealed override Color IconTint => IApTintedRelic.DebuffTint;

    public abstract DraftDebuffTier Tier { get; }

    /// <summary>
    /// The Run Modifiers name whose effect this copies, for the debuffs that option gives as a
    /// modifier instead of as this relic. The shop does not offer a debuff the player already has.
    /// </summary>
    public virtual string? RunModifierName => null;

    /// <summary>Adds a random curse to the deck, the same one each time for the same run and name.</summary>
    protected async Task GainRandomCurse(string rngName)
    {
        IEnumerable<CardModel> curses = ModelDb.CardPool<CurseCardPool>()
            .GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
            .Where(card => card.CanBeGeneratedByModifiers);
        var rng = new Rng(Owner.RunState.Rng.Seed, rngName);
        if (rng.NextItem(curses) is not { } curse)
            return;
        Flash();
        CardCmd.PreviewCardPileAdd(
            await CardPileCmd.Add(Owner.RunState.CreateCard(curse, Owner), PileType.Deck));
    }
}

/// <summary>A draft debuff that counts the cards played in each of its owner's turns.</summary>
public abstract class ApDraftTurnCounterDebuff : ApDraftDebuff
{
    private int _countThisTurn;

    protected int CountThisTurn
    {
        get => _countThisTurn;
        set
        {
            AssertMutable();
            _countThisTurn = value;
            InvokeDisplayAmountChanged();
        }
    }

    public override bool ShowCounter => IsCounting;

    public override int DisplayAmount => CountThisTurn;

    /// <summary>
    /// Whether this is the owner finishing a card they played themselves. Cards played for them do
    /// not count, and neither do the repeats of a card that plays more than once.
    /// </summary>
    protected bool CountsAsPlayed(CardPlay cardPlay) =>
        CombatManager.Instance.IsInProgress
        && !cardPlay.IsAutoPlay
        && cardPlay.IsLastInSeries
        && cardPlay.Card.Owner == Owner;

    public override Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (participants.Contains(Owner.Creature))
            CountThisTurn = 0;
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        CountThisTurn = 0;
        return Task.CompletedTask;
    }
}
