using Godot;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace StS2AP.Patches
{
    /// <summary>
    /// Splits the merchant shop into independent vanilla and AP-check pages.
    /// </summary>
    public static class Patches_ShopPages
    {
        private static Control? _toApPageButton;
        private static Control? _toVanillaButton;
        private static bool _isCoordinatingClose;
        private static int _navigationBlockDepth;

        #region Page Spawning

        /// <summary>
        /// When the vanilla merchant page finishes Initialize(), spawns a second copy of
        /// the same scene parked off-screen and binds it to the AP-only inventory.
        /// </summary>
        [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.Initialize))]
        public static class SpawnApPage
        {
            private const string SpawnedMeta = "StS2AP_ApPageSpawned";
            private static bool _isSpawning;

            [HarmonyPostfix]
            public static void Postfix(NMerchantInventory __instance, MerchantInventory inventory, MerchantDialogueSet dialogue)
            {
                // AP_MP: AP shop pages wait for owner-only slots and synchronized purchases.
                // Initializing the AP page below runs this postfix again, hence _isSpawning.
                if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.Shops)
                    || _isSpawning
                    || !Patches_ShopSanity.TryGetApInventory(inventory, out MerchantInventory apInventory)
                    || __instance.HasMeta(SpawnedMeta))
                {
                    return;
                }
                __instance.SetMeta(SpawnedMeta, true);

                _isSpawning = true;
                NMerchantInventory? apPage = null;
                try
                {
                    ShopPageUtility.Reset();
                    _toApPageButton = null;
                    _toVanillaButton = null;

                    string? scenePath = __instance.SceneFilePath;
                    if (string.IsNullOrEmpty(scenePath))
                    {
                        LogUtility.Error("ShopPages: vanilla merchant inventory has no SceneFilePath, can't duplicate it.");
                        return;
                    }

                    PackedScene? scene = ResourceLoader.Load<PackedScene>(scenePath);
                    if (scene == null)
                    {
                        LogUtility.Error($"ShopPages: failed to (re)load merchant inventory scene at {scenePath}.");
                        return;
                    }

                    apPage = scene.Instantiate<NMerchantInventory>();
                    Node commonParent = __instance.GetParent();
                    commonParent.AddChildSafely(apPage);
                    apPage.Initialize(apInventory, dialogue);

                    // Top-level so the exit buttons stay put while the pages slide.
                    __instance._backButton.TopLevel = true;
                    apPage._backButton.TopLevel = true;

                    // Card removal is vanilla-only, so hide the AP page's copy of it.
                    if (apPage._cardRemovalNode is { } removal)
                    {
                        removal.Visible = false;
                        removal.MouseFilter = Control.MouseFilterEnum.Ignore;
                    }

                    AddNavButtons(commonParent, __instance, apPage);
                    ShopPageUtility.Register(__instance, apPage);

                    foreach (MerchantEntry entry in inventory.AllEntries.Concat(apInventory.AllEntries))
                    {
                        entry.OnMerchantInventoryUpdated();
                    }

                    TaskHelper.RunSafely(ParkApPageOffscreen(__instance, apPage));
                    TaskHelper.RunSafely(ShopPageButtons.PositionEdgeButtonsDeferred(__instance, commonParent, _toApPageButton, _toVanillaButton));
                }
                catch (System.Exception ex)
                {
                    // The AP page is optional presentation. Never let a duplicate-scene or
                    // fake-entry failure abort NMerchantRoom._Ready and strand the run behind
                    // the room-transition blackout.
                    LogUtility.Error(
                        "ShopPages: AP page initialization failed; removing the partial AP "
                            + $"page and continuing with the vanilla shop. {ex}"
                    );

                    ShopPageUtility.Reset();
                    _toApPageButton?.QueueFreeSafely();
                    _toVanillaButton?.QueueFreeSafely();
                    apPage?.QueueFreeSafely();
                    _toApPageButton = null;
                    _toVanillaButton = null;
                }
                finally
                {
                    _isSpawning = false;
                }
            }

            private static void AddNavButtons(Node commonParent, NMerchantInventory vanillaPage, NMerchantInventory apPage)
            {
                _toApPageButton = ShopPageButtons.BuildNavButton(vanillaPage, "AP Checks >", ShopPageButtons.NextPageHotkeys, () =>
                {
                    ShopPageUtility.ShowApPage();
                    SyncNavButtonsToFrontPage();
                });
                if (_toApPageButton is NBackButton apArrow)
                {
                    ShopPageButtons.ConfigureApNavArtwork(apArrow);
                    ShopPageButtons.FlipButtonArtwork(apArrow);
                }
                commonParent.AddChildSafely(_toApPageButton);
                _toApPageButton.Visible = false;

                _toVanillaButton = ShopPageButtons.BuildNavButton(apPage, "< Shop", ShopPageButtons.PreviousPageHotkeys, () =>
                {
                    ShopPageUtility.ShowVanillaPage();
                    SyncNavButtonsToFrontPage();
                });
                if (_toVanillaButton is NBackButton shopArrow)
                {
                    ShopPageButtons.TintNavArrow(shopArrow, ShopPageButtons.ShopNavArrowColor, "shop");
                    ShopPageButtons.TintShopNavBackground(shopArrow);
                }
                commonParent.AddChildSafely(_toVanillaButton);
                _toVanillaButton.Visible = false;
            }

            private static async Task ParkApPageOffscreen(NMerchantInventory vanillaPage, NMerchantInventory apPage)
            {
                await vanillaPage.ToSignal(vanillaPage.GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!GodotObject.IsInstanceValid(vanillaPage) || !GodotObject.IsInstanceValid(apPage))
                {
                    return;
                }
                apPage.Position = vanillaPage.Position + new Vector2(vanillaPage.Size.X, 0f);
                ShopPageUtility.RecordHomePositions();
            }
        }

        #endregion

        #region Open with vanilla

        // 0.113 split the room into a standard and a Blitz one, each with its own OpenInventory.
#if STS2_AT_LEAST_0_113_0
        [HarmonyPatch(typeof(NStandardMerchantRoom), nameof(NStandardMerchantRoom.OpenInventory))]
#else
        [HarmonyPatch(typeof(NMerchantRoom), nameof(NMerchantRoom.OpenInventory))]
#endif
        public static class OpenApPageAlongsideVanilla
        {
            [HarmonyPostfix]
            public static void Postfix() => OpenApPage();
        }

#if STS2_AT_LEAST_0_113_0
        /// <summary>
        /// A Blitz merchant in a standard run (Blitz Merchant Chance) sells Shop Sanity checks on
        /// the same AP page, beside its offers.
        /// </summary>
        [HarmonyPatch(typeof(NBlitzMerchantRoom), nameof(NBlitzMerchantRoom.OpenInventory))]
        public static class OpenApPageAlongsideBlitzOffers
        {
            [HarmonyPostfix]
            public static void Postfix() => OpenApPage();
        }
#endif

        private static void OpenApPage()
        {
            // AP_MP: AP shop presentation follows the synchronized purchase gate.
            if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.Shops))
                return;

            if (ShopPageUtility.TryGetLivePages(out _, out var apPage) && !apPage.IsOpen)
            {
                apPage.Open();
            }
        }

        /// <summary>
        /// The game reports the shop's own inventory as the current screen whenever the shop
        /// is open, and every inventory that is not current turns off focus for its slots. The
        /// AP page is a second inventory, so with keyboard or controller its checks could never
        /// be selected, and focus resets landed on vanilla slots slid off screen. Report the AP
        /// page while it is in front.
        /// </summary>
        [HarmonyPatch(typeof(ActiveScreenContext), nameof(ActiveScreenContext.GetCurrentScreen))]
        public static class ReportFrontApPageAsCurrentScreen
        {
            [HarmonyPostfix]
            public static void Postfix(ref IScreenContext? __result)
            {
                if (!ShopPageUtility.IsApPageFront || !ReferenceEquals(__result, ShopPageUtility.VanillaPageInstance))
                {
                    return;
                }

                NMerchantInventory? apPage = ShopPageUtility.ApPageInstance;
                if (apPage != null && GodotObject.IsInstanceValid(apPage) && apPage.IsOpen)
                {
                    __result = apPage;
                }
            }
        }

        // Each page turns its exit button on when it becomes the current screen and off when it
        // stops being current. Both buttons sit at the same spot and either one closes both pages,
        // so keep only the vanilla one, which then stays put while the pages slide.
        [HarmonyPatch]
        public static class KeepSingleExitButton
        {
            [HarmonyTargetMethods]
            static IEnumerable<MethodBase> TargetMethods() =>
                new[]
                {
                    nameof(NMerchantInventory.OnActiveScreenUpdated),
                    nameof(NMerchantInventory.BlockInput),
                    nameof(NMerchantInventory.UnblockInput),
                }.Select(name => AccessTools.DeclaredMethod(typeof(NMerchantInventory), name));

            [HarmonyPostfix]
            public static void Postfix(NMerchantInventory __instance)
            {
                if (!ShopPageUtility.TryGetLivePages(out var vanillaPage, out var apPage)
                    || (!ReferenceEquals(__instance, vanillaPage) && !ReferenceEquals(__instance, apPage)))
                {
                    return;
                }

                apPage._backButton.Disable();

                // While either page blocks input for a purchase, its blocker sits on top of every
                // hotkey; enabling the button then would push Esc above it.
                ActiveScreenContext screens = ActiveScreenContext.Instance;
                bool shopIsCurrent = vanillaPage.IsOpen && (screens.IsCurrent(vanillaPage) || screens.IsCurrent(apPage));
                vanillaPage._backButton.SetEnabled(
                    shopIsCurrent && !vanillaPage._isInputBlocked && !apPage._isInputBlocked);
            }
        }

        /// <summary>
        /// Shows the nav button for the page behind the one in front. Keyed off IsApPageFront
        /// rather than which page's Open() just fired: both pages call Open() independently,
        /// which raced.
        /// </summary>
        private static void SyncNavButtonsToFrontPage()
        {
            if (_navigationBlockDepth > 0
                || !ShopPageUtility.TryGetLivePages(out var vanillaPage, out var apPage)
                || !vanillaPage.IsOpen
                || !apPage.IsOpen)
            {
                HideNavButtons();
                return;
            }

            bool apInFront = ShopPageUtility.IsApPageFront;
            Control? buttonToEnable = apInFront ? _toVanillaButton : _toApPageButton;
            if (buttonToEnable != null && GodotObject.IsInstanceValid(buttonToEnable))
            {
                ShopPageButtons.EnableNavButton(buttonToEnable);
                buttonToEnable.GetParent()?.MoveChild(buttonToEnable, -1);
            }

            ShopPageButtons.DisableAndHideNavButton(apInFront ? _toApPageButton : _toVanillaButton);
        }

        private static void HideNavButtons()
        {
            ShopPageButtons.DisableAndHideNavButton(_toApPageButton);
            ShopPageButtons.DisableAndHideNavButton(_toVanillaButton);
        }

        internal static void BeginNavigationBlock()
        {
            _navigationBlockDepth++;
            HideNavButtons();
        }

        internal static void EndNavigationBlock()
        {
            _navigationBlockDepth = Math.Max(0, _navigationBlockDepth - 1);
            if (_navigationBlockDepth > 0)
            {
                return;
            }

            if (ShopPageUtility.TryGetLivePages(out var vanillaPage, out var apPage)
                && vanillaPage.IsOpen
                && !apPage.IsOpen)
            {
                apPage.Open();
            }

            SyncNavButtonsToFrontPage();
        }

        /// <summary>
        /// When the merchant inventory page opens, play the native slide-in animation for the corresponding button.
        /// </summary>
        [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.Open))]
        public static class AnimateNavButtonsOnOpen
        {
            [HarmonyPostfix]
            public static void Postfix()
            {
                SyncNavButtonsToFrontPage();
            }
        }

        /// <summary>
        /// Treats the two inventory nodes as one screen. Closing either page closes its
        /// still-open peer, then restores the canonical vanilla-front positions.
        /// </summary>
        [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.Close))]
        public static class CoordinatePageClose
        {
            [HarmonyPostfix]
            public static void Postfix(NMerchantInventory __instance)
            {
                if (_isCoordinatingClose || !IsShopPage(__instance))
                {
                    return;
                }
                NMerchantInventory? peerPage = ReferenceEquals(__instance, ShopPageUtility.VanillaPageInstance)
                    ? ShopPageUtility.ApPageInstance
                    : ShopPageUtility.VanillaPageInstance;

                _isCoordinatingClose = true;
                try
                {
                    if (peerPage != null && GodotObject.IsInstanceValid(peerPage) && peerPage.IsOpen)
                    {
                        peerPage.Close();
                    }
                }
                catch (System.Exception ex)
                {
                    LogUtility.Error($"ShopPages: failed to close the peer inventory page. {ex}");
                }
                finally
                {
                    HideNavButtons();
                    ShopPageUtility.ResetToVanillaPage();
                    _isCoordinatingClose = false;
                }
            }
        }

        private static bool IsShopPage(object? inventory) =>
            inventory != null
            && (ReferenceEquals(inventory, ShopPageUtility.VanillaPageInstance)
                || ReferenceEquals(inventory, ShopPageUtility.ApPageInstance));

        #endregion

        #region Per-Slot Visibility Filter

        /// <summary>
        /// Merchant slots route both controller FocusEntered and hitbox MouseEntered
        /// through the same OnFocus method. With both shop pages open, focus restoration
        /// can deliver both signals before an unfocus, and the base method then tries to
        /// add the same owner to NHoverTipSet's active dictionary twice.
        /// </summary>
        [HarmonyPatch(typeof(NMerchantSlot), nameof(NMerchantSlot.OnFocus))]
        public static class SuppressDuplicateSlotFocus
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantSlot __instance) =>
                !(__instance._isHovered && IsShopPage(__instance._merchantRug));
        }

        /// <summary>Each page shows only its own kind of entry: AP checks or real stock.</summary>
        [HarmonyPatch]
        public static class PageFilter
        {
            [HarmonyTargetMethods]
            static IEnumerable<MethodBase> TargetMethods() =>
                new[] { typeof(NMerchantCard), typeof(NMerchantRelic), typeof(NMerchantPotion) }
                    .Select(slot => AccessTools.DeclaredMethod(slot, nameof(NMerchantCard.UpdateVisual)));

            [HarmonyPostfix]
            public static void Postfix(NMerchantSlot __instance)
            {
                if (!ShopPageUtility.HasPages
                    || !__instance.Entry.IsStocked
                    || __instance._merchantRug is not NMerchantInventory rug)
                {
                    return;
                }

                bool belongsOnThisPage = Patches_ShopSanity.IsApSlot(__instance.Entry)
                    == ReferenceEquals(rug, ShopPageUtility.ApPageInstance);
                __instance.Visible = belongsOnThisPage;
                __instance.MouseFilter = belongsOnThisPage ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
            }
        }

        #endregion

        #region Duplicate-Reaction Guard

        [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.OnPurchaseCompleted))]
        public static class SuppressInactivePageReaction
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantInventory __instance) =>
                !ShopPageUtility.HasPages
                || ReferenceEquals(__instance, ShopPageUtility.ApPageInstance) == ShopPageUtility.IsApPageFront;
        }

        #endregion
    }
}
