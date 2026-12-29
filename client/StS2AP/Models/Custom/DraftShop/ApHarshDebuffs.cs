using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Rooms;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

/// <summary>
/// Cards from the player's deck cost at least 1 Energy. X-cost cards and cards created during
/// combat keep their cost.
/// </summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFullPrice : ApDraftDebuff
{
    protected override string ArtName => "runic_cube";
    public override DraftDebuffTier Tier => DraftDebuffTier.Harsh;

    // Late, so it has the last word over ordinary discounts. Relics act in the order they were
    // obtained, so the shop hands this over before a boon that makes a card free.
    public override bool TryModifyEnergyCostInCombatLate(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (card.Owner != Owner || card.DeckVersion == null || card.EnergyCost.CostsX || originalCost >= 1m)
            return false;
        modifiedCost = 1m;
        return true;
    }
}

/// <summary>
/// Cards drawn and Energy gained by playing cards arrive at the start of the next turn instead.
/// The turn's own hand and Energy are unaffected. The draws are caught in
/// <c>Patches_DraftShopDelayedDraws</c>, because the game's draw hook does not say how many cards
/// are being drawn.
/// </summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftDelayedGratification : ApDraftDebuff
{
    private decimal _energyToDelay;

    protected override string ArtName => "paels_blob";
    public override DraftDebuffTier Tier => DraftDebuffTier.Harsh;

    // Only the part of the turn where the player acts. Effects at the start of a turn, including
    // the delayed ones arriving, come through as normal.
    public bool Delays(Player player) =>
        player == Owner && player.PlayerCombatState?.Phase == PlayerTurnPhase.Play;

    public override decimal ModifyEnergyGain(Player player, decimal amount)
    {
        if (!Delays(player) || amount <= 0m)
            return amount;
        AssertMutable();
        _energyToDelay += amount;
        return 0m;
    }

    public override async Task AfterModifyingEnergyGain()
    {
        decimal amount = _energyToDelay;
        _energyToDelay = 0m;
        if (amount <= 0m)
            return;
        Flash();
        await PowerCmd.Apply<EnergyNextTurnPower>(
            new ThrowingPlayerChoiceContext(), Owner.Creature, amount, Owner.Creature, null);
    }

    public async Task<IEnumerable<CardModel>> DelayDraw(PlayerChoiceContext choiceContext, decimal count)
    {
        Flash();
        await PowerCmd.Apply<DrawCardsNextTurnPower>(
            choiceContext, Owner.Creature, Math.Ceiling(count), Owner.Creature, null);
        return Array.Empty<CardModel>();
    }

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        AssertMutable();
        _energyToDelay = 0m;
        return Task.CompletedTask;
    }
}
