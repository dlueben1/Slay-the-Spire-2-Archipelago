using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using StS2AP.Utils;

namespace StS2AP.Models;

/// <summary>
/// Turns the slot's Run Modifiers and Boons options into run modifiers on each new AP run. Boons
/// with uses to track are relics instead, so the relic bar shows their counter and used-up state,
/// and so are the Run Modifiers that the draft shop also sells as debuffs.
/// </summary>
public static class ApRunModifiers
{
    /// <summary>
    /// One Run Modifier: a run modifier, or one of the draft shop's debuff relics. A relic acts on
    /// its owner only, so every player gets one.
    /// </summary>
    /// <param name="OptionName">The name in the APWorld's RunModifiers option and in slot data.</param>
    public sealed record RunModifierEntry(
        string OptionName,
        string Title,
        string Description,
        Func<ModifierModel>? Modifier = null,
        Func<RelicModel>? Relic = null);

    // Ordered by Combat, Deck, and Resources/map to match the YAML builder table.
    public static readonly IReadOnlyList<RunModifierEntry> All =
    [
        new("RisingStrength", "Rising Strength",
            "Elites and bosses start each combat with 1 Strength in Act 2 and 2 in Act 3.",
            Modifier: ModelDb.Modifier<ApRisingStrength>),
        new("EscalatingBuffs", "Escalating Buffs",
            "Enemies start combat with one random buff in Act 2 and two different ones in Act 3.",
            Modifier: ModelDb.Modifier<ApEscalatingBuffs>),
        new("SlowStart", "Slow Start",
            "Draw 1 fewer card on the first turn of each combat.",
            Modifier: ModelDb.Modifier<ApSlowStart>),
        new("LitteredDeck", "Littered Deck",
            "Start each combat with 1 Dazed in your discard pile, 2 in Act 2 and 3 in Act 3.",
            Relic: ModelDb.Relic<ApDraftLitteredDeck>),
        new("MessyShuffle", "Messy Shuffle",
            "Shuffling your draw pile adds 1 Dazed to it, 2 in Act 3.",
            Relic: ModelDb.Relic<ApDraftMessyShuffle>),
        new("OffBalance", "Off Balance",
            "Start each combat with 1 Weak and 1 Frail, 2 of each in Act 3.",
            Relic: ModelDb.Relic<ApDraftOffBalance>),
        new("Hunger", "Hunger",
            "The first card you play each combat is Exhausted, and the first 2 in Act 3. Powers do not count.",
            Relic: ModelDb.Relic<ApDraftHunger>),
        new("Grip", "Grip",
            "Lose 1 Energy for every 6 cards you play in a turn; every 5 in Act 2, every 4 in Act 3.",
            Relic: ModelDb.Relic<ApDraftGrip>),
        new("Overexertion", "Overexertion",
            "Lose 1 HP for each card you play in a turn after the 6th.",
            Relic: ModelDb.Relic<ApDraftOverexertion>),
        new("Rattled", "Rattled",
            "The first time an attack costs you HP each combat, you cannot draw extra cards on your next turn.",
            Relic: ModelDb.Relic<ApDraftRattled>),
        new("FullPrice", "Full Price",
            "Cards from your deck cost at least 1 Energy. X-cost cards are unaffected.",
            Relic: ModelDb.Relic<ApDraftFullPrice>),
        new("DelayedGratification", "Delayed Gratification",
            "Extra cards you draw and Energy you gain during your turn arrive on your next turn instead.",
            Relic: ModelDb.Relic<ApDraftDelayedGratification>),
        new("MountingCurses", "Mounting Curses",
            "Gain a random curse at the start of Act 2 and of Act 3.",
            Modifier: ModelDb.Modifier<ApMountingCurses>),
        new("MountingBanes", "Mounting Banes",
            "Gain an Ascender's Bane at the start of Act 2 and of Act 3.",
            Modifier: ModelDb.Modifier<ApMountingBanes>),
        new("CursedRun", "Cursed Run",
            "Gain a random curse at the start of every act, including Act 1. Stacks with Mounting Curses.",
            Modifier: ModelDb.Modifier<ApCursedRun>),
        new("ExtraAscendersBane", "Extra Ascender's Bane",
            "Start each run with an extra Ascender's Bane. Stacks with Mounting Banes.",
            Modifier: ModelDb.Modifier<ApExtraAscendersBane>),
        new("SlimPickings", "Slim Pickings",
            "Card rewards show 1 fewer card.",
            Relic: ModelDb.Relic<ApDraftSlimPickings>),
        new("ShrinkingRests", "Shrinking Rests",
            "Resting heals 25% of max HP in Act 2 and 20% in Act 3, instead of 30%.",
            Modifier: ModelDb.Modifier<ApShrinkingRests>),
        new("FrailStart", "Frail Start",
            "Start each run with 10% less max HP.",
            Modifier: ModelDb.Modifier<ApFrailStart>),
        new("DangerousUnknowns", "Dangerous Unknowns",
            "? rooms lean towards fights and elites, more so each time one is not a fight. Resets each act.",
            Modifier: ModelDb.Modifier<ApDangerousUnknowns>),
    ];

    private static readonly IReadOnlyDictionary<string, RunModifierEntry> RunModifiersByOptionName =
        All.ToDictionary(entry => entry.OptionName, StringComparer.Ordinal);

    /// <summary>
    /// A Boon is a run modifier, or a relic given to each player when it has uses to track.
    /// Singleplayer-only Boons hold state or choices that belong to one player, or change the
    /// shared map, so multiplayer runs leave them out.
    /// </summary>
    private sealed record Boon(
        Func<ModifierModel>? Modifier = null, Func<RelicModel>? Relic = null, bool SingleplayerOnly = false);

    // Keys are the APWorld's Boons option names.
    private static readonly IReadOnlyDictionary<string, Boon> BoonsByOptionName =
        new Dictionary<string, Boon>(StringComparer.Ordinal)
        {
            ["EmberEnchanting"] = new(Modifier: ModelDb.Modifier<ApEmberEnchanting>, SingleplayerOnly: true),
            ["CompoundInterest"] = new(Modifier: ModelDb.Modifier<ApCompoundInterest>),
            ["Gilded"] = new(Modifier: ModelDb.Modifier<ApGilded>),
            ["SpringCleaning"] = new(Modifier: ModelDb.Modifier<ApSpringCleaning>, SingleplayerOnly: true),
            ["LoyalCustomer"] = new(Modifier: ModelDb.Modifier<ApLoyalCustomer>),
            ["RecklessSmithing"] = new(Relic: ModelDb.Relic<ApRecklessSmithing>, SingleplayerOnly: true),
            ["CampfireBrewing"] = new(Modifier: ModelDb.Modifier<ApCampfireBrewing>, SingleplayerOnly: true),
            ["EndlessUpgrades"] = new(Modifier: ModelDb.Modifier<ApEndlessUpgrades>),
            ["Wayfinder"] = new(Relic: ModelDb.Relic<ApWayfinder>, SingleplayerOnly: true),
            ["SecondWind"] = new(Relic: ModelDb.Relic<ApSecondWind>, SingleplayerOnly: true),
            ["InkBottle"] = new(Relic: ModelDb.Relic<ApInkBottle>),
            ["MedicalKit"] = new(Relic: ModelDb.Relic<ApMedicalKit>),
            ["BlueCandle"] = new(Relic: ModelDb.Relic<ApBlueCandle>),
            ["PreservedInsect"] = new(Relic: ModelDb.Relic<ApPreservedInsect>),
            ["Torii"] = new(Relic: ModelDb.Relic<ApTorii>),
            ["Turnip"] = new(Relic: ModelDb.Relic<ApTurnip>),
            ["Amphorae"] = new(Relic: ModelDb.Relic<ApAmphorae>),
            ["CursedKettle"] = new(Relic: ModelDb.Relic<ApCursedKettle>),
            ["RelicChoice"] = new(Modifier: ModelDb.Modifier<ApRelicChoice>, SingleplayerOnly: true),
            ["Honed"] = new(Modifier: ModelDb.Modifier<ApHoned>),
        };

    /// <summary>Whether this modifier came from the Run Modifiers or Boons option.</summary>
    public static bool IsArchipelagoModifier(ModifierModel modifier) =>
        modifier.GetType().Assembly == typeof(ApRunModifiers).Assembly;

    /// <summary>The image path of a base-game modifier's icon, by its model ID entry.</summary>
    public static string ModifierIconPath(string modifierEntry) =>
        ImageHelper.GetImagePath($"packed/modifiers/{modifierEntry.ToLowerInvariant()}.png");

    /// <summary>
    /// Adds the configured modifiers to a new standard or Dread run. Call this before the base game
    /// initializes the run's modifiers; in multiplayer, pass the host's settings so every peer
    /// builds the same run.
    /// </summary>
    public static void AddToNewRun(RunState runState, ArchipelagoSettings? settings)
    {
        // Log the skips: without them, a player's log cannot show why a run had no modifiers.
        if (settings == null)
        {
            LogUtility.Info("Skipped run modifiers: no AP slot settings for this run.");
            return;
        }
        // Run Modifiers stack with a Dread run's own rules, so Mounting Banes adds a second
        // Ascender's Bane in Acts 2 and 3.
        if (runState.GameMode != GameMode.Standard && !DreadRuns.IsDreadRun(runState))
        {
            LogUtility.Info($"Skipped run modifiers: game mode is {runState.GameMode}.");
            return;
        }

        var added = new List<ModifierModel>();
        foreach (string optionName in settings.RunModifiers)
        {
            if (!RunModifiersByOptionName.TryGetValue(optionName, out RunModifierEntry? entry))
                LogUtility.Warn($"Ignoring unknown run modifier '{optionName}' from slot data.");
            else if (entry.Relic != null)
                GiveToEveryPlayer(runState, entry.Relic);
            else
                added.Add(entry.Modifier!().ToMutable());
        }
        foreach (string boonName in settings.Boons)
        {
            if (!BoonsByOptionName.TryGetValue(boonName, out Boon? boon))
                LogUtility.Warn($"Ignoring unknown boon '{boonName}' from slot data.");
            else if (runState.Players.Count > 1 && boon.SingleplayerOnly)
                LogUtility.Info($"Skipped boon '{boonName}': it is singleplayer only.");
            else if (boon.Relic != null)
                GiveToEveryPlayer(runState, boon.Relic);
            else
                added.Add(boon.Modifier!().ToMutable());
        }
        if (settings.EnemyHpScaling > 0)
        {
            var hpScaling = (ApEnemyHpScaling)ModelDb.Modifier<ApEnemyHpScaling>().ToMutable();
            hpScaling.Percent = settings.EnemyHpScaling;
            added.Add(hpScaling);
        }
        if (settings.EnemyDamageScaling > 0)
        {
            var damageScaling = (ApEnemyDamageScaling)ModelDb.Modifier<ApEnemyDamageScaling>().ToMutable();
            damageScaling.Percent = settings.EnemyDamageScaling;
            added.Add(damageScaling);
        }

        // Keep one of each type, including any the run already has.
        added = added
            .Where(modifier => runState.Modifiers.All(existing => existing.GetType() != modifier.GetType()))
            .DistinctBy(modifier => modifier.GetType())
            .ToList();
        if (added.Count == 0)
            return;

        runState.Modifiers = runState.Modifiers.Concat(added).ToList();
        LogUtility.Info(
            $"Added run modifiers: {string.Join(", ", added.Select(modifier => modifier.Id.Entry))}"
        );
    }

    /// <summary>
    /// Adds a boon or debuff relic after each player's starting relics. The players exist with their
    /// starting relics at this point, before the run begins, so direct insertion is enough: there
    /// is no relic bar to update yet and no pickup to record in the run history.
    /// </summary>
    private static void GiveToEveryPlayer(RunState runState, Func<RelicModel> canonical)
    {
        foreach (Player player in runState.Players)
        {
            RelicModel relic = canonical();
            if (player.Relics.Any(owned => owned.Id == relic.Id))
                continue;
            RelicModel mutable = relic.ToMutable();
            mutable.FloorAddedToDeck = 1;
            player.AddRelicInternal(mutable, silent: true);
            LogUtility.Info($"Added relic {relic.Id.Entry}");
        }
    }
}
