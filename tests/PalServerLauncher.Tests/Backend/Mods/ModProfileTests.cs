using PalServerLauncher.Config;
using PalServerLauncher.Core;

namespace PalServerLauncher.Tests.Backend.Mods;

public class ModProfileTests
{
    [Fact]
    public void Export_import_round_trips_mod_setup()
    {
        var mods = new[]
        {
            new ModEntry
            {
                WorkshopId = "123",
                ModName = "Example",
                Enabled = true,
                PackageName = "ExamplePackage",
                LoadOrder = 2,
                Dependencies = new List<string> { "Framework" },
                ClientOnly = true,
            },
        };

        var json = ModProfileService.Export(true, mods);
        Assert.True(ModProfileService.TryImport(json, out var profile, out var error), error);
        Assert.True(profile.ModsEnabled);
        Assert.Equal("123", profile.Mods.Single().WorkshopId);
        Assert.Equal("ExamplePackage", profile.Mods.Single().PackageName);
        Assert.Equal(0, profile.Mods.Single().LoadOrder);
        Assert.Equal(new[] { "Framework" }, profile.Mods.Single().Dependencies);
        Assert.True(profile.Mods.Single().ClientOnly);
    }

    [Fact]
    public void Import_rejects_unknown_format()
    {
        Assert.False(ModProfileService.TryImport(
            "{\"FormatVersion\":999,\"ModsEnabled\":true,\"Mods\":[]}",
            out _,
            out var error));
        Assert.Contains("not supported", error);
    }

    [Fact]
    public void Dependency_validation_reports_disabled_dependency()
    {
        var mods = new[]
        {
            new ModEntry
            {
                ModName = "Feature",
                Enabled = true,
                PackageName = "Feature",
                Dependencies = new List<string> { "Framework" },
            },
        };

        var errors = ModProfileService.ValidateDependencies(mods);
        Assert.Contains(errors, error => error.Contains("Framework"));
    }

    [Fact]
    public void Dependency_validation_accepts_enabled_dependency()
    {
        var mods = new[]
        {
            new ModEntry { ModName = "Framework", Enabled = true, PackageName = "Framework" },
            new ModEntry
            {
                ModName = "Feature",
                Enabled = true,
                PackageName = "Feature",
                Dependencies = new List<string> { "Framework" },
            },
        };

        Assert.Empty(ModProfileService.ValidateDependencies(mods));
    }

    [Fact]
    public void Local_client_directory_accepts_install_root_or_direct_mod_folder()
    {
        Assert.Equal(
            @"C:\Palworld\Pal\Content\Paks\~mods",
            ModService.ResolveLocalClientPaksDirectory(@"C:\Palworld"));
        Assert.Equal(
            @"C:\Palworld\Pal\Content\Paks\~mods",
            ModService.ResolveLocalClientPaksDirectory(@"C:\Palworld\Pal\Content\Paks\~mods"));
    }

    [Fact]
    public void Dependency_validation_reports_cycle()
    {
        var mods = new[]
        {
            new ModEntry { ModName = "A", Enabled = true, PackageName = "A", Dependencies = new List<string> { "B" } },
            new ModEntry { ModName = "B", Enabled = true, PackageName = "B", Dependencies = new List<string> { "A" } },
        };
        Assert.Contains(ModProfileService.ValidateModGraph(mods), error => error.Contains("cycle"));
    }

    [Fact]
    public void Client_only_and_local_sync_are_preserved_by_clone()
    {
        var mod = new ModEntry { ClientOnly = true, SyncToLocalClient = true };
        var clone = mod.Clone();
        Assert.True(clone.ClientOnly);
        Assert.True(clone.SyncToLocalClient);
    }

    [Fact]
    public void Remote_source_survives_profile_round_trip_without_changing_layout()
    {
        var mod = new ModEntry
        {
            Source = "LoosePak",
            FolderName = "Example",
            RemoteSourceUrl = "https://www.nexusmods.com/palworld/mods/123",
            RemoteVersion = "v2",
            RemoteFileName = "mod.zip",
            RemoteUpdated = 42,
        };

        var json = ModProfileService.Export(true, [mod]);
        Assert.True(ModProfileService.TryImport(json, out var profile, out var error), error);
        var imported = Assert.Single(profile.Mods);
        Assert.Equal("https://www.nexusmods.com/palworld/mods/123", imported.RemoteSourceUrl);
        Assert.Equal("v2", imported.RemoteVersion);
        Assert.Equal("mod.zip", imported.RemoteFileName);
        Assert.Equal(42, imported.RemoteUpdated);
        Assert.Equal("LoosePak", imported.EffectiveLayout);
    }

    [Fact]
    public void Strict_config_save_reports_an_unwritable_location()
    {
        var file = Path.GetTempFileName();
        try
        {
            var config = new LauncherConfig();
            Assert.ThrowsAny<IOException>(() => config.SaveOrThrow(Path.Combine(file, "launcher.json")));
        }
        finally { File.Delete(file); }
    }
}
