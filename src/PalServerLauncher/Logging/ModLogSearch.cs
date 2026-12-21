using System.IO;
using PalServerLauncher.Config;

namespace PalServerLauncher.Logging;

internal static class ModLogSearch
{
    public static IReadOnlyList<string> Find(string directory, ModEntry mod)
    {
        var terms = new[] { mod.ModName, mod.PackageName, mod.FolderName, mod.WorkshopId }
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .Select(term => term.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0)
            return [];

        var matches = new Queue<string>();
        foreach (var path in Directory.EnumerateFiles(directory, "launcher-*.log")
                     .OrderBy(File.GetLastWriteTimeUtc))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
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
}
