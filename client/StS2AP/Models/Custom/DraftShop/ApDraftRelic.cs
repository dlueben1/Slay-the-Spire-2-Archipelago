using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;

namespace StS2AP.Models;

/// <summary>
/// A lasting effect bought in the draft shop, helpful or harmful. The harmful ones can also come
/// from the Run Modifiers option. Nothing else gives these relics: like every <see cref="ApGameArtRelic"/> they have no rarity, are never allowed in a relic
/// pool and are never taken by relic-trading events. They stay readable when relics are hidden (see
/// <c>Patches_UnknownRelics</c>).
/// </summary>
public abstract class ApDraftRelic : ApGameArtRelic, IApTintedRelic
{
    public abstract Color IconTint { get; }

    /// <summary>The value for the current act. Acts after the third keep the third act's value.</summary>
    protected int ByAct(int act1, int act2, int act3) => Owner.RunState.CurrentActIndex switch
    {
        0 => act1,
        1 => act2,
        _ => act3,
    };

    protected bool IsFirstTurnOf(Player player) =>
        player == Owner && player.PlayerCombatState is { TurnNumber: <= 1 };

    /// <summary>Whether this is a live relic in a fight, so a turn counter has something to show.</summary>
    protected bool IsCounting => !IsCanonical && CombatManager.Instance.IsInProgress;
}
