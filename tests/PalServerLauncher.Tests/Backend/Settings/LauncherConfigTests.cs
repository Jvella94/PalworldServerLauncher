using PalServerLauncher.Config;
using PalServerLauncher.ViewModels;

namespace PalServerLauncher.Tests.Backend.Settings;

public class LauncherConfigTests
{
    [Fact]
    public void Compact_mode_is_removed_from_config_and_view_model()
    {
        Assert.Null(typeof(LauncherConfig).GetProperty("CompactMode"));
        Assert.Null(typeof(MainViewModel).GetProperty("CompactMode"));
        Assert.Null(typeof(MainViewModel).GetProperty("ShowConfigBoxes"));
    }

    [Fact]
    public void Load_missing_file_returns_defaults()
    {
        var cfg = LauncherConfig.Load(@"Z:\does\not\exist\launcher.json");

        Assert.True(cfg.RestartOnCrash);
        Assert.False(cfg.ScheduledRestartEnabled);
        Assert.Equal(new[] { new TimeOnly(3, 0) }, cfg.RestartTimes);
        Assert.Equal(7, cfg.BackupRetentionDays);
        Assert.False(cfg.DiscordEnabled);

        Assert.True(cfg.RestartBroadcastEnabled);
        Assert.Equal(new[] { 15, 5, 1 }, cfg.RestartBroadcastLeadMinutes);
        Assert.True(cfg.AutoUpdateEnabled);
        Assert.False(cfg.VersionPinEnabled);
        Assert.Equal("", cfg.PinnedBuildId);
        Assert.True(cfg.HideSteamCmdWindow);
        Assert.False(cfg.VerifyOnUpdate);
        Assert.False(cfg.LogHealthStats);
        Assert.False(cfg.ClearLogsOnManualStart);
        Assert.False(cfg.ShowLogDate);
        Assert.Equal(0, cfg.LastKnownServerSizeBytes);
        Assert.Equal("", cfg.FailedUpdateBuildId);
        Assert.True(cfg.ZombieCheckEnabled);
        Assert.Equal(10, cfg.ZombieFailureThreshold);

        Assert.True(cfg.BackupOnStartup);
        Assert.True(cfg.BackupOnShutdown);
        Assert.False(cfg.ScheduledBackupEnabled);
        Assert.Empty(cfg.BackupTimes);

        Assert.Equal("Server restart in {minutes} minutes", cfg.RestartAnnounceMessage);
        Assert.Equal("Server update available. Restarting server in {minutes} minutes", cfg.UpdateAnnounceMessage);
        Assert.False(cfg.RecurringAnnounceEnabled);
        Assert.Equal("", cfg.RecurringAnnounceMessage);
        Assert.Equal(60, cfg.RecurringAnnounceIntervalMinutes);

        Assert.Equal("en", cfg.Language);
        Assert.Equal("Overview", cfg.NavigationSection);
        Assert.Equal(24, cfg.MetricsHistoryHours);
        Assert.False(cfg.AutoReconnectSingleInstance);
        Assert.True(cfg.WarnUnknownServers);
        Assert.True(cfg.SyncWorkshopModsOnLaunch);
        Assert.False(cfg.SyncModsToLocalClient);
        Assert.Equal("", cfg.LocalClientModsDirectory);
    }

    [Fact]
    public void Save_then_Load_round_trips_values()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_test_{Guid.NewGuid():N}.json");
        try
        {
            var original = new LauncherConfig
            {
                ServerRoot = @"D:\Palworld",
                ScheduledRestartEnabled = true,
                RestartTimes = new() { new TimeOnly(3, 30), new TimeOnly(15, 30) },
                MinUptimeBeforeRestart = TimeSpan.FromHours(1),
                BackupRetentionDays = 14,
                DiscordEnabled = true,
                DiscordWebhookUrl = "https://discord.example/webhook",
                RestartBroadcastEnabled = false,
                RestartBroadcastLeadMinutes = new() { 15, 5 },
                AutoUpdateEnabled = false,
                VersionPinEnabled = true,
                PinnedBuildId = "12345678",
                HideSteamCmdWindow = true,
                VerifyOnUpdate = true,
                LogHealthStats = true,
                AutoReconnectSingleInstance = true,
                BackupOnStartup = false,
                ScheduledBackupEnabled = true,
                BackupTimes = new() { new TimeOnly(4, 0) },
                RestartAnnounceMessage = "Down in {minutes}!",
                UpdateAnnounceMessage = "Update! {minutes}",
                SyncWorkshopModsOnLaunch = false,
                SyncModsToLocalClient = true,
                LocalClientModsDirectory = @"C:\Palworld",
                NavigationSection = "Logs",
                Mods = [new ModEntry { ModName = "Client only", ClientOnly = true }],
            };
            original.Save(path);

            var loaded = LauncherConfig.Load(path);

            Assert.Equal(@"D:\Palworld", loaded.ServerRoot);
            Assert.True(loaded.ScheduledRestartEnabled);
            Assert.Equal(new[] { new TimeOnly(3, 30), new TimeOnly(15, 30) }, loaded.RestartTimes);
            Assert.Equal(TimeSpan.FromHours(1), loaded.MinUptimeBeforeRestart);
            Assert.Equal(14, loaded.BackupRetentionDays);
            Assert.True(loaded.DiscordEnabled);
            Assert.Equal("https://discord.example/webhook", loaded.DiscordWebhookUrl);
            Assert.False(loaded.RestartBroadcastEnabled);
            Assert.Equal(new[] { 15, 5 }, loaded.RestartBroadcastLeadMinutes);
            Assert.False(loaded.AutoUpdateEnabled);
            Assert.True(loaded.VersionPinEnabled);
            Assert.Equal("12345678", loaded.PinnedBuildId);
            Assert.True(loaded.HideSteamCmdWindow);
            Assert.True(loaded.VerifyOnUpdate);
            Assert.True(loaded.LogHealthStats);
            Assert.True(loaded.AutoReconnectSingleInstance);
            Assert.False(loaded.BackupOnStartup);
            Assert.True(loaded.ScheduledBackupEnabled);
            Assert.Equal(new[] { new TimeOnly(4, 0) }, loaded.BackupTimes);
            Assert.Equal("Down in {minutes}!", loaded.RestartAnnounceMessage);
            Assert.Equal("Update! {minutes}", loaded.UpdateAnnounceMessage);
            Assert.False(loaded.SyncWorkshopModsOnLaunch);
            Assert.True(loaded.SyncModsToLocalClient);
            Assert.Equal(@"C:\Palworld", loaded.LocalClientModsDirectory);
            Assert.Equal("Logs", loaded.NavigationSection);
            Assert.True(Assert.Single(loaded.Mods).ClientOnly);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_mod_without_client_only_flag_defaults_to_false()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_legacy_mod_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"Mods":[{"ModName":"Legacy"}]}""");

            var loaded = LauncherConfig.Load(path);

            Assert.False(Assert.Single(loaded.Mods).ClientOnly);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_self_heals_an_older_file_missing_new_fields()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_migrate_{Guid.NewGuid():N}.json");
        try
        {
            // Simulate a file written by an older launcher version: only a couple of fields.
            File.WriteAllText(path, "{ \"ServerRoot\": \"D:\\\\Pal\", \"BackupRetentionDays\": 3 }");

            var loaded = LauncherConfig.Load(path);

            // Existing values are preserved...
            Assert.Equal(@"D:\Pal", loaded.ServerRoot);
            Assert.Equal(3, loaded.BackupRetentionDays);

            // ...and the on-disk file now contains the new fields (rewritten to the current schema).
            var rewritten = File.ReadAllText(path);
            Assert.Contains("\"ScheduledBackupEnabled\"", rewritten);
            Assert.Contains("\"BackupOnStartup\"", rewritten);
            Assert.Contains("\"AutoUpdateEnabled\"", rewritten);
            Assert.Contains("\"LogHealthStats\"", rewritten);

            // And re-loading the healed file is a no-op (stable - no repeated rewrites).
            var before = File.GetLastWriteTimeUtc(path);
            LauncherConfig.Load(path);
            Assert.Equal(before, File.GetLastWriteTimeUtc(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_repoints_old_exe_folder_ServerRoot_to_the_data_folder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_root_{Guid.NewGuid():N}.json");
        try
        {
            // A config from before the split, whose ServerRoot was the exe folder.
            new LauncherConfig { ServerRoot = AppContext.BaseDirectory }.Save(path);
            var loaded = LauncherConfig.Load(path);
            Assert.Equal(LauncherConfig.DataRoot, loaded.ServerRoot);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Load_corrupt_json_falls_back_to_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_bad_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ this is not valid json ");
            var cfg = LauncherConfig.Load(path);
            Assert.Equal(7, cfg.BackupRetentionDays); // default, not a throw
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_migrates_legacy_nexus_layouts_and_preserves_local_layouts()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_nexus_{Guid.NewGuid():N}.json");
        try
        {
            new LauncherConfig
            {
                Mods =
                [
                    new ModEntry { ModName = "NexusScript", PackageName = "NexusScript", FolderName = "NexusScript", Source = "UE4SS", ExternalId = "375" },
                    new ModEntry { ModName = "NexusSchema", PackageName = "NexusSchema", FolderName = "NexusSchema", Source = "PalSchema", ExternalId = "1999" },
                    new ModEntry { ModName = "LocalScript", PackageName = "LocalScript", FolderName = "LocalScript", Source = "UE4SS" },
                ],
            }.Save(path);

            var loaded = LauncherConfig.Load(path);
            Assert.Equal("Nexus", loaded.Mods[0].Source);
            Assert.Equal("UE4SS", loaded.Mods[0].EffectiveLayout);
            Assert.Equal("Nexus", loaded.Mods[1].Source);
            Assert.Equal("PalSchema", loaded.Mods[1].EffectiveLayout);
            Assert.Equal("UE4SS", loaded.Mods[2].Source);
            Assert.Equal("Nexus", LauncherConfig.Load(path).Mods[0].Source);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Save_preserves_nexus_pak_without_a_package_name()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_nexus_pak_{Guid.NewGuid():N}.json");
        try
        {
            var config = new LauncherConfig
            {
                Mods = [new ModEntry { ModName = "RawPak", FolderName = "RawPak", Source = "Nexus", ExternalId = "42" }],
            };
            config.Save(path);

            var mod = Assert.Single(LauncherConfig.Load(path).Mods);
            Assert.Equal("Nexus", mod.Source);
            Assert.Equal("42", mod.ExternalId);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Load_and_save_remove_default_ue4ss_mod_entries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"launcher_defaults_{Guid.NewGuid():N}.json");
        try
        {
            var original = new LauncherConfig
            {
                Mods = new()
                {
                    new ModEntry { ModName = "BiggerBackpack", PackageName = "BiggerBackpack", FolderName = "BiggerBackpack", Source = "UE4SS", LoadOrder = 0 },
                    new ModEntry { ModName = "BPModLoaderMod", PackageName = "BPModLoaderMod", FolderName = "BPModLoaderMod", Source = "UE4SS", LoadOrder = 1 },
                    new ModEntry { ModName = "ConsoleCommandsMod", PackageName = "ConsoleCommandsMod", FolderName = "ConsoleCommandsMod", Source = "UE4SS", LoadOrder = 2 },
                },
            };
            original.Save(path);

            var loaded = LauncherConfig.Load(path);

            Assert.Single(loaded.Mods);
            Assert.Equal("BiggerBackpack", loaded.Mods[0].ModName);
            Assert.Equal(0, loaded.Mods[0].LoadOrder);
            Assert.DoesNotContain(loaded.Mods, mod => ModEntry.IsDefaultUe4ssModName(mod.ModName));

            var onDisk = File.ReadAllText(path);
            Assert.DoesNotContain("BPModLoaderMod", onDisk);
            Assert.DoesNotContain("ConsoleCommandsMod", onDisk);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
