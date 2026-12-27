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
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

/// <summary>Resting heals 30%, 25% and 20% of max HP by act, as the Shrinking Rests run modifier does.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftShrinkingRests : ApDraftDebuff
{
    private const decimal HealShareCutPerAct = 0.05m;

    protected override string ArtName => "matryoshka";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override string RunModifierName => "ShrinkingRests";

    public override decimal ModifyRestSiteHealAmount(Creature creature, decimal amount) =>
        creature == Owner.Creature
            ? Math.Max(0m, amount - creature.MaxHp * HealShareCutPerAct * Owner.RunState.CurrentActIndex)
            : amount;
}

/// <summary>A random curse at the start of Act 2 and of Act 3, as the Mounting Curses run modifier gives.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftMountingCurses : ApDraftDebuff
{
    protected override string ArtName => "lost_soul";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override string RunModifierName => "MountingCurses";

    public override Task AfterActEntered() =>
        Owner.RunState.CurrentActIndex == 0
            ? Task.CompletedTask
            : GainRandomCurse($"ap_draft_mounting_curses_{Owner.RunState.CurrentActIndex}");
}

/// <summary>Elites and bosses start with 1 Strength in Act 2 and 2 in Act 3, as the Rising Strength run modifier gives.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftRisingStrength : ApDraftDebuff
{
    protected override string ArtName => "battle_horn";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;
    public override string RunModifierName => "RisingStrength";

    // Enemies placed by the encounter join without the creature-added hook (see ApRisingStrength).
    public override async Task AfterRoomEntered(AbstractRoom room)
    {
        if (room is not CombatRoom combat || !IsEliteOrBoss(room.RoomType) || Strength == 0)
            return;
        Flash();
        foreach (Creature enemy in combat.CombatState.Enemies.ToList())
            await AddStrength(enemy);
    }

    public override Task AfterCreatureAddedToCombat(Creature creature) =>
        creature.Side != CombatSide.Player
            && Strength > 0
            && creature.CombatState?.Encounter is { } encounter
            && IsEliteOrBoss(encounter.RoomType)
                ? AddStrength(creature)
                : Task.CompletedTask;

    private int Strength => ByAct(0, 1, 2);

    private Task AddStrength(Creature enemy) =>
        PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), enemy, Strength, null, null);

    private static bool IsEliteOrBoss(RoomType roomType) => roomType is RoomType.Elite or RoomType.Boss;
}

/// <summary>Every 6, 5 or 4 cards played in a turn, by act, lose 1 Energy.</summary>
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

/// <summary>Each card played after the sixth in a turn costs 1 HP.</summary>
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

/// <summary>
/// The first time an attack costs the player HP each combat, they cannot draw extra cards on their
/// next turn. The cards drawn at the start of the turn are unaffected.
/// </summary>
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

    // No Draw ends with the turn, so it is applied once the turn it is meant for has begun.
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

/// <summary>Card rewards show one fewer card.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftSlimPickings : ApDraftDebuff
{
    protected override string ArtName => "bug_buddy";
    public override DraftDebuffTier Tier => DraftDebuffTier.Medium;

    // A reward built around specific cards, such as one restored from a save or offered by an
    // event, runs this hook again when it is shown. It carries NoCardModelModifications, which
    // tells the two apart, so no reward loses two cards.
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

/// <summary>Every shuffle adds Dazed to the draw pile: one, or two from Act 3.</summary>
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

/// <summary>Start each combat with 1 Weak and Frail, or 2 from Act 3.</summary>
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
