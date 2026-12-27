using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Rooms;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

/// <summary>
/// A lasting boon sold by the draft shop. Boons that happen once, such as a card removal, have no
/// relic. Wayfinder and Second Wind are sold as the relics the Boons option already uses.
/// </summary>
public abstract class ApDraftBoon : ApDraftRelic
{
    // No other relic uses this art, so it needs no tint to tell it apart. Red is left to the debuffs.
    public sealed override Color IconTint => Colors.White;
}

/// <summary>The Relic Choice boon as a relic. <see cref="ApRelicChoice.AppliesTo"/> looks for it.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftRelicChoice : ApDraftBoon
{
    protected override string ArtName => "ostys_devotion";
}

/// <summary>The Endless Upgrades boon as a relic. <see cref="ApEndlessUpgrades.AppliesTo"/> looks for it.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftEndlessUpgrades : ApDraftBoon
{
    protected override string ArtName => "bagh_nakh";
}

/// <summary>
/// Campfire Smith works one act earlier for this run, for slots whose Smiths are items. Counted as
/// one more Progressive Smith by <see cref="ApRestSiteModel"/>.
/// </summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftBorrowedAnvil : ApDraftBoon
{
    protected override string ArtName => "stone_ring";
}

/// <summary>One more Energy each turn.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftWellspring : ApDraftBoon
{
    protected override string ArtName => "tezcataras_candle";

    public override decimal ModifyMaxEnergy(Player player, decimal amount) =>
        player == Owner ? amount + 1m : amount;
}

/// <summary>One more card at the start of each turn.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftOpenHand : ApDraftBoon
{
    protected override string ArtName => "bird_faced_urn";

    public override decimal ModifyHandDraw(Player player, decimal count) =>
        player == Owner ? count + 1m : count;
}

/// <summary>The first card played each turn is free. Follows the game's own Brilliant Scarf.</summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFirstOnTheHouse : ApDraftBoon
{
    private bool _usedThisTurn;

    protected override string ArtName => "paper_lotus";

    private bool UsedThisTurn
    {
        get => _usedThisTurn;
        set
        {
            AssertMutable();
            _usedThisTurn = value;
            Status = !value && CombatManager.Instance.IsInProgress ? RelicStatus.Active : RelicStatus.Normal;
        }
    }

    public override bool TryModifyEnergyCostInCombatLate(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = IsFree(card) ? 0m : originalCost;
        return modifiedCost != originalCost;
    }

    public override bool TryModifyStarCost(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = IsFree(card) ? 0m : originalCost;
        return modifiedCost != originalCost;
    }

    public override Task BeforeSideTurnStart(
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (participants.Contains(Owner.Creature))
            UsedThisTurn = false;
        return Task.CompletedTask;
    }

    // A card played for the player does not use it up.
    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (CombatManager.Instance.IsInProgress && !cardPlay.IsAutoPlay && cardPlay.Card.Owner == Owner)
            UsedThisTurn = true;
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        UsedThisTurn = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    private bool IsFree(CardModel card) =>
        CombatManager.Instance.IsInProgress
        && !UsedThisTurn
        && card.Owner == Owner
        && card.Pile?.Type is PileType.Hand or PileType.Play;
}
