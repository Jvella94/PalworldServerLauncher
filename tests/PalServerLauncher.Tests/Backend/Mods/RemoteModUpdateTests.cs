using System.IO.Compression;
using System.Text;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Mods;

public class RemoteModUpdateTests
{
    [Theory]
    [InlineData("ExampleRar4.rar")]
    [InlineData("ExampleRar5Solid.rar")]
    public void Updates_a_disabled_loose_pak_from_a_rar(string fixture)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-rar-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Updates_a_disabled_loose_pak_from_a_seven_zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-7z-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
            File.WriteAllText(pak, "old");
            var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
            var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "Example7z.7z"));

            service.UpdateExistingModArchive(entry, archive, "update.7z");

            Assert.Equal("new pak", File.ReadAllText(pak));
            Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.LoosePaksDir, "Example.utoc.disabled")));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Workshop_copy_updates_installation_time_only_when_source_exists()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var source = Path.Combine(root, "download");
            var entry = new ModEntry { WorkshopId = "123", TimeInstalled = 946684800 };
            Assert.False(service.CopyDownloadedMod(entry, source));
            Assert.Equal(946684800, entry.TimeInstalled);
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "mod.pak"), "new");
            Assert.True(service.CopyDownloadedMod(entry, source));
            Assert.True(entry.TimeInstalled > 946684800);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Updates_matching_workshop_folder_and_preserves_existing_config()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("""{"PackageName":"Other"}""")]
    [InlineData("invalid")]
    public void Rejects_unmatched_workshop_archive_without_changing_files(string newInfo)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Rejects_multi_mod_archive_without_changing_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var folder = Path.Combine(service.WorkshopDir, "example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
            var entry = new ModEntry { Source = "Local", FolderName = "example", PackageName = "Example" };
            var archive = Archive(("a/Info.json", """{"PackageName":"Example"}"""),
                ("b/Info.json", """{"PackageName":"Other"}"""));
            Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, archive, "update.zip"));
            Assert.Equal("""{"PackageName":"Example"}""", File.ReadAllText(Path.Combine(folder, "Info.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Updates_disabled_loose_pak_without_enabling_it()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
            File.WriteAllText(pak, "old");
            var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
            service.UpdateExistingModArchive(entry, Archive(("Example.pak", "new")), "update.zip");
            Assert.Equal("new", File.ReadAllText(pak));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Rejects_a_loose_pak_for_another_mod()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(pak, "old");
            var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
            Assert.Throws<InvalidDataException>(() =>
                service.UpdateExistingModArchive(entry, Archive(("Other.pak", "new")), "update.zip"));
            Assert.Equal("old", File.ReadAllText(pak));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Other.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Restores_existing_pak_if_a_new_companion_file_cannot_be_installed()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Updates_matching_ue4ss_script_folder_without_overwriting_settings()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Preserves_config_in_the_actual_workshop_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var folder = Path.Combine(service.WorkshopDir, "123");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
            File.WriteAllText(Path.Combine(folder, "settings.ini"), "mine");
            var entry = new ModEntry { Source = "Steam", WorkshopId = "123", FolderName = "stale", PackageName = "Example" };
            service.UpdateExistingModArchive(entry, Archive(("Info.json", """{"PackageName":"Example"}"""),
                ("settings.ini", "default")), "update.zip");
            Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "settings.ini")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Does_not_claim_to_update_schema_content_when_all_downloaded_files_are_preserved_configs()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var folder = Path.Combine(service.PalSchemaContentDir, "Example", "blueprints");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "rules.jsonc"), "old");
            var entry = new ModEntry { Source = "PalSchema", FolderName = "Example" };
            Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry,
                Archive(("Example/blueprints/rules.jsonc", "new")), "update.zip"));
            Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "rules.jsonc")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Does_not_silently_update_only_one_part_of_a_pak_schema_bundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(pak, "old");
            var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
            var archive = Archive(("Example.pak", "new"), ("Example/blueprints/rules.jsonc", "{}"));
            Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, archive, "update.zip"));
            Assert.Equal("old", File.ReadAllText(pak));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Does_not_update_only_the_pak_of_a_json_schema_bundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-json-bundle-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
            File.WriteAllText(pak, "old");
            var entry = new ModEntry { Source = "LoosePak", FolderName = "Example" };
            var update = Archive(("Example.pak", "new"), ("Example/blueprints/Rules.json", "{}"));
            Assert.Throws<InvalidDataException>(() => service.UpdateExistingModArchive(entry, update, "update.zip"));
            Assert.Equal("old", File.ReadAllText(pak));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static ModService BundleService(string root, params string[] identifiers)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "mod-bundles.json"),
            $$"""[{"Id":"bundle","Identifiers":[{{string.Join(",", identifiers.Select(id => $"\"{id}\""))}}]}]""");
        return new ModService(root, new Logger(verbose: false));
    }

    [Fact]
    public void Updates_every_component_of_a_pak_and_ue4ss_bundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Updates_a_pak_and_palschema_bundle()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejects_bundle_update_that_is_missing_or_adds_components(bool addExtra)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Restores_already_updated_bundle_components_when_a_later_component_fails()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-remote-{Guid.NewGuid():N}");
        try
        {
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
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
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
