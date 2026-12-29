using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace StS2AP.Patches;

/// <summary>
/// Moves cards drawn during the player's turn to the next turn for the draft shop's Delayed
/// Gratification debuff (<see cref="ApDraftDelayedGratification"/>). Every draw in the game ends in
/// this one method, and it already returns no cards when nothing can be drawn, so callers cope.
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.DrawInternal))]
internal static class Patches_DraftShopDelayedDraws
{
    [HarmonyPrefix]
    private static bool Delay(
        PlayerChoiceContext choiceContext,
        decimal count,
        Player player,
        bool fromHandDraw,
        ref Task<IEnumerable<CardModel>> __result)
    {
        // A draw that No Draw would have stopped is lost, not saved for later.
        if (fromHandDraw
            || count <= 0m
            || player.GetRelic<ApDraftDelayedGratification>() is not { } debuff
            || !debuff.IsInOwnerPlayPhase(player)
            || player.Creature.HasPower<NoDrawPower>())
        {
            return true;
        }
        __result = debuff.DelayDraw(choiceContext, count);
        return false;
    }
}
