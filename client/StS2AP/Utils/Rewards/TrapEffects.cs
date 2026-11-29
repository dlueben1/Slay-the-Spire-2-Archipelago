using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using StS2AP.Models;
using static StS2AP.Data.ItemTable;

namespace StS2AP.Utils;

internal static class TrapEffects
{
    // Option docstrings in options.py and the YAML template comments state these numbers.
    private const int DebuffStacks = 3;
    private const int DazedCount = 4;
    private const int SlothCardLimit = 4;

    public static async Task<bool> Apply(APItem item, Player player, PlayerChoiceContext context)
    {
        Task effect = item switch
        {
            APItem.WeakTrap => ApplyTimed<WeakPower>(player, context),
            APItem.FrailTrap => ApplyTimed<FrailPower>(player, context),
            APItem.VulnerableTrap => ApplyTimed<VulnerablePower>(player, context),
            APItem.NoDrawTrap => ApplyForTwoTurns<NoDrawPower, NoDrawTrapPower>(player, context),
            APItem.TangledTrap => ApplyForTwoTurns<TangledPower, TangledTrapPower>(player, context),
            APItem.VakuuTrap => PowerCmd.Apply<VakuuTrapPower>(context, player.Creature, 1, null, null),
            APItem.ConfusedTrap => PowerCmd.Apply<ConfusedPower>(context, player.Creature, 1, null, null),
            APItem.SlothTrap => ApplySloth(player, context),
            // Run on every peer through the native managed action
            APItem.DazedTrap => CardPileCmd.AddToCombatAndPreview<Dazed>(
                player.Creature, PileType.Draw, DazedCount, null, CardPilePosition.Random),
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };
        await effect;
        return true;
    }

    private static async Task ApplyTimed<T>(Player player, PlayerChoiceContext context) where T : PowerModel
    {
        var existing = player.Creature.GetPower<T>();
        var power = await PowerCmd.Apply<T>(context, player.Creature, DebuffStacks, null, null);
        // These traps arrive on the player's turn, before the next enemy turn. The native
        // default skips that enemy-end tick, which would give a fresh trap an extra turn.
        // Preserve an existing debuff's duration policy when adding a stack to it. This can lead to funny situations
        // but its easier this way
        if (existing == null && power != null)
            power.SkipNextDurationTick = false;
    }

    /// <summary>
    /// Applies a native debuff that lasts the turn it lands, plus one stack of its next-turn
    /// power, which applies the debuff again at the start of the next turn.
    /// </summary>
    private static async Task ApplyForTwoTurns<TNative, TNextTurn>(Player player, PlayerChoiceContext context)
        where TNative : PowerModel
        where TNextTurn : PowerModel
    {
        var power = await PowerCmd.Apply<TNative>(context, player.Creature, 1, null, null);
        // Artifact may block the debuff and return an unattached power; then there is no second turn.
        if (power == null || player.Creature.GetPower<TNative>() != power)
            return;
        await PowerCmd.Apply<TNextTurn>(context, player.Creature, 1, null, null);
    }

    private static async Task ApplySloth(Player player, PlayerChoiceContext context)
    {
        // Keep native stacking: adding to an existing cap can help the player.
        var existing = player.Creature.GetPower<SlothPower>();
        var power = await PowerCmd.Apply<SlothPower>(context, player.Creature, SlothCardLimit, null, null);
        if (existing != null || power == null || player.Creature.GetPower<SlothPower>() != power)
            return; // Preserve an existing counter; Artifact may return an unattached power.

        // Multiplayer receipts may arrive after cards were played. Start the native counter
        // from this turn's history so a late trap does not grant a fresh set of card plays.
        power._cardsPlayedThisTurn = CombatManager.Instance.History.CardPlaysStarted.Count(
            entry => entry.CardPlay.Card.Owner == player && entry.HappenedThisTurn(player.Creature.CombatState));
        power.InvokeDisplayAmountChanged();
    }
}
