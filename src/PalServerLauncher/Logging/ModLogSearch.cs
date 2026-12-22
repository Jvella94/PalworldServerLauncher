using System.IO;
using System.Text.RegularExpressions;
using PalServerLauncher.Config;

namespace PalServerLauncher.Logging;

internal sealed record FrameworkLogReadResult(string Path, string Content, bool ReadFailed);
internal sealed record ModLogLine(string Path, string Text);
internal sealed record ModLogSearchResult(IReadOnlyList<ModLogLine> Lines, IReadOnlyList<FrameworkLogReadResult> Errors);
internal enum ModLogLevel { Other, Info, Warning, Error }

internal static class ModLogSearch
{
    private static readonly Regex LevelMarker = new(@"\[(error|fatal|warning|warn|info)\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ErrorText = new(@"\b(?:ERROR|FATAL)\b|(?i:\berror\s*[:=])",
        RegexOptions.CultureInvariant);
    private static readonly Regex WarningText = new(@"\b(?:WARNING|WARN)\b|(?i:\b(?:warning|warn)\s*:)",
        RegexOptions.CultureInvariant);

    public static ModLogLevel Classify(string text)
    {
        var level = ModLogLevel.Other;
        foreach (Match match in LevelMarker.Matches(text))
        {
            var marker = match.Groups[1].Value.ToUpperInvariant() switch
            {
                "ERROR" or "FATAL" => ModLogLevel.Error,
                "WARNING" or "WARN" => ModLogLevel.Warning,
                _ => ModLogLevel.Info,
            };
            if (marker > level)
                level = marker;
        }
        if (ErrorText.IsMatch(text))
            return ModLogLevel.Error;
        if (level < ModLogLevel.Warning && WarningText.IsMatch(text))
            return ModLogLevel.Warning;
        return level;
    }

    public static IReadOnlyList<string> Find(string directory, ModEntry mod) =>
        Find(directory, mod, []);

    public static IReadOnlyList<string> Find(string directory, ModEntry mod, IEnumerable<string> frameworkLogPaths) =>
        FindEntries(directory, mod, frameworkLogPaths)
            .Select(line => $"{Path.GetFileName(line.Path)}: {line.Text}").ToArray();

    public static IReadOnlyList<ModLogLine> FindEntries(
        string directory, ModEntry mod, IEnumerable<string> frameworkLogPaths) =>
        Search(directory, mod, frameworkLogPaths, captureErrors: false).Lines;

    public static ModLogSearchResult FindForViewer(
        string directory, ModEntry mod, IEnumerable<string> frameworkLogPaths) =>
        Search(directory, mod, frameworkLogPaths, captureErrors: true);

    private static ModLogSearchResult Search(
        string directory, ModEntry mod, IEnumerable<string> frameworkLogPaths, bool captureErrors)
    {
        var terms = new[] { mod.ModName, mod.PackageName, mod.FolderName, mod.WorkshopId }
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Select(term => term.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0)
            return new ModLogSearchResult([], []);

        var matches = new Queue<ModLogLine>();
        var errors = new List<FrameworkLogReadResult>();
        var paths = Directory.EnumerateFiles(directory, "launcher-*.log")
            .Concat(frameworkLogPaths)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths
                     .OrderBy(File.GetLastWriteTimeUtc))
        {
            try
            {
                using var stream = OpenIfPresent(path);
                if (stream is null)
                    continue;
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                {
                    if (!terms.Any(term => line.Contains(term, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (matches.Count == 500)
                        matches.Dequeue();
                    matches.Enqueue(new ModLogLine(path, line));
                }
            }
            catch (Exception ex) when (captureErrors && ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(new FrameworkLogReadResult(path, ex.Message, ReadFailed: true));
            }
        }
        return new ModLogSearchResult(matches.ToArray(), errors);
    }

    public static IReadOnlyList<FrameworkLogReadResult> ReadFrameworkLogs(IEnumerable<string> logPaths)
    {
        var logs = new List<FrameworkLogReadResult>();
        foreach (var path in logPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var stream = OpenIfPresent(path);
                if (stream is null)
                    continue;
                using var reader = new StreamReader(stream);
                logs.Add(new FrameworkLogReadResult(path, reader.ReadToEnd(), ReadFailed: false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logs.Add(new FrameworkLogReadResult(path, ex.Message, ReadFailed: true));
            }
        }
        return logs;
    }

    private static FileStream? OpenIfPresent(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
