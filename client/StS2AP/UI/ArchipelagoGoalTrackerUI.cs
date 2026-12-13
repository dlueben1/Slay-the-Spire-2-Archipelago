using Godot;
using MegaCrit.Sts2.addons.mega_text;
using StS2AP.UI.RunGraph;
using StS2AP.Utils;

namespace StS2AP.UI
{
    /// <summary>
    /// Static class that creates and manages the Archipelago Goal Tracker panel
    /// on the Character Select screen.
    ///
    /// Injected and removed alongside <see cref="ArchipelagoCharTrackerUI"/> via the
    /// <c>CharTrackerPanelPatches</c> in <c>Patches_MainMenuBehavior</c>.
    /// </summary>
    public static class ArchipelagoGoalTrackerUI
    {
        #region Node References

        /// <summary>The root Control node added to the CanvasLayer.</summary>
        private static Control? _rootPanel;

        /// <summary>The CanvasLayer that hosts our panel so it renders on top of the scene.</summary>
        private static CanvasLayer? _canvasLayer;

        /// <summary>
        /// The rich-text label inside the panel where goal content will be written.
        /// Uses <see cref="MegaRichTextLabel"/> to support BBCode and the game's custom text effects.
        /// </summary>
        private static MegaRichTextLabel? _contentLabel;

        #endregion

        #region Constants

        // The game font used throughout the mod for consistency

        // Font size for the goal text
        private const int FontSize = 24;

        // Padding inside the panel
        private const float PanelPadding = 16f;

        // Panel offsets — positioned in the bottom(ish)-left corner of the screen
        private const float PanelLeftOffset   = 220f;
        private const float PanelBottomOffset = 268f;

        // Panel size — kept compact since it only holds a single label
        private const float PanelWidth  = 400f;
        private const float PanelHeight = 70f;

        // Semi-transparent dark background matching ArchipelagoCharTrackerUI
        private static readonly Color PanelBgColor = new Color(0.10f, 0.10f, 0.13f, 0.5f);

        // CanvasLayer rendering order — same layer as ArchipelagoCharTrackerUI
        private const int CanvasLayerIndex = 0;

        #endregion

        #region Public API

        /// <summary>
        /// Injects the goal tracker panel into the scene tree, creating it if it does not yet exist.
        /// Safe to call multiple times — duplicate injection is ignored.
        /// </summary>
        public static void InjectUI()
        {
            try
            {
                if (!OverlayUi.TryGetSceneRoot("the goal tracker UI", out Window? root))
                    return;

                // Avoid rebuilding the UI if it is already present
                if (_rootPanel != null && GodotObject.IsInstanceValid(_rootPanel))
                {
                    Show();
                    return;
                }

                // Build and attach
                _rootPanel = CreateUI();

                _canvasLayer = new CanvasLayer();
                _canvasLayer.Name = "ArchipelagoGoalTrackerLayer";
                _canvasLayer.Layer = CanvasLayerIndex;
                _canvasLayer.AddChild(_rootPanel);
                root.AddChild(_canvasLayer);

                LogUtility.Success("[GoalTracker] Archipelago goal-tracker UI injected successfully");
            }
            catch (Exception ex)
            {
                LogUtility.Error($"[GoalTracker] Failed to inject goal tracker UI: {ex.Message}");
            }
        }

        /// <summary>
        /// Removes the goal tracker panel from the scene tree entirely and resets all node references.
        /// Called when the Character Select screen is closed.
        /// </summary>
        public static void RemoveUI()
        {
            if (_canvasLayer != null && GodotObject.IsInstanceValid(_canvasLayer))
            {
                _canvasLayer.QueueFree();
                _canvasLayer  = null;
                _rootPanel    = null;
                _contentLabel = null;
            }
        }

        /// <summary>
        /// Makes the goal tracker panel visible.
        /// </summary>
        public static void Show()
        {
            if (_rootPanel != null && GodotObject.IsInstanceValid(_rootPanel))
            {
                _rootPanel.Visible = true;
            }
        }

        /// <summary>
        /// Replaces the content displayed inside the goal tracker panel.
        /// Supports full BBCode (including the game's custom [sine], [rainbow], etc. effects).
        /// </summary>
        /// <param name="bbcodeText">BBCode-formatted string to display.</param>
        private static void SetContent(string bbcodeText)
        {
            if (_contentLabel != null && GodotObject.IsInstanceValid(_contentLabel))
            {
                // Re-apply the font size each time — the game sometimes resets theme overrides
                _contentLabel.RemoveThemeFontSizeOverride("normal_font_size");
                _contentLabel.AddThemeFontSizeOverride("normal_font_size", FontSize);

                _contentLabel.Text = bbcodeText;
            }
        }

        /// <summary>
        /// Refreshes the goal progress text based on the current number of goal-achieved characters.
        /// </summary>
        public static void UpdateGoalProgress()
        {
            ArchipelagoSettings? settings = ArchipelagoClient.Settings;
            if (settings == null)
            {
                LogUtility.Error("Cannot update goal progress without AP slot settings.");
                return;
            }
            // Get the number of characters you need to beat the game with. If the value for `NumCharsGoal` is `0`, we need to use the number of characters available
            var charsToGoal = settings.NumCharsGoal > 0 ? settings.NumCharsGoal : settings.TotalCharacters;

            // Update the UI
            SetContent($"[gold]Goal: Slay the Spire with {charsToGoal} Characters[/gold]\nProgress: {GameUtility.GoaledCharactersCount} / {charsToGoal}");
        }

        #endregion

        #region UI Construction

        /// <summary>
        /// Builds the entire panel hierarchy from scratch.
        ///
        /// Layout:
        /// <code>
        ///   Control (root, FullRect)
        ///     └─ PanelContainer  ← semi-transparent background, fixed size, bottom-left anchor
        ///          └─ MegaRichTextLabel  ← goal progress text
        /// </code>
        /// </summary>
        private static Control CreateUI()
        {
            // Every node passes the mouse through, so the tracker never blocks game input.
            var root = new Control { Name = "ArchipelagoGoalTrackerUI", MouseFilter = Control.MouseFilterEnum.Ignore };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

            // Anchored to the bottom-left corner.
            var panel = new PanelContainer
            {
                Name = "GoalTrackerPanel",
                CustomMinimumSize = new Vector2(PanelWidth, PanelHeight),
                AnchorLeft = 0f,
                AnchorRight = 0f,
                AnchorTop = 1f,
                AnchorBottom = 1f,
                OffsetLeft = PanelLeftOffset,
                OffsetRight = PanelLeftOffset + PanelWidth,
                OffsetTop = -(PanelBottomOffset + PanelHeight),
                OffsetBottom = -PanelBottomOffset,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            panel.AddThemeStyleboxOverride("panel",
                RunGraphStyle.Box(PanelBgColor, PanelBgColor, radius: 10, margin: PanelPadding, borderWidth: 0));
            root.AddChild(panel);

            _contentLabel = new MegaRichTextLabel
            {
                Name = "GoalTrackerLabel",
                SizeFlagsHorizontal = Control.SizeFlags.Fill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                FitContent = true,
                AutowrapMode = TextServer.AutowrapMode.Word,
                BbcodeEnabled = true,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };

            // Apply the game font so the text matches the rest of the UI
            OverlayUi.ApplyKreon(_contentLabel, "normal_font", "GoalTracker");

            /// Font size is intentionally NOT set here — MegaRichTextLabel._Ready() fires when the
            /// node enters the tree and resets font size overrides. SetContent() applies it at runtime
            /// after _Ready() has already fired, matching the pattern in ArchipelagoCharTrackerUI.
            _contentLabel.Text = "";

            panel.AddChild(_contentLabel);

            return root;
        }

        #endregion
    }
}
