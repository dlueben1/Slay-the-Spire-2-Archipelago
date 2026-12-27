using Archipelago.MultiClient.Net.Enums;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using StS2AP.Data;
using StS2AP.Entities.RestSite;
using StS2AP.Utils;
using STS2RitsuLib.Interop.AutoRegistration;
using STS2RitsuLib.Models;

namespace StS2AP.Models.Singleton;

/// <summary>
/// Adds AP Campfire checks and progressive Rest/Smith locks through the base game's run-model
/// hook. RestSiteSynchronizer remains the sole owner of multiplayer selection semantics.
/// </summary>
[RegisterSingleton]
public sealed class ApRestSiteModel : HookedSingletonModel
{
    public ApRestSiteModel() : base(HookType.Run) { }

    public override bool TryModifyRestSiteOptions(
        Player player,
        ICollection<RestSiteOption> options)
    {
        if (!MultiplayerSupport.ShouldRunReplicatedConstruction(MultiplayerFeature.RestSites)
            || !ApPlayerContextResolver.TryGetRewardSettings(
                player,
                out ArchipelagoSettings settings
            )
            || !settings.CampfireSanity
            || !ApPlayerContextResolver.TryGetCharacterConfig(
                player,
                out CharacterConfig config
            ))
        {
            return false;
        }

        if (!TryGetProgress(
                player,
                config.CharOffset,
                out int restLevel,
                out int smithLevel,
                out IReadOnlySet<long> checkedLocations,
                out string reason
            ))
        {
            LogUtility.Error(
                $"Leaving native rest-site options unchanged for player {player.NetId}: {reason}"
            );
            return false;
        }

        var policy = new RestSitePolicy(player.RunState.CurrentActIndex + 1, restLevel, smithLevel);
        bool skipIsOnlyExit = policy.ApplyLocks(
            options,
            option => option.OptionId,
            // A free action such as Campfire Brewing does not end the campfire, so it cannot be
            // the player's only way out.
            option => option.IsEnabled && option is not ApBoonRestSiteOption { IsFreeAction: true },
            () => new FakeRestSiteOption(player));

        if (ApPlayerContextResolver.HasCharacterChecks(player))
        {
            string characterName = config.Name;
            var availableChecks = policy.GetAvailableChecks(
                checkedLocations,
                (act, campfire) => LocationData.GetCampfireLocationId(config.CharOffset, act, campfire))
                .ToArray();
            foreach (var (act, campfire, locationId) in availableChecks)
            {
                string locationName = $"{characterName} Act {act} Campfire {campfire}";
                options.Add(new ApRestSiteOption(player, locationId, locationName));
            }

            HintAvailableChecks(player, availableChecks.Select(check => check.LocationId).ToArray());
        }

        LogUtility.Info(
            $"Applied AP rest-site options for player {player.NetId}: act={policy.CurrentAct}, "
                + $"restLevel={restLevel}, smithLevel={smithLevel}, skipIsOnlyExit={skipIsOnlyExit}"
        );
        return true;
    }

    /// <summary>
    /// Whether this player's current campfire allows Smith: always without Campfire Sanity,
    /// otherwise once this act's Progressive Smith is received. Options that share Smith's lock,
    /// such as Ember Enchanting, ask this instead of relying on hook order.
    /// </summary>
    public static bool IsSmithUnlocked(Player player)
    {
        if (!ApPlayerContextResolver.TryGetRewardSettings(player, out ArchipelagoSettings settings)
            || !settings.CampfireSanity
            || !ApPlayerContextResolver.TryGetCharacterConfig(player, out CharacterConfig config)
            || !TryGetProgress(player, config.CharOffset, out _, out int smithLevel, out _, out _))
        {
            return true;
        }
        return new RestSitePolicy(player.RunState.CurrentActIndex + 1, 0, smithLevel).CanSmith;
    }

    private static void HintAvailableChecks(Player player, long[] locationIds)
    {
        var session = ArchipelagoClient.Session;
        // Options are constructed on every replica, but only their owner may hint through this slot.
        if (locationIds.Length == 0 || session == null || !ArchipelagoClient.IsConnected
            || !MultiplayerLocationChecks.IsCheckWriter(player))
            return;

        try
        {
            session.Hints.CreateHints(HintStatus.Unspecified, locationIds);
            LogUtility.Info($"CampfireSanity: automatically hinted {locationIds.Length} available campfire check(s).");
        }
        catch (Exception ex)
        {
            // Hinting is QoL only; a socket failure must not block campfire entry.
            LogUtility.Error($"CampfireSanity: failed to automatically hint available campfire checks; continuing without hints. {ex}");
        }
    }

    private static bool TryGetProgress(
        Player player,
        long characterOffset,
        out int restLevel,
        out int smithLevel,
        out IReadOnlySet<long> checkedLocations,
        out string reason)
    {
        if (!MultiplayerSupport.IsRealMultiplayerRun)
        {
            restLevel = ArchipelagoClient.Progress.MaxRestLevel(characterOffset) ?? 0;
            smithLevel = ArchipelagoClient.Progress.MaxSmithLevel(characterOffset) ?? 0;
            // The draft shop lends one Progressive Smith for the run.
            if (player.GetRelic<ApDraftBorrowedAnvil>() != null)
                smithLevel++;
            checkedLocations = ArchipelagoClient.Progress.CheckedCampfireLocationIds;
            reason = string.Empty;
            return true;
        }

        restLevel = 0;
        smithLevel = 0;
        checkedLocations = new HashSet<long>();
        if (!ApPlayerContextResolver.TryGetRewardProgress(
                player,
                out var progress,
                out reason
            ))
        {
            return false;
        }

        progress.ProgressiveRests.TryGetValue(characterOffset, out restLevel);
        progress.ProgressiveSmiths.TryGetValue(characterOffset, out smithLevel);
        checkedLocations = progress.CheckedCampfireLocationIds;
        return true;
    }
}
