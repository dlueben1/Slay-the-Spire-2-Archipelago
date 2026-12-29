using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace StS2AP.Models;

/// <summary>
/// A lasting effect bought in the draft shop, or applied at run start by Run Modifiers. Like every
/// <see cref="ApGameArtRelic"/>, these have no rarity, never enter relic pools or relic-trading
/// events, and stay readable under Hidden Relics (<c>Patches_UnknownRelics</c>).
/// </summary>
public abstract class ApDraftRelic : ApGameArtRelic, IApTintedRelic
{
    // Boons use untinted art; debuffs override this with DebuffTint.
    public virtual Color IconTint => Colors.White;

    protected int ByAct(int act1, int act2, int act3) => Owner.RunState.CurrentActIndex switch
    {
        0 => act1,
        1 => act2,
        _ => act3,
    };

    protected bool IsFirstTurnOf(Player player) =>
        player == Owner && player.PlayerCombatState is { TurnNumber: <= 1 };
}
