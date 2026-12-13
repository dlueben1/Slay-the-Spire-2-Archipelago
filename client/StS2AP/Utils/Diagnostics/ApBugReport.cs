using Godot;
#if STS2_AT_LEAST_0_115_0
using MegaCrit.Sts2.Core.Modding;
#endif

namespace StS2AP.Utils;

/// <summary>Shared Settings/console entry point; compression runs off the Godot thread.</summary>
internal static class ApBugReport
{
    private static bool _exporting;

#if STS2_AT_LEAST_0_115_0
    // From 0.115.0 the mod reads only the current game log, through ModHelper. RitsuLib's
    // state-divergence report sits in the game's logs folder, which the mod may no longer read.
    private const string DivergenceNote =
        "RitsuLib's state-divergence report is not included. For a multiplayer desync, also attach "
        + "the newest ritsulib_state_divergence_*.zip from the game's logs folder.";

    public static string Status { get; private set; } =
        "Export the current game log. For a multiplayer desync, also attach RitsuLib's newest state-divergence file.";

    public const string Description =
        "Packages the current game log, then opens the mod's data folder, where the ZIP is in reports. "
        + "For a desync, also send the newest ritsulib_state_divergence ZIP from the game's logs folder. "
        + "You can also type ap report in the console.";
#else
    public static string Status { get; private set; } = "Export the newest state-divergence report and available game logs.";

    public const string Description =
        "Packages the newest divergence report and available game logs, then opens the mod's data folder, "
        + "where the ZIP is in reports. You can also type ap report in the console.";
#endif

    public static bool TryStart(out string message, Action? refresh = null)
    {
        if (_exporting)
        {
            message = "A bug report export is already running.";
            return false;
        }

#if STS2_AT_LEAST_0_115_0
        string logText = ModHelper.GetLogText() ?? "";
        Func<ApBugReportFiles.ExportResult> build = () => ApBugReportFiles.Build(null,
            [new ApBugReportFiles.GameLog("godot.log", null, logText)], [DivergenceNote]);
#else
        string userDirectory = OS.GetUserDataDir();
        string logsDirectory = Path.Combine(string.IsNullOrWhiteSpace(userDirectory)
            ? AppContext.BaseDirectory : userDirectory, "logs");
        Func<ApBugReportFiles.ExportResult> build = () => ApBugReportFiles.Create(logsDirectory);
#endif
        _exporting = true;
        message = Status = "Exporting bug report...";
        _ = ExportAsync(build, refresh);
        return true;
    }

    private static async Task ExportAsync(Func<ApBugReportFiles.ExportResult> build, Action? refresh)
    {
        ApBugReportFiles.ExportResult? result = null;
        string? name = null;
        string error = "";
        try
        {
            name = ApStorageLayout.Report($"ap-report_{DateTime.Now:yyyyMMdd_HHmmss_fffffff}.zip");
            result = await Task.Run(() =>
            {
                var report = build();
                ApLocalStorage.Store.WriteBytes(name, report.Zip);
                return report;
            });
        }
        catch (Exception ex)
        {
            error = "Bug report export failed: " + ex.Message;
            LogUtility.Error($"[AP report] Export failed: {ex}");
        }

        Callable.From(() =>
        {
            _exporting = false;
            Status = error;
            if (result is not null && name is not null)
            {
                Status = $"Bug report ready in {ApLocalStorage.Describe(name)}.";
                if (result.DivergenceTimeUtc is { } divergenceTime)
                    Status += $"\nDivergence file: {divergenceTime.ToLocalTime():yyyy-MM-dd HH:mm:ss}.";
                try
                {
                    ApLocalStorage.ShowFolder();
                }
                catch (Exception ex)
                {
                    Status += "\nCould not open the folder automatically.";
                    LogUtility.Warn("[AP report] Could not open folder: " + ex.Message);
                }
                LogUtility.Info("[AP report] " + Status);
            }
            NotificationUtility.ShowRawText(Status, timeout: 10);
            // The user may have closed Settings while compression was running.
            try { refresh?.Invoke(); }
            catch (Exception ex) { LogUtility.Warn("[AP report] Settings refresh unavailable: " + ex.Message); }
        }).CallDeferred();
    }
}
