using System.IO.Compression;
using System.Text;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using PalServerLauncher.Tests.Support;

namespace PalServerLauncher.Tests.Backend.Mods;

public class RemoteModUpdateTests
{
    [Theory]
    [InlineData("ExampleRar4.rar")]
    [InlineData("ExampleRar5Solid.rar")]
    [InlineData("Example7z.7z")]
    public void Updates_a_disabled_loose_pak_from_an_archive(string fixture)
    {
        using var tempDir = new TempDirectory("pal-remote-archive", create: false);
        var service = TestMods.Service(tempDir.Path);
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
        File.WriteAllText(pak, "old");
        var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
        var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", fixture));

        service.UpdateExistingModArchive(entry, archive, fixture);

        Assert.Equal("new pak", File.ReadAllText(pak).Trim());
        Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.LoosePaksDir, "Example.utoc.disabled")).Trim());
        Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
    }

    [Fact]
    public void Workshop_copy_updates_installation_time_only_when_source_exists()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var source = Path.Combine(root, "download");
        var entry = new ModEntry { WorkshopId = "123", TimeInstalled = 946684800 };
        Assert.False(service.CopyDownloadedMod(entry, source));
        Assert.Equal(946684800, entry.TimeInstalled);
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "mod.pak"), "new");
        Assert.True(service.CopyDownloadedMod(entry, source));
        Assert.True(entry.TimeInstalled > 946684800);
    }

    [Fact]
    public void Updates_matching_workshop_folder_and_preserves_existing_config()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.WorkshopDir, "local-example");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
        File.WriteAllText(Path.Combine(folder, "settings.ini"), "user setting");
        File.WriteAllText(Path.Combine(folder, "mod.pak"), "old");
        var entry = new ModEntry { Source = "Local", FolderName = "local-example", PackageName = "Example",
            TimeInstalled = 946684800 };
        var archive = Archive(("Wrapper/Info.json", """{"PackageName":"Example"}"""),
            ("Wrapper/settings.ini", "default"), ("Wrapper/mod.pak", "new"));

        service.UpdateExistingModArchive(entry, archive, "update.zip");

        Assert.Equal("new", File.ReadAllText(Path.Combine(folder, "mod.pak")));
        Assert.Equal("user setting", File.ReadAllText(Path.Combine(folder, "settings.ini")));
        Assert.Equal("local-example", entry.FolderName);
        Assert.Equal("Local", entry.Source);
        Assert.True(entry.TimeInstalled > 946684800);
    }

    [Theory]
    [InlineData("""{"PackageName":"Other"}""")]
    [InlineData("invalid")]
    public void Rejects_unmatched_workshop_archive_without_changing_files(string newInfo)
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.WorkshopDir, "local-example");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
        File.WriteAllText(Path.Combine(folder, "mod.pak"), "old");
        var entry = new ModEntry { Source = "Local", FolderName = "local-example", PackageName = "Example",
            TimeInstalled = 946684800 };

        Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry,
            Archive(("Info.json", newInfo), ("mod.pak", "new")), "update.zip"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "mod.pak")));
        Assert.Equal(946684800, entry.TimeInstalled);
    }

    [Fact]
    public void Rejects_multi_mod_archive_without_changing_files()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.WorkshopDir, "example");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
        var entry = new ModEntry { Source = "Local", FolderName = "example", PackageName = "Example" };
        var archive = Archive(("a/Info.json", """{"PackageName":"Example"}"""),
            ("b/Info.json", """{"PackageName":"Other"}"""));
        Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, archive, "update.zip"));
        Assert.Equal("""{"PackageName":"Example"}""", File.ReadAllText(Path.Combine(folder, "Info.json")));
    }

    [Fact]
    public void Updates_disabled_loose_pak_without_enabling_it()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
        File.WriteAllText(pak, "old");
        var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
        service.UpdateExistingModArchive(entry, Archive(("Example.pak", "new")), "update.zip");
        Assert.Equal("new", File.ReadAllText(pak));
        Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
    }

    /// <summary>An update archive that doesn't match the installed loose pak, or that would update only the pak of
    /// a pak + PalSchema bundle, is refused and leaves the installed pak exactly as it was.</summary>
    [Theory]
    [InlineData("Other.pak")]                                         // a pak for another mod
    [InlineData("Example.pak", "Example/blueprints/rules.jsonc")]     // only part of a pak + jsonc schema bundle
    [InlineData("Example.pak", "Example/blueprints/Rules.json")]      // only part of a pak + json schema bundle
    public void Rejects_an_archive_that_does_not_match_the_loose_pak(params string[] files)
    {
        using var tempDir = new TempDirectory("pal-remote-reject", create: false);
        var service = TestMods.Service(tempDir.Path);
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
        File.WriteAllText(pak, "old");
        var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
        var update = Archive(files.Select(file => (file, file.EndsWith(".pak") ? "new" : "{}")).ToArray());

        Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, update, "update.zip"));

        Assert.Equal("old", File.ReadAllText(pak));
        Assert.Equal([pak], Directory.GetFiles(service.LoosePaksDir));
    }

    [Fact]
    public void Restores_existing_pak_if_a_new_companion_file_cannot_be_installed()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
        File.WriteAllText(pak, "old");
        Directory.CreateDirectory(Path.Combine(service.LoosePaksDir, "Example.utoc"));
        var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
        var error = Record.Exception(() => service.UpdateExistingModArchive(entry,
            Archive(("Example.pak", "new"), ("Example.utoc", "companion")), "update.zip"));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal("old", File.ReadAllText(pak));
    }

    [Fact]
    public void Updates_matching_ue4ss_script_folder_without_overwriting_settings()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.CustomUe4ssModsDir, "Example");
        Directory.CreateDirectory(Path.Combine(folder, "Scripts"));
        File.WriteAllText(Path.Combine(folder, "Scripts", "main.lua"), "old");
        File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
        File.WriteAllText(Path.Combine(folder, "disabled.txt"), "");
        var entry = new ModEntry { Source = "UE4SS", FolderName = "Example", PackageName = "Example" };
        var archive = Archive(("ue4ss/Mods/Example/Scripts/main.lua", "new"),
            ("ue4ss/Mods/Example/settings.ini", "default"),
            ("ue4ss/Mods/Example/enabled.txt", ""));
        service.UpdateExistingModArchive(entry, archive, "update.zip");
        Assert.Equal("new", File.ReadAllText(Path.Combine(folder, "Scripts", "main.lua")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "settings.ini")));
        Assert.True(File.Exists(Path.Combine(folder, "disabled.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "enabled.txt")));
    }

    [Fact]
    public void Preserves_config_in_the_actual_workshop_folder()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.WorkshopDir, "123");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
        File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
        var entry = new ModEntry { Source = "Steam", WorkshopId = "123", FolderName = "stale", PackageName = "Example" };
        service.UpdateExistingModArchive(entry, Archive(("Info.json", """{"PackageName":"Example"}"""),
            ("settings.ini", "default")), "update.zip");
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "settings.ini")));
    }

    [Fact]
    public void Does_not_claim_to_update_schema_content_when_all_downloaded_files_are_preserved_configs()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.PalSchemaContentDir, "Example", "blueprints");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "rules.jsonc"), "old");
        var entry = new ModEntry { Source = "PalSchema", FolderName = "Example" };
        Assert.Throws<PalSchemaConfigChangedException>(() => service.UpdateExistingModArchive(entry,
            Archive(("Example/blueprints/rules.jsonc", "new")), "update.zip"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "rules.jsonc")));
    }

    [Fact]
    public void Changed_palschema_files_are_reported_and_replaced_only_when_allowed()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        var folder = Path.Combine(service.PalSchemaContentDir, "Example");
        Directory.CreateDirectory(Path.Combine(folder, "raw"));
        Directory.CreateDirectory(Path.Combine(folder, "blueprints"));
        File.WriteAllText(Path.Combine(folder, "raw", "speeds.jsonc"), "old");
        File.WriteAllText(Path.Combine(folder, "blueprints", "same.jsonc"), "same", Encoding.UTF8);
        var entry = new ModEntry { Source = "PalSchema", InstallLayout = "PalSchema", FolderName = "Example" };
        var archive = Archive(("Example/raw/speeds.jsonc", "new"), ("Example/blueprints/same.jsonc", "same"));

        var error = Assert.Throws<PalSchemaConfigChangedException>(() =>
            service.UpdateExistingModArchive(entry, archive, "update.zip"));
        Assert.Equal(new[] { Path.Combine("raw", "speeds.jsonc") }, error.ChangedFiles);
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "raw", "speeds.jsonc")));

        service.UpdateExistingModArchive(entry, archive, "update.zip", replacePalSchemaConfig: true);
        Assert.Equal("new", File.ReadAllText(Path.Combine(folder, "raw", "speeds.jsonc")));
    }
    private static ModService BundleService(string root, params string[] identifiers)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "mod-bundles.json"),
            $$"""[{"Id":"bundle","Identifiers":[{{string.Join(",", identifiers.Select(id => $"\"{id}\""))}}]}]""");
        return TestMods.Service(root);
    }

    [Fact]
    public void Updates_every_component_of_a_pak_and_ue4ss_bundle()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = BundleService(root, "Script", "Example");
        var script = Path.Combine(service.CustomUe4ssModsDir, "Script");
        Directory.CreateDirectory(Path.Combine(script, "Scripts"));
        File.WriteAllText(Path.Combine(script, "Scripts", "main.lua"), "old");
        File.WriteAllText(Path.Combine(script, "settings.ini"), "mine");
        Directory.CreateDirectory(service.LoosePaksDir);
        File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "old");
        var entry = new ModEntry { ModName = "Script", FolderName = "Example", PackageName = "Example",
            BundleId = "bundle", InstallLayout = "UE4SS" };

        service.UpdateExistingModArchive(entry, Archive(("Example.pak", "new"),
            ("ue4ss/Mods/Script/Scripts/main.lua", "new"),
            ("ue4ss/Mods/Script/settings.ini", "default")), "update.zip");

        Assert.Equal("new", File.ReadAllText(Path.Combine(service.LoosePaksDir, "Example.pak")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(script, "Scripts", "main.lua")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(script, "settings.ini")));
    }

    [Fact]
    public void Updates_a_pak_and_palschema_bundle()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = BundleService(root, "Schema", "Example");
        var package = Path.Combine(service.PalSchemaPackageRoots.First(), "Schema");
        Directory.CreateDirectory(Path.Combine(package, "blueprints"));
        File.WriteAllText(Path.Combine(package, "blueprints", "Rules.json"), "{\"v\":1}", Encoding.UTF8);
        Directory.CreateDirectory(service.LoosePaksDir);
        File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "old");
        var entry = new ModEntry { ModName = "Schema", FolderName = "Example", PackageName = "Schema",
            BundleId = "bundle", InstallLayout = "PalSchema" };

        service.UpdateExistingModArchive(entry, Archive(("Example.pak", "new"),
            ("Schema/blueprints/Rules.json", "{\"v\":1}"), ("Schema/blueprints/Added.json", "{}")), "update.zip");

        Assert.Equal("new", File.ReadAllText(Path.Combine(service.LoosePaksDir, "Example.pak")));
        Assert.True(File.Exists(Path.Combine(package, "blueprints", "Added.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_bundle_update_that_is_missing_or_adds_components(bool addExtra)
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = BundleService(root, "Script", "Example");
        var script = Path.Combine(service.CustomUe4ssModsDir, "Script", "Scripts");
        Directory.CreateDirectory(script);
        File.WriteAllText(Path.Combine(script, "main.lua"), "old");
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
        File.WriteAllText(pak, "old");
        var entry = new ModEntry { FolderName = "Example", BundleId = "bundle" };
        var archive = addExtra
            ? Archive(("Example.pak", "new"), ("Other.pak", "x"), ("ue4ss/Mods/Script/Scripts/main.lua", "new"))
            : Archive(("Example.pak", "new"));

        Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, archive, "update.zip"));

        Assert.Equal("old", File.ReadAllText(pak));
        Assert.Equal("old", File.ReadAllText(Path.Combine(script, "main.lua")));
    }

    [Fact]
    public void Restores_already_updated_bundle_components_when_a_later_component_fails()
    {
        using var tempDir = new TempDirectory("pal-remote", create: false);
        var root = tempDir.Path;
        var service = BundleService(root, "Script", "Example");
        var script = Path.Combine(service.CustomUe4ssModsDir, "Script");
        Directory.CreateDirectory(Path.Combine(script, "Scripts"));
        var lua = Path.Combine(script, "Scripts", "main.lua");
        File.WriteAllText(lua, "old");
        Directory.CreateDirectory(service.LoosePaksDir);
        var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
        File.WriteAllText(pak, "old");
        var entry = new ModEntry { FolderName = "Example", BundleId = "bundle" };
        var archive = Archive(("Example.pak", "new"), ("Example.utoc", "new"),
            ("ue4ss/Mods/Script/Scripts/main.lua", "new"));

        // Pak components are applied first; an open handle makes the script folder swap fail afterwards.
        Exception? error;
        using (new FileStream(lua, FileMode.Open, FileAccess.Read, FileShare.Read))
            error = Record.Exception(() => service.UpdateExistingModArchive(entry, archive, "update.zip"));

        Assert.True(error is IOException or UnauthorizedAccessException, $"Unexpected failure: {error}");
        Assert.Equal("old", File.ReadAllText(pak));
        Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.utoc")));
        Assert.Equal("old", File.ReadAllText(lua));
        Assert.Empty(Directory.EnumerateDirectories(service.LoosePaksDir, ".mod-*"));
        Assert.Empty(Directory.EnumerateDirectories(service.CustomUe4ssModsDir, ".mod-*"));
    }

    private static byte[] Archive(params (string Path, string Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), Encoding.UTF8);
                writer.Write(content);
            }
        return buffer.ToArray();
    }
}
