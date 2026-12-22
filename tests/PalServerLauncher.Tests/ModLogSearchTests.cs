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
    public void Searches_framework_logs_for_nonempty_mod_identifiers()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var frameworkLog = Path.Combine(root, "UE4SS.log");
            File.WriteAllText(frameworkLog, "[Lua] [ExamplePackage] mod loaded\n[Lua] [AnotherMod] unrelated\n");
            var mod = new ModEntry { PackageName = "ExamplePackage" };

            var matches = ModLogSearch.Find(root, mod, [frameworkLog]);

            Assert.Single(matches);
            Assert.Contains("UE4SS.log: [Lua] [ExamplePackage] mod loaded", matches[0]);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Reads_complete_framework_logs_while_they_are_open_for_writing()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var logPath = Path.Combine(root, "UE4SS.log");
            using (var stream = new FileStream(logPath, FileMode.Create, FileAccess.Write,
                       FileShare.ReadWrite | FileShare.Delete))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write("[PalSchema] framework ready\n[Lua] [Example] runtime loaded");
                writer.Flush();

                var logs = ModLogSearch.ReadFrameworkLogs([logPath]);

                Assert.Single(logs);
                Assert.Equal(logPath, logs[0].Path);
                Assert.Contains("[PalSchema] framework ready", logs[0].Content);
                Assert.Contains("[Lua] [Example] runtime loaded", logs[0].Content);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Keeps_readable_framework_logs_when_another_log_cannot_be_read()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var readableLog = Path.Combine(root, "readable.log");
            var unreadableLog = Path.Combine(root, "unreadable.log");
            File.WriteAllText(readableLog, "[PalSchema] readable output");
            Directory.CreateDirectory(unreadableLog);

            var logs = ModLogSearch.ReadFrameworkLogs([readableLog, unreadableLog]);

            Assert.Equal(2, logs.Count);
            var readable = Assert.Single(logs, log => log.Path == readableLog);
            Assert.False(readable.ReadFailed);
            Assert.Contains("[PalSchema] readable output", readable.Content);
            var unreadable = Assert.Single(logs, log => log.Path == unreadableLog);
            Assert.True(unreadable.ReadFailed);
            Assert.NotEmpty(unreadable.Content);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Ignores_missing_framework_log_files()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Empty(ModLogSearch.ReadFrameworkLogs([Path.Combine(root, "UE4SS.log")]));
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
