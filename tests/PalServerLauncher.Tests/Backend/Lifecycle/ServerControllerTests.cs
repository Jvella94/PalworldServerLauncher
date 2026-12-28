using System.Net.Sockets;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Lifecycle;

public class ServerControllerTests
{
    [Fact]
    public async Task Client_only_mod_is_not_activated_while_server_mods_remain_active()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-active-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var clientOnly = new ModEntry
            {
                ModName = "ClientOnly", WorkshopId = "111", Enabled = true, ClientOnly = true,
            };
            var serverMod = new ModEntry { ModName = "Server", WorkshopId = "222", Enabled = true };
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ModsEnabled = true,
                SyncWorkshopModsOnLaunch = false,
                Mods = [clientOnly, serverMod],
            };
            using var controller = new ServerController(config, logger);
            foreach (var (mod, package) in new[] { (clientOnly, "ClientPackage"), (serverMod, "ServerPackage") })
            {
                var folder = Path.Combine(controller.ModService.WorkshopDir, mod.WorkshopId);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "Info.json"),
                    $$"""{"PackageName":"{{package}}","InstallRule":[{"IsServer":true}]}""");
            }

            await controller.UpdateWorkshopModsAsync();

            var settings = File.ReadAllText(controller.ModService.PalModSettingsPath);
            Assert.DoesNotContain("ActiveModList=ClientPackage", settings);
            Assert.Contains("ActiveModList=ServerPackage", settings);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Client_only_installed_mod_syncs_when_server_mods_are_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-sync-{Guid.NewGuid():N}");
        var client = Path.Combine(root, "client");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var mod = new ModEntry
            {
                ModName = "ClientOnly", FolderName = "ClientOnly", Source = "Nexus",
                Enabled = false, ClientOnly = true, SyncToLocalClient = false,
            };
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ModsEnabled = false,
                SyncModsToLocalClient = true,
                LocalClientModsDirectory = client,
                Mods = [mod],
            };
            using var controller = new ServerController(config, logger);
            var source = Path.Combine(controller.ModService.WorkshopDir, mod.FolderName);
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "ClientOnly.pak"), "client package");

            await controller.UpdateWorkshopModsAsync();

            var synced = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "ClientOnly.pak");
            Assert.Equal("client package", File.ReadAllText(synced));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Disabled_client_only_workshop_mod_remains_a_launch_download_candidate()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-download-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ModsEnabled = true,
                SyncWorkshopModsOnLaunch = true,
                SyncModsToLocalClient = true,
                Mods = [new ModEntry
                {
                    ModName = "ClientOnly", WorkshopId = "123", Enabled = false, ClientOnly = true,
                }],
            };
            using var controller = new ServerController(config, logger);

            await controller.UpdateWorkshopModsAsync();

            Assert.Contains("no Steam account is connected", File.ReadAllText(logger.FilePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Client_only_workshop_mod_is_not_downloaded_when_local_sync_is_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-no-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ModsEnabled = false,
                SyncWorkshopModsOnLaunch = true,
                SyncModsToLocalClient = false,
                Mods = [new ModEntry
                {
                    ModName = "ClientOnly", WorkshopId = "123", Enabled = false, ClientOnly = true,
                }],
            };
            using var controller = new ServerController(config, logger);

            await controller.UpdateWorkshopModsAsync();

            Assert.DoesNotContain("no Steam account is connected", File.ReadAllText(logger.FilePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Enabled_client_only_workshop_mod_is_not_downloaded_when_local_sync_is_disabled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-enabled-no-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var config = new LauncherConfig
            {
                ServerRoot = root,
                ModsEnabled = true,
                SyncWorkshopModsOnLaunch = true,
                SyncModsToLocalClient = false,
                Mods = [new ModEntry
                {
                    ModName = "ClientOnly", WorkshopId = "123", Enabled = true, ClientOnly = true,
                }],
            };
            using var controller = new ServerController(config, logger);

            await controller.UpdateWorkshopModsAsync();

            Assert.DoesNotContain("no Steam account is connected", File.ReadAllText(logger.FilePath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Loose_paks_do_not_produce_missing_info_json_warnings()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-mod-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var config = new LauncherConfig
            {
                ServerRoot = root, ModsEnabled = true, SyncWorkshopModsOnLaunch = false,
                Mods =
                [
                    new ModEntry { ModName = "RawPak", FolderName = "RawPak", Source = "Nexus", ExternalId = "42" },
                    new ModEntry { ModName = "MissingWorkshop", WorkshopId = "123", Source = "Steam" },
                ],
            };
            using var controller = new ServerController(config, logger);
            Directory.CreateDirectory(controller.ModService.LoosePaksDir);
            File.WriteAllText(Path.Combine(controller.ModService.LoosePaksDir, "RawPak.pak"), "pak");

            await controller.UpdateWorkshopModsAsync();

            var log = File.ReadAllText(logger.FilePath);
            Assert.DoesNotContain("Mod 'RawPak' has no readable Info.json", log);
            Assert.Contains("Mod 'MissingWorkshop' has no readable Info.json", log);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Previously_forced_mod_is_not_activated_without_a_clean_original()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-force-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var config = new LauncherConfig
            {
                ServerRoot = root, ModsEnabled = true, SyncWorkshopModsOnLaunch = false,
                Mods = [new ModEntry { ModName = "Forced", WorkshopId = "123", ForceServerInstall = true }],
            };
            using var controller = new ServerController(config, logger);
            var folder = Path.Combine(controller.ModService.WorkshopDir, "123");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Info.json"),
                """{"PackageName":"ForcedPackage","InstallRule":[{"IsServer":true}]}""");

            await controller.UpdateWorkshopModsAsync();

            Assert.DoesNotContain("ActiveModList=ForcedPackage",
                File.ReadAllText(controller.ModService.PalModSettingsPath));
            Assert.True(config.Mods[0].ForceServerInstall);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Previously_forced_local_mod_is_not_activated_without_an_original()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-local-force-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            var mod = new ModEntry { ModName = "Local", FolderName = "Local", Source = "Local", ForceServerInstall = true };
            var config = new LauncherConfig
            {
                ServerRoot = root, ModsEnabled = true, SyncWorkshopModsOnLaunch = false, Mods = [mod],
            };
            using var controller = new ServerController(config, logger);
            var folder = Path.Combine(controller.ModService.WorkshopDir, "Local");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Info.json"),
                """{"PackageName":"LocalPackage","InstallRule":[{"IsServer":true}]}""");

            await controller.UpdateWorkshopModsAsync();

            Assert.DoesNotContain("ActiveModList=LocalPackage",
                File.ReadAllText(controller.ModService.PalModSettingsPath));
            Assert.True(mod.ForceServerInstall);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Restore_original_workshop_info_requires_readable_metadata()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-restore-info-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var logger = new Logger(false, Path.Combine(root, "logs"));
            using var controller = new ServerController(new LauncherConfig { ServerRoot = root }, logger);
            var destination = Path.Combine(controller.ModService.WorkshopDir, "123", "Info.json");
            var original = Path.Combine(new SteamCmd(root).WorkshopContentDir("123"), "Info.json");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.CreateDirectory(Path.GetDirectoryName(original)!);
            const string forced = """{"PackageName":"Test","InstallRule":[{"IsServer":true}]}""";
            const string clean = """{"PackageName":"Test","InstallRule":[{"IsServer":false}]}""";
            File.WriteAllText(destination, forced);
            File.WriteAllText(original, "invalid");

            Assert.False(controller.RestoreOriginalModInfoCore("123"));
            Assert.Equal(forced, File.ReadAllText(destination));

            File.WriteAllText(original, clean);
            Assert.True(controller.RestoreOriginalModInfoCore("123"));
            Assert.Equal(clean, File.ReadAllText(destination));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FindFreeUdpPort_returns_the_start_port_when_free()
    {
        // Pick a high port unlikely to be in use.
        var port = ServerController.FindFreeUdpPort(51000);
        Assert.InRange(port, 51000, 65535);

        // Confirm it really is bindable.
        using var probe = new UdpClient(port);
        Assert.True(true);
    }

    [Fact]
    public void FindFreeUdpPort_skips_a_port_already_in_use()
    {
        using var occupied = new UdpClient(52000);
        var port = ServerController.FindFreeUdpPort(52000);

        Assert.NotEqual(52000, port);
        Assert.InRange(port, 52001, 65535);
    }

    [Fact]
    public void GenerateAdminPassword_is_20_alphanumeric_chars()
    {
        var password = ServerController.GenerateAdminPassword();
        Assert.Equal(20, password.Length);
        Assert.All(password, c => Assert.True(char.IsAsciiLetterOrDigit(c)));
    }

    [Fact]
    public void GenerateAdminPassword_differs_each_call()
    {
        // CSPRNG - two draws must not collide (not a time/source-derivable value).
        Assert.NotEqual(ServerController.GenerateAdminPassword(), ServerController.GenerateAdminPassword());
    }

    [Theory]
    [InlineData(60, 60)]   // an explicit timed shutdown keeps its duration...
    [InlineData(5, 5)]
    [InlineData(3600, 3600)]
    public void ShutdownWaitSeconds_honors_an_explicit_timer(int requested, int expected)
    {
        // ...even on an empty server. The bug: an empty server clamped a requested timer down to 1s.
        Assert.Equal(expected, ServerController.ShutdownWaitSeconds(requested));
    }

    [Theory]
    [InlineData(0)]        // a plain Stop passes 0
    [InlineData(-5)]       // and never below Palworld's minimum
    public void ShutdownWaitSeconds_clamps_to_one_second_minimum(int requested)
    {
        // Palworld's POST /shutdown rejects waittime=0 with a 400.
        Assert.Equal(1, ServerController.ShutdownWaitSeconds(requested));
    }

    [Theory]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/metrics OK")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/info OK")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/players OK")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/announce OK")] // commands are noise too
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/kick OK")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/shutdown OK")]
    public void IsRestAccessLogLine_filters_every_rest_access(string line)
    {
        Assert.True(ServerController.IsRestAccessLogLine(line));
    }

    [Theory]
    [InlineData("[2026-07-12 03:48:24] [LOG] Server started on port 8211")] // ordinary output stays
    [InlineData("[2026-07-12 03:48:24] [CHAT] <SSyl> hello")]
    [InlineData("")]
    public void IsRestAccessLogLine_keeps_ordinary_output(string line)
    {
        Assert.False(ServerController.IsRestAccessLogLine(line));
    }

    [Theory]
    [InlineData(null)]   // end-of-stream marker
    [InlineData("")]     // blank line the server emits after each REST access
    [InlineData("   ")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/players OK")] // health-poll spam
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/ban OK")]     // command spam, dropped now
    public void ShouldLogServerLine_drops_noise(string? line)
    {
        Assert.False(ServerController.ShouldLogServerLine(line));
    }

    [Theory]
    [InlineData("[2026-07-12 03:48:24] [LOG] Server started on port 8211")] // ordinary output
    [InlineData("[2026-07-12 03:48:24] [CHAT] <SSyl> hello")]               // chat output stays
    public void ShouldLogServerLine_keeps_real_output(string line)
    {
        Assert.True(ServerController.ShouldLogServerLine(line));
    }

    [Theory]
    [InlineData("[2026-07-12 03:48:24] [CHAT] <SSyl> hello there")]
    [InlineData("[2026-07-09 22:57:26] [CHAT] <Someone> 2.5 is ok")]
    // PalDefender replaces the vanilla [CHAT] line with its own tags (GitHub issue #8)
    [InlineData("[20:03:50][info] [Chat::Global]['Someone' (UserId=steam_11111111111111111, IP=127.0.0.1)]: hello")]
    [InlineData("[20:03:50][info] [Chat::Local]['Someone' (UserId=steam_11111111111111111, IP=127.0.0.1)]: hello")]
    [InlineData("[20:03:50][info] [Chat::Guild]['Someone' (UserId=steam_11111111111111111, IP=127.0.0.1)]: hello")]
    public void IsChatLine_matches_chat_output(string line)
    {
        Assert.True(ServerController.IsChatLine(line));
    }

    [Theory]
    [InlineData("[2026-07-12 03:48:24] [LOG] Server started on port 8211")]
    [InlineData("[2026-07-12 03:48:24] [LOG] REST accessed endpoint /v1/api/players OK")]
    public void IsChatLine_ignores_non_chat(string line)
    {
        Assert.False(ServerController.IsChatLine(line));
    }

    [Fact]
    public void Redact_blanks_the_admin_password_whatever_command_carried_it()
    {
        const string password = "AUzACTZuMsCznh0it2Xi";

        // Matching on the value, so every spelling of the command goes the same way.
        Assert.Equal("[04:22:51][info] [Chat::Global]['SSyl' (UserId=steam_765)]: /adminlogin ***",
            ServerController.Redact(
                $"[04:22:51][info] [Chat::Global]['SSyl' (UserId=steam_765)]: /adminlogin {password}", password));
        Assert.Equal("[CHAT] <SSyl> /AdminPassword ***",
            ServerController.Redact($"[CHAT] <SSyl> /AdminPassword {password}", password));
        Assert.Equal("/moderator *** please",
            ServerController.Redact($"/moderator {password} please", password));
    }

    [Fact]
    public void Redact_blanks_every_occurrence_in_one_line()
    {
        Assert.Equal("*** and ***", ServerController.Redact("hunter2hunter2 and hunter2hunter2", "hunter2hunter2"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]    // under MinRedactableSecret
    [InlineData("1234567")]  // one under
    public void Redact_leaves_the_line_alone_when_there_is_no_usable_secret(string? secret)
    {
        const string line = "Server started, short 1234567 password";

        Assert.Equal(line, ServerController.Redact(line, secret));
    }

    [Fact]
    public void Redact_is_case_sensitive_because_the_password_is()
    {
        Assert.Equal("login PASSWORD1", ServerController.Redact("login PASSWORD1", "password1"));
    }

    [Fact]
    public void Redact_leaves_a_line_that_never_held_the_secret()
    {
        const string line = "[04:22:56][warning] 'SSyl' (UserId=steam_765) is a cheater! Reason: used /imcheater command";

        Assert.Equal(line, ServerController.Redact(line, "AUzACTZuMsCznh0it2Xi"));
    }
}
