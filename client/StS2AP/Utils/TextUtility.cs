using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;

namespace StS2AP.Utils;

/// <summary>
/// Allows you to inject localization strings into the game's localization tables.
/// Too much of MegaCrit's UI requires localized strings and we can't just put raw/fallback values, so this the workaround.
/// </summary>
public static class TextUtility
{
    /// <summary>
    /// Registers a new LocTable at runtime in LocManager's table dictionary.
    /// This takes effect immediately for any subsequent LocString lookups.
    /// The publicized game reference makes the internal table a compile-time checked member.
    /// </summary>
    public static void RegisterLocTableAtRuntime(string tableName, Dictionary<string, string> entries)
    {
        if (LocManager.Instance == null)
        {
            throw new InvalidOperationException("LocManager.Instance is not initialized.");
        }

        var copy = new Dictionary<string, string>(entries);
        LocManager.Instance._tables[tableName] = new LocTable(tableName, copy, null);
    }

    /// <summary>
    /// Inject a localized string into the specified localization table.
    /// </summary>
    /// <param name="key">The key to log</param>
    /// <param name="englishText">The English text for the localization string</param>
    /// <param name="tableName">The name of the localization table</param>
    public static void RegisterLocString(string key, string englishText, string tableName)
    {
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
}
