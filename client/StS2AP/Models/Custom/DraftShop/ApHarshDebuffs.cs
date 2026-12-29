using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Rooms;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftFullPrice : ApDraftDebuff
{
    protected override string ArtName => "runic_cube";
    public override DraftDebuffTier Tier => DraftDebuffTier.Harsh;

    // Late so it overrides ordinary discounts. Relics run in obtain order, so the shop grants this
    // debuff before any relic boon that makes a card free.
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
/// Extra draws are intercepted in <c>Patches_DraftShopDelayedDraws</c> because the game's draw hook
/// does not expose the draw count.
/// </summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApDraftDelayedGratification : ApDraftDebuff
{
    private decimal _energyToDelay;

    protected override string ArtName => "paels_blob";
    public override DraftDebuffTier Tier => DraftDebuffTier.Harsh;

    // Restrict to the Play phase so start-of-turn effects (including delayed payouts) resolve normally.
    public bool IsInOwnerPlayPhase(Player player) =>
        player == Owner && player.PlayerCombatState?.Phase == PlayerTurnPhase.Play;

    public override decimal ModifyEnergyGain(Player player, decimal amount)
    {
        if (!IsInOwnerPlayPhase(player) || amount <= 0m)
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
