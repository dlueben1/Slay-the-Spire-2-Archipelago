using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace StS2AP.Utils;

/// <summary>
/// Packages existing diagnostics into one ZIP, built in memory, without changing RitsuLib's
/// original report. The caller decides where the ZIP is stored.
/// </summary>
internal static class ApBugReportFiles
{
    internal sealed record Divergence(string Name, DateTime LastWriteUtc, byte[] Zip);
    internal sealed record GameLog(string Name, DateTime? LastWriteUtc, string Text);
    internal sealed record ExportResult(byte[] Zip, DateTime? DivergenceTimeUtc);

#if !STS2_AT_LEAST_0_115_0
    /// <summary>
    /// Reads the newest RitsuLib state-divergence report and up to five game logs from the game's
    /// logs folder. Only for games without ModHelper.GetLogText: from 0.115.0 the mod may not
    /// read outside its own storage.
    /// </summary>
    public static ExportResult Create(string logsDirectory)
    {
        // Matches RitsuLib's StateDivergenceLogBundleWriter publication directory/prefix.
        FileInfo? source = Directory.Exists(logsDirectory)
            ? new DirectoryInfo(logsDirectory).EnumerateFiles("ritsulib_state_divergence_*.zip")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenByDescending(file => file.Name, StringComparer.Ordinal).FirstOrDefault()
            : null;
        if (source is null)
            throw new FileNotFoundException("No RitsuLib state-divergence report found in " + logsDirectory);

        var logs = new List<GameLog>();
        var unreadable = new List<string>();
        foreach (FileInfo log in new DirectoryInfo(logsDirectory).EnumerateFiles("godot*.log")
            .OrderByDescending(file => file.LastWriteTimeUtc).Take(5))
        {
            try
            {
                // Godot can still be writing this file while the user exports.
                using var input = new FileStream(log.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(input);
                logs.Add(new GameLog(log.Name, log.LastWriteTimeUtc, reader.ReadToEnd()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable.Add($"Game log missing or incomplete: {log.Name}: {ex.Message}");
            }
        }

        var divergence = new Divergence(source.Name, source.LastWriteTimeUtc, File.ReadAllBytes(source.FullName));
        return Build(divergence, logs, unreadable);
    }
#endif

    /// <param name="divergence">RitsuLib's report, or null when the mod cannot read it.</param>
    /// <param name="notes">Extra lines for README.txt.</param>
    public static ExportResult Build(Divergence? divergence, IReadOnlyList<GameLog> logs, IEnumerable<string> notes)
    {
        var readme = new StringBuilder()
            .AppendLine("Archipelago bug report")
            .AppendLine($"Exported (UTC): {DateTime.UtcNow:O}");
        if (divergence != null)
        {
            readme.AppendLine($"Divergence source: {divergence.Name}")
                .AppendLine($"Divergence file timestamp (UTC): {divergence.LastWriteUtc:O}")
                .AppendLine("divergence/ preserves all original ZIP entries, including capture metadata and available replica logs.")
                .AppendLine("warnings-errors.txt is extracted from those replica logs, including multiline messages/stack traces.")
                .AppendLine("game-logs/ contains up to five newest available Godot logs. These may be from later sessions.")
                .AppendLine("The original divergence ZIP is unchanged. No live viewer or log-buffer capture is used.");
        }
        foreach (string note in notes)
            readme.AppendLine(note);
        var warnings = new StringBuilder();

        using var output = new MemoryStream();
        using (ZipArchive report = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (divergence != null)
            {
                using ZipArchive original = new(new MemoryStream(divergence.Zip), ZipArchiveMode.Read);
                foreach (ZipArchiveEntry entry in original.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Contains(".."))
                        throw new InvalidDataException("Invalid divergence ZIP entry: " + name);
                    using (Stream input = entry.Open())
                    using (Stream target = report.CreateEntry("divergence/" + name).Open())
                        input.CopyTo(target);

                    if (!name.EndsWith("-debug-log.records.json", StringComparison.Ordinal))
                        continue;
                    try
                    {
                        using Stream input = entry.Open();
                        AppendWarnings(input, name, warnings);
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                    {
                        readme.AppendLine($"Warning extraction unavailable for {name}: {ex.Message}");
                    }
                }
            }

            foreach (GameLog log in logs)
            {
                WriteText(report, "game-logs/" + log.Name, log.Text);
                readme.AppendLine(log.LastWriteUtc is { } written
                    ? $"Game log: {log.Name}; last written (UTC): {written:O}"
                    : $"Game log: {log.Name}");
            }

            if (divergence != null)
            {
                WriteText(report, "warnings-errors.txt", warnings.Length == 0
                    ? "No warning/error records extracted. See README.txt and the original replica logs.\n"
                    : warnings.ToString());
            }
            WriteText(report, "README.txt", readme.ToString());
        }
        return new ExportResult(output.ToArray(), divergence?.LastWriteUtc);
    }

    private static void AppendWarnings(Stream input, string name, StringBuilder output)
    {
        using JsonDocument records = JsonDocument.Parse(input);
        foreach (JsonElement record in records.RootElement.EnumerateArray())
        {
            if (!record.TryGetProperty("severityNumber", out JsonElement severity)
                || !severity.TryGetInt32(out int level) || level < 13)
                continue;
            output.AppendLine($"[{name}] {Field(record, "timestamp")} [{Field(record, "severityText")}] {Field(record, "source")}")
                .AppendLine(Field(record, "body")).AppendLine();
        }
    }

    private static string Field(JsonElement record, string key) =>
        record.TryGetProperty(key, out JsonElement value) ? value.ToString() : "";

    private static void WriteText(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }
}
