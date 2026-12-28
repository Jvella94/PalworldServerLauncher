using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Settings;

public class ConfigurationProfileTests
{
    [Fact]
    public void Diff_reports_changed_keys_side_by_side()
    {
        var before = new Dictionary<string, string?> { ["ServerName"] = "Old", ["MaxPlayers"] = "32" };
        var after = new Dictionary<string, string?> { ["ServerName"] = "New", ["MaxPlayers"] = "32" };

        var diff = ConfigurationProfileService.Diff(before, after);

        var change = Assert.Single(diff);
        Assert.Equal("ServerName", change.Key);
        Assert.Equal("Old", change.Before);
        Assert.Equal("New", change.After);
    }

    [Fact]
    public void Profile_export_import_round_trips_game_and_launcher_values()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal_cfg_profile_{Guid.NewGuid():N}");
        try
        {
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ServerPort = 8211,
                MaxPlayers = 16,
                CommunityServer = true,
            };
            var logger = new Logger(verbose: false);
            var game = new GameSettingsService(root, logger);
            var service = new ConfigurationProfileService(config, game, logger);
            var json = service.ExportProfile("PvP profile",
                new Dictionary<string, string?> { ["bIsPvP"] = "True" });

            Assert.True(service.TryImportProfile(json, out var profile, out var error), error);
            Assert.NotNull(profile);
            Assert.Equal("PvP profile", profile!.Name);
            Assert.Equal("True", profile.GameSettings["bIsPvP"]);
            Assert.Equal("8211", profile.LauncherSettings["ServerPort"]);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Profile_import_rejects_unknown_format()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal_cfg_profile_{Guid.NewGuid():N}");
        try
        {
            var config = new LauncherConfig { ServerRoot = root };
            var logger = new Logger(verbose: false);
            var service = new ConfigurationProfileService(
                config,
                new GameSettingsService(root, logger),
                logger);

            Assert.False(service.TryImportProfile(
                "{\"FormatVersion\":99,\"Name\":\"Bad\",\"GameSettings\":{},\"LauncherSettings\":{}}",
                out _,
                out var error));
            Assert.Contains("Unsupported", error);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Config_archive_contains_launcher_and_windows_server_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal_cfg_archive_{Guid.NewGuid():N}");
        var output = Path.Combine(root, "output");
        try
        {
            var config = new LauncherConfig { ServerRoot = root };
            var windowsConfig = Path.Combine(
                LauncherConfig.ServerDir(root),
                "Pal", "Saved", "Config", "WindowsServer");
            Directory.CreateDirectory(windowsConfig);
            File.WriteAllText(Path.Combine(windowsConfig, "PalWorldSettings.ini"), "test");
            config.Save();

            var logger = new Logger(verbose: false);
            var service = new ConfigurationProfileService(
                config,
                new GameSettingsService(root, logger),
                logger);
            var archive = service.CreateConfigArchive(output);

            Assert.True(File.Exists(archive));
            using var zip = System.IO.Compression.ZipFile.OpenRead(archive);
            Assert.Contains(zip.Entries, entry =>
                entry.FullName == "Config/WindowsServer/PalWorldSettings.ini");
            Assert.Contains(zip.Entries, entry => entry.FullName == "launcher.json");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
