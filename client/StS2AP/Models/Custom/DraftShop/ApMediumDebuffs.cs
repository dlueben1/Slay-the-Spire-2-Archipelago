using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using StS2AP.Utils;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftShrinkingRests : ApDraftDebuff
{
    private const decimal HealShareCutPerAct = 0.05m;

    protected override string ArtName => "matryoshka";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override Type RunModifierType => typeof(ApShrinkingRests);

    public override decimal ModifyRestSiteHealAmount(Creature creature, decimal amount) =>
        creature == Owner.Creature
            ? Math.Max(0m, amount - creature.MaxHp * HealShareCutPerAct * Owner.RunState.CurrentActIndex)
            : amount;
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftMountingCurses : ApDraftDebuff
{
    protected override string ArtName => "lost_soul";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override Type RunModifierType => typeof(ApMountingCurses);

    public override Task AfterActEntered() =>
        Owner.RunState.CurrentActIndex == 0
            ? Task.CompletedTask
            : DraftShop.AddRandomCurseToDeck(
                Owner,
                new Rng(Owner.RunState.Rng.Seed, $"ap_draft_mounting_curses_{Owner.RunState.CurrentActIndex}"),
                this);
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftRisingStrength : ApDraftDebuff
{
    protected override string ArtName => "battle_horn";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override Type RunModifierType => typeof(ApRisingStrength);

    // Starting enemies join before the creature-added hook runs (see ApRisingStrength).
    public override async Task AfterRoomEntered(AbstractRoom room)
    {
        int strength = ByAct(0, 1, 2);
        if (room is not CombatRoom combat || room.RoomType is not (RoomType.Elite or RoomType.Boss) || strength == 0)
            return;
        Flash();
        foreach (Creature enemy in combat.CombatState.Enemies.ToList())
            await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), enemy, strength, null, null);
    }

    public override Task AfterCreatureAddedToCombat(Creature creature)
    {
        int strength = ByAct(0, 1, 2);
        return creature.Side != CombatSide.Player
            && strength > 0
            && creature.CombatState?.Encounter is { RoomType: RoomType.Elite or RoomType.Boss }
                ? PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), creature, strength, null, null)
                : Task.CompletedTask;
    }
}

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

    public override bool ShowCounter => !IsCanonical && CombatManager.Instance.IsInProgress;

    public override int DisplayAmount => CountThisTurn;

    // Auto-plays and intermediate hits of multi-play cards do not increment the counter.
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

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftGrip : ApDraftTurnCounterDebuff
{
    protected override string ArtName => "thread_and_needle";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (!CountsAsPlayed(cardPlay))
            return;
        CountThisTurn++;
        if (CountThisTurn < ByAct(6, 5, 4))
            return;
        CountThisTurn = 0;
        Flash();
        await PlayerCmd.LoseEnergy(1m, Owner);
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftOverexertion : ApDraftTurnCounterDebuff
{
    private const int FreeCardsPerTurn = 6;

    protected override string ArtName => "undulating_mass";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (!CountsAsPlayed(cardPlay))
            return;
        CountThisTurn++;
        if (CountThisTurn <= FreeCardsPerTurn)
            return;
        Flash();
        await CreatureCmd.Damage(
            choiceContext,
            Owner.Creature,
            1m,
            ValueProp.Unblockable | ValueProp.Unpowered,
            null,
            null,
            null);
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftRattled : ApDraftDebuff
{
    private bool _hitThisCombat;
    private bool _appliesNextTurn;

    protected override string ArtName => "singing_bowl";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    public override Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        if (_hitThisCombat
            || target != Owner.Creature
            || result.UnblockedDamage <= 0
            || dealer == null
            || dealer.Side == CombatSide.Player
            || !props.IsPoweredAttack())
        {
            return Task.CompletedTask;
        }
        AssertMutable();
        _hitThisCombat = true;
        _appliesNextTurn = true;
        Flash();
        return Task.CompletedTask;
    }

    // NoDrawPower expires at end of turn, so wait until the affected turn has started to apply it.
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner || !_appliesNextTurn)
            return;
        _appliesNextTurn = false;
        Flash();
        await PowerCmd.Apply<NoDrawPower>(choiceContext, Owner.Creature, 1m, null, null);
    }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        AssertMutable();
        _hitThisCombat = false;
        _appliesNextTurn = false;
        return Task.CompletedTask;
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftSlimPickings : ApDraftDebuff
{
    protected override string ArtName => "bug_buddy";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    // Rewards rebuilt from specific cards (such as save reloads or events) re-run this hook with
    // NoCardModelModifications; skip those so a reward never loses two cards.
    public override bool TryModifyCardRewardOptions(
        Player player, List<CardCreationResult> cardRewardOptions, CardCreationOptions creationOptions)
    {
        if (player != Owner
            || cardRewardOptions.Count < 2
            || !creationOptions.Flags.HasFlag(CardCreationFlags.IsCardReward)
            || creationOptions.Flags.HasFlag(CardCreationFlags.NoCardModelModifications))
        {
            return false;
        }
        cardRewardOptions.RemoveAt(cardRewardOptions.Count - 1);
        return true;
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftMessyShuffle : ApDraftDebuff
{
    protected override string ArtName => "inaccurate_ephemeris";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    public override async Task AfterShuffle(PlayerChoiceContext choiceContext, Player shuffler)
    {
        if (shuffler != Owner)
            return;
        Flash();
        await CardPileCmd.AddToCombatAndPreview<Dazed>(
            Owner.Creature, PileType.Draw, ByAct(1, 1, 2), null, CardPilePosition.Random);
    }
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftOffBalance : ApDraftDebuff
{
    protected override string ArtName => "toric_satisfaction";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    public override async Task BeforeHandDraw(Player player, PlayerChoiceContext choiceContext, ICombatState combatState)
    {
        if (!IsFirstTurnOf(player))
            return;
        Flash();
        int turns = ByAct(1, 1, 2);
        await PowerCmd.Apply<WeakPower>(choiceContext, Owner.Creature, turns, null, null);
        await PowerCmd.Apply<FrailPower>(choiceContext, Owner.Creature, turns, null, null);
    }
}
