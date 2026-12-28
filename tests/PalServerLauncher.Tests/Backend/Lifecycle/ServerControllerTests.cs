using System.Net.Sockets;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using PalServerLauncher.Tests.Support;

namespace PalServerLauncher.Tests.Backend.Lifecycle;

public class ServerControllerTests
{
    [Fact]
    public async Task Client_only_mod_is_not_activated_while_server_mods_remain_active()
    {
        using var tempDir = new TempDirectory("pal-client-only-active");
        var root = tempDir.Path;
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

    [Fact]
    public async Task Client_only_installed_mod_syncs_when_server_mods_are_disabled()
    {
        using var tempDir = new TempDirectory("pal-client-only-sync", create: false);
        var root = tempDir.Path;
        var client = Path.Combine(root, "client");
        Directory.CreateDirectory(root);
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

    /// <summary>A client-only Workshop mod is downloaded on launch only when local client sync is on, whether or not
    /// it or server mods are enabled. Reaching the download step without a Steam account logs "no Steam account is
    /// connected", which is the observable sign the mod was a download candidate.</summary>
    [Theory]
    [InlineData(true, false, true, true)]    // disabled mod, sync on: still a download candidate
    [InlineData(false, false, false, false)] // sync off: not downloaded
    [InlineData(true, true, false, false)]   // enabled mod, sync off: not downloaded
    public async Task Client_only_workshop_mod_is_downloaded_only_with_local_sync(
        bool modsEnabled, bool modEnabled, bool syncToClient, bool downloaded)
    {
        using var tempDir = new TempDirectory("pal-client-only-download");
        var logger = new Logger(false, tempDir.Combine("logs"));
        var config = new LauncherConfig
        {
            ServerRoot = tempDir.Path,
            ModsEnabled = modsEnabled,
            SyncWorkshopModsOnLaunch = true,
            SyncModsToLocalClient = syncToClient,
            Mods = [new ModEntry
            {
                ModName = "ClientOnly", WorkshopId = "123", Enabled = modEnabled, ClientOnly = true,
            }],
        };
        using var controller = new ServerController(config, logger);

        await controller.UpdateWorkshopModsAsync();

        Assert.Equal(downloaded, File.ReadAllText(logger.FilePath).Contains("no Steam account is connected"));
    }

    [Fact]
    public async Task Loose_paks_do_not_produce_missing_info_json_warnings()
    {
        using var tempDir = new TempDirectory("pal-mod-sync");
        var root = tempDir.Path;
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

    [Fact]
    public async Task Previously_forced_mod_is_not_activated_without_a_clean_original()
    {
        using var tempDir = new TempDirectory("pal-force-sync");
        var root = tempDir.Path;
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

    [Fact]
    public async Task Previously_forced_local_mod_is_not_activated_without_an_original()
    {
        using var tempDir = new TempDirectory("pal-local-force");
        var root = tempDir.Path;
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

    [Fact]
    public void Restore_original_workshop_info_requires_readable_metadata()
    {
        using var tempDir = new TempDirectory("pal-restore-info");
        var root = tempDir.Path;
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

    [Theory]
    [InlineData("hunter2hunter2 and hunter2hunter2", "hunter2hunter2", "*** and ***")] // every occurrence in one line
    [InlineData("login PASSWORD1", "password1", "login PASSWORD1")]                   // case-sensitive, like the password
    public void Redact_blanks_exact_matches_of_the_secret(string line, string secret, string expected) =>
        Assert.Equal(expected, ServerController.Redact(line, secret));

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
    public void Redact_leaves_a_line_that_never_held_the_secret()
    {
        const string line = "[04:22:56][warning] 'SSyl' (UserId=steam_765) is a cheater! Reason: used /imcheater command";

        Assert.Equal(line, ServerController.Redact(line, "AUzACTZuMsCznh0it2Xi"));
    }
}
