using System.Diagnostics;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace StS2AP.Patches;

/// <summary>
/// Breadcrumbs for merchant transitions that can leave the black room-transition overlay up:
/// stage timings, stalls and failures. These patches only observe, and every failure is
/// rethrown. The one fallback, dropping a broken AP page, is in <see cref="Patches_ShopPages"/>.
/// </summary>
public static class Patches_MerchantTransitionDiagnostics
{
    private static readonly TimeSpan StallWarningDelay = TimeSpan.FromSeconds(10);
    private static long _travelId;
    private static string _pointType = "none";
    // Limits the sync, save and fade traces, which every room goes through, to merchants.
    private static bool _tracing;

    private static string ActiveTravel => $"travel={_travelId} point={_pointType}";

    private static string Context => $"{ActiveTravel} {NetworkContext()}";

    private static string NetworkContext()
    {
        try
        {
            RunManager? manager = RunManager.Instance;
            RunState? runState = manager?.DebugOnlyGetState();
            if (manager == null || runState == null)
                return "run=unavailable";

            string players = string.Join(",", runState.Players.Select(player => player.NetId));
            return $"role={manager.NetService.Type} localNetId={manager.NetService.NetId} "
                + $"players=[{players}] act={runState.CurrentActIndex + 1} "
                + $"floor={runState.ActFloor}";
        }
        catch (Exception ex)
        {
            return $"run=context-error({ex.GetType().Name})";
        }
    }

    private static string DescribePlayer(Player player)
    {
        bool? isLocal = null;
        try
        {
            isLocal = LocalContext.IsMe(player);
        }
        catch
        {
            // Logged as blank; a breadcrumb must not be what fails.
        }
        return $"player={player.NetId} local={isLocal}";
    }

    private static string DescribePage(MerchantInventory inventory)
    {
        string kind;
        try
        {
            kind = inventory.AllEntries.Any(Patches_ShopSanity.IsApSlot) ? "ap" : "vanilla";
        }
        catch (Exception ex)
        {
            kind = $"unknown({ex.GetType().Name})";
        }
        return $"page={kind} owner={inventory.Player.NetId}";
    }

    private static Stopwatch LogStart(string stage)
    {
        LogUtility.Info($"MerchantTransition: starting stage={stage} {Context}");
        return Stopwatch.StartNew();
    }

    private static void LogFailure(string stage, Exception exception) =>
        LogUtility.Error($"MerchantTransition: FAILED stage={stage} {Context} {exception}");

    private static async Task ObserveTask(Task task, string stage, Stopwatch timer)
    {
        if (await Task.WhenAny(task, Task.Delay(StallWarningDelay)) != task)
        {
            LogUtility.Warn(
                $"MerchantTransition: STALLED stage={stage} elapsed={timer.ElapsedMilliseconds}ms {Context}");
        }

        try
        {
            await task;
            LogUtility.Info(
                $"MerchantTransition: completed stage={stage} elapsed={timer.ElapsedMilliseconds}ms {Context}");
        }
        catch (Exception ex)
        {
            LogFailure($"{stage} elapsed={timer.ElapsedMilliseconds}ms", ex);
            throw;
        }
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.EnterMapPointInternal))]
    private static class TraceMapPointTravel
    {
        [HarmonyPrefix]
        private static void Prefix(int actFloor, MapPointType pointType, bool saveGame, out Stopwatch? __state)
        {
            _travelId++;
            _pointType = pointType.ToString();
            _tracing = pointType == MapPointType.Shop;
            __state = null;
            if (!_tracing)
                return;

            LogUtility.Info(
                $"MerchantTransition: starting stage=map-travel {ActiveTravel} "
                    + $"targetFloor={actFloor} save={saveGame} {NetworkContext()}"
            );
            __state = Stopwatch.StartNew();
        }

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch? __state)
        {
            if (__state != null)
                __result = ObserveTask(__result, "map-travel/Shop", __state);
        }
    }

    [HarmonyPatch(typeof(CombatStateSynchronizer), nameof(CombatStateSynchronizer.StartSync))]
    private static class TraceSyncStart
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            if (_tracing)
                LogStart("multiplayer-sync");
        }

        [HarmonyFinalizer]
        private static Exception? Finalizer(Exception? __exception)
        {
            if (_tracing && __exception != null)
                LogFailure("multiplayer-sync-start", __exception);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CombatStateSynchronizer), nameof(CombatStateSynchronizer.WaitForSync))]
    private static class TraceSyncWait
    {
        [HarmonyPrefix]
        private static void Prefix(out Stopwatch? __state)
        {
            __state = null;
            if (!_tracing)
                return;

            LogUtility.Info($"MerchantTransition: waiting stage=multiplayer-sync {Context}");
            __state = Stopwatch.StartNew();
        }

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch? __state)
        {
            if (__state != null)
                __result = ObserveTask(__result, "multiplayer-sync", __state);
        }
    }

    [HarmonyPatch(typeof(MerchantInventory), nameof(MerchantInventory.CreateForNormalMerchant))]
    private static class TraceMerchantInventoryCreation
    {
        [HarmonyPrefix]
        private static void Prefix(Player player, out Stopwatch __state) =>
            __state = LogStart($"inventory-create {DescribePlayer(player)}");

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(
            Player player,
            MerchantInventory __result,
            Stopwatch __state)
        {
            LogUtility.Info(
                $"MerchantTransition: completed stage=inventory-create {DescribePlayer(player)} "
                    + $"elapsed={__state.ElapsedMilliseconds}ms "
                    + $"cards={__result.CharacterCardEntries.Count}+{__result.ColorlessCardEntries.Count} "
                    + $"relics={__result.RelicEntries.Count} potions={__result.PotionEntries.Count} "
                    + $"stocked={__result.AllEntries.Count(entry => entry.IsStocked)} {ActiveTravel}"
            );
        }

        [HarmonyFinalizer]
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(
            Exception? __exception,
            Player player,
            Stopwatch __state)
        {
            if (__exception != null)
            {
                LogFailure(
                    $"inventory-create {DescribePlayer(player)} elapsed={__state.ElapsedMilliseconds}ms",
                    __exception);
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRun))]
    private static class TraceRunSave
    {
        [HarmonyPrefix]
        private static void Prefix(out Stopwatch? __state) =>
            __state = _tracing ? LogStart("run-save") : null;

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch? __state)
        {
            if (__state != null)
                __result = ObserveTask(__result, "run-save", __state);
        }
    }

    [HarmonyPatch(typeof(MerchantRoom), nameof(MerchantRoom.EnterInternal))]
    private static class TraceMerchantRoomEntry
    {
        [HarmonyPrefix]
        private static void Prefix(out Stopwatch __state)
        {
            // Also enables the remaining breadcrumbs when an Unknown map point rolls a shop.
            _tracing = true;
            __state = LogStart("merchant-room-enter");
        }

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch __state) =>
            __result = ObserveTask(__result, "merchant-room-enter", __state);
    }

    [HarmonyPatch(typeof(PreloadManager), nameof(PreloadManager.LoadRoomMerchantAssets))]
    private static class TraceMerchantAssetPreload
    {
        [HarmonyPrefix]
        private static void Prefix(out Stopwatch __state) => __state = LogStart("merchant-assets");

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch __state) =>
            __result = ObserveTask(__result, "merchant-assets", __state);
    }

    [HarmonyPatch(typeof(NMerchantRoom), nameof(NMerchantRoom._Ready))]
    private static class TraceMerchantRoomNodeReady
    {
        [HarmonyPrefix]
        private static void Prefix() => LogStart("merchant-node-ready");

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix() =>
            LogUtility.Info($"MerchantTransition: completed stage=merchant-node-ready {Context}");

        [HarmonyFinalizer]
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(Exception? __exception)
        {
            if (__exception != null)
                LogFailure("merchant-node-ready", __exception);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(NMerchantInventory), nameof(NMerchantInventory.Initialize))]
    private static class TraceMerchantInventoryNodeInitialization
    {
        [HarmonyPrefix]
        private static void Prefix(MerchantInventory inventory, out Stopwatch __state) =>
            __state = LogStart(
                $"inventory-node-initialize {DescribePage(inventory)} "
                    + $"stocked={inventory.AllEntries.Count(entry => entry.IsStocked)}");

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(MerchantInventory inventory, Stopwatch __state)
        {
            LogUtility.Info(
                $"MerchantTransition: completed stage=inventory-node-initialize {DescribePage(inventory)} "
                    + $"elapsed={__state.ElapsedMilliseconds}ms {ActiveTravel}"
            );
        }

        [HarmonyFinalizer]
        [HarmonyPriority(Priority.Last)]
        private static Exception? Finalizer(
            Exception? __exception,
            MerchantInventory inventory,
            Stopwatch __state)
        {
            if (__exception != null)
            {
                LogFailure(
                    $"inventory-node-initialize {DescribePage(inventory)} elapsed={__state.ElapsedMilliseconds}ms",
                    __exception);
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(NTransition), nameof(NTransition.RoomFadeIn))]
    private static class TraceRoomFadeIn
    {
        [HarmonyPrefix]
        private static void Prefix(out Stopwatch? __state) =>
            __state = _tracing ? LogStart("room-fade-in") : null;

        [HarmonyPostfix]
        private static void Postfix(ref Task __result, Stopwatch? __state)
        {
            if (__state != null)
                __result = ObserveTask(__result, "room-fade-in", __state);
        }
    }
}
