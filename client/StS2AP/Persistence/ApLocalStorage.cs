using Godot;
using MegaCrit.Sts2.Core.Saves;
using StS2AP.Utils;
#if STS2_AT_LEAST_0_115_0
using MegaCrit.Sts2.Core.Modding;
#endif

namespace StS2AP.Persistence;

/// <summary>
/// The mod's local data store. From 0.115.0 that is the game's ModStorage, which the Workshop
/// rules ask mods to use instead of reaching into the file system. Older games have no ModStorage,
/// so the same names go into a plain folder where ModStorage would put them. See
/// <see cref="ApStorageLayout"/> for what goes where.
/// </summary>
/// <remarks>
/// Data from before ModStorage, in the account's <c>mod_data/Archipelago</c> folder, is left
/// behind: the user decided on 2026-12-11 that moving old checkpoints wasn't worth the effort.
/// </remarks>
internal static class ApLocalStorage
{
    private static readonly object Gate = new();
    private static IApFileStore? _store;

    internal static IApFileStore Store
    {
        get
        {
            lock (Gate)
                return _store ??= Open();
        }
    }

    /// <summary>Marks the slot as just played. A failure only costs the cleanup list a date.</summary>
    internal static void NoteSlotPlayed(string seed, int team, int slot, string? slotName, string? server)
    {
        try
        {
            ApStorageLayout.NoteSlot(Store, seed, team, slot, slotName, server, DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not record the AP slot in local storage: {ex.Message}");
        }
    }

    /// <summary>How to point a player at a stored file, since ModStorage gives no path.</summary>
    internal static string Describe(string name) => $"the mod's data folder, {name}";

    /// <summary>Opens the mod's data folder in the platform's file manager.</summary>
    internal static void ShowFolder()
    {
#if STS2_AT_LEAST_0_115_0
        ModStorage.For(ModEntry.ModId).ShowFolder();
#else
        string root = ((DirectoryFileStore)Store).Root;
        Directory.CreateDirectory(root);
        if (OS.ShellOpen(root) != Error.Ok)
            NotificationUtility.ShowRawText($"Couldn't open the folder automatically. It is at {root}", timeout: 8);
#endif
    }

    /// <summary>A file shipped in the mod's folder, such as <c>data/relic_custom_pools.data</c>, or null when missing.</summary>
    internal static string? ReadModFolderText(string name)
    {
#if STS2_AT_LEAST_0_115_0
        return ModStorage.For(ModEntry.ModId).ReadModFolderText(name);
#else
        string? path = FindModFolderFile(name);
        return path == null ? null : File.ReadAllText(path);
#endif
    }

    private static IApFileStore Open()
    {
#if STS2_AT_LEAST_0_115_0
        return new GameModStorageStore(ModStorage.For(ModEntry.ModId));
#else
        // ModStorage's place for the mod: <account>/mod_data/<folder>/data.
        string accountData = ProjectSettings.GlobalizePath(UserDataPathProvider.GetAccountScopedBasePath("mod_data"));
        return new DirectoryFileStore(Path.Combine(accountData,
            ApStorageLayout.ModStorageFolderName(ModEntry.ModId), "data"));
#endif
    }

#if !STS2_AT_LEAST_0_115_0
    private static string? FindModFolderFile(string name)
    {
        string? assemblyDirectory = Path.GetDirectoryName(typeof(ApLocalStorage).Assembly.Location);
        if (string.IsNullOrEmpty(assemblyDirectory))
            return null;
        string path = Path.Combine(assemblyDirectory, name);
        // The compatibility loader places the client assembly under lib/<version>.
        if (!File.Exists(path) && Path.GetFileName(Path.GetDirectoryName(assemblyDirectory)) == "lib")
            path = Path.GetFullPath(Path.Combine(assemblyDirectory, "..", "..", name));
        return File.Exists(path) ? path : null;
    }
#endif
}
