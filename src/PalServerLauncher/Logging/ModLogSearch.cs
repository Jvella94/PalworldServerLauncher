using System.IO;
using PalServerLauncher.Config;

namespace PalServerLauncher.Logging;

internal sealed record FrameworkLogReadResult(string Path, string Content, bool ReadFailed);

internal static class ModLogSearch
{
    public static IReadOnlyList<string> Find(string directory, ModEntry mod) =>
        Find(directory, mod, []);

    public static IReadOnlyList<string> Find(string directory, ModEntry mod, IEnumerable<string> frameworkLogPaths)
    {
        var terms = new[] { mod.ModName, mod.PackageName, mod.FolderName, mod.WorkshopId }
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Select(term => term.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0)
            return [];

        var matches = new Queue<string>();
        var paths = Directory.EnumerateFiles(directory, "launcher-*.log")
            .Concat(frameworkLogPaths)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths
                     .OrderBy(File.GetLastWriteTimeUtc))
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
                matches.Enqueue($"{Path.GetFileName(path)}: {line}");
            }
        }
        return matches.ToArray();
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
