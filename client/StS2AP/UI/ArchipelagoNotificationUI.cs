using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Nodes.Debug;
using StS2AP.Utils;
using STS2RitsuLib;

namespace StS2AP.UI
{
    /// <summary>
    /// Static class that creates and manages the Archipelago notification UI.
    /// Displays a stack of notifications in the upper left corner beside a speaker icon.
    /// </summary>
    public static class ArchipelagoNotificationUI
    {
        private static Control? _rootPanel;
        private static CanvasLayer? _canvasLayer;
        private static HBoxContainer? _notificationContainer;
        private static Control? _speakerContainer;
        private static Control? _dialogueTail;
        private static TextureRect? _speakerIcon;
        private static SceneTree? _sceneTree;
        private static readonly List<ToastSlot> _slots = new();

        /// <summary>
        /// A reusable bubble. These are built once because every MegaRichTextLabel that enters
        /// the tree logs a theme-font complaint, and a long session would otherwise add hundreds.
        /// </summary>
        private sealed class ToastSlot(PanelContainer panel, MegaRichTextLabel label)
        {
            public PanelContainer Panel { get; } = panel;
            public MegaRichTextLabel Label { get; } = label;
            public long? ToastId { get; set; }
            public string Text { get; set; } = "";
        }

        // UI Constants
        private const float IconSize = 64f;
        private const float BubblePadding = 12f;
        private const float LeftOffset = 16f;
        private const float TopOffset = 154f;
        private const int FontSize = 24;
        private const float TailWidth = 16f;
        private const float BubbleWidth = 480f;
        private const float BubbleGap = 6f;
        private const float SlideSpeed = 14f;
        private const int MaxDevConsoleParagraphs = 1000;

        /// <summary>
        /// Whether the UI is currently visible
        /// </summary>
        public static bool IsVisible => _rootPanel?.Visible ?? false;

        #region UI Injection

        /// <summary>
        /// Injects the Archipelago notification UI into the current scene tree.
        /// Should be called when the user successfully connects to the Archipelago server.
        /// </summary>
        public static void InjectUI()
        {
            try
            {
                // Get the scene tree root
                var sceneTree = Engine.GetMainLoop() as SceneTree;
                if (sceneTree == null)
                {
                    LogUtility.Error("Failed to get SceneTree - cannot inject notification UI");
                    return;
                }

                var root = sceneTree.Root;
                if (root == null)
                {
                    LogUtility.Error("Failed to get root node - cannot inject notification UI");
                    return;
                }

                // Don't build the UI if it's already present
                if (_rootPanel != null && IsInstanceValid(_rootPanel))
                {
                    StartProcessing(sceneTree);
                    return;
                }

                // Create the UI
                _rootPanel = CreateUI();

                // Add to the root as a CanvasLayer so it renders on top
                _canvasLayer = new CanvasLayer();
                _canvasLayer.Name = "ArchipelagoNotificationLayer";
                _canvasLayer.Layer = 101; // Above the connection UI layer
                _canvasLayer.AddChild(_rootPanel);
                root.AddChild(_canvasLayer);

                // This UI is attached to the scene-tree root and outlives NRun, so it is
                // also the appropriate owner for processing notifications in every scene.
                StartProcessing(sceneTree);

                // Load the desired ancient as the announcer icon
                UpdateSpeakerIcon();

                LogUtility.Success("Archipelago notification UI injected successfully");
            }
            catch (Exception ex)
            {
                LogUtility.Error($"Failed to inject Archipelago notification UI: {ex.Message}");
            }
        }

        /// <summary>
        /// Removes the UI from the scene tree
        /// </summary>
        public static void RemoveUI()
        {
            StopProcessing();

            if (_canvasLayer != null && IsInstanceValid(_canvasLayer))
            {
                _canvasLayer.QueueFree();
                _canvasLayer = null;
                _rootPanel = null;
                _notificationContainer = null;
                _speakerContainer = null;
                _dialogueTail = null;
                _speakerIcon = null;
                _slots.Clear();
            }
        }

        #endregion

        private static void StartProcessing(SceneTree sceneTree)
        {
            if (_sceneTree == sceneTree)
            {
                return;
            }

            StopProcessing();
            _sceneTree = sceneTree;
            _sceneTree.ProcessFrame += CheckAndHandleNotification;
        }

        private static void StopProcessing()
        {
            if (_sceneTree == null)
            {
                return;
            }

            _sceneTree.ProcessFrame -= CheckAndHandleNotification;
            _sceneTree = null;
        }

        #region Speaker Icon Management

        /// <summary>
        /// Updates the speaker icon based on the current announcer setting.
        /// Can be called at any time - will handle cases where UI is not yet injected.
        /// </summary>
        public static void UpdateSpeakerIcon()
        {
            // If the UI hasn't been injected yet, there's nothing to update
            if (_speakerIcon == null || !IsInstanceValid(_speakerIcon))
            {
                LogUtility.Error($"AP: FAILED TO RUN!");
                return;
            }

            try
            {
                // Get the current announcer setting
                var store = RitsuLibFramework.GetDataStore(ModEntry.ModId);
                var settings = store.Get<ClientSettings>("apsettings");
                var announcer = settings.Announcer?.ToLower() ?? "neow";

                // Load the appropriate icon texture
                var iconPath = $"res://images/ui/run_history/{announcer}.png";
                _speakerIcon.Texture = GD.Load<Texture2D>(iconPath);

                LogUtility.Debug($"AP: Updated notification speaker icon to: {announcer}");
            }
            catch (Exception ex)
            {
                LogUtility.Warn(
                    $"Failed to update speaker icon: {ex.Message}. Falling back to Neow."
                );

                // Fallback to Neow if something goes wrong
                try
                {
                    _speakerIcon.Texture = GD.Load<Texture2D>(
                        "res://images/ui/run_history/neow.png"
                    );
                }
                catch (Exception fallbackEx)
                {
                    LogUtility.Error($"Failed to load fallback Neow icon: {fallbackEx.Message}");
                }
            }
        }

        #endregion

        /// <summary>
        /// Draws the current toasts and forwards dev console messages. Runs every frame.
        /// </summary>
        public static void CheckAndHandleNotification()
        {
            if (_rootPanel == null || !IsInstanceValid(_rootPanel))
                return;

            RenderToasts(_rootPanel, NotificationUtility.AdvanceToasts());

            string? devMessage = NotificationUtility.DequeueDevNotification();
            if (devMessage != null)
            {
                WriteToDevConsole(devMessage);
            }
        }

        private static void RenderToasts(Control rootPanel, IReadOnlyList<VisibleToast> toasts)
        {
            foreach (ToastSlot slot in _slots)
            {
                if (slot.ToastId is long id && !toasts.Any(toast => toast.Id == id))
                {
                    slot.ToastId = null;
                    slot.Panel.Visible = false;
                }
            }

            rootPanel.Visible = toasts.Count > 0;

            float slideWeight = Mathf.Min(1f, (float)rootPanel.GetProcessDeltaTime() * SlideSpeed);
            float targetY = 0f;
            float strongestOpacity = 0f;
            foreach (VisibleToast toast in toasts)
            {
                ToastSlot slot = _slots.Find(candidate => candidate.ToastId == toast.Id)
                    ?? OccupyFreeSlot(toast.Id, targetY);

                if (slot.Text != toast.Text)
                {
                    slot.Text = toast.Text;
                    slot.Label.Text = toast.Text;
                }

                // A free child of a plain Control grows to fit but never shrinks by itself.
                slot.Panel.Size = slot.Panel.GetCombinedMinimumSize();
                slot.Panel.Modulate = new Color(1, 1, 1, toast.Opacity);
                slot.Panel.Position = new Vector2(0, Mathf.Lerp(slot.Panel.Position.Y, targetY, slideWeight));

                targetY += slot.Panel.Size.Y + BubbleGap;
                strongestOpacity = Mathf.Max(strongestOpacity, toast.Opacity);
            }

            var announcerColor = new Color(1, 1, 1, strongestOpacity);
            if (_speakerContainer != null)
                _speakerContainer.Modulate = announcerColor;
            if (_dialogueTail != null)
                _dialogueTail.Modulate = announcerColor;
        }

        private static ToastSlot OccupyFreeSlot(long toastId, float y)
        {
            // NotificationBoard never shows more toasts than there are slots.
            ToastSlot slot = _slots.First(candidate => candidate.ToastId == null);
            slot.ToastId = toastId;
            slot.Text = "";
            slot.Panel.Position = new Vector2(0, y);
            slot.Panel.Visible = true;
            return slot;
        }

        /// <summary>
        /// Writes to the dev console from the main-thread notification processor.
        /// </summary>
        /// <param name="msg"></param>
        private static void WriteToDevConsole(string msg)
        {
            RichTextLabel? outputBuffer = GetDevConsoleBuffer();
            if (outputBuffer != null)
            {
                outputBuffer.AppendText(msg);
                outputBuffer.Newline();

                while (outputBuffer.GetParagraphCount() > MaxDevConsoleParagraphs)
                {
                    if (!outputBuffer.RemoveParagraph(0))
                    {
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Obtains the output buffer in the dev console, if the dev console exists.
        /// </summary>
        /// <returns></returns>
        private static RichTextLabel? GetDevConsoleBuffer()
        {
            try
            {
                var console = NDevConsole.Instance;
                if (console == null)
                {
                    return null;
                }

                return console._outputBuffer;
            }
            catch (Exception ex)
            {
                // Can throw if the dev console isn't instantiated.
                LogUtility.Debug("No dev console" + ex.Message);
            }
            return null;
        }

        /// <summary>
        /// Checks if a GodotObject instance is valid (not null and not freed)
        /// </summary>
        /// <param name="obj">The GodotObject instance to check</param>
        /// <returns>True if the instance is valid, false otherwise</returns>
        private static bool IsInstanceValid(GodotObject obj)
        {
            return GodotObject.IsInstanceValid(obj);
        }

        /// <summary>
        /// Builds the UI from scratch, since we don't have the Godot editor
        /// </summary>
        private static Control CreateUI()
        {
            // Keep the root pinned to the known-good top-left layout. The child
            // container owns the notification's fixed screen-space offset.
            var root = new Control();
            root.Name = "ArchipelagoNotificationUI";
            root.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            root.MouseFilter = Control.MouseFilterEnum.Ignore;

            // Main container for the notification (positioned with offset from top-left)
            _notificationContainer = new HBoxContainer();
            _notificationContainer.Name = "NotificationContainer";
            _notificationContainer.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            _notificationContainer.Position = new Vector2(LeftOffset, TopOffset);
            _notificationContainer.MouseFilter = Control.MouseFilterEnum.Ignore;
            _notificationContainer.AddThemeConstantOverride("separation", 0); // No gap, tail connects them
            root.AddChild(_notificationContainer);

            // Speaker icon container (left side)
            _speakerContainer = CreateSpeakerIcon();
            _notificationContainer.AddChild(_speakerContainer);

            // Tail pointing from the oldest message to the speaker
            _dialogueTail = CreateDialogueTail();
            _notificationContainer.AddChild(_dialogueTail);

            // Toasts are placed by hand so they can slide up as older ones leave
            var bubbleColumn = new Control();
            bubbleColumn.Name = "ArchipelagoBubbleColumn";
            bubbleColumn.CustomMinimumSize = new Vector2(BubbleWidth, IconSize);
            bubbleColumn.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            bubbleColumn.MouseFilter = Control.MouseFilterEnum.Ignore;
            _notificationContainer.AddChild(bubbleColumn);

            _slots.Clear();
            for (int index = 0; index < NotificationBoard.MaxVisible; index++)
            {
                ToastSlot slot = CreateToastSlot(index);
                bubbleColumn.AddChild(slot.Panel);
                _slots.Add(slot);
            }

            // Start hidden until we have a message to show
            root.Visible = false;

            return root;
        }

        /// <summary>
        /// Creates the speaker icon on the left side of the notification.
        /// It will be set to an Ancient of the user's preference when the UI is injected or
        /// the user updates their settings.
        /// </summary>
        private static Control CreateSpeakerIcon()
        {
            // Build the Control
            var container = new Control();
            container.Name = "SpeakerIconContainer";
            container.CustomMinimumSize = new Vector2(IconSize, IconSize);
            container.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            container.MouseFilter = Control.MouseFilterEnum.Ignore;

            // Configure the Control
            _speakerIcon = new TextureRect();
            _speakerIcon.Name = "SpeakerIcon";
            _speakerIcon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _speakerIcon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            _speakerIcon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            _speakerIcon.MouseFilter = Control.MouseFilterEnum.Ignore;
            container.AddChild(_speakerIcon);

            return container;
        }

        /// <summary>
        /// Creates one hidden speech bubble
        /// </summary>
        private static ToastSlot CreateToastSlot(int index)
        {
            var panel = new PanelContainer();
            panel.Name = $"ArchipelagoBubble{index}";
            panel.CustomMinimumSize = new Vector2(BubbleWidth, IconSize);
            panel.MouseFilter = Control.MouseFilterEnum.Ignore;
            panel.Visible = false;

            // Style the bubble like NAncientDialogueLine
            var bubbleStyle = new StyleBoxFlat();
            bubbleStyle.BgColor = new Color(0.18f, 0.15f, 0.25f, 0.95f);
            bubbleStyle.SetBorderWidthAll(0);
            bubbleStyle.SetCornerRadiusAll(8);
            bubbleStyle.ContentMarginLeft = BubblePadding;
            bubbleStyle.ContentMarginRight = BubblePadding;
            bubbleStyle.ContentMarginTop = BubblePadding;
            bubbleStyle.ContentMarginBottom = BubblePadding;
            panel.AddThemeStyleboxOverride("panel", bubbleStyle);

            // Container for centering the text vertically
            var textContainer = new CenterContainer();
            textContainer.Name = "ArchipelagoTextContainer";
            textContainer.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            textContainer.SizeFlagsVertical = Control.SizeFlags.Fill;
            textContainer.MouseFilter = Control.MouseFilterEnum.Ignore;
            panel.AddChild(textContainer);

            // Message label using MegaRichTextLabel (the in-game rich text label with effects support)
            // MegaRichTextLabel defaults to AutoSizeEnabled=true so explicitly set it to false.
            // Notifications instead use a fixed font size and let FitContent grow only their height.
            // MegaCrit's spaghetti code forces AutoSizeEnabled to be false only if you try assign it AFTER
            // FitContent is true, very annoying.
            var label = new MegaRichTextLabel
            {
                Name = "ArchipelagoNotificationLabel",
                CustomMinimumSize = new Vector2(BubbleWidth - BubblePadding * 2, 0),
                SizeFlagsHorizontal = Control.SizeFlags.Fill,
                AutoSizeEnabled = false,
                FitContent = true,
                AutowrapMode = TextServer.AutowrapMode.Word,
                BbcodeEnabled = true,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("normal_font_size", FontSize);

            /// MegaRichTextLabel._Ready() calls AssertThemeFontOverride with ThemeConstants.RichTextLabel.normalFont,
            /// which is the "normal_font" theme property on RichTextLabel.
            ///
            /// Please note: The terminal still complains that we didn't set a "Theme Font", but there won't be a problem
            /// since we apply it right away.
            try
            {
                var font = GD.Load<Font>("res://fonts/kreon_regular.ttf");
                if (font != null)
                {
                    label.AddThemeFontOverride("normal_font", font);
                }
                else
                {
                    LogUtility.Warn("Could not load font res://fonts/kreon_regular.ttf");
                }
            }
            catch (Exception ex)
            {
                LogUtility.Warn($"Failed to load notification label font: {ex.Message}");
            }

            // Attach everything together
            textContainer.AddChild(label);

            return new ToastSlot(panel, label);
        }

        /// <summary>
        /// Creates the dialogue tail that points toward the speaker icon
        /// </summary>
        private static Control CreateDialogueTail()
        {
            // Use a custom drawing control for the tail triangle
            var tailContainer = new Control();
            tailContainer.Name = "DialogueTailLeft";
            tailContainer.CustomMinimumSize = new Vector2(TailWidth, IconSize);
            tailContainer.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
            tailContainer.MouseFilter = Control.MouseFilterEnum.Ignore;

            // We'll use a ColorRect with a custom shape via a Polygon2D
            var tail = new Polygon2D();
            tail.Name = "TailPolygon";

            // Triangle pointing left
            // Points: top-right, bottom-right, middle-left (pointing to speaker)
            float midY = IconSize / 2;
            tail.Polygon = new Vector2[]
            {
                new Vector2(TailWidth, midY - 10), // Top right
                new Vector2(TailWidth, midY + 10), // Bottom right
                new Vector2(0, midY), // Point (left, center)
            };
            tail.Color = new Color(0.18f, 0.15f, 0.25f, 0.95f); // Match bubble background
            tailContainer.AddChild(tail);

            return tailContainer;
        }
    }
}
