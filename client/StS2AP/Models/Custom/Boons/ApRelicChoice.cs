using MegaCrit.Sts2.Core.Runs;

namespace StS2AP.Models;

/// <summary>
/// Relic rewards offer one more relic to choose from, and the relics left behind go back into the
/// pool. It adds to the Relic Sight bonus, so both together offer three. The choices are built in
/// <see cref="StS2AP.Utils.RelicRewardChoices"/>. Singleplayer only: multiplayer chests are already
/// one relic per player, and the extra relics would have to come out of pools that every player's
/// game keeps in step.
/// </summary>
public sealed class ApRelicChoice : ApRunModifier
{
    protected override string IconModifierEntry => "vintage";

    /// <summary>Whether this run has the boon.</summary>
    public static bool AppliesTo(IRunState? runState) =>
        runState?.Modifiers.Any(modifier => modifier is ApRelicChoice) ?? false;
}
