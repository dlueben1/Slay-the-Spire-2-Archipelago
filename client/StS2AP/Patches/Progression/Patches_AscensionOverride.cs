using Godot;
using HarmonyLib;
using MegaCrit.sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using StS2AP.Data;
using StS2AP.Utils;

namespace StS2AP.Patches
{
    /// <summary>
    /// Patches for to override ascension UI behavior and values for Archipelago.
    /// </summary>
    public static class Patches_AscensionOverride
    {
        #region Set In-Game Ascension Level


        /// <summary>
        /// Sets the hover tooltip based on the currently enabled ascensions.
        /// </summary>
        [HarmonyPatch(typeof(NTopBarPortraitTip), nameof(NTopBarPortraitTip.OnFocus))]
        public static class ChangeHoverTip
        {
            [HarmonyPrefix]
            public static bool Prefix(NTopBarPortraitTip __instance)
            {
                // AP_MP: Ascension presentation stays native until the shared set is staged.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return true;

#if !STS2_AT_LEAST_0_113_0
                // Older versions show no portrait tip at Ascension 0; 0.113 always shows one.
                if (!__instance.ShowTip)
                    return false;
#endif
                NHoverTipSet.CreateAndShow(__instance, ArchipelagoClient.Progress.Ascensions.HoverTip)
                    ?.SetGlobalPosition(__instance.GlobalPosition + new Vector2(0f, __instance.Size.Y + 20f));
                return false;
            }
        }

        private static MegaLabel? _ascensionLabel;
        public static MegaLabel? AscensionLabel
        {
            get
            {
                if(_ascensionLabel == null || !GodotObject.IsInstanceValid(_ascensionLabel))
                {
                    return null;
                }
                return _ascensionLabel;
            }
        }

        /// <summary>
        /// Sets the Ascension number in the top left during a run to be the number of enabled ascensions.
        /// </summary>
        public static void ChangeAscensionLabel(String newText)
        {
            Callable.From(() => AscensionLabel?.SetTextAutoSize(newText)).CallDeferred();
        }


        /// <summary>
        /// Captures the ascension number label, so we can change the number.
        /// </summary>
        [HarmonyPatch(typeof(NTopBar), nameof(NTopBar.Initialize))]
        public static class CaptureAscensionLabel
        {
            [HarmonyPostfix]
            public static void PostFix(NTopBar __instance, MegaLabel ____ascensionLabel, IRunState runState)
            {
                // AP_MP: Ascension UI overrides require a host-authoritative shared set.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return;

                _ascensionLabel = ____ascensionLabel;
                // Initialize is already on the UI thread. Replace the native 10 before drawing.
                ____ascensionLabel.SetTextAutoSize(AscensionMultiplayer.GetCurrentCount().ToString());
                // A Dread run hides the label while the base game's Dread streak is zero.
                ____ascensionLabel.Visible = true;
                if (DreadRuns.IsDreadRun(runState))
                    ArchipelagoClient.Progress.Ascensions.InvalidateHoverTip();
                __instance._ascensionIcon.Visible = true;
            }
        }


        ///<summary>
        /// Changes the AscensionManager lookup to check an in memory Set for whether a particular level is toggled.
        /// During a run, everything gets piped to this method.  There are some things that happen outside of runs, but
        /// we mostly don't care.
        /// </summary>
        [HarmonyPatch(
            typeof(MegaCrit.Sts2.Core.Entities.Ascension.AscensionManager),
            nameof(MegaCrit.Sts2.Core.Entities.Ascension.AscensionManager.HasLevel)
        )]
        public static class InGameAscensionOverride
        {
            [HarmonyPostfix]
            public static void Postfix(AscensionLevel level, ref bool __result)
            {
                // AP_MP: Ascension queries require a host-authoritative shared set.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return;

                if (AscensionMultiplayer.TryHasLevel(level, out bool enabled))
                    __result = enabled;
            }
        }
        
        /// <summary>
        /// Helps disable Double Boss when that ascension was active, but is no longer.
        /// </summary>
        [HarmonyPatch(typeof(SavedActMap), nameof(SavedActMap.SecondBossMapPoint), MethodType.Getter)]
        public static class DisableSecondBossMapPointSaved
        {
            [HarmonyPostfix]
            public static void Postfix(ref MapPoint? __result)
            {
                // AP_MP: Double-boss map changes must be identical on every peer.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return;

                if (AscensionMultiplayer.TryHasLevel(
                        AscensionLevel.DoubleBoss,
                        out bool enabled)
                    && !enabled)
                {
                    __result = null;
                }
            }

        }

        /// <summary>
        /// Helps disable Double Boss when that ascension was active, but is no longer.
        /// </summary>
        [HarmonyPatch(
            typeof(SerializableActMap),
            nameof(SerializableActMap.SecondBossPoint),
            MethodType.Getter
        )]
        public static class DisableSecondBossMapPointSerializable
        {
            [HarmonyPostfix]
            public static void Postfix(ref SerializableMapPoint? __result)
            {
                // AP_MP: Double-boss serialization waits for synchronized ascension state.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return;

                if (AscensionMultiplayer.TryHasLevel(
                        AscensionLevel.DoubleBoss,
                        out bool enabled)
                    && !enabled)
                {
                    __result = null;
                }
            }

        }

        /// <summary>
        /// Helps disable Double Boss when that ascension was active, but is no longer.
        /// </summary>
        [HarmonyPatch(typeof(StandardActMap), nameof(StandardActMap.SecondBossMapPoint), MethodType.Getter)]
        public static class DisableSecondBossMapPoint
        {
            [HarmonyPostfix]
            public static void Postfix(ref MapPoint? __result)
            {
                // AP_MP: Double-boss restore waits for synchronized ascension state.
                if (!MultiplayerSupport.ShouldRunReplicatedConstruction(
                        MultiplayerFeature.AscensionEffects))
                    return;

                if (AscensionMultiplayer.TryHasLevel(
                        AscensionLevel.DoubleBoss,
                        out bool enabled)
                    && !enabled)
                {
                    __result = null;
                }
            }

        }

        #endregion

        #region Update Ascension-Related UI

        /// <summary>
        /// Shows the active AP ascension count and ranges for the selected character without
        /// changing the base game's ascension or lobby state.
        /// </summary>
        public static void UpdateCharacterSelectAscension(
            NCharacterSelectScreen screen,
            NCharacterSelectButton? characterButton,
            CharacterModel? character
        )
        {
            if (!MultiplayerSupport.ShouldRunReplicatedConstruction(MultiplayerFeature.AscensionEffects))
                return;

            var panel = screen._ascensionPanel;
            if (panel == null || panel._ascensionLevel == null || panel._info == null)
            {
                return;
            }

            if (screen.Lobby?.NetService.Type == NetGameType.Client
                && ApRunData.TryGetLobbySharedState(screen.Lobby, out var shared)
                && shared.AscensionStateInitialized)
            {
                SetPanelLevels(panel, shared.CurrentAscensions);
                return;
            }

            // Client lobby contributions do not include the host's shared block until launch.
            // Never interpret the native construction value as the host's actual AP settings.
            if (screen.Lobby?.NetService.Type == NetGameType.Client)
            {
                panel._ascensionLevel.SetTextAutoSize("—");
                panel._info.Text = "Ascensions are set by the host.";
                panel.Visible = true;
                return;
            }

            // A new host lobby raises the ascension signals while the panel is set up, before
            // the local player has a character. Leave the panel alone until one is selected.
            if (character == null)
                return;

            ArchipelagoSettings? settings = ArchipelagoClient.Settings;
            if (characterButton?.IsLocked == true
                || settings == null
                || !settings.TryGetCharacterConfig(
                    character.Id.Entry,
                    out var config
                ))
            {
                panel.Visible = false;
                return;
            }

            var effectiveAscensions = GetEffectiveAscensions(config);
            SetPanelLevels(panel, effectiveAscensions.Select(level => (int)level));
            // Guests learn the host's mode when the run starts, so only the slot that decides
            // the mode shows it here.
            if (DreadRuns.IsSlotSetting
                && screen.Lobby?.NetService.Type is NetGameType.Singleplayer or NetGameType.Host)
            {
                panel._info.Text += "\n[aqua]Dread Mode[/aqua]";
            }
        }

        private static void SetPanelLevels(NAscensionPanel panel, IEnumerable<int> levels)
        {
            int[] currentLevels = levels.Distinct().OrderBy(level => level).ToArray();
            panel._ascensionLevel.SetTextAutoSize(currentLevels.Length.ToString());
            // The native description names just one level and cannot describe gaps from Ascension Downs.
            panel._info.Text = "[b][gold]" + AscensionBanner.FormatLevels(currentLevels) + "[/gold][/b]";
            panel.Visible = true;
        }

        [HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.AscensionChanged))]
        public static class RefreshLobbyAscension
        {
            [HarmonyPostfix]
            public static void Postfix(NCharacterSelectScreen __instance)
            {
                if (__instance.Lobby == null)
                    return;
                UpdateCharacterSelectAscension(__instance, __instance._selectedButton,
                    __instance.Lobby.LocalPlayer.character);
            }
        }

        [HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.MaxAscensionChanged))]
        public static class RefreshLobbyMaxAscension
        {
            [HarmonyPostfix]
            public static void Postfix(NCharacterSelectScreen __instance) =>
                RefreshLobbyAscension.Postfix(__instance);
        }

        [HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.OnSubmenuOpened))]
        public static class RefreshOpenedLobbyAscension
        {
            [HarmonyPostfix]
            public static void Postfix(NCharacterSelectScreen __instance) =>
                RefreshLobbyAscension.Postfix(__instance);
        }

        private static HashSet<AscensionLevel> GetEffectiveAscensions(CharacterConfig config)
        {
            var effectiveAscensions = new HashSet<AscensionLevel>();
            foreach (var configuredAscension in config.Ascension)
            {
                var level = Utils.AscensionManager.GetLevel(configuredAscension);
                if (level is > AscensionLevel.None)
                {
                    effectiveAscensions.Add(level.Value);
                }
            }

            foreach (var receivedItem in ArchipelagoClient.Progress.AllReceivedItems)
            {
                var item = receivedItem.Item;
                if (!ArchipelagoIdCodec.IsCharacterItemId(item.ItemId)
                    || item.GetAPCharacterNumber() != config.CharOffset)
                {
                    continue;
                }

                var itemId = item.GetCharacterItemType();
                if ((int)itemId < 19 || (int)itemId > 28)
                {
                    continue;
                }

                effectiveAscensions.Remove(Utils.AscensionManager.ToAscensionLevel(itemId));
            }

            return effectiveAscensions;
        }

        /// <summary>
        /// Hides the Ascension Arrows from the UI during Character Select
        /// </summary>
        [HarmonyPatch(typeof(NAscensionPanel))]
        public static class HideAscensionArrows
        {
            [HarmonyPatch(nameof(NAscensionPanel.RefreshArrowVisibility))]
            [HarmonyPostfix]
            public static void Postfix(NAscensionPanel __instance)
            {
                // AP_MP: Ascension controls require host overwrite and mismatch diagnostics.
                if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.AscensionEffects))
                    return;

                // Access Left/Right Ascension Modifying Arrows
                Control? leftObj = __instance._leftArrow;
                Control? rightObj = __instance._rightArrow;

                if (leftObj != null)
                {
                    leftObj.Visible = false;
                }

                if (rightObj != null)
                {
                    rightObj.Visible = false;
                }
            }
        }


        #endregion
    }
}
