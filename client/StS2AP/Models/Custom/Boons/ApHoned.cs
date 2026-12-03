using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using StS2AP.Patches;

namespace StS2AP.Models;

/// <summary>
/// Cards in AP card rewards, Rare ones included, get one act's worth of extra upgrade chance:
/// 25%, or 12.5% with Scarcity. Normal combat rewards are unchanged. AP card rewards are generated
/// the same way on every player's game, so this works in multiplayer.
/// </summary>
public sealed class ApHoned : ApRunModifier
{
    protected override string IconModifierEntry => "specialized";

    public override decimal ModifyCardRewardUpgradeOdds(Player player, CardModel card, decimal odds) =>
        Patches_APCardRewardUpgradeOdds.IsGeneratingApReward
            ? odds + Patches_APCardRewardUpgradeOdds.UpgradeOddsPerAct()
            : odds;
}
