using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using PalServerLauncher.Localization;

namespace PalServerLauncher.Tests.Backend.Mods;

public class LocalClientSyncTests
{
    [Fact]
    public void Manifest_replace_retries_transient_lock_errors()
    {
        var attempts = 0;
        var waits = new List<TimeSpan>();
        LocalClientSyncSession.RetryOnLock(() =>
        {
            if (++attempts < 3)
                throw new UnauthorizedAccessException("locked");
        }, waits.Add);

        Assert.Equal(3, attempts);
        Assert.Equal(LocalClientSyncSession.LockRetryDelays.Take(2), waits);
    }

    [Fact]
    public void Manifest_replace_gives_up_after_retry_budget()
    {
        var attempts = 0;
        Assert.Throws<IOException>(() => LocalClientSyncSession.RetryOnLock(() =>
        {
            attempts++;
            throw new IOException("locked");
        }, _ => { }));
        Assert.Equal(LocalClientSyncSession.LockRetryDelays.Length + 1, attempts);
    }

    [Fact]
    public void Manifest_replace_does_not_retry_unrelated_errors()
    {
        var attempts = 0;
        Assert.Throws<InvalidOperationException>(() => LocalClientSyncSession.RetryOnLock(() =>
        {
            attempts++;
            throw new InvalidOperationException();
        }, _ => { }));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void Mod_save_files_with_a_rolling_backup_are_not_synced_or_reported()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-saves-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var source = Path.Combine(service.CustomUe4ssModsDir, "Example");
            var target = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "enabled.txt"), "");
            File.WriteAllText(Path.Combine(source, "journal.lua"), "server journal");
            File.WriteAllText(Path.Combine(source, "journal.lua.bak"), "server journal");
            File.WriteAllText(Path.Combine(source, "places.lua"), "server places");
            File.WriteAllText(Path.Combine(source, "places.lua.bak"), "server places");
            var journal = Path.Combine(target, "journal.lua");
            File.WriteAllText(journal, "client journal");
            File.WriteAllText(journal + ".bak", "client journal");
            var notices = new List<string>();
            service.LocalClientSyncNotice += paths => notices.AddRange(paths.Select(item => item.Path));
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };

            Assert.True(service.SyncToLocalClientPaks([mod], client));

            Assert.True(File.Exists(Path.Combine(target, "enabled.txt")));
            Assert.Equal("client journal", File.ReadAllText(journal));
            Assert.False(File.Exists(Path.Combine(target, "places.lua")));
            Assert.False(File.Exists(Path.Combine(target, "places.lua.bak")));

            // The client keeps playing and writes its own saves; cleanup leaves and does not report them.
            File.WriteAllText(Path.Combine(target, "places.lua"), "client places");
            File.WriteAllText(Path.Combine(target, "places.lua.bak"), "client places");
            Assert.True(service.SyncToLocalClientPaks([], client));

            Assert.Equal("client journal", File.ReadAllText(journal));
            Assert.Equal("client places", File.ReadAllText(Path.Combine(target, "places.lua")));
            Assert.DoesNotContain(notices, path => path.Contains("journal", StringComparison.OrdinalIgnoreCase)
                                                   || path.Contains("places", StringComparison.OrdinalIgnoreCase));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\scenes.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\TIMERS.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\settings.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\wheel.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\places.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\automations.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\journal.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\magentory.lua", true)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\Scripts\timers.lua", false)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\FTVModController\enabled.txt", false)]
    [InlineData(@"Pal\Binaries\Win64\ue4ss\Mods\OtherMod\scenes.lua", false)]
    public void Known_mod_save_files_are_runtime_data_without_a_backup(string path, bool expected) =>
        Assert.Equal(expected, LocalClientSyncSession.IsRuntimeDataFile(path));

    /// <summary>Checks the FTVModController ignore list against the mod's real <c>store.save("name", ...)</c> calls.
    /// The mod is not part of this repository, so set <c>PALWORLD_FTVMODCONTROLLER_DIR</c> to its folder (the one
    /// containing <c>Scripts</c>) to run the check; without it the test has nothing to compare and returns.</summary>
    [Fact]
    public void Ftv_mod_controller_save_names_match_store_save_calls()
    {
        var modDirectory = Environment.GetEnvironmentVariable("PALWORLD_FTVMODCONTROLLER_DIR");
        if (string.IsNullOrWhiteSpace(modDirectory))
            return;
        var scripts = Path.Combine(modDirectory, "Scripts");
        Assert.True(File.Exists(Path.Combine(scripts, "store.lua")), $"store.lua not found under {scripts}");

        var call = new System.Text.RegularExpressions.Regex(@"\bstore\.save\(\s*""([^""]+)""");
        var saved = Directory.EnumerateFiles(scripts, "*.lua", SearchOption.AllDirectories)
            .SelectMany(file => call.Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value + ".lua"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(saved);

        var listed = LocalClientSyncSession.KnownModSaveFiles["FTVModController"];
        Assert.Empty(saved.Except(listed, StringComparer.OrdinalIgnoreCase));
        Assert.Empty(listed.Except(saved, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Notice_groups_paths_by_reason_and_keeps_errors_separate()
    {
        var text = MainWindow.FormatLocalClientSyncNotice(
        [
            new("first", ClientSyncNoticeReason.Added),
            new("changed", ClientSyncNoticeReason.Changed),
            new("second", ClientSyncNoticeReason.Added),
            new("access denied", ClientSyncNoticeReason.Error),
        ]);

        var added = text.IndexOf(Strings.Mods_ClientSyncReasonAdded, StringComparison.Ordinal);
        var changed = text.IndexOf(Strings.Mods_ClientSyncReasonChanged, StringComparison.Ordinal);
        var error = text.IndexOf(Strings.Mods_ClientSyncReasonError, StringComparison.Ordinal);
        Assert.True(added >= 0 && changed > added && error > changed);
        Assert.True(text.IndexOf("first", StringComparison.Ordinal) < changed);
        Assert.True(text.IndexOf("second", StringComparison.Ordinal) < changed);
        Assert.True(text.IndexOf("access denied", StringComparison.Ordinal) > error);
    }

    [Fact]
    public void Cleanup_reports_distinct_reasons_for_preserved_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-reasons-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            Directory.CreateDirectory(target);
            var existing = Path.Combine(target, "existing.pak");
            var changed = Path.Combine(target, "changed.pak");
            var added = Path.Combine(target, "added.pak");
            var source = Path.Combine(root, "source.pak");
            File.WriteAllText(existing, "client");
            File.WriteAllText(source, "server");
            var session = LocalClientSyncSession.Start(client, target, root);
            session.Copy(source, existing);
            session.Copy(source, changed);
            File.WriteAllText(changed, "modified");
            File.WriteAllText(added, "added");

            var notices = LocalClientSyncSession.Cleanup(client, target, root);

            Assert.Contains(notices, notice => notice.Path == Path.GetRelativePath(client, existing)
                && notice.Reason == ClientSyncNoticeReason.AlreadyExists);
            Assert.Contains(notices, notice => notice.Path == Path.GetRelativePath(client, changed)
                && notice.Reason == ClientSyncNoticeReason.Changed);
            Assert.Contains(notices, notice => notice.Path == Path.GetRelativePath(client, added)
                && notice.Reason == ClientSyncNoticeReason.Added);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Existing_client_config_is_preserved_without_a_conflict_notice()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-config-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var source = Path.Combine(service.CustomUe4ssModsDir, "Example");
            var target = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "config.lua"), "server config");
            File.WriteAllText(Path.Combine(source, "main.lua"), "server script");
            var config = Path.Combine(target, "config.lua");
            var script = Path.Combine(target, "main.lua");
            File.WriteAllText(config, "client config");
            File.WriteAllText(script, "client script");
            var notices = new List<string>();
            service.LocalClientSyncNotice += paths => notices.AddRange(paths.Select(item => item.Path));
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };

            Assert.True(service.SyncToLocalClientPaks([mod], client));
            Assert.True(service.SyncToLocalClientPaks([], client));

            Assert.Equal("client config", File.ReadAllText(config));
            Assert.DoesNotContain(config, notices);
            Assert.Contains(script, notices);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Changed_or_added_client_configs_are_kept_without_cleanup_notices()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-config-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var source = Path.Combine(service.CustomUe4ssModsDir, "Example");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "CONFIG.LUA"), "server config");
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));

            var target = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example");
            var changed = Path.Combine(target, "CONFIG.LUA");
            var addedDirectory = Path.Combine(target, "nested");
            Directory.CreateDirectory(addedDirectory);
            var added = Path.Combine(addedDirectory, "config.lua");
            var other = Path.Combine(target, "settings.lua");
            File.WriteAllText(changed, "changed config");
            File.WriteAllText(added, "added config");
            File.WriteAllText(other, "added settings");
            var notices = new List<string>();
            service.LocalClientSyncNotice += paths => notices.AddRange(paths.Select(item => item.Path));

            Assert.True(service.SyncToLocalClientPaks([], client));

            Assert.Equal("changed config", File.ReadAllText(changed));
            Assert.Equal("added config", File.ReadAllText(added));
            Assert.DoesNotContain(changed, notices);
            Assert.DoesNotContain(added, notices);
            Assert.Contains(other, notices);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Sync_logs_manifest_write_failure_with_the_affected_path()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            var temporary = Path.Combine(target, ".palworld-launcher-mods.json.tmp");
            Directory.CreateDirectory(temporary);
            var logger = new Logger(verbose: false, logDirectory: Path.Combine(root, "logs"));
            var service = new ModService(root, logger);
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example" };

            Assert.False(service.SyncToLocalClientPaks([mod], client));

            var failure = File.ReadLines(logger.FilePath).Single(line => line.Contains("sync or cleanup failed"));
            Assert.Contains(temporary, failure, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("writ", failure, StringComparison.OrdinalIgnoreCase);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Cleanup_logs_the_client_file_it_could_not_remove()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var logger = new Logger(verbose: false, logDirectory: Path.Combine(root, "logs"));
            var service = new ModService(root, logger);
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak");
            IReadOnlyList<ClientSyncNotice>? notice = null;
            service.LocalClientSyncNotice += items => notice = items;

            using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.False(service.SyncToLocalClientPaks([], client));

            Assert.NotNull(notice);
            Assert.Contains(notice, item => item.Reason == ClientSyncNoticeReason.Error
                && item.Path.Contains(target, StringComparison.OrdinalIgnoreCase)
                && item.Path.Contains("delet", StringComparison.OrdinalIgnoreCase));
            var failure = File.ReadLines(logger.FilePath).Single(line => line.Contains("sync or cleanup failed"));
            Assert.Contains(target, failure, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("delet", failure, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(target));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Manifest_replacement_failure_identifies_both_paths()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-move-error-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            var manifest = Path.Combine(target, ".palworld-launcher-mods.json");
            var session = LocalClientSyncSession.Start(client, target, root);
            var source = Path.Combine(root, "Example.pak");
            File.WriteAllText(source, "server");
            using var locked = File.Open(manifest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            var error = Assert.ThrowsAny<IOException>(() => session.Copy(source, Path.Combine(target, "Example.pak")));

            Assert.Contains(manifest + ".tmp", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains($"to '{manifest}'", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("mov", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Client_only_mod_is_selected_for_local_sync_without_server_or_client_flags()
    {
        var clientOnly = new ModEntry
        {
            ModName = "ClientOnly", Enabled = false, ClientOnly = true, SyncToLocalClient = false,
        };
        var shared = new ModEntry
        {
            ModName = "Shared", Enabled = true, SyncToLocalClient = true,
        };
        var serverOnly = new ModEntry
        {
            ModName = "ServerOnly", Enabled = false, SyncToLocalClient = true,
        };
        var notSelected = new ModEntry
        {
            ModName = "NotSelected", Enabled = true, SyncToLocalClient = false,
        };

        var selected = ModService.SelectLocalClientMods([clientOnly, shared, serverOnly, notSelected]);

        Assert.Equal(new[] { "ClientOnly", "Shared" }, selected.Select(mod => mod.ModName));
    }

    [Fact]
    public void Client_sync_skips_server_logs_and_does_not_report_new_client_logs()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-logs-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var source = Path.Combine(service.CustomUe4ssModsDir, "Example", "Scripts");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "main.lua"), "script");
            File.WriteAllText(Path.Combine(source, "Server.LOG"), "server log");
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };
            IReadOnlyList<string>? notice = null;
            service.LocalClientSyncNotice += paths => notice = paths.Select(item => item.Path).ToArray();

            Assert.True(service.SyncToLocalClientPaks([mod], client));
            var target = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example", "Scripts");
            Assert.False(File.Exists(Path.Combine(target, "Server.LOG")));
            Assert.True(File.Exists(Path.Combine(target, "main.lua")));
            var log = Path.Combine(target, "Client.log");
            File.WriteAllText(log, "client log");
            var additional = Path.Combine(target, "settings.txt");
            File.WriteAllText(additional, "user file");

            Assert.True(service.SyncToLocalClientPaks([], client));
            Assert.True(File.Exists(log));
            Assert.NotNull(notice);
            Assert.Contains(additional, notice);
            Assert.DoesNotContain(log, notice);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Cleanup_preserves_logs_tracked_by_an_earlier_sync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-old-log-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var pakDirectory = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            Directory.CreateDirectory(pakDirectory);
            var log = Path.Combine(pakDirectory, "Old.LOG");
            File.WriteAllText(log, "server log");
            var relative = Path.GetRelativePath(client, log);
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("server log")));
            var manifest = new
            {
                Version = 2,
                OwnerServerRoot = Path.GetFullPath(root),
                Files = new Dictionary<string, string?> { [relative] = hash },
                Conflicts = new[] { relative },
            };
            File.WriteAllText(Path.Combine(pakDirectory, ".palworld-launcher-mods.json"),
                System.Text.Json.JsonSerializer.Serialize(manifest));

            var notices = LocalClientSyncSession.Cleanup(client, pakDirectory, root);
            Assert.True(File.Exists(log));
            Assert.Empty(notices);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Sync_preserves_preexisting_client_paks_when_names_collide()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            Directory.CreateDirectory(target);
            var existing = Path.Combine(target, "Example.pak");
            File.WriteAllText(existing, "manual");

            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));
            Assert.Equal("manual", File.ReadAllText(existing));
            Assert.True(service.SyncToLocalClientPaks([], client));
            Assert.Equal("manual", File.ReadAllText(existing));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Cleanup_removes_synced_framework_files_but_preserves_new_files_and_modified_paks()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            IReadOnlyList<string>? notice = null;
            service.LocalClientSyncNotice += paths => notice = paths.Select(item => item.Path).ToArray();
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var scripts = Path.Combine(service.CustomUe4ssModsDir, "Example", "Scripts");
            Directory.CreateDirectory(scripts);
            File.WriteAllText(Path.Combine(scripts, "main.lua"), "server script");
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));

            var pak = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak");
            var clientScripts = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example", "Scripts");
            var script = Path.Combine(clientScripts, "main.lua");
            var added = Path.Combine(clientScripts, "user.txt");
            var addedFolder = Path.Combine(clientScripts, "user-folder");
            Directory.CreateDirectory(addedFolder);
            File.WriteAllText(pak, "user changes");
            File.WriteAllText(added, "user file");

            Assert.True(service.SyncToLocalClientPaks([], client));
            Assert.Equal("user changes", File.ReadAllText(pak));
            Assert.False(File.Exists(script));
            Assert.Equal("user file", File.ReadAllText(added));
            Assert.NotNull(notice);
            Assert.Contains(notice, path => path.EndsWith("Example.pak", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(notice, path => path.EndsWith("user.txt", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(notice, path => path.EndsWith("user-folder", StringComparison.OrdinalIgnoreCase));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Sync_preserves_existing_script_files_and_cleans_only_new_copies()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-script-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var source = Path.Combine(service.CustomUe4ssModsDir, "Example", "Scripts");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "main.lua"), "server");
            File.WriteAllText(Path.Combine(source, "extra.lua"), "extra");
            var target = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "Example", "Scripts");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "main.lua"), "manual");
            var mod = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };

            Assert.True(service.SyncToLocalClientPaks([mod], client));
            Assert.Equal("manual", File.ReadAllText(Path.Combine(target, "main.lua")));
            Assert.True(service.SyncToLocalClientPaks([], client));
            Assert.Equal("manual", File.ReadAllText(Path.Combine(target, "main.lua")));
            Assert.False(File.Exists(Path.Combine(target, "extra.lua")));
            Assert.True(Directory.Exists(target));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Stopping_server_removes_synced_client_files_even_when_sync_was_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-stop-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var logger = new Logger(verbose: false, logDirectory: Path.Combine(root, "logs"));
            var config = new LauncherConfig { ServerRoot = root, LocalClientModsDirectory = client };
            using var controller = new ServerController(config, logger);
            Directory.CreateDirectory(controller.ModService.LoosePaksDir);
            File.WriteAllText(Path.Combine(controller.ModService.LoosePaksDir, "Example.pak"), "server");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(controller.ModService.SyncToLocalClientPaks([mod], client));
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak");

            await controller.StopAsync(graceful: false);
            Assert.False(File.Exists(target));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Stop_cleans_the_original_client_when_the_configured_path_changes()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-path-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "first-client");
            var config = new LauncherConfig { ServerRoot = root, LocalClientModsDirectory = Path.Combine(root, "other-client") };
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak");

            using var controller = new ServerController(config, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            await controller.StopAsync(graceful: false);
            Assert.False(File.Exists(target));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Old_unverified_manifest_does_not_authorize_deleting_client_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-old-sync-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            Directory.CreateDirectory(target);
            var file = Path.Combine(target, "Example.pak");
            File.WriteAllText(file, "manual");
            File.WriteAllText(Path.Combine(target, ".palworld-launcher-mods.json"), """{"CopiedFiles":["Example.pak"]}""");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            IReadOnlyList<string>? notice = null;
            service.LocalClientSyncNotice += paths => notice = paths.Select(item => item.Path).ToArray();

            Assert.False(service.SyncToLocalClientPaks([], client));
            Assert.Equal("manual", File.ReadAllText(file));
            Assert.NotNull(notice);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Missing_manifest_preserves_synced_files_and_reports_cleanup_failure()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-missing-manifest-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));
            var target = Path.Combine(client, "Pal", "Content", "Paks", "~mods");
            File.Delete(Path.Combine(target, ".palworld-launcher-mods.json"));
            IReadOnlyList<string>? notice = null;
            service.LocalClientSyncNotice += paths => notice = paths.Select(item => item.Path).ToArray();

            Assert.False(service.SyncToLocalClientPaks([], client));
            Assert.True(File.Exists(Path.Combine(target, "Example.pak")));
            Assert.NotNull(notice);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Delayed_stop_cleanup_does_not_remove_a_newer_sync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-race-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var service = new ModService(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "server");
            var generation = service.ClientSyncGeneration;
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(service.SyncToLocalClientPaks([mod], client));

            service.CleanupSyncedLocalClients(client, generation);
            Assert.True(File.Exists(Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Server_start_reconciles_disabled_bundled_components()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-disabled-bundle-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "mod-bundles.json"),
                """[{"Id":"bundle","Identifiers":["ScriptPart","SchemaPart","Example_P"]}]""");
            var mod = new ModEntry { Source = "Nexus", InstallLayout = "UE4SS", FolderName = "Example_P",
                PackageName = "Example_P", BundleId = "bundle", Enabled = false };
            var config = new LauncherConfig
            {
                ServerRoot = root, ModsEnabled = true, Mods = [mod], SyncWorkshopModsOnLaunch = false,
                BackupOnStartup = false, UpdateOnStart = false,
            };
            var exe = ProcessScanner.ExpectedExePath(root);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");
            using var controller = new ServerController(config, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            var service = controller.ModService;
            var script = Path.Combine(service.CustomUe4ssModsDir, "ScriptPart");
            var schema = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "SchemaPart");
            Directory.CreateDirectory(script);
            Directory.CreateDirectory(schema);
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(script, "enabled.txt"), "script");
            File.WriteAllText(Path.Combine(schema, "config.json"), "schema");
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example_P.pak.disabled"), "pak");

            await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => controller.StartAsync());

            Assert.False(Directory.Exists(script));
            Assert.False(Directory.Exists(schema));
            Assert.Single(Directory.GetFiles(root, "enabled.txt", SearchOption.AllDirectories));
            Assert.Single(Directory.GetFiles(root, "config.json", SearchOption.AllDirectories));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example_P.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Server_start_stops_when_bundle_metadata_is_missing()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-missing-bundle-{Guid.NewGuid():N}");
        try
        {
            var config = new LauncherConfig
            {
                ServerRoot = root, ModsEnabled = true, SyncWorkshopModsOnLaunch = false,
                BackupOnStartup = false, UpdateOnStart = false,
                Mods = [new ModEntry { FolderName = "Example", BundleId = "missing", Enabled = false }],
            };
            var exe = ProcessScanner.ExpectedExePath(root);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");
            var logger = new Logger(verbose: false, logDirectory: Path.Combine(root, "logs"));
            var messages = new List<LogEntry>();
            logger.LineForUi += messages.Add;
            using var controller = new ServerController(config, logger);

            await controller.StartAsync();

            Assert.Equal(PalServerLauncher.State.ServerState.Stopped, controller.State);
            Assert.Contains(messages, entry => entry.Text.Contains(
                "Server start cancelled because mod components could not be reconciled", StringComparison.Ordinal));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Failed_server_launch_cleans_the_synced_client_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-launch-fail-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example",
                Enabled = true, SyncToLocalClient = true };
            var config = new LauncherConfig
            {
                ServerRoot = root, LocalClientModsDirectory = client, ModsEnabled = true, Mods = [mod],
                SyncModsToLocalClient = true, SyncWorkshopModsOnLaunch = false,
                BackupOnStartup = false, UpdateOnStart = false,
            };
            var exe = ProcessScanner.ExpectedExePath(root);
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");
            using var controller = new ServerController(config, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
            Directory.CreateDirectory(controller.ModService.LoosePaksDir);
            File.WriteAllText(Path.Combine(controller.ModService.LoosePaksDir, "Example.pak"), "server");

            await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => controller.StartAsync());
            Assert.False(File.Exists(Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Another_server_does_not_remove_or_replace_an_active_client_sync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-sync-owner-{Guid.NewGuid():N}");
        try
        {
            var client = Path.Combine(root, "client");
            var firstRoot = Path.Combine(root, "first");
            var secondRoot = Path.Combine(root, "second");
            var first = new ModService(firstRoot, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs1")));
            var second = new ModService(secondRoot, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs2")));
            Directory.CreateDirectory(first.LoosePaksDir);
            File.WriteAllText(Path.Combine(first.LoosePaksDir, "Example.pak"), "first");
            var mod = new ModEntry { Source = "LoosePak", FolderName = "Example", PackageName = "Example" };
            Assert.True(first.SyncToLocalClientPaks([mod], client));

            Assert.False(second.SyncToLocalClientPaks([], client));
            Assert.Equal("first", File.ReadAllText(Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
