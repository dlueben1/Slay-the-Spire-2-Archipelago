using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.TestSupport;

namespace StS2AP.Utils;

/// <summary>
/// Game API differences between the versions the client builds against, one method per difference.
/// Branch on an STS2_AT_LEAST_x_y_z symbol here. Branch in place only when a patch or an override
/// itself differs and can't go through a method, as in Patches_LastingCandy and ApEnemyDamageScaling.
/// </summary>
public static class GameApiCompat
{
    /// <summary>
    /// The method every purchase of a merchant entry runs through. 0.113 renamed it when it added
    /// the MerchantSynchronizer, which replays each purchase on every player's copy of the shop.
    /// </summary>
    public const string MerchantEntryPurchaseMethod =
#if STS2_AT_LEAST_0_113_0
        nameof(MerchantEntry.OnTryPurchaseUnsynchronized);
#else
        nameof(MerchantEntry.OnTryPurchaseWrapper);
#endif

    /// <summary>A relic from the player's grab bag at a rarity rolled on their rewards RNG.</summary>
    public static RelicModel PullNextRewardRelic(Player player)
    {
#if STS2_AT_LEAST_0_113_0
        return RelicFactory.PullNextRelicForRewardFromFront(player);
#else
        return RelicFactory.PullNextRelicFromFront(player);
#endif
    }

    /// <summary>Lowers max HP outside combat, for a cause that is not a card.</summary>
    public static Task LoseMaxHp(Creature creature, decimal amount)
    {
#if STS2_AT_LEAST_0_113_0
        return CreatureCmd.LoseMaxHp(new ThrowingPlayerChoiceContext(), creature, amount, cardSource: null);
#else
        return CreatureCmd.LoseMaxHp(new ThrowingPlayerChoiceContext(), creature, amount, isFromCard: false);
#endif
    }

    /// <summary>Answers the player's card selections with a selector until the result is disposed.</summary>
    public static IDisposable PushCardSelector(Player player, ICardSelector selector)
    {
#if STS2_AT_LEAST_0_113_0
        return RunManager.Instance.CardSelectorStack.PushSelector(player, selector);
#else
        return CardSelectCmd.PushSelector(selector);
#endif
    }

    /// <summary>
    /// Starts hosting a lobby. From 0.113 a custom run is a flag beside the game mode; before
    /// that it was a game mode of its own, so older versions ignore the flag.
    /// </summary>
    public static void StartHost(NMultiplayerHostSubmenu hostSubmenu, GameMode gameMode, bool isCustom)
    {
#if STS2_AT_LEAST_0_113_0
        hostSubmenu.StartHost(gameMode, isCustom);
#else
        hostSubmenu.StartHost(gameMode);
#endif
    }

    public static void FastHostStandard(NMultiplayerSubmenu submenu)
    {
#if STS2_AT_LEAST_0_113_0
        submenu.FastHost(GameMode.Standard, isCustom: false);
#else
        submenu.FastHost(GameMode.Standard);
#endif
    }

    /// <summary>Runs the screen's reaction to a character button being selected.</summary>
    public static void SelectCharacter(NCharacterSelectScreen screen, NCharacterSelectButton button)
    {
#if STS2_AT_LEAST_0_113_0
        screen.SelectCharacter(button);
#else
        screen.SelectCharacter(button, button.Character);
#endif
    }

    /// <summary>The name of an ascension level in a standard run. From 0.113 Blitz names its own.</summary>
    public static LocString GetAscensionTitle(int level)
    {
#if STS2_AT_LEAST_0_113_0
        return AscensionHelper.GetTitle(level, GameMode.Standard);
#else
        return AscensionHelper.GetTitle(level);
#endif
    }

    /// <summary>
    /// Shows hover tips hanging below a point, with any card tips laid out beside the text, the way
    /// the game's boss icon shows a Dread run's Dominion. 0.113.1 replaced the Center alignment
    /// with SetAlignmentBelow.
    /// </summary>
    public static void ShowHoverTipsBelow(
        Control owner,
        IEnumerable<IHoverTip> hoverTips,
        Vector2 globalPosition)
    {
#if STS2_AT_LEAST_0_113_1
        NHoverTipSet.CreateAndShow(owner, hoverTips)?.SetAlignmentBelow(globalPosition);
#else
        NHoverTipSet.CreateAndShow(owner, hoverTips, HoverTipAlignment.Center)
            ?.SetGlobalPosition(globalPosition);
#endif
    }

    // 0.114.0 gave every hotkey binding an owner node. A binding fires only while its owner is in
    // the tree, visible, not behind a capstone screen such as the deck view, and inside the newest
    // blocking screen; removing it needs the same owner. Older versions give each input to the
    // newest binding, so the owner is unused there.

    /// <summary>Gives a pressed input to <paramref name="action"/> while <paramref name="owner"/> can receive it.</summary>
    public static void PushHotkeyPressedBinding(NHotkeyManager hotkeys, string input, Node owner, Action action)
    {
#if STS2_AT_LEAST_0_114_0
        hotkeys.PushHotkeyPressedBinding(input, owner, action);
#else
        hotkeys.PushHotkeyPressedBinding(input, action);
#endif
    }

    /// <summary>Removes a binding added with <see cref="PushHotkeyPressedBinding"/>.</summary>
    public static void RemoveHotkeyPressedBinding(NHotkeyManager hotkeys, string input, Node owner, Action action)
    {
#if STS2_AT_LEAST_0_114_0
        hotkeys.RemoveHotkeyPressedBinding(input, owner, action);
#else
        hotkeys.RemoveHotkeyPressedBinding(input, action);
#endif
    }

    /// <summary>Gives a released input to <paramref name="action"/> while <paramref name="owner"/> can receive it.</summary>
    public static void PushHotkeyReleasedBinding(NHotkeyManager hotkeys, string input, Node owner, Action action)
    {
#if STS2_AT_LEAST_0_114_0
        hotkeys.PushHotkeyReleasedBinding(input, owner, action);
#else
        hotkeys.PushHotkeyReleasedBinding(input, action);
#endif
    }

    /// <summary>Removes a binding added with <see cref="PushHotkeyReleasedBinding"/>.</summary>
    public static void RemoveHotkeyReleasedBinding(NHotkeyManager hotkeys, string input, Node owner, Action action)
    {
#if STS2_AT_LEAST_0_114_0
        hotkeys.RemoveHotkeyReleasedBinding(input, owner, action);
#else
        hotkeys.RemoveHotkeyReleasedBinding(input, action);
#endif
    }

    /// <summary>The finished run the game-over screen was opened for.</summary>
    public static SerializableRun? GetRun(NGameOverScreen screen)
    {
#if STS2_AT_LEAST_0_113_0
        return screen._result.run;
#else
        return screen._serializableRun;
#endif
    }

    public static string GetRunSavePath(int profileId, string fileName)
    {
#if STS2_AT_LEAST_0_111_0
        return RunSaveManager.GetRunSavePath(profileId, fileName, null);
#else
        return RunSaveManager.GetRunSavePath(profileId, fileName);
#endif
    }

    public static IReadOnlyList<ulong> GetConnectedRunPlayerNetIds(LoadRunLobby lobby)
    {
#if STS2_AT_LEAST_0_111_0
        return lobby.PlayerIds.ToArray();
#else
        return lobby.ConnectedPlayerIds.ToArray();
#endif
    }

    public static CardCreationOptions WithCombatRewardCompatibility(CardCreationOptions options)
    {
#if STS2_AT_LEAST_0_111_0
        return options.WithFlags(CardCreationFlags.IsFromCombat);
#else
        return options;
#endif
    }

    /// <summary>Older versions carry a custom card pool on the options, which 0.111 removed.</summary>
    public static bool HasCustomCardPool(CardCreationOptions options)
    {
#if STS2_AT_LEAST_0_111_0
        return false;
#else
        return options.CustomCardPool is not null;
#endif
    }

    public static CardCreationOptions WithCardPools(
        CardCreationOptions options,
        IEnumerable<CardPoolModel> pools)
    {
#if STS2_AT_LEAST_0_111_0
        return options.WithCardPools(pools);
#else
        // Older versions clear the filter unless it is explicitly passed back in.
        return options.WithCardPools(pools, options.CardPoolFilter);
#endif
    }

    /// <summary>
    /// A copy of a random number generator at its current position, for looking ahead at its rolls
    /// without moving the original. 0.111 replaced the seed-and-counter state with a saved form.
    /// </summary>
    public static Rng CopyRng(Rng rng)
    {
#if STS2_AT_LEAST_0_111_0
        return new Rng(rng.ToSerializable());
#else
        return new Rng(rng.Seed, rng.Counter);
#endif
    }
}
