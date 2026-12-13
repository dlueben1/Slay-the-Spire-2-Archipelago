using Archipelago.MultiClient.Net.BounceFeatures.DeathLink;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using STS2RitsuLib.Settings;
using StS2AP.Utils.RunGraph;

namespace StS2AP.Utils
{
    /// <summary>
    /// Provides utility methods for handling Death Link functionality in the Archipelago mod,
    /// taking into account both Slot and Client settings.
    ///
    /// Because of the disparity between Slot and Client settings, this utility class should be used
    /// as the *single source of truth* for what Death Link options are in-play.
    /// </summary>
    public static class DeathLinkUtility
    {
        #region General

        /// <summary>
        /// Based on both Client and Server settings, determines if Death Link is enabled for this player.
        /// </summary>
        // AP_MP: multiplayer effects are enabled only through the reviewed synchronized transport.
        public static bool IsDeathLinkEnabled =>
            MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.DeathLink)
            && (UsesLocalDeathLinkOptions
                ? ArchipelagoClient.LocalSettings.Value.EnableDeathLink
                : (ArchipelagoClient.Settings?.IsDeathLinkEnabled ?? false));

        /// <summary>
        /// The client's own Death Link options apply when the player overrides the slot's, except
        /// in a run that uses the host's frozen settings.
        /// </summary>
        private static bool UsesLocalDeathLinkOptions =>
            !MultiplayerSupport.UsesFrozenHostSettings
            && ArchipelagoClient.LocalSettings.Value.OverrideDeathLinkOptions;

        public static void Initialize()
        {
            DeathLinkMultiplayer.Initialize();

            // Subscribe to all mod settings value writes
            ModSettingsBindingWriteEvents.ValueWritten += OnSettingChanged;
        }

        #endregion

        #region Damage

        /// <summary>
        /// The percentage of your Max Health to use when calculating the damage you take from a Death Link.
        /// </summary>
        public static int DeathLinkDamagePercent =>
            UsesLocalDeathLinkOptions
                ? ArchipelagoClient.LocalSettings.Value.DeathLinkPercentDamage
                : ArchipelagoClient.Settings?.DeathLinkDamagePercent ?? 0;

        #endregion

        #region Death Fragments

        /// <summary>
        /// Whether or not Death Fragments are enabled
        /// </summary>
        // AP_MP: synchronized DeathLink damage is enabled separately from permanent deck mutation.
        public static bool AreDeathFragmentsEnabled =>
            MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.DeathFragments)
            && (UsesLocalDeathLinkOptions
                ? ArchipelagoClient.LocalSettings.Value.EnableDeathFragments
                : (ArchipelagoClient.Settings?.EnableDeathFragments ?? false));

        /// <summary>
        /// Adds the Death Link Curse to the deck.
        /// </summary>
        private static async Task AddCurseToDeck(string deathMessage)
        {
            // Cache the death message, so that the Curse can store it after it's been properly cloned
            ArchipelagoClient.LastDeathLinkMessage = deathMessage;

            try
            {
                // Permanently adds a clone with its saved attached state to the deck
                await CardPileCmd.AddCursesToDeck(
                    new[] { ModelDb.Card<DeathLinkCurse>() },
                    GameUtility.CurrentPlayer!
                );

                // Also add to the current combat draw pile, if in combat
                if (GameUtility.CurrentPlayer!.Creature.CombatState != null)
                {
                    var combatCard = (DeathLinkCurse)
                        GameUtility.CurrentPlayer.Creature.CombatState.CreateCard(
                            ModelDb.Card<DeathLinkCurse>(),
                            GameUtility.CurrentPlayer
                        );
                    await CardPileCmd.AddGeneratedCardToCombat(
                        combatCard,
                        PileType.Draw,
                        GameUtility.CurrentPlayer,
                        CardPilePosition.Random
                    );
                }
            }
            finally
            {
                // Flush the buffer death message (good stewardship but honestly probably unnecessary)
                ArchipelagoClient.LastDeathLinkMessage = null;
            }
        }

        #endregion

        #region Receiving Death Links

        /// <summary>
        /// Processes a received Death Link from the Multiworld.
        ///
        /// BTW, I'm using `TaskHelper.RunSafely()` because that seems to be a way that MegaCrit runs Async tasks from sync functions,
        /// and it's helpful because it won't silently consume any exceptions like the `_ = func()` syntax does.
        /// </summary>
        public static void OnDeathLinkReceived(DeathLink info)
        {
            // It shouldn't be possible, but to be defensive, ignore this function if Death Link is disabled and somehow we got here
            if (!IsDeathLinkEnabled)
                return;

            LogUtility.Info($"Received Death Link from {info.Source}");

            // If we're not in the run, there's nothing to do other than log it
            if (!GameUtility.IsInRun || GameUtility.CurrentPlayer == null)
                return;

            if (MultiplayerSupport.IsRealMultiplayerRun)
            {
                DeathLinkMultiplayer.Receive(info);
                return;
            }

            ApRunGraphRecorder.RecordDeathLinkReceived(info.Source);

            // Notify the User
            try
            {
                NotificationUtility.ShowDeathLink(info);
            }
            // Process the Death Link
            finally
            {
                // If Damage is to be dealt to the player, calculate it and apply it
                int newHp = GameUtility.CurrentPlayer.Creature.CurrentHp;
                if (DeathLinkDamagePercent > 0)
                {
                    /// Record the timestamp so the send patch can suppress re-triggering a Death Link
                    /// if the incoming damage is lethal and we hit the Game Over screen.
                    ArchipelagoClient.LastDeathLinkReceivedAt = DateTime.UtcNow;

                    /// Deal a percentage of the player's max health, as damage
                    int damage = Mathf.RoundToInt(
                        GameUtility.CurrentPlayer.Creature.MaxHp * (DeathLinkDamagePercent / 100.0f)
                    );
                    newHp = Math.Max(0, GameUtility.CurrentPlayer.Creature.CurrentHp - damage);
                    TaskHelper.RunSafely(
                        CreatureCmd.SetCurrentHp(GameUtility.CurrentPlayer.Creature, newHp)
                    );
                }
                // If Death Fragments are enabled, and the player hasn't died, add a curse to the player's deck
                if (newHp > 0 && AreDeathFragmentsEnabled)
                {
                    var deathMsg = info.Cause ?? $"{info.Source} died";
                    if (!deathMsg.Contains(info.Source))
                        deathMsg = $"{deathMsg} ({info.Source})";
                    TaskHelper.RunSafely(AddCurseToDeck(deathMsg));
                }
            }
        }

        #endregion

        #region Handle Settings Changes

        /// <summary>
        /// When Death Link Settings are changed, this function reacts to those changes.
        /// </summary>
        private static void OnSettingChanged(IModSettingsBinding binding)
        {
            // Grab the entry ID of the setting that was changed
            var entryId = binding.DataKey;

            // Listen for changes that may require us to enable/disable death link
            if (entryId == "apsettings")
            {
                // Ignore if we're not connected to Archipelago
                if (!ArchipelagoClient.IsConnected)
                    return;

                // Determine if we need to Enable or Disable Death Link
                DeathLinkService? deathLinkController = ArchipelagoClient.DeathLinkController;
                if (deathLinkController == null)
                {
                    LogUtility.Error(
                        "Cannot apply changed Death Link settings because the service is unavailable."
                    );
                    return;
                }
                if (IsDeathLinkEnabled)
                {
                    LogUtility.Info("Enabling Death Link");
                    deathLinkController.EnableDeathLink();
                }
                else
                {
                    LogUtility.Info("Disabling Death Link");
                    deathLinkController.DisableDeathLink();
                }
            }
        }

        #endregion
    }
}
