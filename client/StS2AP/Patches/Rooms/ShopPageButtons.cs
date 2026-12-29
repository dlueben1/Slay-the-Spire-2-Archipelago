using Godot;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace StS2AP.Patches
{
    /// <summary>
    /// The side arrows that switch between two merchant pages, used by the AP shop page and the
    /// draft shop.
    /// </summary>
    public static class ShopPageButtons
    {
        private const string ApNavIconPath = "res://images/APIcon.png";
        private const string HsvShaderPath = "res://shaders/hsv.gdshader";
        private static readonly Color ApNavArrowColor = new("62D68B");
        internal static readonly Color ShopNavArrowColor = new("86B8CC");
        private static Texture2D? _apNavIconTexture;
        private static Shader? _hsvShader;

        /// <summary>
        /// Prevents NBackButton's OnWindowChange from resetting show/hide positions back to bottom-left
        /// </summary>
        [HarmonyPatch(typeof(NBackButton), nameof(NBackButton.OnWindowChange))]
        public static class SuppressBackButtonWindowChange
        {
            [HarmonyPrefix]
            public static bool Prefix(NBackButton __instance) =>
                PageSwitchHotkeys(__instance) == null;
        }

        // The page buttons are copies of the back button, whose Esc hotkey would close the
        // shop (and once soft-locked it). They use the game's tab keys instead, as Settings
        // and Run History do: Q/F in keyboard-only mode, LB/RB on a controller.
        internal static readonly string[] NextPageHotkeys = [MegaInput.viewExhaustPileAndTabRight];
        internal static readonly string[] PreviousPageHotkeys = [MegaInput.viewDeckAndTabLeft];

        private static readonly ConditionalWeakTable<NBackButton, string[]> PageButtonHotkeys = new();

        private static string[]? PageSwitchHotkeys(NBackButton button) =>
            PageButtonHotkeys.TryGetValue(button, out string[]? hotkeys) ? hotkeys : null;

        [HarmonyPatch(typeof(NBackButton), nameof(NBackButton.Hotkeys), MethodType.Getter)]
        public static class UsePageSwitchHotkeys
        {
            [HarmonyPostfix]
            public static void Postfix(NBackButton __instance, ref string[] __result)
            {
                if (PageSwitchHotkeys(__instance) is string[] hotkeys)
                {
                    __result = hotkeys;
                }
            }
        }

        /// <summary>
        /// The back button always shows the Esc icon, whatever its hotkeys are, so the page
        /// buttons would advertise a key that closes the shop.
        /// </summary>
        [HarmonyPatch(typeof(NBackButton), nameof(NBackButton.ControllerIconHotkey), MethodType.Getter)]
        public static class ShowPageSwitchHotkeyIcon
        {
            [HarmonyPostfix]
            public static void Postfix(NBackButton __instance, ref string __result)
            {
                if (PageSwitchHotkeys(__instance) is string[] hotkeys)
                {
                    __result = hotkeys[0];
                }
            }
        }

        /// <summary>
        /// Waits a frame before reading button.Size / ContentScaleSize, since both are
        /// unreliable during room pre-warm.
        /// </summary>
        internal static async Task PositionEdgeButtonsDeferred(NMerchantInventory vanillaPage, Node commonParent, Control? toApButton, Control? toVanillaButton)
        {
            await vanillaPage.ToSignal(vanillaPage.GetTree(), SceneTree.SignalName.ProcessFrame);

            if (toApButton != null && GodotObject.IsInstanceValid(toApButton))
            {
                PositionEdgeButton(toApButton, commonParent, onRight: true);
            }
            if (toVanillaButton != null && GodotObject.IsInstanceValid(toVanillaButton))
            {
                PositionEdgeButton(toVanillaButton, commonParent, onRight: false);
            }
        }

        /// <summary>
        /// A page button made from the back button under <paramref name="searchRoot"/>. It answers
        /// to <paramref name="hotkeys"/> instead of Esc.
        /// </summary>
        internal static Control BuildNavButton(
            Node searchRoot, string fallbackText, string[] hotkeys, System.Action onPressed)
        {
            // %BackButton is a required child of the merchant inventory scene (_Ready fetches it
            // with GetNode), so the template is always present; only its scene file can fail.
            NBackButton template = FindDescendant<NBackButton>(searchRoot)!;
            if (string.IsNullOrEmpty(template.SceneFilePath))
            {
                LogUtility.Error("ShopPages: existing NBackButton has no SceneFilePath, falling back to a plain button.");
            }
            else if (ResourceLoader.Load<PackedScene>(template.SceneFilePath) is not { } scene)
            {
                LogUtility.Error($"ShopPages: failed to load back button scene at {template.SceneFilePath}, falling back to a plain button.");
            }
            else
            {
                NBackButton realButton = scene.Instantiate<NBackButton>();
                PageButtonHotkeys.Add(realButton, hotkeys);
                realButton.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => onPressed()));

                LogUtility.Info($"ShopPages: successfully reused NBackButton for '{fallbackText}'.");
                return realButton;
            }

            Button fallback = new Button
            {
                Text = fallbackText,
                CustomMinimumSize = new Vector2(160f, 60f),
                Visible = false
            };
            fallback.Pressed += onPressed;
            return fallback;
        }

        internal static T? FindDescendant<T>(Node root) where T : class
        {
            foreach (Node child in root.GetChildren())
            {
                if (child is T match)
                {
                    return match;
                }
                T? found = FindDescendant<T>(child);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private static void PositionEdgeButton(Control button, Node commonParent, bool onRight)
        {
            // Measure commonParent directly rather than the window, since the merchant
            // panel isn't guaranteed to span the full window.
            Vector2 windowSize = commonParent is Control commonControl && commonControl.Size.X > 0f && commonControl.Size.Y > 0f
                ? commonControl.Size
                : button.GetWindow()?.ContentScaleSize ?? new Vector2I(1920, 1080);

            Vector2 size = button.Size;
            if (size.X <= 0f || size.Y <= 0f)
            {
                // Matches back_button.tscn's baked rect, not a rough guess.
                size = new Vector2(200f, 110f);
            }

            const float edgeMargin = 30f;
            float xPos = onRight ? windowSize.X - size.X - edgeMargin : edgeMargin;
            float yPos = (windowSize.Y / 2f) - (size.Y / 2f);

            Vector2 targetShowPos = new Vector2(xPos, yPos);
            Vector2 hideOffset = onRight ? new Vector2(250f, 0f) : new Vector2(-250f, 0f);

            if (button is NBackButton backButton)
            {
                // Override the internal show/hide positions so the button doesn't
                // reset to its vanilla bottom-left spot.
                backButton._showPos = targetShowPos;
                backButton._hidePos = targetShowPos + hideOffset;

                // _Ready() already started a hide tween toward the old _hidePos; kill
                // it now that we own positioning, or it'll fight the line below.
                if (backButton._moveTween is Tween staleTween)
                {
                    staleTween.Kill();
                }

                backButton.GlobalPosition = targetShowPos + hideOffset;
            }
            else
            {
                button.CustomMinimumSize = size;
                button.Size = size;
                button.GlobalPosition = targetShowPos;
            }
        }

        internal static void FlipButtonArtwork(NBackButton button)
        {
            foreach (string childName in new[] { "Outline", "Image" })
            {
                if (button.GetNodeOrNull(childName) is Control child)
                {
                    float pivotX = (button.Size.X + child.OffsetRight - child.OffsetLeft) / 2f;
                    float pivotY = (button.Size.Y + child.OffsetBottom - child.OffsetTop) / 2f;
                    child.PivotOffset = new Vector2(pivotX, pivotY);
                    child.Scale = new Vector2(-1f, child.Scale.Y);
                }
                else
                {
                    LogUtility.Error($"ShopPages: couldn't find '{childName}' on the AP-checks button to flip, it may render pointing the wrong way.");
                }
            }

            // The keyboard/controller hotkey icon lives inside the mirrored artwork, which
            // would show its key label backwards. Mirror it back around its own centre.
            if (FindDescendant<NHotkeyIcon>(button) is NHotkeyIcon hotkeyIcon && IsMirroredWithin(hotkeyIcon, button))
            {
                hotkeyIcon.PivotOffset = hotkeyIcon.Size / 2f;
                hotkeyIcon.Resized += () => hotkeyIcon.PivotOffset = hotkeyIcon.Size / 2f;
                hotkeyIcon.Scale = new Vector2(-hotkeyIcon.Scale.X, hotkeyIcon.Scale.Y);
            }
        }

        private static bool IsMirroredWithin(Control control, Control root)
        {
            bool mirrored = false;
            for (Node? node = control.GetParent(); node != null && !ReferenceEquals(node, root); node = node.GetParent())
            {
                if (node is Control ancestor && ancestor.Scale.X < 0f)
                {
                    mirrored = !mirrored;
                }
            }
            return mirrored;
        }

        /// <summary>
        /// Keeps the native arrow, hover outline, focus handling, and slide animation while
        /// making the AP destination unmistakable with a green arrow and AP flower badge.
        /// </summary>
        internal static void ConfigureApNavArtwork(NBackButton button)
        {
            if (!TintNavArrow(button, ApNavArrowColor, "AP checks"))
            {
                return;
            }

            _apNavIconTexture ??= ResourceLoader.Load<Texture2D>(
                ApNavIconPath,
                null,
                ResourceLoader.CacheMode.Reuse);
            if (_apNavIconTexture == null)
            {
                LogUtility.Error($"ShopPages: failed to load AP navigation icon at {ApNavIconPath}.");
                return;
            }

            Vector2 buttonSize = button.Size;
            if (buttonSize.X <= 0f || buttonSize.Y <= 0f)
            {
                // Matches back_button.tscn's baked rect while the scene is still
                // waiting for its first layout pass.
                buttonSize = new Vector2(200f, 110f);
            }

            float iconSize = Mathf.Min(44f, buttonSize.Y * 0.4f);
            var apIcon = new TextureRect
            {
                Name = "ArchipelagoShopNavIcon",
                Texture = _apNavIconTexture,
                // Mirror the badge to the plaque's right side, clear of the
                // native directional arrow.
                Position = new Vector2(
                    buttonSize.X - iconSize - (buttonSize.X * 0.01f),
                    ((buttonSize.Y - iconSize) / 2f) - 4f),
                Size = new Vector2(iconSize, iconSize),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            button.AddChildSafely(apIcon);
        }

        internal static bool TintNavArrow(NBackButton button, Color tint, string destination)
        {
            if (button.GetNodeOrNull<CanvasItem>("Image/Icon") is not CanvasItem arrow)
            {
                LogUtility.Error($"ShopPages: couldn't find 'Image/Icon' on the {destination} navigation button, so its arrow tint was not applied.");
                return false;
            }

            arrow.SelfModulate = tint;
            return true;
        }

        internal static void TintShopNavBackground(NBackButton button)
        {
            if (button.GetNodeOrNull<TextureRect>("Image") is not TextureRect background)
            {
                LogUtility.Error("ShopPages: couldn't find 'Image' on the shop navigation button, so its background was not recolored.");
                return;
            }

            _hsvShader ??= ResourceLoader.Load<Shader>(
                HsvShaderPath,
                null,
                ResourceLoader.CacheMode.Reuse);
            if (_hsvShader == null)
            {
                LogUtility.Error($"ShopPages: failed to load the navigation background shader at {HsvShaderPath}.");
                return;
            }

            var material = new ShaderMaterial
            {
                Shader = _hsvShader,
            };
            // Shift the native red plaque toward blue while retaining its painted
            // texture, shadows, hover outline, and cream arrow artwork.
            material.SetShaderParameter("h", 0.34f);
            material.SetShaderParameter("s", 0.8f);
            material.SetShaderParameter("v", 0.9f);
            background.Material = material;
        }

        internal static void EnableNavButton(Control button)
        {
            button.Visible = true;
            button.MouseFilter = Control.MouseFilterEnum.Stop;

            if (button is NBackButton realButton)
            {
                realButton.Enable();
            }
            else if (button is Button fallbackButton)
            {
                fallbackButton.Disabled = false;
            }
        }

        internal static void DisableAndHideNavButton(Control? button)
        {
            if (button == null || !GodotObject.IsInstanceValid(button))
            {
                return;
            }

            if (button is NBackButton realButton)
            {
                realButton.Disable();
            }
            else if (button is Button fallbackButton)
            {
                fallbackButton.Disabled = true;
            }

            button.MouseFilter = Control.MouseFilterEnum.Ignore;
            button.Visible = false;
        }
    }
}
