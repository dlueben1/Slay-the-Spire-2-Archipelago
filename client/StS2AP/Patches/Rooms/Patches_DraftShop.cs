using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using StS2AP.UI;
using StS2AP.Utils;

namespace StS2AP.Patches;

/// <summary>
/// Opens the draft shop when the player leaves the Ancient at the start of the run, before the map
/// appears. Going back to that room and leaving again returns to the shop until it is sold out.
/// </summary>
[HarmonyPatch(typeof(NEventRoom), nameof(NEventRoom.Proceed))]
internal static class Patches_DraftShop
{
    // Set while the shop itself is letting the player through.
    private static bool s_leavingShop;

    [HarmonyPrefix]
    private static bool OpenShopFirst(ref Task __result)
    {
        try
        {
            if (s_leavingShop || !DraftShop.OpensOnLeaving(out Player player))
                return true;
            __result = ShopThenProceed(player);
            return false;
        }
        catch (Exception ex)
        {
            // The shop is an extra. Whatever is wrong with it, the run has to go on.
            LogUtility.Error($"Could not open the draft shop: {ex}");
            return true;
        }
    }

    private static async Task ShopThenProceed(Player player)
    {
        if (!await ApDraftShopScreen.Open(player))
            return;
        s_leavingShop = true;
        try
        {
            await NEventRoom.Proceed();
        }
        finally
        {
            s_leavingShop = false;
        }
    }
}
