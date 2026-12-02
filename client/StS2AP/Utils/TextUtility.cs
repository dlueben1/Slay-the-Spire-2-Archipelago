using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace StS2AP.Utils;

/// <summary>
/// Allows you to inject localization strings into the game's localization tables.
/// Too much of MegaCrit's UI requires localized strings and we can't just put raw/fallback values, so this the workaround.
/// </summary>
public static class TextUtility
{
    /// <summary>Table for text the mod builds at runtime, such as AP reward descriptions.</summary>
    private const string ApTable = "ap";

    // Tables the mod creates itself. No localization file backs them, and loading a language
    // replaces every table, so their entries are kept here and a missing table is put back on the
    // next write. That is enough because the game only changes language outside a run, and every
    // reader of these tables writes its key first. A LocTable keeps the dictionary it is given,
    // so these stay in sync.
    private static readonly Dictionary<string, Dictionary<string, string>> RuntimeTables = new()
    {
        [ApTable] = new Dictionary<string, string>(),
    };

    /// <summary>
    /// Puts the mod's runtime tables into LocManager's table dictionary if they are missing.
    /// The publicized game reference makes the internal table a compile-time checked member.
    /// </summary>
    private static void RestoreRuntimeTables()
    {
        if (LocManager.Instance == null)
            return;

        Dictionary<string, LocTable> tables = LocManager.Instance._tables;
        foreach (var (name, entries) in RuntimeTables)
        {
            if (!tables.ContainsKey(name))
                tables[name] = new LocTable(name, entries);
        }
    }

    /// <summary>
    /// Empties the mod's runtime tables when leaving an AP slot, so text from one room does not
    /// pile up for the rest of the game session. The dictionaries are cleared in place because the
    /// installed tables share them.
    /// </summary>
    internal static void ClearRuntimeText()
    {
        foreach (var entries in RuntimeTables.Values)
            entries.Clear();
    }

    /// <summary>
    /// Inject a localized string into the specified localization table.
    /// </summary>
    /// <param name="key">The key to log</param>
    /// <param name="englishText">The English text for the localization string</param>
    /// <param name="tableName">The name of the localization table</param>
    public static void RegisterLocString(string key, string englishText, string tableName)
    {
        if (RuntimeTables.TryGetValue(tableName, out var runtimeEntries))
        {
            runtimeEntries[key] = englishText;
            RestoreRuntimeTables();
            return;
        }

        try
        {
            LocTable table = LocManager.Instance.GetTable(tableName);
            table.MergeWith(new Dictionary<string, string> { { key, englishText } });
        }
        catch (LocException)
        {
            Log.Warn($"Loc table '{tableName}' not found. Consider pre-creating it.");
        }
    }

    /// <summary>
    /// Retrieve a string from a localization table using the specified key.
    /// </summary>
    /// <param name="key">The key to retrieve</param>
    /// <param name="tableName">The name of the localization table</param>
    /// <returns>The localized string</returns>
    public static LocString GetLocString(string key, string tableName)
    {
        return new LocString(tableName, key);
    }
}
