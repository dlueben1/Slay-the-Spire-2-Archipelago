using StS2AP.UI;
using StS2AP.Utils;
using STS2RitsuLib;
using STS2RitsuLib.RuntimeInput;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Utils.Persistence;

namespace StS2AP;

/// <summary>
/// Registers the player-facing settings UI for the Archipelago client.
/// </summary>
public static class ModSettingsRegistration
{
    #region Settings Keys

    // Keybindings
    private const string KeyBinds_APMenuId = "keybind_ap_menu";

    // Controller.joystickPress was renamed to Controller.lStickPress in 0.108. Keeping both
    // action strings lets the multiplayer branch retain the cross-version runtime binding.
    private const string LegacyControllerStickPress = "controller_joystick_press";
    private const string CurrentControllerStickPress = "controller_l_stick_press";

    // Notifications
    private const string Notif_AnnouncerId = "notif_announcer";

    // Death Link
    private const string DeathLink_OverrideId = "override_deathlink";
    private const string DeathLink_EnableId = "enable_deathlink";
    private const string DeathLink_FragmentsOnId = "enable_death_fragments";
    private const string DeathLink_DamageId = "deathlink_damage";

    // Relic rewards
    private const string RelicRewards_OverrideId = "override_relic_rewards_available_anytime";
    private const string RelicRewards_AvailableAnytimeId = "relic_rewards_available_anytime";

    // Card rewards
    private const string CardRewards_OverrideStrictId = "override_strict_card_rewards";
    private const string CardRewards_StrictId = "strict_card_rewards";

    // Run modifiers
    private const string RunModifiers_OverrideId = "override_run_modifiers";

    // Cloud saves
    private const string CloudSaves_EnableId = "enable_remote_singleplayer_saves";

    // Local saves
    private const string LocalSaves_ForgetUnplayedId = "forget_unplayed_local_seeds";
    private const string LocalSaves_ForgetOthersId = "forget_other_local_seeds";
    private const string LocalSaves_OpenFolderId = "open_local_data_folder";

    #endregion

    #region Handle Hotkeys

    /// <summary>
    /// The Handle for the current registered hotkey for opening the Archipelago Loot Menu.
    /// </summary>
    private static IRuntimeHotkeyHandle? ApLootHotkeyHandle;

    /// <summary>
    /// The normalized keyboard binding that currently opens the AP Loot Menu, e.g. "P" or "Ctrl+P".
    /// The top-bar button's keybind badge shows it.
    /// </summary>
    public static string ApLootKeyboardBinding { get; private set; } = "P";

    /// <summary>
    /// Registers runtime hotkeys after the game is ready.
    /// Currently we don't have more than one hotkey, but if we ever end up with a lot more
    /// we probably want to refactor this into a separate hotkey registration system.
    /// </summary>
    public static void RegisterHotkeys()
    {
        // Pull the settings from the data store and normalize the hotkey binding
        var settings = StoredSettings;

        var normalizedBinding = RuntimeHotkeyService.NormalizeOrDefault(
            settings.OpenArchLootHotKey,
            "P"
        );

        // Map the normalized binding
        settings.OpenArchLootHotKey = normalizedBinding;
        ApLootKeyboardBinding = normalizedBinding;

        // And register it
        ApLootHotkeyHandle?.Dispose();
        ApLootHotkeyHandle = RuntimeHotkeyService.Register(
            GetApLootBindings(normalizedBinding),
            ToggleApLootMenu,
            new RuntimeHotkeyOptions
            {
                Id = $"{ModEntry.ModId}.{KeyBinds_APMenuId}",
                DisplayName = RuntimeHotkeyText.Literal("Open AP Loot Menu"),
                Description = RuntimeHotkeyText.Literal(
                    "Opens the Archipelago Loot menu with the configured keyboard shortcut, or with L3 (press the left stick down) on a controller."
                ),
                Category = RuntimeHotkeyText.Literal("Archipelago"),
                MarkInputHandled = true,
            }
        );
    }

    /// <summary>Opens or closes the AP Loot menu; does nothing outside a run.</summary>
    internal static void ToggleApLootMenu()
    {
        if (!GameUtility.IsInRun)
            return;

        ArchipelagoRewardUI.Toggle();
    }

    private static string[] GetApLootBindings(string keyboardBinding)
    {
        return
        [
            keyboardBinding,
            RuntimeHotkeyService.ActionBinding(LegacyControllerStickPress),
            RuntimeHotkeyService.ActionBinding(CurrentControllerStickPress),
        ];
    }

    #endregion

    #region Settings Screen Composition

    /// <summary>
    /// Registers the Archipelago settings page with RitsuLib.
    /// </summary>
    public static void Register()
    {
        RitsuLibFramework.RegisterModSettings(
            ModEntry.ModId,
            page =>
                page.WithTitle(ModSettingsText.Literal("Archipelago Settings"))
                    .WithModDisplayName(ModSettingsText.Literal("Archipelago"))
                    .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
                    .AddSection("charnames", ConfigureModdedCharactersSection)
                    .AddSection("keybinds", ConfigureKeybindsSection)
                    .AddSection("notifications", ConfigureNotificationsSection)
                    .AddSection("cloud_saves", ConfigureCloudSavesSection)
                    .AddSection("local_saves", ConfigureLocalSavesSection)
                    .AddSection("relic_rewards", ConfigureRelicRewardsSection)
                    .AddSection("card_rewards", ConfigureCardRewardsSection)
                    .AddSection("ancient_rewards", ConfigureAncientRewardsSection)
                    .AddSection("run_modifiers", ConfigureRunModifiersSection)
                    .AddSection("deathlink", ConfigureDeathLinkSection)
                    .AddSection("bug_reports", ConfigureBugReportsSection)
        );
        RegisterHotkeys();
    }

    private static void ConfigureModdedCharactersSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(ModSettingsText.Literal("Installed Characters"))
                .WithDescription(ModSettingsText.Literal("Internal Names of Installed Modded Characters"))
                // The info card cannot scroll or select text, so long rosters need the copy button.
                .AddButton("copy_modded_character_ids", ModSettingsText.Literal("Copy character IDs"),
                    ModSettingsText.Literal("Copy"), host =>
                    {
                        InstalledCharacterIds.TryCopyToClipboard(out _);
                        host.RequestRefresh();
                    }, description: ModSettingsText.Dynamic(() =>
                        InstalledCharacterIds.Status + " You can also type ap characters in the console."))
                .AddInfoCard("ap-modded-chars", ModSettingsText.Literal("Character Names"), ModSettingsText.Dynamic(GetModdedNames));

    }

    private static void ConfigureBugReportsSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(ModSettingsText.Literal("Bug Reports"))
            .AddButton("export_bug_report", ModSettingsText.Literal("Multiplayer diagnostics"),
                ModSettingsText.Literal("Export Bug Report"), host =>
                {
                    ApBugReport.TryStart(out _, host.RequestRefresh);
                    host.RequestRefresh();
                }, description: ModSettingsText.Literal(ApBugReport.Description))
            .AddInfoCard("bug_report_status", ModSettingsText.Literal("Export status"),
                ModSettingsText.Dynamic(() => ApBugReport.Status));
    }

    private static string GetModdedNames() =>
        string.Join(System.Environment.NewLine, InstalledCharacterIds.GetModdedIds());

    /// <summary>
    /// Composes the Keybinds settings section
    /// </summary>
    private static void ConfigureKeybindsSection(ModSettingsSectionBuilder section)
    {
        section
            .WithTitle(ModSettingsText.Literal("Controls"))
            .WithDescription(
                ModSettingsText.Literal(
                    "Configure Archipelago controls. On a controller, the AP Loot Menu opens with L3 (press the left stick down)."
                )
            )
            .AddKeyBinding(
                KeyBinds_APMenuId,
                ModSettingsText.Literal("Open AP Loot Menu"),
                CreateBinding(
                    static settings => settings.OpenArchLootHotKey,
                    static (settings, value) =>
                    {
                        // Normalize the input and save it
                        var normalizedBinding = RuntimeHotkeyService.NormalizeOrDefault(value, "P");
                        settings.OpenArchLootHotKey = normalizedBinding;
                        ApLootKeyboardBinding = normalizedBinding;

                        // Attempt to rebind it (it should have been initially bound during startup)
                        if (ApLootHotkeyHandle is not null)
                        {
                            if (!ApLootHotkeyHandle.TryRebind(
                                    GetApLootBindings(normalizedBinding),
                                    out _
                                ))
                            {
                                RitsuLibFramework.Logger.Warn(
                                    $"Unable to rebind AP menu keyboard hotkey to '{normalizedBinding}'."
                                );
                            }
                        }
                    }
                )
            )
            .ConfigureEntryMenu(
                KeyBinds_APMenuId,
                ModSettingsMenuCapabilities.Copy | ModSettingsMenuCapabilities.Paste
            );
    }

    /// <summary>
    /// Composes the Notifications settings section
    /// </summary>
    private static void ConfigureNotificationsSection(ModSettingsSectionBuilder section)
    {
        section
            .WithTitle(ModSettingsText.Literal("Notifications"))
            .WithDescription(
                ModSettingsText.Literal("Configure how Archipelago notifications are displayed.")
            )
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddChoice(
                Notif_AnnouncerId,
                ModSettingsText.Literal("Announcer"),
                CreateBinding(
                    static settings => settings.Announcer,
                    static (settings, value) =>
                    {
                        settings.Announcer = value;

                        // Update the speaker icon immediately if the UI is already injected
                        ArchipelagoNotificationUI.UpdateSpeakerIcon();
                    }
                ),
                options: new[]
                {
                    new ModSettingsChoiceOption<string>("neow", ModSettingsText.Literal("Neow")),
                    new ModSettingsChoiceOption<string>("pael", ModSettingsText.Literal("Pael")),
                    new ModSettingsChoiceOption<string>(
                        "orobas",
                        ModSettingsText.Literal("Orobas")
                    ),
                    new ModSettingsChoiceOption<string>(
                        "tezcatara",
                        ModSettingsText.Literal("Tezcatara")
                    ),
                    new ModSettingsChoiceOption<string>("darv", ModSettingsText.Literal("Darv")),
                    new ModSettingsChoiceOption<string>("vakuu", ModSettingsText.Literal("Vakuu")),
                    new ModSettingsChoiceOption<string>("tanx", ModSettingsText.Literal("Tanx")),
                    new ModSettingsChoiceOption<string>(
                        "nonupeipe",
                        ModSettingsText.Literal("Nonupeipe")
                    ),
                },
                description: ModSettingsText.Literal(
                    "Select which Ancient announces notifications"
                ),
                presentation: ModSettingsChoicePresentation.Dropdown
            )
            .ConfigureEntryMenu(Notif_AnnouncerId, ModSettingsMenuCapabilities.None);
    }

    /// <summary>
    /// Composes the Death Link settings section
    /// </summary>
    private static void ConfigureDeathLinkSection(ModSettingsSectionBuilder section)
    {
        section
            .WithTitle(ModSettingsText.Literal("Death Link"))
            .WithDescription(
                ModSettingsText.Literal("Configure how received Death Links affect this game.")
            )
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddToggle(
                DeathLink_OverrideId,
                ModSettingsText.Literal("Use Custom Death Link Settings"),
                CreateBinding(
                    static settings => settings.OverrideDeathLinkOptions,
                    static (settings, value) => settings.OverrideDeathLinkOptions = value
                ),
                ModSettingsText.Literal(
                    "Override the Death Link options supplied by the Archipelago slot data."
                )
            )
            .ConfigureEntryMenu(DeathLink_OverrideId, ModSettingsMenuCapabilities.None)
            .AddToggle(
                DeathLink_EnableId,
                ModSettingsText.Literal("Enable Death Link"),
                CreateBinding(
                    static settings => settings.EnableDeathLink,
                    static (settings, value) => settings.EnableDeathLink = value
                ),
                ModSettingsText.Literal("Opt in to or out of Death Link.")
            )
            .ConfigureEntryMenu(DeathLink_EnableId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(DeathLink_EnableId, IsDeathLinkOverriden)
            .AddToggle(
                DeathLink_FragmentsOnId,
                ModSettingsText.Literal("Enable Death Fragments"),
                CreateBinding(
                    static settings => settings.EnableDeathFragments,
                    static (settings, value) => settings.EnableDeathFragments = value
                ),
                ModSettingsText.Literal("Receive a special curse when a Death Link is received.")
            )
            .ConfigureEntryMenu(DeathLink_FragmentsOnId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(DeathLink_FragmentsOnId, IsDeathLinkOverriden)
            .AddIntSlider(
                DeathLink_DamageId,
                ModSettingsText.Literal("Death Link Damage"),
                CreateBinding(
                    static settings => settings.DeathLinkPercentDamage,
                    static (settings, value) => settings.DeathLinkPercentDamage = value
                ),
                minValue: 0,
                maxValue: 100,
                step: 5,
                valueFormatter: static value => $"{value}%",
                description: ModSettingsText.Literal(
                    "The percentage of maximum health lost when a Death Link is received."
                )
            )
            .ConfigureEntryMenu(DeathLink_DamageId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(DeathLink_DamageId, IsDeathLinkOverriden);
    }

    private static void ConfigureAncientRewardsSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(ModSettingsText.Literal("Ancient Rewards"))
            .WithDescription(ModSettingsText.Literal(
                "Applies only to new runs, including multiplayer. Continuing a run keeps its saved mode and pool."))
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddChoice(
                "ancient_mode", ModSettingsText.Literal("Ancient Mode"),
                CreateBinding(
                    static settings => settings.AncientRelicLocationOverride is { } mode ? (int)mode : -1,
                    static (settings, value) => settings.AncientRelicLocationOverride =
                        value == -1 ? null : (AncientRelicLocation)value),
                options: new[]
                {
                    new ModSettingsChoiceOption<int>(-1, ModSettingsText.Literal("Use AP Slot Setting")),
                    new ModSettingsChoiceOption<int>(0, ModSettingsText.Literal("Start of Act")),
                    new ModSettingsChoiceOption<int>(1, ModSettingsText.Literal("Anytime")),
                },
                description: ModSettingsText.Literal(
                    "Anytime is recommended for multiplayer. Start of Act rewards missed before a checkpoint cannot be claimed later in that run."))
            .AddChoice(
                "ancient_pool", ModSettingsText.Literal("Ancient Pool"),
                CreateBinding(
                    static settings => settings.AncientRelicPoolOverride is { } pool ? (int)pool : -1,
                    static (settings, value) => settings.AncientRelicPoolOverride =
                        value == -1 ? null : (AncientRelicPoolMode)value),
                options: new[]
                {
                    new ModSettingsChoiceOption<int>(-1, ModSettingsText.Literal("Use AP Slot Setting")),
                    new ModSettingsChoiceOption<int>(0, ModSettingsText.Literal("Balanced")),
                    new ModSettingsChoiceOption<int>(1, ModSettingsText.Literal("Chaos")),
                    new ModSettingsChoiceOption<int>(2, ModSettingsText.Literal("True Chaos")),
                },
                description: ModSettingsText.Literal(
                    "Balanced uses the run's Ancient; Chaos uses the act's pool; True Chaos combines Acts 2 and 3. Neow remains Neow-only."));
    }

    private static void ConfigureCloudSavesSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(ModSettingsText.Literal("Cloud Saves"))
            .WithDescription(ModSettingsText.Literal(
                "Local checkpoints are always created. Cloud saves are an optional remote backup stored on the connected Archipelago server."))
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddToggle(
                CloudSaves_EnableId,
                ModSettingsText.Literal("Enable AP Server Cloud Saves"),
                CreateBinding(
                    static settings => settings.EnableRemoteSingleplayerSaves,
                    static (settings, value) => settings.EnableRemoteSingleplayerSaves = value
                ),
                ModSettingsText.Literal(
                    "Uploads the latest eligible singleplayer checkpoint per character and enables Load Remote Save. Disabled by default."))
            .ConfigureEntryMenu(CloudSaves_EnableId, ModSettingsMenuCapabilities.None);
    }

    private static void ConfigureLocalSavesSection(ModSettingsSectionBuilder section)
    {
        section.WithTitle(ModSettingsText.Literal("Local Save Management"))
            .WithDescription(ModSettingsText.Literal(
                "Each AP seed keeps its checkpoints, multiplayer campaigns, run graphs and unsent checks on this computer until you forget it."))
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddButton(
                LocalSaves_ForgetUnplayedId,
                ModSettingsText.Literal($"Seeds not played in {LocalSaveManagement.UnplayedDays} days"),
                ModSettingsText.Literal("Forget"),
                host => LocalSaveManagement.ShowForgetConfirmation(onlyUnplayed: true, host.RequestRefresh),
                description: ModSettingsText.Literal(
                    "Deletes the local data of every AP seed you have not played for a while. You see the list before anything is deleted."))
            .ConfigureEntryMenu(LocalSaves_ForgetUnplayedId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(LocalSaves_ForgetUnplayedId, LocalSaveManagement.CanForget)
            .AddButton(
                LocalSaves_ForgetOthersId,
                ModSettingsText.Literal("All seeds except the connected one"),
                ModSettingsText.Literal("Forget"),
                host => LocalSaveManagement.ShowForgetConfirmation(onlyUnplayed: false, host.RequestRefresh),
                description: ModSettingsText.Literal(
                    "Deletes the local data of every AP seed but the one you are connected to. AP server cloud saves are kept."))
            .ConfigureEntryMenu(LocalSaves_ForgetOthersId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(LocalSaves_ForgetOthersId, LocalSaveManagement.CanForget)
            .AddButton(
                LocalSaves_OpenFolderId,
                ModSettingsText.Literal("Local AP data folder"),
                ModSettingsText.Literal("Open"),
                _ => LocalSaveManagement.OpenFolder(),
                description: ModSettingsText.Literal(
                    "Opens the folder with every seed's data, plus saved recap images and run exports."))
            .ConfigureEntryMenu(LocalSaves_OpenFolderId, ModSettingsMenuCapabilities.None);
    }

    private static void ConfigureRelicRewardsSection(ModSettingsSectionBuilder section)
    {
        section
            .WithTitle(ModSettingsText.Literal("Relic Rewards"))
            .WithDescription(
                ModSettingsText.Literal("Configure Relic availability for future runs.")
            )
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddToggle(
                RelicRewards_OverrideId,
                ModSettingsText.Literal("Override AP Relic Availability"),
                CreateBinding(
                    static settings => settings.OverrideRelicRewardsAvailableAnytime,
                    static (settings, value) =>
                    {
                        // Start an override from the slot's value instead of a stale local value.
                        if (value && !settings.OverrideRelicRewardsAvailableAnytime)
                        {
                            settings.RelicRewardsAvailableAnytime =
                                ArchipelagoClient.Settings?.RelicRewardsAvailableAnytime
                                ?? settings.RelicRewardsAvailableAnytime;
                        }

                        settings.OverrideRelicRewardsAvailableAnytime = value;
                    }
                ),
                ModSettingsText.Literal(
                    "Use a local value instead of the one supplied by the Archipelago slot."
                )
            )
            .ConfigureEntryMenu(
                RelicRewards_OverrideId,
                ModSettingsMenuCapabilities.None
            )
            .AddIntSlider(
                RelicRewards_AvailableAnytimeId,
                ModSettingsText.Literal("Relics Available Anytime"),
                CreateBinding(
                    static settings => settings.OverrideRelicRewardsAvailableAnytime
                        ? settings.RelicRewardsAvailableAnytime
                        : ArchipelagoClient.Settings?.RelicRewardsAvailableAnytime
                            ?? settings.RelicRewardsAvailableAnytime,
                    static (settings, value) => settings.RelicRewardsAvailableAnytime = value
                ),
                minValue: 0,
                maxValue: 10,
                step: 1,
                description: ModSettingsText.Literal(
                    "Overrides the AP slot setting for new runs. Does not affect the current run."
                )
            )
            .ConfigureEntryMenu(
                RelicRewards_AvailableAnytimeId,
                ModSettingsMenuCapabilities.None
            )
            .WithEntryEnabledWhen(
                RelicRewards_AvailableAnytimeId,
                IsRelicRewardsOverrideEnabled
            );
    }

    private static void ConfigureCardRewardsSection(ModSettingsSectionBuilder section)
    {
        section
            .WithTitle(ModSettingsText.Literal("Card Rewards"))
            .WithDescription(
                ModSettingsText.Literal("Configure how AP menu card rewards are opened.")
            )
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddToggle(
                CardRewards_OverrideStrictId,
                ModSettingsText.Literal("Override AP Strict Card Rewards"),
                CreateBinding(
                    static settings => settings.OverrideStrictCardRewards,
                    static (settings, value) =>
                    {
                        // Start an override from the slot's value instead of a stale local value.
                        if (value && !settings.OverrideStrictCardRewards)
                        {
                            settings.StrictCardRewards =
                                ArchipelagoClient.Settings?.StrictCardRewards
                                ?? settings.StrictCardRewards;
                        }

                        settings.OverrideStrictCardRewards = value;
                    }
                ),
                ModSettingsText.Literal(
                    "Use a local value instead of the one supplied by the Archipelago slot."
                )
            )
            .ConfigureEntryMenu(CardRewards_OverrideStrictId, ModSettingsMenuCapabilities.None)
            .AddToggle(
                CardRewards_StrictId,
                ModSettingsText.Literal("Strict Card Rewards"),
                CreateBinding(
                    static settings => settings.OverrideStrictCardRewards
                        ? settings.StrictCardRewards
                        : ArchipelagoClient.Settings?.StrictCardRewards
                            ?? settings.StrictCardRewards,
                    static (settings, value) => settings.StrictCardRewards = value
                ),
                ModSettingsText.Literal(
                    "Harder: opening an AP card reward locks the others until you take a card or Discard it. Skip, the map, the deck and closing the menu keep it for later. Applies the next time the AP menu opens."
                )
            )
            .ConfigureEntryMenu(CardRewards_StrictId, ModSettingsMenuCapabilities.None)
            .WithEntryEnabledWhen(CardRewards_StrictId, IsStrictCardRewardsOverrideEnabled);
    }

    private static void ConfigureRunModifiersSection(ModSettingsSectionBuilder section)
    {
        // Share one parent binding so flipping the override toggle refreshes every modifier switch.
        var rootBinding = CreateBinding(
            static settings => (Override: settings.OverrideRunModifiers, Modifiers: settings.RunModifiers.ToList()),
            static (settings, value) =>
            {
                settings.OverrideRunModifiers = value.Override;
                settings.RunModifiers = value.Modifiers;
            });

        section
            .WithTitle(ModSettingsText.Literal("Run Modifiers"))
            .WithDescription(ModSettingsText.Literal(
                "Choose which Run Modifiers apply to new runs, including multiplayer when you host. Continuing a run keeps the modifiers it started with."))
            .Collapsible(startCollapsed: !StoredSettings.OverrideRunModifiers)
            .WithMenuCapabilities(ModSettingsMenuCapabilities.None)
            .AddToggle(
                RunModifiers_OverrideId,
                ModSettingsText.Literal("Override AP Run Modifiers"),
                ModSettingsBindings.Project(
                    rootBinding,
                    RunModifiers_OverrideId,
                    static state => state.Override,
                    static (state, value) =>
                    {
                        // Start an override from the connected slot's modifiers instead of an empty or stale list.
                        List<string> modifiers = value && !state.Override && ArchipelagoClient.Settings is { } slot
                            ? slot.RunModifiers.ToList()
                            : state.Modifiers;
                        return (value, modifiers);
                    }),
                ModSettingsText.Literal(
                    "Use local toggles instead of the Run Modifiers supplied by the Archipelago slot."))
            .ConfigureEntryMenu(RunModifiers_OverrideId, ModSettingsMenuCapabilities.None);

        foreach (ApRunModifiers.RunModifierEntry modifier in ApRunModifiers.All)
        {
            string entryId = $"run_modifier_{modifier.OptionName}";
            string optionName = modifier.OptionName;
            section
                .AddToggle(
                    entryId,
                    ModSettingsText.Literal(modifier.Title),
                    ModSettingsBindings.Project(
                        rootBinding,
                        entryId,
                        state =>
                        {
                            IReadOnlyCollection<string> active = state.Override
                                ? state.Modifiers
                                : ArchipelagoClient.Settings?.RunModifiers ?? state.Modifiers;
                            return active.Contains(optionName);
                        },
                        (state, enabled) =>
                        {
                            var updated = state.Modifiers
                                .Where(name => !string.Equals(name, optionName, StringComparison.Ordinal))
                                .ToList();
                            if (enabled)
                                updated.Add(optionName);
                            return (state.Override, updated);
                        }),
                    ModSettingsText.Literal(modifier.Description))
                .ConfigureEntryMenu(entryId, ModSettingsMenuCapabilities.None)
                .WithEntryEnabledWhen(entryId, IsRunModifiersOverrideEnabled);
        }
    }

    #endregion

    #region Helper Functions

    /// <summary>
    /// Local Check to use in-settings only for determining if Death Link overrides are enabled or not.
    /// Do NOT use this outside of this class - if you want to check if Death Link is overridden, use
    /// <see cref="ArchipelagoClient.LocalSettings"/>
    /// </summary>
    private static bool IsDeathLinkOverriden() => StoredSettings.OverrideDeathLinkOptions;

    private static bool IsRelicRewardsOverrideEnabled() => StoredSettings.OverrideRelicRewardsAvailableAnytime;

    private static bool IsStrictCardRewardsOverrideEnabled() => StoredSettings.OverrideStrictCardRewards;

    private static bool IsRunModifiersOverrideEnabled() => StoredSettings.OverrideRunModifiers;

    private static ClientSettings StoredSettings =>
        RitsuLibFramework.GetDataStore(ModEntry.ModId).Get<ClientSettings>("apsettings");

    /// <summary>
    /// Factory Pattern for Settings Binding
    /// </summary>
    private static ModSettingsValueBinding<ClientSettings, TValue> CreateBinding<TValue>(
        Func<ClientSettings, TValue> getter,
        Action<ClientSettings, TValue> setter
    )
    {
        return new ModSettingsValueBinding<ClientSettings, TValue>(
            ModEntry.ModId,
            "apsettings",
            SaveScope.Global,
            getter,
            setter
        );
    }

    #endregion
}
