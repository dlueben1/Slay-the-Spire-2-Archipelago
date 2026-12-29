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

// Checked by ApRelicChoice.AppliesTo.
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftRelicChoice : ApDraftRelic
{
    protected override string ArtName => "ostys_devotion";
}

// Checked by ApEndlessUpgrades.AppliesTo.
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftEndlessUpgrades : ApDraftRelic
{
    protected override string ArtName => "bagh_nakh";
}

// Counted as one extra Progressive Smith for the run by ApRestSiteModel and ProgressiveCampfireTopBarHandler.
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftBorrowedAnvil : ApDraftRelic
{
    protected override string ArtName => "stone_ring";
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftWellspring : ApDraftRelic
{
    protected override string ArtName => "tezcataras_candle";

    public override decimal ModifyMaxEnergy(Player player, decimal amount) =>
        player == Owner ? amount + 1m : amount;
}

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftOpenHand : ApDraftRelic
{
    protected override string ArtName => "bird_faced_urn";

    public override decimal ModifyHandDraw(Player player, decimal count) =>
        player == Owner ? count + 1m : count;
}

// Follows the base game's Brilliant Scarf.
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFirstOnTheHouse : ApDraftRelic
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

    // Auto-played cards do not consume the free play.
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
