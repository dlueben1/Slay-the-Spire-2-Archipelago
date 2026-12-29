namespace StS2AP.Models
{
    /// <summary>
    /// Represents a collection of user-configurable settings for the mod.
    ///
    /// Compared to <seealso cref="ArchipelagoSettings"/>, these settings represent
    /// local preferences and configuration, intended to be read/written to at runtime.
    /// </summary>
    public sealed class ClientSettings
    {
        /// <summary>
        /// Opts in to mirroring eligible local singleplayer checkpoints to AP DataStorage.
        /// Local checkpoints are always created regardless of this setting.
        /// </summary>
        public bool EnableRemoteSingleplayerSaves { get; set; } = false;

        #region Notifications

        /// <summary>
        /// Preference for which reward notifications to display.
        /// Values: "All", "My Checks & Items", "Only My Checks"
        /// </summary>
        public string RewardNotificationPref { get; set; } = "All";

        /// <summary>
        /// Which Ancient will announce your Archipelago Messages
        /// </summary>
        public string Announcer { get; set; } = "neow";

        #endregion

        #region Death Link

        /// <summary>
        /// If true, allows overriding the server-provided Death Link settings with client-side options.
        /// When false, the server settings from ArchipelagoSettings are used instead.
        /// </summary>
        public bool OverrideDeathLinkOptions { get; set; } = false;

        /// <summary>
        /// Client-side override for Death Link enablement.
        /// Only applies if OverrideDeathLinkOptions is true.
        /// </summary>
        public bool EnableDeathLink { get; set; } = false;

        /// <summary>
        /// Client-side override for Death Fragment enablement.
        /// Only applies if OverrideDeathLinkOptions is true.
        /// </summary>
        public bool EnableDeathFragments { get; set; } = false;

        /// <summary>
        /// Client-side override for Death Link damage percentage.
        /// Value should be between 0 and 100, inclusive.
        /// Only applies if OverrideDeathLinkOptions is true.
        /// </summary>
        public int DeathLinkPercentDamage { get; set; } = 15;

        #endregion

        #region Relic Rewards

        /// <summary>Whether the local anytime value replaces the AP slot setting.</summary>
        public bool OverrideRelicRewardsAvailableAnytime { get; set; } = false;

        /// <summary>
        /// Local anytime value. It is only read when the override is enabled and only affects new runs.
        /// </summary>
        public int RelicRewardsAvailableAnytime { get; set; } = 2;

        #endregion

        #region Card Rewards

        // Side note: this is more of a setting I used to make it easier to test but this is also
        // quite cool to have in general. So keep it
        /// <summary>Whether the local Strict Card Rewards value replaces the AP slot setting.</summary>
        public bool OverrideStrictCardRewards { get; set; } = false;

        /// <summary>
        /// Local Strict Card Rewards value, read only when the override is enabled. Opening an
        /// AP menu card reward then locks the others until a card is taken or it is discarded.
        /// </summary>
        public bool StrictCardRewards { get; set; } = false;

        #endregion

        /// <summary>Null uses the AP slot default. Only captured for new runs.</summary>
        public AncientRelicLocation? AncientRelicLocationOverride { get; set; }
        public AncientRelicPoolMode? AncientRelicPoolOverride { get; set; }

        #region Run Modifiers

        /// <summary>Whether local Run Modifier choices replace the AP slot setting for new runs.</summary>
        public bool OverrideRunModifiers { get; set; } = false;

        /// <summary>Enabled Run Modifier option names, read only when <see cref="OverrideRunModifiers"/> is true.</summary>
        public List<string> RunModifiers { get; set; } = new();

        #endregion

        #region Key/Button Bindings

        /// <summary>
        /// Keybinding for opening the Archipelago Loot window.
        /// </summary>
        public string OpenArchLootHotKey { get; set; } = "P";

        #endregion
    }
}
