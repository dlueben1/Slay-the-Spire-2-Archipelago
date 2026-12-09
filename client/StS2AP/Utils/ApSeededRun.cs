using System.Security.Cryptography;
using System.Text;
using StS2AP.Models;
using StS2AP.Persistence;
using StS2AP.Utils.RunGraph;

namespace StS2AP.Utils;

/// <summary>
/// Seeded Run gives every character a few fixed seeds for the whole multiworld, and the player
/// picks one for each new singleplayer run. Seed 1 is the seed in slot data, so always picking it
/// plays exactly like the single-seed mode. The others are worked out from it here, so the count
/// can change without touching the APWorld.
/// </summary>
internal static class ApSeededRun
{
    internal const int SeedCount = 3;

    // The alphabet the APWorld draws seed 1 from, so every seed looks alike.
    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const int DerivedLength = 16;

    // The seed the picker chose for the run about to start, as a 1-based number.
    private static int? _chosenNumber;

    /// <summary>What a seed's earlier runs show on its card.</summary>
    internal sealed record SeedHistory(int Runs, int BestFloor, bool Won, ApRunGraphLog Latest);

    /// <summary>The character's seeds in order, or none when the slot is not seeded.</summary>
    internal static IReadOnlyList<string> SeedsFor(CharacterConfig? config)
    {
        if (string.IsNullOrEmpty(config?.Seed))
            return Array.Empty<string>();
        var seeds = new List<string> { config.Seed };
        for (int number = 2; number <= SeedCount; number++)
            seeds.Add(Derive(config.Seed, number));
        return seeds;
    }

    internal static IReadOnlyList<string> SeedsFor(string character) =>
        ArchipelagoClient.Settings is { } settings && settings.TryGetCharacterConfig(character, out var config)
            ? SeedsFor(config)
            : Array.Empty<string>();

    private static string Derive(string firstSeed, int number)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{firstSeed}/seed {number}"));
        var seed = new char[DerivedLength];
        for (int i = 0; i < seed.Length; i++)
            seed[i] = Letters[hash[i] % Letters.Length];
        return new string(seed);
    }

    /// <summary>The 1-based number of <paramref name="runSeed"/> among the seeds, or null if it is none of them.</summary>
    internal static int? NumberOf(IReadOnlyList<string> seeds, string? runSeed)
    {
        int index = runSeed == null ? -1 : seeds.ToList().IndexOf(runSeed);
        return index < 0 ? null : index + 1;
    }

    /// <summary>Remembers the picker's choice until the run starts.</summary>
    internal static void Choose(int number) => _chosenNumber = number;

    /// <summary>
    /// The seed for a new run, which uses up the picker's choice. A run started some other way
    /// gets seed 1, as the single-seed mode did. Null when the slot is not seeded.
    /// </summary>
    internal static string? TakeSeedForNewRun(CharacterConfig config)
    {
        int number = _chosenNumber ?? 1;
        _chosenNumber = null;
        var seeds = SeedsFor(config);
        return seeds.Count == 0 ? null : seeds[Math.Clamp(number, 1, seeds.Count) - 1];
    }

    /// <summary>
    /// The character's singleplayer runs on this slot, grouped by run seed. Logs from before the
    /// run seed was recorded are left out.
    /// </summary>
    internal static IReadOnlyDictionary<string, SeedHistory> HistoryFor(string character)
    {
        var store = ApRunGraphRecorder.CurrentSlotStore();
        if (store == null)
            return new Dictionary<string, SeedHistory>();

        var logs = new List<ApRunGraphLog>();
        foreach (long startTime in store.ListStartTimes())
        {
            var log = store.Load(startTime, out _);
            if (log != null && !log.IsMultiplayer && log.Character == character && log.RunSeed.Length > 0)
                logs.Add(log);
        }
        return logs
            .GroupBy(log => log.RunSeed)
            .ToDictionary(
                runs => runs.Key,
                runs => new SeedHistory(
                    runs.Count(),
                    runs.Max(log => log.FurthestFloor),
                    runs.Any(log => log.Outcome == ApRunOutcome.Won),
                    runs.MaxBy(log => log.StartTime)!));
    }
}
