using Godot;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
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
    /// Splits the merchant shop into independent vanilla and AP-check pages. The draft shop builds its
    /// own page buttons with the helpers here.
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
            private static bool _isSpawning;

            [HarmonyPostfix]
            public static void Postfix(NMerchantInventory __instance, MerchantInventory inventory, MerchantDialogueSet dialogue)
            {
                // AP_MP: AP shop pages wait for owner-only slots and synchronized purchases.
                if (!MultiplayerSupport.IsFeatureEnabled(MultiplayerFeature.Shops))
                    return;

                if (_isSpawning)
                {
                    return;
                }

                if (!Patches_ShopSanity.TryGetApInventory(inventory, out MerchantInventory apInventory))
                {
                    return;
                }

                if (__instance.HasMeta("StS2AP_ApPageSpawned"))
                {
                    return;
                }
                __instance.SetMeta("StS2AP_ApPageSpawned", true);

                _isSpawning = true;
                NMerchantInventory? spawnedApPage = null;
                Control? spawnedToApButton = null;
                Control? spawnedToVanillaButton = null;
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

                    NMerchantInventory apPage = scene.Instantiate<NMerchantInventory>();
                    spawnedApPage = apPage;
                    __instance.GetParent().AddChildSafely(apPage);
                    apPage.Initialize(apInventory, dialogue);

                    // Top-level so the exit buttons stay put while the pages slide.
                    if (ShopPageButtons.FindDescendant<NBackButton>(__instance) is { } vanillaExit)
                        vanillaExit.TopLevel = true;
                    if (ShopPageButtons.FindDescendant<NBackButton>(apPage) is { } apExit)
                        apExit.TopLevel = true;

                    // Card removal is vanilla-only, so hide the AP page's copy of it.
                    NMerchantCardRemoval? apPageRemoval = apPage.GetAllSlots().OfType<NMerchantCardRemoval>().FirstOrDefault();
                    if (apPageRemoval != null)
                    {
                        apPageRemoval.Visible = false;
                        apPageRemoval.MouseFilter = Control.MouseFilterEnum.Ignore;
                        LogUtility.Info("ShopPages: hid AP page's card removal slot.");
                    }
                    else
                    {
                        LogUtility.Error("ShopPages: couldn't find a card removal slot on the AP page to hide.");
                    }

                    Node commonParent = __instance.GetParent();

                    _toApPageButton = spawnedToApButton = ShopPageButtons.BuildNavButton(__instance, "AP Checks >", ShopPageButtons.NextPageHotkeys, () =>
                    {
                        ShopPageUtility.ShowApPage();
                        SyncNavButtonsToFrontPage();
                    });

                    if (_toApPageButton is NBackButton apRealButton)
                    {
                        ShopPageButtons.ConfigureApNavArtwork(apRealButton);
                        ShopPageButtons.FlipButtonArtwork(apRealButton);
                    }
                    commonParent.AddChildSafely(_toApPageButton);
                    _toApPageButton.Visible = false;

                    _toVanillaButton = spawnedToVanillaButton = ShopPageButtons.BuildNavButton(apPage, "< Shop", ShopPageButtons.PreviousPageHotkeys, () =>
                    {
                        ShopPageUtility.ShowVanillaPage();
                        SyncNavButtonsToFrontPage();
                    });
                    if (_toVanillaButton is NBackButton shopRealButton)
                    {
                        ShopPageButtons.TintNavArrow(shopRealButton, ShopPageButtons.ShopNavArrowColor, "shop");
                        ShopPageButtons.TintShopNavBackground(shopRealButton);
                    }
                    commonParent.AddChildSafely(_toVanillaButton);
                    _toVanillaButton.Visible = false;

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
                    QueueFreeIfValid(spawnedToApButton);
                    QueueFreeIfValid(spawnedToVanillaButton);
                    QueueFreeIfValid(spawnedApPage);
                    _toApPageButton = null;
                    _toVanillaButton = null;
                }
                finally
                {
                    _isSpawning = false;
                }
            }

            private static void QueueFreeIfValid(Node? node)
            {
                if (node != null && GodotObject.IsInstanceValid(node))
                {
                    node.QueueFreeSafely();
                }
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

            NMerchantInventory? apPage = ShopPageUtility.ApPageInstance;
            if (ShopPageUtility.HasPages && apPage != null && GodotObject.IsInstanceValid(apPage) && !apPage.IsOpen)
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
                if (ShopPageUtility.HasPages
                    && ShopPageUtility.TryGetLivePages(out var vanillaPage, out var apPage)
                    && (ReferenceEquals(__instance, vanillaPage) || ReferenceEquals(__instance, apPage)))
                {
                    KeepVanillaExitButtonOnly(vanillaPage, apPage);
                }
            }
        }

        private static void KeepVanillaExitButtonOnly(NMerchantInventory vanillaPage, NMerchantInventory apPage)
        {
            if (apPage._backButton.IsEnabled)
            {
                apPage._backButton.Disable();
            }

            // While either page blocks input for a purchase, its blocker sits on top of every
            // hotkey; enabling the button then would push Esc above it.
            ActiveScreenContext screens = ActiveScreenContext.Instance;
            bool shopIsCurrent = vanillaPage.IsOpen && (screens.IsCurrent(vanillaPage) || screens.IsCurrent(apPage));
            bool exitAvailable = shopIsCurrent && !vanillaPage._isInputBlocked && !apPage._isInputBlocked;
            if (exitAvailable && !vanillaPage._backButton.IsEnabled)
            {
                vanillaPage._backButton.Enable();
            }
            else if (!exitAvailable && vanillaPage._backButton.IsEnabled)
            {
                vanillaPage._backButton.Disable();
            }
        }

        /// <summary>
        /// Shows whichever nav button matches the page currently in front (per
        /// ShopPageUtility.IsApPageFront) and hides the other. Keyed off IsApPageFront
        /// rather than which page's Open() just fired, since both pages call Open()
        /// independently and that turned into a race.
        /// </summary>
        private static void SyncNavButtonsToFrontPage()
        {
            if (!ShopPageUtility.HasPages)
            {
                return;
            }

            if (_navigationBlockDepth > 0)
            {
                ShopPageButtons.DisableAndHideNavButton(_toApPageButton);
                ShopPageButtons.DisableAndHideNavButton(_toVanillaButton);
                return;
            }

            if (!ShopPageUtility.TryGetLivePages(out var vanillaPage, out var apPage)
                || !vanillaPage.IsOpen
                || !apPage.IsOpen)
            {
                ShopPageButtons.DisableAndHideNavButton(_toApPageButton);
                ShopPageButtons.DisableAndHideNavButton(_toVanillaButton);
                return;
            }

            bool isApPageFront = ShopPageUtility.IsApPageFront;
            Control? buttonToEnable = isApPageFront ? _toVanillaButton : _toApPageButton;
            Control? buttonToDisable = isApPageFront ? _toApPageButton : _toVanillaButton;

            if (buttonToEnable != null && GodotObject.IsInstanceValid(buttonToEnable))
            {
                ShopPageButtons.EnableNavButton(buttonToEnable);
                buttonToEnable.GetParent()?.MoveChild(buttonToEnable, -1);
            }

            ShopPageButtons.DisableAndHideNavButton(buttonToDisable);
        }

        internal static void BeginNavigationBlock()
        {
            _navigationBlockDepth++;
            ShopPageButtons.DisableAndHideNavButton(_toApPageButton);
            ShopPageButtons.DisableAndHideNavButton(_toVanillaButton);
        }

        internal static void EndNavigationBlock()
        {
            if (_navigationBlockDepth > 0)
            {
                _navigationBlockDepth--;
            }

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
                if (_isCoordinatingClose || !TryGetPeerPage(__instance, out NMerchantInventory? peerPage))
                {
                    return;
                }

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
                    ShopPageButtons.DisableAndHideNavButton(_toApPageButton);
                    ShopPageButtons.DisableAndHideNavButton(_toVanillaButton);
                    ShopPageUtility.ResetToVanillaPage();
                    _isCoordinatingClose = false;
                }
            }

            private static bool TryGetPeerPage(NMerchantInventory instance, out NMerchantInventory? peerPage)
            {
                if (ReferenceEquals(instance, ShopPageUtility.VanillaPageInstance))
                {
                    peerPage = ShopPageUtility.ApPageInstance;
                    return true;
                }

                if (ReferenceEquals(instance, ShopPageUtility.ApPageInstance))
                {
                    peerPage = ShopPageUtility.VanillaPageInstance;
                    return true;
                }

                peerPage = null;
                return false;
            }
        }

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
            public static bool Prefix(NMerchantSlot __instance)
            {
                if (!ShopPageUtility.HasPages
                    || __instance._merchantRug is not NMerchantInventory rug
                    || (!ReferenceEquals(rug, ShopPageUtility.VanillaPageInstance)
                        && !ReferenceEquals(rug, ShopPageUtility.ApPageInstance)))
                {
                    return true;
                }

                return !__instance._isHovered;
            }
        }

        private static void ApplyPageFilter(NMerchantSlot slot)
        {
            if (!ShopPageUtility.HasPages)
            {
                return;
            }
            if (!slot.Entry.IsStocked)
            {
                return;
            }
            if (slot._merchantRug is not NMerchantInventory rug)
            {
                return;
            }

            bool onApPage = ReferenceEquals(rug, ShopPageUtility.ApPageInstance);
            bool isApSlot = Patches_ShopSanity.IsApSlot(slot.Entry);
            bool belongsOnThisPage = isApSlot == onApPage;

            slot.Visible = belongsOnThisPage;
            slot.MouseFilter = belongsOnThisPage ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        }

        [HarmonyPatch]
        public static class PageFilter
        {
            [HarmonyTargetMethods]
            static IEnumerable<MethodBase> TargetMethods() =>
                new[] { typeof(NMerchantCard), typeof(NMerchantRelic), typeof(NMerchantPotion) }
                    .Select(slot => AccessTools.DeclaredMethod(slot, nameof(NMerchantCard.UpdateVisual)));

            [HarmonyPostfix]
            public static void Postfix(NMerchantSlot __instance) => ApplyPageFilter(__instance);
        }

        #endregion

        #region Duplicate-Reaction Guard

        [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.OnPurchaseCompleted))]
        public static class SuppressInactivePageReaction
        {
            [HarmonyPrefix]
            public static bool Prefix(NMerchantInventory __instance)
            {
                if (!ShopPageUtility.HasPages)
                {
                    return true;
                }
                bool isApPageInstance = ReferenceEquals(__instance, ShopPageUtility.ApPageInstance);
                return isApPageInstance == ShopPageUtility.IsApPageFront;
            }
        }

        #endregion
    }
}
