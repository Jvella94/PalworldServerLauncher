using System.Linq;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Mods;

public class LoosePakModsTests
{
    [Fact]
    public void Reconcile_moves_disabled_tracked_pak_outside_server_paks()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var disabled = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
            File.WriteAllText(disabled, "pak");
            var entry = new ModEntry { FolderName = "Example", PackageName = "Example", Enabled = false };

            service.ReconcileManagedModComponents([entry]);

            Assert.False(File.Exists(disabled));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
            var sources = Directory.GetFiles(root, "Example.pak", SearchOption.AllDirectories);
            Assert.Single(sources);
            Assert.Equal("pak", File.ReadAllText(sources[0]));
            Assert.False(sources[0].StartsWith(service.LoosePaksDir + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Client_only_pak_is_staged_and_synced_without_server_deployment(bool enabled)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var serverFile = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(serverFile, "pak");
            var mod = new ModEntry { FolderName = "Example", PackageName = "Example", Enabled = enabled, ClientOnly = true };
            var client = Path.Combine(root, "client");

            service.ReconcileManagedModComponents([mod]);
            Assert.True(service.SyncToLocalClientPaks(ModService.SelectLocalClientMods([mod]), client));

            Assert.False(File.Exists(serverFile));
            var clientFile = Path.Combine(client, "Pal", "Content", "Paks", "~mods", "Example.pak");
            Assert.Equal("pak", File.ReadAllText(clientFile));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Staged_disabled_pak_remains_discoverable()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak.disabled"), "pak");
            service.ReconcileManagedModComponents(
                [new ModEntry { FolderName = "Example", PackageName = "Example", Enabled = false }]);

            var detected = Assert.Single(service.ScanDetectedModEntries());
            Assert.Equal("Example", detected.FolderName);
            Assert.False(detected.Enabled);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Imported_pak_is_staged_until_server_deployment()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1, 2, 3], "Example.pak", 42));
            var serverFile = Path.Combine(service.LoosePaksDir, "Example.pak");
            Assert.False(File.Exists(serverFile));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));

            service.ReconcileManagedModComponents([entry]);

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(serverFile));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Updating_a_staged_disabled_pak_preserves_server_disable()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak.disabled"), "old");
            var entry = new ModEntry { FolderName = "Example", PackageName = "Example", Enabled = false };
            service.ReconcileManagedModComponents([entry]);
            var download = Path.Combine(root, "download");
            Directory.CreateDirectory(download);
            File.WriteAllText(Path.Combine(download, "Example.pak"), "new");

            service.UpdateExistingModDirectory(entry, download);

            Assert.Equal("new", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Removing_staged_mod_removes_only_its_owned_deployment()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var first = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "First.pak", 1));
            var second = Assert.IsType<ModEntry>(service.InstallNexusArchive([2], "Second.pak", 2));
            service.ReconcileManagedModComponents([first, second]);

            Assert.True(service.MoveModEntrySourceToRecycleBin(first));

            Assert.False(File.Exists(Path.Combine(service.StagedLoosePaksDir, "First.pak")));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "First.pak")));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Second.pak")));
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "Second.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, true, false, true, true)]
    [InlineData(false, false, true, false, true)]
    [InlineData(false, true, true, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, true, true, false, true)]
    public void Server_and_client_pak_deployment_follow_selection(
        bool enabled, bool clientSync, bool clientOnly, bool serverExpected, bool clientExpected)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "pak");
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.utoc"), "utoc");
            var entry = new ModEntry { FolderName = "Example", Enabled = enabled,
                SyncToLocalClient = clientSync, ClientOnly = clientOnly };
            service.ReconcileManagedModComponents([entry]);
            var client = Path.Combine(root, "client");

            Assert.True(service.SyncToLocalClientPaks(ModService.SelectLocalClientMods([entry]), client));

            var clientPaks = ModService.ResolveLocalClientPaksDirectory(client);
            foreach (var name in new[] { "Example.pak", "Example.utoc" })
            {
                Assert.Equal(serverExpected, File.Exists(Path.Combine(service.LoosePaksDir, name)));
                Assert.Equal(clientExpected, File.Exists(Path.Combine(clientPaks, name)));
                Assert.False(File.Exists(Path.Combine(clientPaks, name + ".disabled")));
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Changed_server_deployment_is_preserved_when_disabling()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            service.ReconcileManagedModComponents([entry]);
            var serverFile = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(serverFile, "user change");
            entry.Enabled = false;

            Assert.Throws<IOException>(() => service.ReconcileManagedModComponents([entry]));
            Assert.Equal("user change", File.ReadAllText(serverFile));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Interrupted_deployment_without_destination_is_retried()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            File.WriteAllText(Path.Combine(root, ".palworld-server-paks.json"),
                """{"Version":1,"Files":{"Example.pak":null}}""");

            service.ReconcileManagedModComponents([entry]);

            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Client_only_bundle_syncs_script_from_inactive_server_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "mod-bundles.json"),
                """[{"Id":"bundle","Identifiers":["Script","Example"]}]""");
            var service = new ModService(root, new Logger(verbose: false));
            var script = Path.Combine(service.CustomUe4ssModsDir, "Script", "Scripts");
            Directory.CreateDirectory(script);
            File.WriteAllText(Path.Combine(script, "main.lua"), "script");
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "pak");
            var entry = new ModEntry { FolderName = "Example", BundleId = "bundle",
                ClientOnly = true, Enabled = false };
            service.ReconcileManagedModComponents([entry]);
            var client = Path.Combine(root, "client");

            Assert.True(service.SyncToLocalClientPaks(ModService.SelectLocalClientMods([entry]), client));

            Assert.False(Directory.Exists(script));
            Assert.Equal("script", File.ReadAllText(Path.Combine(client, "Pal", "Binaries", "Win64",
                "ue4ss", "Mods", "Script", "Scripts", "main.lua")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Removing_native_client_only_mod_does_not_remove_unrelated_staged_pak()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var pak = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            service.ReconcileManagedModComponents([pak]);
            var native = new ModEntry { FolderName = "Example", PackageName = "Example",
                InstallLayout = "UE4SSClientOnly", ClientOnly = true };

            Assert.True(service.MoveModEntrySourceToRecycleBin(native));

            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Missing_staged_original_does_not_delete_only_remaining_server_copy()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            service.ReconcileManagedModComponents([entry]);
            File.Delete(Path.Combine(service.StagedLoosePaksDir, "Example.pak"));
            entry.Enabled = false;

            Assert.Throws<IOException>(() => service.ReconcileManagedModComponents([entry]));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Unowned_server_pak_is_not_overwritten_by_staged_mod()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            Directory.CreateDirectory(service.LoosePaksDir);
            var serverFile = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(serverFile, "user file");

            Assert.Throws<IOException>(() => service.ReconcileManagedModComponents([entry]));
            Assert.Equal("user file", File.ReadAllText(serverFile));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Interrupted_deployment_with_existing_destination_requires_review()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallNexusArchive([1], "Example.pak", 42));
            Directory.CreateDirectory(service.LoosePaksDir);
            var serverFile = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(serverFile, "unknown");
            File.WriteAllText(Path.Combine(root, ".palworld-server-paks.json"),
                """{"Version":1,"Files":{"Example.pak":null}}""");

            Assert.Throws<InvalidDataException>(() => service.ReconcileManagedModComponents([entry]));
            Assert.Equal("unknown", File.ReadAllText(serverFile));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Toggle_does_not_overwrite_existing_disabled_companion()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var active = Path.Combine(service.LoosePaksDir, "Example.pak");
            var disabled = active + ".disabled";
            File.WriteAllText(active, "active");
            File.WriteAllText(disabled, "disabled");
            var mod = Assert.Single(service.ScanLoosePaks());
            Assert.Throws<IOException>(() => service.SetLoosePakEnabled(mod, false));
            Assert.Equal("active", File.ReadAllText(active));
            Assert.Equal("disabled", File.ReadAllText(disabled));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Groups_an_iostore_trio_into_one_enabled_mod()
    {
        var mods = LoosePakMods.Scan(new[] { "CoolMod.pak", "CoolMod.utoc", "CoolMod.ucas" });

        var mod = Assert.Single(mods);
        Assert.Equal("CoolMod", mod.BaseName);
        Assert.True(mod.Enabled);
        Assert.Equal(3, mod.Files.Count);
    }

    [Fact]
    public void A_lone_pak_is_one_mod()
    {
        var mod = Assert.Single(LoosePakMods.Scan(new[] { "Simple.pak" }));
        Assert.Equal("Simple", mod.BaseName);
        Assert.True(mod.Enabled);
    }

    [Fact]
    public void All_files_disabled_reads_as_disabled()
    {
        var mod = Assert.Single(LoosePakMods.Scan(new[]
        {
            "CoolMod.pak.disabled", "CoolMod.utoc.disabled", "CoolMod.ucas.disabled",
        }));

        Assert.Equal("CoolMod", mod.BaseName);
        Assert.False(mod.Enabled);
        Assert.Equal(3, mod.Files.Count);
    }

    [Fact]
    public void Ignores_non_pak_files()
    {
        var mods = LoosePakMods.Scan(new[] { "readme.txt", "Mod.pak", "notes.md", "image.png" });
        Assert.Single(mods);
        Assert.Equal("Mod", mods[0].BaseName);
    }

    [Fact]
    public void Separate_base_names_are_separate_mods_sorted()
    {
        var mods = LoosePakMods.Scan(new[] { "Zebra.pak", "Alpha.pak", "Alpha.utoc" });

        Assert.Equal(2, mods.Count);
        Assert.Equal("Alpha", mods[0].BaseName);
        Assert.Equal("Zebra", mods[1].BaseName);
    }

    [Fact]
    public void Toggle_disable_appends_suffix_to_every_file()
    {
        var mod = Assert.Single(LoosePakMods.Scan(new[] { "CoolMod.pak", "CoolMod.utoc", "CoolMod.ucas" }));

        var plan = LoosePakMods.TogglePlan(mod, enable: false);

        Assert.Equal(3, plan.Count);
        Assert.All(plan, p => Assert.EndsWith(".disabled", p.To));
        Assert.Contains(plan, p => p is { From: "CoolMod.pak", To: "CoolMod.pak.disabled" });
    }

    [Fact]
    public void Toggle_enable_strips_the_suffix()
    {
        var mod = Assert.Single(LoosePakMods.Scan(new[] { "CoolMod.pak.disabled", "CoolMod.utoc.disabled" }));

        var plan = LoosePakMods.TogglePlan(mod, enable: true);

        Assert.Equal(2, plan.Count);
        Assert.Contains(plan, p => p is { From: "CoolMod.pak.disabled", To: "CoolMod.pak" });
        Assert.DoesNotContain(plan, p => p.To.EndsWith(".disabled"));
    }

    [Fact]
    public void Toggle_returns_only_files_that_change()
    {
        // Already-disabled files shouldn't be re-renamed when disabling again.
        var mod = new LoosePakMods.LoosePakMod("CoolMod", Enabled: true, new[] { "CoolMod.pak", "CoolMod.utoc.disabled" });

        var plan = LoosePakMods.TogglePlan(mod, enable: false);

        var only = Assert.Single(plan);
        Assert.Equal("CoolMod.pak", only.From);
        Assert.Equal("CoolMod.pak.disabled", only.To);
    }

    [Theory]
    [InlineData("Mod.pak", true)]
    [InlineData("Mod.utoc", true)]
    [InlineData("Mod.ucas", true)]
    [InlineData("Mod.pak.disabled", true)]
    [InlineData("Mod.txt", false)]
    [InlineData("Mod", false)]
    public void IsPakFamily_recognizes_pak_files(string name, bool expected) =>
        Assert.Equal(expected, LoosePakMods.IsPakFamily(name));
}
