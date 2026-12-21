using PalServerLauncher.Config;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests;

public class ModLogSearchTests
{
    [Fact]
    public void Searches_retained_logs_for_nonempty_mod_identifiers()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "launcher-older.log"), "unrelated error\nExamplePackage: failed to load\n");
            File.WriteAllText(Path.Combine(root, "launcher-newer.log"), "folder-name loaded\nanother line\n");
            File.WriteAllText(Path.Combine(root, "other.log"), "ExamplePackage ignored\n");
            var mod = new ModEntry { PackageName = "ExamplePackage", FolderName = "folder-name" };

            var matches = ModLogSearch.Find(root, mod);

            Assert.Equal(2, matches.Count);
            Assert.Contains(matches, line => line.Contains("ExamplePackage: failed to load"));
            Assert.Contains(matches, line => line.Contains("folder-name loaded"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Empty_identifiers_never_match_every_line()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "launcher-test.log"), "unrelated error\n");
            Assert.Empty(ModLogSearch.Find(root, new ModEntry()));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Missing_log_directory_is_reported()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Throws<DirectoryNotFoundException>(() =>
            ModLogSearch.Find(root, new ModEntry { ModName = "Example" }));
    }

    [Fact]
    public void Keeps_only_latest_500_matching_lines()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllLines(Path.Combine(root, "launcher-test.log"),
                Enumerable.Range(0, 501).Select(i => $"Example item {i}"));
            var matches = ModLogSearch.Find(root, new ModEntry { ModName = "Example" });
            Assert.Equal(500, matches.Count);
            Assert.EndsWith("Example item 1", matches[0]);
            Assert.EndsWith("Example item 500", matches[^1]);
        }
        finally { Directory.Delete(root, true); }
    }
}
