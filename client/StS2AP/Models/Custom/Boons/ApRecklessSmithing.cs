using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Random;
using StS2AP.Entities.RestSite;
using StS2AP.Models.Singleton;
using STS2RitsuLib.Interop.AutoRegistration;

namespace StS2AP.Models;

/// <summary>
/// Campfires offer a second way to smith: upgrade 2 random cards instead of 1 of the player's
/// choice. It shares Smith's Progressive Smith lock. A relic rather than a run modifier, so the
/// Boons option and the draft shop can both give it. Singleplayer only.
/// </summary>
[RegisterRelic(typeof(SharedRelicPool))]
public sealed class ApRecklessSmithing : ApGameArtRelic, IApTintedRelic
{
    protected override string ArtName => "war_hammer";

    public Godot.Color IconTint => IApTintedRelic.BoonTint;

    public override bool TryModifyRestSiteOptions(Player player, ICollection<RestSiteOption> options)
    {
        if (player != Owner || !ApRestSiteModel.IsSmithUnlocked(player))
            return false;
        options.Add(new ApRecklessSmithOption(player));
        return true;
    }
}

/// <summary>The campfire option that Reckless Smithing adds.</summary>
public sealed class ApRecklessSmithOption(Player owner) : ApBoonRestSiteOption(owner)
{
    private const int CardsToUpgrade = 2;

    private CardModel[] _upgraded = [];

    public override string OptionId => "AP_RECKLESS_SMITH";

    protected override string BorrowedIconEntry => "smith";

    public override bool IsEnabled => Owner.Deck.UpgradableCardCount != 0;

    public override async Task<bool> OnSelect()
    {
        // The stream is named for the floor, so a reload upgrades the same cards and the run's other
        // random rolls stay as they were.
        var rng = new Rng(Owner.RunState.Rng.Seed, $"ap_reckless_smithing_{Owner.RunState.TotalFloor}");
        _upgraded = Owner.Deck.Cards
            .Where(card => card.IsUpgradable)
            .ToList()
            .StableShuffle(rng)
            .Take(CardsToUpgrade)
            .ToArray();
        if (_upgraded.Length == 0)
            return false;
        foreach (CardModel card in _upgraded)
            CardCmd.Upgrade(card, CardPreviewStyle.None);
        // Relics that react to smithing react to this too.
        await Hook.AfterRestSiteSmith(Owner.RunState, Owner);
        return true;
    }

    // The game's own Smith animation, which shows the cards being upgraded.
    public override async Task DoLocalPostSelectVfx(CancellationToken ct = default)
    {
        NRun.Instance?.GlobalUi.CardPreviewContainer.AddChildSafely(NCardSmithVfx.Create(_upgraded));
        await Cmd.CustomScaledWait(1f, 2f, ignoreCombatEnd: false, ct);
    }
}
