using Godot;
using Newtonsoft.Json;
using StS2AP.UI.RunGraph;
using StS2AP.Utils;

namespace StS2AP.UI
{
    /// <summary>
    /// Static class that creates and manages the Archipelago connection UI overlay.
    /// All UI is created programmatically from C# since we cannot modify Godot assets directly.
    /// </summary>
    public static class ArchipelagoConnectionUI
    {
        private static Control? _rootPanel;
        private static LineEdit? _slotNameInput;
        private static LineEdit? _urlInput;
        private static LineEdit? _passwordInput;
        private static Button? _connectButton;
        private static Button? _closeButton;
        private static Label? _statusLabel;
        // True while the label shows the progress of an attempt started from this form,
        // rather than a result or an error.
        private static bool _statusShowsProgress;

        /// <summary>
        /// Injects the Archipelago connection UI into the current scene tree.
        /// Should be called when the main menu is ready.
        /// </summary>
        public static void InjectUI(
            string? serverOverride = null,
            string? slotNameOverride = null)
        {
            try
            {
                if (!OverlayUi.TryGetSceneRoot("the connection UI", out Window? root))
                    return;

                // Don't build the UI if it's already present, just make sure it's visible
                if (_rootPanel != null && GodotObject.IsInstanceValid(_rootPanel))
                {
                    // reset the button's, this previously didn't happen during a disconnect
                    SetStatus("");
                    SetConnectButtonEnabled(true);
                    SetCloseButtonEnabled(true);
                    ApplyConnectionOverrides(serverOverride, slotNameOverride);
                    _rootPanel.Visible = true;
                    FocusFirstInput();
                    return;
                }

                // Create the UI
                _rootPanel = CreateUI();
                ApplyConnectionOverrides(serverOverride, slotNameOverride);

                // Add to the root as a CanvasLayer so it renders on top
                var canvasLayer = new CanvasLayer();
                canvasLayer.Name = "ArchipelagoUILayer";
                canvasLayer.Layer = 100; // High layer to render on top
                canvasLayer.AddChild(_rootPanel);
                root.AddChild(canvasLayer);

                ConfigureKeyboardNavigation();
                FocusFirstInput();

                LogUtility.Success("Archipelago connection UI injected successfully");
            }
            catch (Exception ex)
            {
                LogUtility.Error($"Failed to inject Archipelago UI: {ex.Message}");
            }
        }

        /// <summary>
        /// Applies process-local developer launch values after loading the shared cached form.
        /// These values are persisted only if the user presses Connect.
        /// </summary>
        private static void ApplyConnectionOverrides(
            string? serverOverride,
            string? slotNameOverride)
        {
            if (!string.IsNullOrWhiteSpace(serverOverride) && _urlInput != null)
                _urlInput.Text = serverOverride;
            if (!string.IsNullOrWhiteSpace(slotNameOverride) && _slotNameInput != null)
                _slotNameInput.Text = slotNameOverride;
        }

        internal static void CancelPendingAttempt()
        {
            ArchipelagoClient.ConnectionStateChanged -= OnConnectionResult;
            SetConnectButtonEnabled(true);
            SetCloseButtonEnabled(true);
            SetStatus("");
            Hide();
        }

        /// <summary>
        /// Shows the connection UI
        /// </summary>
        public static void Show()
        {
            if (_rootPanel != null && GodotObject.IsInstanceValid(_rootPanel))
            {
                _rootPanel.Visible = true;
                FocusFirstInput();
            }
        }

        /// <summary>
        /// Hides the connection UI, returns to the main menu
        /// </summary>
        public static void Hide()
        {
            // Hide the Connection UI
            if (_rootPanel != null && GodotObject.IsInstanceValid(_rootPanel))
            {
                _rootPanel.Visible = false;
            }
        }

        /// <summary>
        /// Updates the status label text
        /// </summary>
        public static void SetStatus(string status)
        {
            _statusShowsProgress = false;
            if (_statusLabel != null && GodotObject.IsInstanceValid(_statusLabel))
            {
                _statusLabel.Text = status;
            }
        }

        /// <summary>
        /// Shows the current step of a connection attempt started from this form. Does nothing
        /// once the form shows a result or an error, or for automatic reconnects.
        /// </summary>
        internal static void ShowConnectProgress(string status)
        {
            if (_statusShowsProgress && _statusLabel != null && GodotObject.IsInstanceValid(_statusLabel))
                _statusLabel.Text = status;
        }

        /// <summary>
        /// Enables or disables the connect button
        /// </summary>
        public static void SetConnectButtonEnabled(bool enabled)
        {
            if (_connectButton != null && GodotObject.IsInstanceValid(_connectButton))
            {
                _connectButton.Disabled = !enabled;
            }
        }

        /// <summary>
        /// Enables or disables the close button
        /// </summary>
        public static void SetCloseButtonEnabled(bool enabled)
        {
            if (_closeButton != null && GodotObject.IsInstanceValid(_closeButton))
            {
                _closeButton.Disabled = !enabled;
                _closeButton.Text = enabled && ArchipelagoClient.State is
                    ConnectionState.Connecting or ConnectionState.Reconnecting
                        ? "Cancel connection" : "Close";
            }
        }

        private static Control CreateUI()
        {
            // A dark overlay over the whole screen, with the form centered on it.
            var root = new Control { Name = "ArchipelagoConnectionUI", MouseFilter = Control.MouseFilterEnum.Stop };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

            var overlay = new ColorRect
            {
                Name = "Overlay",
                Color = new Color(0, 0, 0, 0.7f),
                MouseFilter = Control.MouseFilterEnum.Stop,
            };
            overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            root.AddChild(overlay);

            var centerContainer = new CenterContainer { Name = "CenterContainer", MouseFilter = Control.MouseFilterEnum.Ignore };
            centerContainer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            root.AddChild(centerContainer);

            var panel = new PanelContainer { Name = "MainPanel", CustomMinimumSize = new Vector2(400, 300) };
            panel.AddThemeStyleboxOverride("panel",
                RunGraphStyle.Box(new Color(0.1f, 0.1f, 0.15f, 0.95f), Gold, radius: 8, margin: 20, borderWidth: 2));
            centerContainer.AddChild(panel);

            var vbox = new VBoxContainer { Name = "ContentVBox" };
            vbox.AddThemeConstantOverride("separation", 15);
            panel.AddChild(vbox);

            var title = new Label
            {
                Name = "Title",
                Text = "Archipelago Connection",
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            title.AddThemeFontSizeOverride("font_size", 24);
            title.AddThemeColorOverride("font_color", new Color(0.9f, 0.75f, 0.3f));
            vbox.AddChild(title);

            var separator = new HSeparator();
            separator.AddThemeConstantOverride("separation", 10);
            vbox.AddChild(separator);

            var cachedData = ConnectionData.Load();
            vbox.AddChild(CreateLabeledInput("Slot Name:", "Enter your slot name...", "SlotNameInput", cachedData.SlotName, out _slotNameInput));
            vbox.AddChild(CreateLabeledInput("Server URL:", "archipelago.gg:38281", "UrlInput", cachedData.Connection, out _urlInput));
            vbox.AddChild(CreateLabeledInput("Password:", "(optional)", "PasswordInput", cachedData.Password, out _passwordInput, isSecret: true));

            vbox.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });

            var buttonContainer = new HBoxContainer { Name = "ButtonContainer", Alignment = BoxContainer.AlignmentMode.Center };
            buttonContainer.AddThemeConstantOverride("separation", 20);
            vbox.AddChild(buttonContainer);

            _closeButton = CreateStyledButton("Close", "CloseButton", new Color(0.5f, 0.5f, 0.5f));
            _closeButton.Pressed += OnCloseButtonPressed;
            buttonContainer.AddChild(_closeButton);

            _connectButton = CreateStyledButton("Connect", "ConnectButton", new Color(0.2f, 0.6f, 0.3f));
            _connectButton.Pressed += OnConnectButtonPressed;
            buttonContainer.AddChild(_connectButton);

            _statusLabel = new Label { Name = "StatusLabel", Text = "", HorizontalAlignment = HorizontalAlignment.Center };
            _statusShowsProgress = false;
            _statusLabel.AddThemeFontSizeOverride("font_size", 14);
            _statusLabel.AddThemeColorOverride("font_color", new Color(0.7f, 0.7f, 0.7f));
            vbox.AddChild(_statusLabel);

            return root;
        }

        private static readonly Color Gold = new(0.8f, 0.6f, 0.2f, 1f);

        private static Control CreateLabeledInput(
            string labelText, string placeholder, string name, string text, out LineEdit lineEdit, bool isSecret = false)
        {
            var container = new VBoxContainer();
            container.AddThemeConstantOverride("separation", 5);

            var label = new Label { Text = labelText };
            label.AddThemeFontSizeOverride("font_size", 16);
            label.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));
            container.AddChild(label);

            lineEdit = new LineEdit
            {
                PlaceholderText = placeholder,
                CustomMinimumSize = new Vector2(350, 35),
                Secret = isSecret,
            };
            lineEdit.TextSubmitted += OnInputSubmitted;
            lineEdit.AddThemeStyleboxOverride("normal",
                RunGraphStyle.Box(new Color(0.15f, 0.15f, 0.2f, 1f), new Color(0.4f, 0.4f, 0.5f, 1f), radius: 4, margin: 8));
            lineEdit.AddThemeStyleboxOverride("focus",
                RunGraphStyle.Box(new Color(0.18f, 0.18f, 0.25f, 1f), Gold, radius: 4, margin: 8, borderWidth: 2));
            lineEdit.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f));
            lineEdit.AddThemeColorOverride("font_placeholder_color", new Color(0.5f, 0.5f, 0.5f));
            lineEdit.AddThemeFontSizeOverride("font_size", 16);
            container.AddChild(lineEdit);

            lineEdit.Name = name;
            lineEdit.Text = text;
            return container;
        }

        /// <summary>
        /// Defines the Tab and Shift+Tab order for every interactive control.
        /// </summary>
        private static void ConfigureKeyboardNavigation()
        {
            var focusOrder = GetFocusOrder();
            if (focusOrder == null)
            {
                return;
            }

            for (var i = 0; i < focusOrder.Length; i++)
            {
                var control = focusOrder[i];
                var previous = focusOrder[(i - 1 + focusOrder.Length) % focusOrder.Length];
                var next = focusOrder[(i + 1) % focusOrder.Length];

                control.FocusMode = Control.FocusModeEnum.All;
                control.FocusPrevious = previous.GetPath();
                control.FocusNext = next.GetPath();
                control.GuiInput += OnKeyboardInput;
            }
        }

        private static Control[]? GetFocusOrder()
        {
            if (_slotNameInput == null || _urlInput == null || _passwordInput == null ||
                _connectButton == null || _closeButton == null)
            {
                return null;
            }

            return
            [
                _slotNameInput,
                _urlInput,
                _passwordInput,
                _connectButton,
                _closeButton,
            ];
        }

        /// <summary>
        /// The base game routes keyboard actions through MegaInput and leaves Godot's
        /// standard UI actions unbound, so handle this overlay's keys locally.
        /// </summary>
        private static void OnKeyboardInput(InputEvent inputEvent)
        {
            if (inputEvent is not InputEventKey keyEvent)
            {
                return;
            }

            var isTab = keyEvent.Keycode is Key.Tab or Key.Backtab;
            var isEnter = keyEvent.Keycode is Key.Enter or Key.KpEnter;
            var isEscape = keyEvent.Keycode == Key.Escape;
            if (!isTab && !isEnter && !isEscape)
            {
                return;
            }

            var viewport = _rootPanel?.GetViewport();

            if (keyEvent.Pressed && !keyEvent.Echo && viewport != null)
            {
                if (isTab)
                {
                    var focusOrder = GetFocusOrder();
                    if (focusOrder != null)
                    {
                        var currentIndex = Array.IndexOf(focusOrder, viewport.GuiGetFocusOwner());
                        if (currentIndex >= 0)
                        {
                            var moveBackward = keyEvent.ShiftPressed || keyEvent.Keycode == Key.Backtab;
                            var direction = moveBackward ? -1 : 1;
                            var nextIndex = (currentIndex + direction + focusOrder.Length) % focusOrder.Length;
                            focusOrder[nextIndex].GrabFocus();
                        }
                    }
                }
                else if (isEnter && viewport.GuiGetFocusOwner() is Button focusedButton &&
                    (ReferenceEquals(focusedButton, _connectButton) || ReferenceEquals(focusedButton, _closeButton)) &&
                    !focusedButton.Disabled)
                {
                    focusedButton.EmitSignal(BaseButton.SignalName.Pressed);
                }
                else if (isEscape && _closeButton != null && GodotObject.IsInstanceValid(_closeButton) &&
                    !_closeButton.Disabled)
                {
                    _closeButton.EmitSignal(BaseButton.SignalName.Pressed);
                }
            }

            // Match the game's explicit navigation handlers: do not let this key leak to
            // the hidden submenu or other global input listeners after the overlay handles it.
            viewport?.SetInputAsHandled();
        }

        private static void FocusFirstInput()
        {
            if (_slotNameInput != null && GodotObject.IsInstanceValid(_slotNameInput))
            {
                _slotNameInput.GrabFocus();
            }
        }

        private static void OnInputSubmitted(string _)
        {
            if (_connectButton != null && GodotObject.IsInstanceValid(_connectButton) && !_connectButton.Disabled)
            {
                _connectButton.EmitSignal(BaseButton.SignalName.Pressed);
            }
        }

        private static Button CreateStyledButton(string text, string name, Color baseColor)
        {
            // Enter already submits the form through OnKeyboardInput, so only Space presses here.
            var button = ApButtonInput.PressOnGameInput(new Button(), confirm: false);
            button.Text = text;
            button.CustomMinimumSize = new Vector2(120, 40);

            StyleBoxFlat Style(Color background) =>
                RunGraphStyle.Box(background, background, radius: 6, margin: 10, borderWidth: 0);
            button.AddThemeStyleboxOverride("normal", Style(baseColor));
            button.AddThemeStyleboxOverride("hover", Style(baseColor.Lightened(0.2f)));
            button.AddThemeStyleboxOverride("pressed", Style(baseColor.Darkened(0.2f)));
            button.AddThemeStyleboxOverride("disabled", Style(new Color(0.3f, 0.3f, 0.3f, 0.5f)));

            button.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f));
            button.AddThemeColorOverride("font_hover_color", new Color(1f, 1f, 1f));
            button.AddThemeColorOverride("font_pressed_color", new Color(0.9f, 0.9f, 0.9f));
            button.AddThemeColorOverride("font_disabled_color", new Color(0.5f, 0.5f, 0.5f));
            button.AddThemeFontSizeOverride("font_size", 16);

            button.Name = name;
            return button;
        }

        /// <summary>
        /// Fires when "Connect" is pressed, handles connecting to Archipelago
        /// </summary>
        private static void OnConnectButtonPressed()
        {
            if (ArchipelagoClient.State != ConnectionState.Disconnected)
                return;
            var slotName = _slotNameInput?.Text ?? "";
            var url = _urlInput?.Text ?? "";
            var password = _passwordInput?.Text ?? "";

            // Validates the Slot Name
            if (string.IsNullOrWhiteSpace(slotName))
            {
                SetStatus("Please enter a slot name");
                return;
            }

            // Validates a URL is present
            if (string.IsNullOrWhiteSpace(url))
            {
                SetStatus("Please enter a server URL");
                return;
            }

            if (!ArchipelagoClient.CanLeaveSlot && ArchipelagoClient.Settings != null
                && !string.Equals(slotName, ArchipelagoClient.PlayerName, StringComparison.Ordinal))
            {
                SetStatus("Return to the main menu and disconnect before changing AP slots.");
                return;
            }
            if (ArchipelagoClient.CanLeaveSlot && ArchipelagoClient.HasSlotConnection)
            {
                // A failed/offline attempt may have left this form open with the old slot's
                // caches. Apply the same departure boundary before a home-screen retry.
                if (!ArchipelagoClient.TryLeaveSlot())
                    return;
                Show();
                ArchipelagoNotificationUI.InjectUI();
            }

            // Begin Connecting
            LogUtility.Info($"Connect pressed - Slot: {slotName}, URL: {url}");
            SetStatus("Connecting...");
            _statusShowsProgress = true;
            SetConnectButtonEnabled(false);
            SetCloseButtonEnabled(ArchipelagoClient.CanLeaveSlot);
            ArchipelagoClient.ServerAddress = url;
            ArchipelagoClient.ServerPassword = password;
            ArchipelagoClient.PlayerName = slotName;

            // A connection attempt has exactly one terminal result. Remove any
            // stale registration defensively before subscribing for this attempt.
            ArchipelagoClient.ConnectionStateChanged -= OnConnectionResult;
            ArchipelagoClient.ConnectionStateChanged += OnConnectionResult;
            ArchipelagoClient.Connect();
            SetCloseButtonEnabled(ArchipelagoClient.CanLeaveSlot);

            var connectionData = new ConnectionData()
            {
                SlotName = slotName,
                Connection = url,
                Password = password,
            };
            connectionData.Save();
        }

        /// <summary>
        /// Fires on when a connection attempt to Archipelago completes
        /// </summary>
        private static void OnConnectionResult(ConnectionState state)
        {
            if (state is not ConnectionState.Connected and not ConnectionState.Disconnected)
            {
                return;
            }

            // Connected and Disconnected are terminal results for this attempt.
            // Do not let this callback accumulate across retries or reconnects.
            ArchipelagoClient.ConnectionStateChanged -= OnConnectionResult;

            // Did we connect?
            if (state == ConnectionState.Connected)
            {
                // Set status
                SetStatus("Connected successfully!");

                // Hide the connection UI
                Hide();

                // Normal login is connection-only and returns to the main menu. The explicit
                // developer fast-multiplayer harness is the sole auto-continuation path.
                ApFastMpLaunchController.TryResumeAfterApPrepared();
            }
            // We failed to connect
            else if (state == ConnectionState.Disconnected)
            {
                if (_statusLabel == null || !GodotObject.IsInstanceValid(_statusLabel) || _statusShowsProgress)
                    SetStatus("Failed to connect. Please check your details and try again.");
                SetConnectButtonEnabled(true);
                SetCloseButtonEnabled(true);
            }
        }

        /// <summary>
        /// Fires when the Close button is pressed
        /// </summary>
        private static void OnCloseButtonPressed()
        {
            if (ArchipelagoClient.State is ConnectionState.Connecting or ConnectionState.Reconnecting)
            {
                ArchipelagoClient.TryLeaveSlot();
                return;
            }
            Hide();
        }

        private class ConnectionData
        {
            private static string ConnectionFile => ApStorageLayout.ConnectionFile(ApLocalStorage.Root);
            public string SlotName { get; set; } = "Player1";
            public string Connection { get; set; } = "archipelago.gg:38281";
            public string Password { get; set; } = "";

            public static ConnectionData Load()
            {
                try
                {
                    string path = ConnectionFile;
                    if (!File.Exists(path))
                        return new ConnectionData();
                    var connectionData = JsonConvert.DeserializeObject<ConnectionData>(File.ReadAllText(path));
                    return connectionData ?? new ConnectionData();
                }
                catch(Exception ex)
                {
                    LogUtility.Error($"Failed to read connection data from disk {ex.Message}");
                    return new ConnectionData();
                }
            }

            public void Save()
            {
                try
                {
                    ApStorageLayout.WriteAtomically(ConnectionFile, JsonConvert.SerializeObject(this));
                }
                catch(Exception ex)
                {
                    LogUtility.Error($"Failed to save connection data to disk {ex.Message}");
                }
            }
        }
    }
}
