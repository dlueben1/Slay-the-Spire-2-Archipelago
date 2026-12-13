using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.UI;
using StS2AP.Utils;

namespace StS2AP.Multiplayer;

/// <summary>Coordinates the native host flow with the AP campaign picker.</summary>
public static class ApMultiplayerCampaignFlow
{
    private static bool _resumingNativeStart;

    public static bool IsResumingNativeStart => _resumingNativeStart;

    internal static void OpenPicker(NMultiplayerHostSubmenu hostSubmenu, GameMode gameMode, bool isCustom)
    {
        ApMultiplayerCampaignStore.CancelPendingNewCampaign();
        try
        {
            ApMultiplayerCampaignStore.ImportCanonicalSave();
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not import the existing multiplayer host save: {ex.Message}");
        }
        ApMultiplayerCampaignPicker.Show(hostSubmenu, gameMode, isCustom);
    }

    internal static void ResumeNewCampaign(
        NMultiplayerHostSubmenu hostSubmenu,
        GameMode gameMode,
        bool isCustom)
    {
        _resumingNativeStart = true;
        try
        {
            GameApiCompat.StartHost(hostSubmenu, gameMode, isCustom);
        }
        finally
        {
            _resumingNativeStart = false;
        }
    }

    internal static bool AllowNewCampaignEmbark(NCharacterSelectScreen screen)
    {
        if (!ApMultiplayerCampaignStore.IsStartingNewCampaign
            || screen.Lobby.NetService.Type != NetGameType.Host
            || !ApMultiplayerCampaignStore.TryGetActiveCampaignForRoster(
                screen.Lobby,
                out ApMultiplayerCampaignStore.CampaignMetadata existing))
        {
            return true;
        }

        string key = $"AP_MP_REPLACE_{Guid.NewGuid():N}";
        TextUtility.RegisterLocString(
            key + "_HEADER",
            "Replace Multiplayer Campaign?",
            "ap"
        );
        TextUtility.RegisterLocString(
            key + "_BODY",
            "This exact player and character lineup already has an active campaign for this "
                + "Archipelago slot. Confirm to archive its checkpoint and start this new campaign.",
            "ap"
        );

        var popup = new ConfirmPopup
        {
            Header = new LocString("ap", key + "_HEADER"),
            Body = new LocString("ap", key + "_BODY"),
            ButtonPressed = confirmed =>
            {
                if (!confirmed)
                    return;

                bool archived = false;
                try
                {
                    ApMultiplayerCampaignStore.ArchiveCampaign(existing.CampaignId);
                    archived = true;
                    screen.OnEmbarkPressed(null!);
                }
                catch (Exception ex)
                {
                    LogUtility.Error($"Could not replace the existing AP campaign: {ex}");
                    NotificationUtility.ShowRawText(
                        archived
                            ? "The existing campaign was archived, but the new run could not be "
                                + "started. Press Embark again to retry."
                            : "The existing campaign could not be archived. The new run was not started."
                    );
                }
            },
        };
        popup.Show();
        return false;
    }

    internal static bool ValidateLoadLobby(
        NMultiplayerLoadGameScreen screen,
        out string reason)
    {
        reason = string.Empty;
        try
        {
            if (screen._runLobby is not LoadRunLobby lobby)
                return true;

            if (MultiplayerSupport.PendingDestination == ApPlayDestination.Multiplayer
                && lobby.NetService.Type == NetGameType.Host)
            {
                string? compatibilityError = ApMultiplayerCampaignStore.GetActiveCompatibilityError(
                    lobby.Run.Players.Select(player => player.NetId));
                if (compatibilityError != null)
                {
                    reason = compatibilityError;
                    return false;
                }
            }

            HashSet<ulong> connectedIds = GameApiCompat
                .GetConnectedRunPlayerNetIds(lobby)
                .ToHashSet();
            connectedIds.Add(lobby.NetService.NetId);
            return ApMultiplayerCampaignStore.ValidateSelectedCampaignRoster(
                connectedIds,
                out reason
            );
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not check the saved-run lobby campaign: {ex.Message}");
            reason = "The saved campaign could not be checked. It was preserved. Return to the campaign picker and try again.";
            return MultiplayerSupport.PendingDestination != ApPlayDestination.Multiplayer;
        }
    }
}
