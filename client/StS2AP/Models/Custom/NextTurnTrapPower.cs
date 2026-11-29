using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using STS2RitsuLib.Interop.AutoRegistration;
using STS2RitsuLib.Scaffolding.Content;

namespace StS2AP.Models;

/// <summary>
/// Gives a one-turn native trap debuff one more turn. The native power removes itself at the end of
/// the turn it lands, so this applies it again at the start of the next player turn. Each stack is
/// one more turn. Timing follows <see cref="VakuuTrapPower"/>, which already runs on every peer.
/// </summary>
public abstract class NextTurnTrapPower<TNative> : ModPowerTemplate where TNative : PowerModel
{
    private int _activationTurn;
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override PowerAssetProfile AssetProfile { get; } = new(
        IconPath: "res://images/cards/trap.png",
        BigIconPath: "res://images/cards/trap.png");

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        _activationTurn = (Owner.Player?.PlayerCombatState?.TurnNumber ?? 1) + 1;
        return Task.CompletedTask;
    }

    public override async Task AfterAutoPrePlayPhaseEnteredLate(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner.Player || player.PlayerCombatState is not { } playerCombat
            || playerCombat.TurnNumber < _activationTurn)
            return;

        Flash();
        _activationTurn = playerCombat.TurnNumber + 1;
        await PowerCmd.Decrement(this);
        await PowerCmd.Apply<TNative>(choiceContext, player.Creature, 1, null, null);
    }
}

/// <summary>No Draw Trap's second turn.</summary>
[RegisterPower]
public sealed class NoDrawTrapPower : NextTurnTrapPower<NoDrawPower>;

/// <summary>Tangled Trap's second turn.</summary>
[RegisterPower]
public sealed class TangledTrapPower : NextTurnTrapPower<TangledPower>;
