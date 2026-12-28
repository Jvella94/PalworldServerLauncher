using System.IO.Compression;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Mods;

public class FrameworkInstallTests
{
    [Fact]
    public void Disabled_bundle_components_remain_discoverable_and_restore_when_enabled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-bundle-toggle-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "mod-bundles.json"),
                """[{"Id":"bundle","Identifiers":["ScriptPart","SchemaPart","Example_P"]}]""");
            var service = new ModService(root, new Logger(verbose: false));
            var script = Path.Combine(service.CustomUe4ssModsDir, "ScriptPart");
            var schema = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "SchemaPart");
            Directory.CreateDirectory(script);
            Directory.CreateDirectory(schema);
            Directory.CreateDirectory(service.LoosePaksDir);
            File.WriteAllText(Path.Combine(script, "enabled.txt"), "");
            File.WriteAllText(Path.Combine(script, "config.json"), """{"script":1}""");
            File.WriteAllText(Path.Combine(schema, "config.json"), """{"schema":1}""");
            File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example_P.pak"), "pak");
            var entry = new ModEntry { Source = "Nexus", InstallLayout = "UE4SS", BundleId = "bundle",
                FolderName = "Example_P", PackageName = "Example_P", Enabled = false };

            service.ReconcileManagedModComponents([entry]);
            service.ReconcileManagedModComponents([entry]);

            Assert.False(Directory.Exists(script));
            Assert.False(Directory.Exists(schema));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example_P.pak")));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example_P.pak")));
            Assert.Equal(2, new ModConfigService(service).Discover(entry).Count);
            Assert.False(Assert.Single(service.ScanDetectedModEntries()).Enabled);

            entry.Enabled = true;
            service.ReconcileManagedModComponents([entry]);
            Assert.True(File.Exists(Path.Combine(script, "config.json")));
            Assert.True(File.Exists(Path.Combine(schema, "config.json")));
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "Example_P.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("UE4SS")]
    [InlineData("PalSchema")]
    public void Standalone_disabled_component_remains_discoverable_and_can_be_reenabled(string layout)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-single-toggle-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var folder = layout == "UE4SS"
                ? Path.Combine(service.CustomUe4ssModsDir, "Example")
                : Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "Example");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config.json"), "{}");
            var entry = new ModEntry { Source = layout, PackageName = "Example", FolderName = "Example", Enabled = false };
            service.ReconcileManagedModComponents([entry]);

            var detected = Assert.Single(service.ScanDetectedModEntries());
            Assert.False(detected.Enabled);
            Assert.Single(new ModConfigService(service).Discover(entry));
            Assert.False(Directory.Exists(folder));

            entry.Enabled = true;
            service.ReconcileManagedModComponents([entry]);
            Assert.True(File.Exists(Path.Combine(folder, "config.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Component_destination_collision_does_not_overwrite_either_copy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-toggle-conflict-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var active = Path.Combine(service.CustomUe4ssModsDir, "Example");
            var disabled = Path.Combine(ModService.DisabledComponentRoot(service.CustomUe4ssModsDir), "Example");
            Directory.CreateDirectory(active);
            Directory.CreateDirectory(disabled);
            File.WriteAllText(Path.Combine(active, "config.json"), "active");
            File.WriteAllText(Path.Combine(disabled, "config.json"), "disabled");
            var entry = new ModEntry { Source = "UE4SS", FolderName = "Example", Enabled = false };

            Assert.Throws<IOException>(() => service.ReconcileManagedModComponents([entry]));
            Assert.Equal("active", File.ReadAllText(Path.Combine(active, "config.json")));
            Assert.Equal("disabled", File.ReadAllText(Path.Combine(disabled, "config.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Client_only_entries_do_not_reconcile_server_mod_components()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-client-only-reconcile-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var active = Path.Combine(service.CustomUe4ssModsDir, "PalpediaEnhancer");
            var disabled = Path.Combine(ModService.DisabledComponentRoot(service.CustomUe4ssModsDir), "PalpediaEnhancer");
            Directory.CreateDirectory(active);
            File.WriteAllText(Path.Combine(active, "server-mod.txt"), "keep");
            var entry = new ModEntry
            {
                ModName = "PalpediaEnhancer",
                PackageName = "PalpediaEnhancer",
                FolderName = "PalpediaEnhancer",
                Source = "ZIP",
                InstallLayout = "UE4SSClientOnly",
                Enabled = false,
                ClientOnly = true,
            };

            service.ReconcileManagedModComponents([entry]);

            Assert.True(File.Exists(Path.Combine(active, "server-mod.txt")));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(active, "server-mod.txt")));
            Assert.False(Directory.Exists(disabled));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Additional_nexus_files_are_separate_and_existing_files_are_not_overwritten()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-files-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var first = service.InstallNexusArchive([1], "Catch.pak", 2574, 10)!;
            first.NexusFileId = 10;

            service.ValidateAdditionalNexusArchive([2], "Respawn.pak", 2574, 11, [first]);
            var second = service.InstallNexusArchive([2], "Respawn.pak", 2574, 11)!;
            Assert.NotEqual(first.FolderName, second.FolderName);
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.StagedLoosePaksDir, "Catch.pak")));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(Path.Combine(service.StagedLoosePaksDir, "Respawn.pak")));

            Assert.Throws<InvalidDataException>(() =>
                service.ValidateAdditionalNexusArchive([3], "Catch.pak", 2574, 12, [first, second]));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(Path.Combine(service.StagedLoosePaksDir, "Catch.pak")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Nexus_workshop_archives_from_same_mod_use_separate_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-workshop-{Guid.NewGuid():N}");
        try
        {
            static byte[] Archive(string package)
            {
                using var buffer = new MemoryStream();
                using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
                    CreateEntry(zip, "Info.json", $$"""{"PackageName":"{{package}}"}""");
                return buffer.ToArray();
            }

            var service = new ModService(root, new Logger(verbose: false));
            var first = service.InstallNexusArchive(Archive("Catch"), "catch.zip", 2574, 10)!;
            var secondArchive = Archive("Respawn");
            service.ValidateAdditionalNexusArchive(secondArchive, "respawn.zip", 2574, 11, [first]);
            var second = service.InstallNexusArchive(secondArchive, "respawn.zip", 2574, 11)!;

            Assert.NotEqual(first.FolderName, second.FolderName);
            Assert.Equal("Catch", service.ScanInstalledMods().Single(mod => mod.FolderId == first.FolderName).PackageName);
            Assert.Equal("Respawn", service.ScanInstalledMods().Single(mod => mod.FolderId == second.FolderName).PackageName);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Installs_palschema_json_blueprints_to_the_runtime_mods_folder(bool nexus)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-json-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-json-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "Example/blueprints/Rules.json", """{"Example":{}}""");

            var service = new ModService(root, new Logger(verbose: false));
            var entry = nexus
                ? service.InstallNexusArchive(File.ReadAllBytes(zip), "Example.zip", 2872)
                : service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal("Example", entry.PackageName);
            var serverFile = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                "Example", "blueprints", "Rules.json");
            Assert.True(File.Exists(serverFile));
            Assert.Contains(serverFile, new ModConfigService(service).Discover(entry));
            Assert.False(service.PalSchemaInstalled);
            Assert.Contains(service.ScanDetectedModEntries(), mod => mod.PackageName == "Example");

            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));
            Assert.True(File.Exists(Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods",
                "PalSchema", "mods", "Example", "blueprints", "Rules.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_content_into_the_existing_workshop_runtime()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-workshop-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-workshop-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "Example/blueprints/Rules.json", "{}");
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(Path.Combine(service.Ue4ssModsDir, "PalSchema"));

            Assert.NotNull(service.InstallLocalModZip(zip));
            Assert.True(File.Exists(Path.Combine(service.Ue4ssModsDir, "PalSchema", "mods",
                "Example", "blueprints", "Rules.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_items_folder_archive()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-items-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-items-{Guid.NewGuid():N}.zip");
        const string content = """{"AffectionFruit_01":{"Type":"Consumable","MaxStackCount":9999}}""";
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "Instant Max Friendship Fruits/items/Instant Max Friendship Fruits.json", content);

            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallLocalModZip(zip));

            Assert.Equal("Instant Max Friendship Fruits", entry.PackageName);
            var installedFile = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                "Instant Max Friendship Fruits", "items", "Instant Max Friendship Fruits.json");
            Assert.Equal(content, File.ReadAllText(installedFile));
            Assert.Contains(installedFile, new ModConfigService(service).Discover(entry));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_archive_with_a_root_blueprints_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-root-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-root-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "blueprints/Rules.json", "{}");
            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallLocalModZip(zip));

            Assert.True(File.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                entry.PackageName, "blueprints", "Rules.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_raw_jsonc_archive_with_raw_folder_preserved()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-raw-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-raw-{Guid.NewGuid():N}.zip");
        const string content = "// PalSchema mod\n{\n  \"DT_ArenaSoloRewardTable\": {}\n}\n";
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "SoloArenaRewardModifier/raw/solo_arena_reward_modifier.jsonc", content);

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal("SoloArenaRewardModifier", entry!.PackageName);
            var installedFile = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                "SoloArenaRewardModifier", "raw", "solo_arena_reward_modifier.jsonc");
            Assert.Equal(content, File.ReadAllText(installedFile));
            Assert.Contains(installedFile, new ModConfigService(service).Discover(entry));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_package_with_raw_blueprints_and_translations_verbatim()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-mixed-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-mixed-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "MixedMod/raw/raw_table.jsonc", "{\"raw\":1}");
                CreateEntry(archive, "MixedMod/blueprints/bp.json", "{\"bp\":1}");
                CreateEntry(archive, "MixedMod/translations/en/strings.json", "{\"en\":1}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            var package = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "MixedMod");
            Assert.Equal("{\"raw\":1}", File.ReadAllText(Path.Combine(package, "raw", "raw_table.jsonc")));
            Assert.Equal("{\"bp\":1}", File.ReadAllText(Path.Combine(package, "blueprints", "bp.json")));
            Assert.Equal("{\"en\":1}", File.ReadAllText(Path.Combine(package, "translations", "en", "strings.json")));
            Assert.False(File.Exists(Path.Combine(package, "blueprints", "raw_table.jsonc")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Unrelated_jsonc_archive_is_not_installed_as_palschema()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-unrelated-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-unrelated-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "SoloArenaRewardModifier/config/solo_arena_reward_modifier.jsonc", "{}");

            var service = new ModService(root, new Logger(verbose: false));

            Assert.Null(service.InstallLocalModZip(zip));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_prepackaged_palschema_archive_as_one_bundle()
    {
        const string mainPackage = "ZZZ_MelwenMods - Better Lucky Pals";
        const string patchPackage = "ZZZ_MelwenMods - Permanent Surgery Implants BLP Patch";
        const string rawContent = "// Better Lucky Pals\n{}";
        const string mainTranslation = "{ \"text\": \"Better Lucky Pals\" }";
        const string patchTranslation = "{ \"text\": \"Implant patch\" }";
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-bundle-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-bundle-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive,
                    $"Mods/PalSchema/mods/{mainPackage}/raw/betterlucky_passive.jsonc", rawContent);
                CreateEntry(archive,
                    $"Mods/PalSchema/mods/{mainPackage}/translations/en/betterlucky_text.jsonc", mainTranslation);
                CreateEntry(archive,
                    $"Mods/PalSchema/mods/{patchPackage}/translations/en/blppatch_luckyimplant_en.jsonc",
                    patchTranslation);
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal(mainPackage, entry!.PackageName);
            Assert.NotEmpty(entry.BundleId);
            var runtimeMods = Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods");
            Assert.Equal(rawContent, File.ReadAllText(Path.Combine(runtimeMods, mainPackage,
                "raw", "betterlucky_passive.jsonc")));
            Assert.Equal(mainTranslation, File.ReadAllText(Path.Combine(runtimeMods, mainPackage,
                "translations", "en", "betterlucky_text.jsonc")));
            Assert.Equal(patchTranslation, File.ReadAllText(Path.Combine(runtimeMods, patchPackage,
                "translations", "en", "blppatch_luckyimplant_en.jsonc")));
            var detected = Assert.Single(service.ScanDetectedModEntries());
            Assert.Equal(entry.BundleId, detected.BundleId);

            var configFiles = new ModConfigService(service).Discover(entry);
            Assert.Contains(Path.Combine(runtimeMods, mainPackage, "raw", "betterlucky_passive.jsonc"), configFiles);
            Assert.Contains(Path.Combine(runtimeMods, mainPackage, "translations", "en", "betterlucky_text.jsonc"),
                configFiles);
            Assert.Contains(Path.Combine(runtimeMods, patchPackage, "translations", "en",
                "blppatch_luckyimplant_en.jsonc"), configFiles);

            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));
            var clientMods = Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods",
                "PalSchema", "mods");
            Assert.Equal(rawContent, File.ReadAllText(Path.Combine(clientMods, mainPackage,
                "raw", "betterlucky_passive.jsonc")));
            Assert.Equal(mainTranslation, File.ReadAllText(Path.Combine(clientMods, mainPackage,
                "translations", "en", "betterlucky_text.jsonc")));
            Assert.Equal(patchTranslation, File.ReadAllText(Path.Combine(clientMods, patchPackage,
                "translations", "en", "blppatch_luckyimplant_en.jsonc")));

            Assert.True(service.MoveModEntrySourceToRecycleBin(entry));
            Assert.False(Directory.Exists(Path.Combine(runtimeMods, mainPackage)));
            Assert.False(Directory.Exists(Path.Combine(runtimeMods, patchPackage)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bundled_palschema_archive_with_pak_keeps_all_package_identifiers(bool withUe4ss)
    {
        const string mainPackage = "ZZZ_MelwenMods - Better Lucky Pals";
        const string patchPackage = "ZZZ_MelwenMods - Permanent Surgery Implants BLP Patch";
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-pak-bundle-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-pak-bundle-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive,
                    $"Mods/PalSchema/mods/{mainPackage}/raw/betterlucky_passive.jsonc", "{}");
                CreateEntry(archive,
                    $"Mods/PalSchema/mods/{patchPackage}/translations/en/blppatch_luckyimplant_en.jsonc", "{}");
                CreateEntry(archive, "BetterLucky_P.pak", "pak");
                if (withUe4ss)
                {
                    CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/BetterLucky/enabled.txt", "true");
                    CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/BetterLucky/Scripts/main.lua", "print('mod')");
                }
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            var identifiers = service.GetBundleIdentifiers(entry!);
            Assert.Contains(mainPackage, identifiers);
            Assert.Contains(patchPackage, identifiers);
            Assert.True(service.MoveModEntrySourceToRecycleBin(entry!));
            Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                mainPackage)));
            Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                patchPackage)));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "BetterLucky_P.pak")));
            if (withUe4ss)
                Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "BetterLucky")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Legacy_palschema_package_remains_discoverable_and_syncs_to_the_runtime_layout()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-legacy-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var package = Path.Combine(service.PalSchemaContentDir, "Example", "blueprints");
            Directory.CreateDirectory(package);
            var blueprint = Path.Combine(package, "Rules.jsonc");
            File.WriteAllText(blueprint, "{}");
            var entry = Assert.Single(service.ScanDetectedModEntries());
            Assert.Contains(blueprint, new ModConfigService(service).Discover(entry));
            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));
            Assert.True(File.Exists(Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods",
                "PalSchema", "mods", "Example", "blueprints", "Rules.jsonc")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Palschema_framework_json_syncs_to_local_client_with_folder_structure()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-sync-tree-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var source = Path.Combine(service.WorkshopDir, "SchemaFramework");
            Directory.CreateDirectory(Path.Combine(source, "translations", "en"));
            Directory.CreateDirectory(Path.Combine(source, "blueprints"));
            File.WriteAllText(Path.Combine(source, "PalSchema.dll"), "");
            File.WriteAllText(Path.Combine(source, "translations", "en", "strings.json"), "{\"en\":1}");
            File.WriteAllText(Path.Combine(source, "blueprints", "strings.json"), "{\"bp\":1}");
            var entry = new ModEntry { ModName = "SchemaFramework", FolderName = "SchemaFramework", Enabled = true };

            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));

            var content = Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "PalSchema", "Content");
            Assert.Equal("{\"en\":1}", File.ReadAllText(Path.Combine(content, "translations", "en", "strings.json")));
            Assert.Equal("{\"bp\":1}", File.ReadAllText(Path.Combine(content, "blueprints", "strings.json")));
            Assert.False(File.Exists(Path.Combine(content, "strings.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Palschema_sync_removes_only_matching_stale_flat_json(bool matchesSource)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-stale-flat-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var source = Path.Combine(service.WorkshopDir, "SchemaFramework");
            Directory.CreateDirectory(Path.Combine(source, "translations", "en"));
            File.WriteAllText(Path.Combine(source, "PalSchema.dll"), "");
            File.WriteAllText(Path.Combine(source, "translations", "en", "strings.json"), "{\"en\":1}");
            var entry = new ModEntry { ModName = "SchemaFramework", FolderName = "SchemaFramework", Enabled = true };

            var clientRoot = Path.Combine(root, "client");
            var content = Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "PalSchema", "Content");
            Directory.CreateDirectory(content);
            var flat = Path.Combine(content, "strings.json");
            File.WriteAllText(flat, matchesSource ? "{\"en\":1}" : "{\"user\":1}");

            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));

            Assert.Equal(!matchesSource, File.Exists(flat));
            Assert.True(File.Exists(Path.Combine(content, "translations", "en", "strings.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Reinstalling_a_legacy_palschema_package_places_it_in_the_runtime_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-schema-reinstall-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"schema-reinstall-{Guid.NewGuid():N}.zip");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var legacy = Path.Combine(service.PalSchemaContentDir, "Example", "blueprints");
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "Rules.json"), "old");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                CreateEntry(archive, "Example/blueprints/Rules.json", "new");

            Assert.NotNull(service.InstallLocalModZip(zip));
            Assert.Equal("new", File.ReadAllText(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods",
                "Example", "blueprints", "Rules.json")));
            Assert.Equal("old", File.ReadAllText(Path.Combine(legacy, "Rules.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Theory]
    [InlineData("ExampleRar4.rar")]
    [InlineData("ExampleRar5Solid.rar")]
    public void Installs_loose_pak_files_from_a_nexus_rar(string fixture)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-rar-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", fixture));

            var entry = service.InstallNexusArchive(archive, fixture, 4242);

            Assert.NotNull(entry);
            Assert.Equal("Nexus", entry.Source);
            Assert.Equal("Example", entry.FolderName);
            Assert.Equal("new pak", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")).Trim());
            Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.utoc")).Trim());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("ExampleRar4.rar")]
    [InlineData("ExampleRar5Solid.rar")]
    public void Installs_loose_pak_files_from_a_local_rar(string fixture)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-local-rar-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = Path.Combine(AppContext.BaseDirectory, "TestData", fixture);

            var entry = service.InstallLocalModZip(archive);

            Assert.NotNull(entry);
            Assert.Equal("Example", entry.FolderName);
            Assert.Equal("new pak", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")).Trim());
            Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.utoc")).Trim());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Installs_loose_pak_files_from_a_local_seven_zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-local-7z-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = Path.Combine(AppContext.BaseDirectory, "TestData", "Example7z.7z");

            var entry = service.InstallLocalModZip(archive);

            Assert.NotNull(entry);
            Assert.Equal("7Z", entry.Source);
            Assert.Equal("Example", entry.FolderName);
            Assert.Equal("new pak", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.utoc")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Installs_loose_pak_files_from_a_nexus_seven_zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-7z-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "Example7z.7z"));

            var entry = service.InstallNexusArchive(archive, "Example.7z", 4242);

            Assert.NotNull(entry);
            Assert.Equal("Nexus", entry.Source);
            Assert.Equal("Example", entry.FolderName);
            Assert.Equal("new pak", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.Equal("new companion", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.utoc")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Rejects_seven_zip_entries_that_escape_the_staging_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-7z-traversal-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = Path.Combine(AppContext.BaseDirectory, "TestData", "Traversal7z.7z");

            var error = Assert.Throws<InvalidDataException>(() => service.InstallLocalModZip(archive));

            Assert.Contains("unsafe path", error.Message);
            Assert.False(Directory.Exists(service.LoosePaksDir));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Rejects_an_encrypted_seven_zip_without_installing_files()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-7z-encrypted-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "Encrypted7z.7z"));

            var error = Assert.Throws<InvalidDataException>(() => service.InstallNexusArchive(archive, "mod.7z", 4242));

            Assert.Contains("encrypted", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(service.LoosePaksDir));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Reports_a_corrupt_seven_zip_as_an_invalid_archive()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-invalid-7z-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));

            Assert.Throws<InvalidDataException>(() => service.InstallNexusArchive([0x37, 0x7A, 0xBC], "broken.7z", 4242));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Rejects_rar_entries_that_escape_the_staging_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-rar-traversal-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var archive = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "TraversalRar4.rar"));

            var error = Assert.Throws<InvalidDataException>(() => service.InstallNexusArchive(archive, "mod.rar", 4242));
            Assert.Contains("unsafe path", error.Message);
            Assert.False(File.Exists(Path.Combine(root, "evil.pak")));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "Example.utoc")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Reports_a_corrupt_rar_as_an_invalid_archive()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-invalid-rar-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Assert.Throws<InvalidDataException>(() => service.InstallNexusArchive([1, 2, 3], "broken.rar", 4242));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Detects_zip_content_even_when_nexus_filename_has_a_rar_extension()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-misnamed-archive-{Guid.NewGuid():N}");
        try
        {
            using var buffer = new MemoryStream();
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
                CreateEntry(archive, "Example.pak", "zip content");
            var service = new ModService(root, new Logger(verbose: false));

            var entry = service.InstallNexusArchive(buffer.ToArray(), "example.rar", 4242);

            Assert.NotNull(entry);
            Assert.Equal("zip content", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void Removing_a_missing_bundle_clears_its_registration_before_a_pak_is_reinstalled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-missing-bundle-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"missing-bundle-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Content/Paks/~mods/Glass_P.pak", "pak");
                CreateEntry(archive, "Glass/blueprints/Feature.jsonc", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallLocalModZip(zip));
            File.Delete(Path.Combine(service.StagedLoosePaksDir, "Glass_P.pak"));
            Directory.Delete(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "Glass"), recursive: true);

            Assert.True(service.MoveModEntrySourceToRecycleBin(entry));

            File.WriteAllText(Path.Combine(service.StagedLoosePaksDir, "Glass_P.pak"), "reinstalled");
            var detected = Assert.Single(service.ScanDetectedModEntries());
            Assert.True(string.IsNullOrEmpty(detected.BundleId));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Removing_a_missing_loose_pak_succeeds_without_touching_other_mods()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-missing-pak-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var unrelated = Path.Combine(service.LoosePaksDir, "Other.pak");
            File.WriteAllText(unrelated, "other");

            Assert.True(service.MoveModEntrySourceToRecycleBin(new ModEntry
            {
                Source = "LoosePak", FolderName = "Glass_P", PackageName = "Glass_P",
            }));
            Assert.True(File.Exists(unrelated));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Removing_a_locked_loose_pak_reports_failure()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-locked-pak-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Glass_P.pak");
            File.WriteAllText(pak, "pak");
            using (File.Open(pak, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.False(service.MoveModEntrySourceToRecycleBin(new ModEntry
                {
                    Source = "LoosePak", FolderName = "Glass_P",
                }));
                Assert.True(File.Exists(pak));
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nexus_bundles_keep_pak_and_framework_content_available(bool ue4ss)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-bundle-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"nexus-bundle-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Content/Paks/~mods/DifferentPak_P.pak", "pak");
                if (ue4ss)
                {
                    CreateEntry(archive, "ue4ss/Mods/ScriptFolder/enabled.txt", "");
                    CreateEntry(archive, "ue4ss/Mods/ScriptFolder/Scripts/main.lua", "main");
                    CreateEntry(archive, "ue4ss/Mods/ScriptFolder/settings.ini", "x=1");
                }
                else
                {
                    CreateEntry(archive, "SchemaFolder/blueprints/Feature.jsonc", "{}");
                }
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallNexusArchive(File.ReadAllBytes(zip), "Bundle.zip", 4242);
            Assert.NotNull(entry);
            entry!.ModName = "Nexus display name";
            Assert.Equal("Nexus", entry.Source);
            var expectedConfig = ue4ss ? "settings.ini" : "Feature.jsonc";
            Assert.Contains(new ModConfigService(service).Discover(entry),
                path => Path.GetFileName(path) == expectedConfig);

            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));
            Assert.True(File.Exists(Path.Combine(clientRoot, "Pal", "Content", "Paks", "~mods", "DifferentPak_P.pak")));
            var frameworkFile = ue4ss
                ? Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "ScriptFolder", "Scripts", "main.lua")
                : Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "PalSchema", "mods", "SchemaFolder", "blueprints", "Feature.jsonc");
            Assert.True(File.Exists(frameworkFile));

            Assert.True(service.MoveModEntrySourceToRecycleBin(entry));
            Assert.False(File.Exists(Path.Combine(service.LoosePaksDir, "DifferentPak_P.pak")));
            if (ue4ss)
            {
                Assert.False(Directory.Exists(Path.Combine(service.Ue4ssModsDir, "ScriptFolder")));
                Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "ScriptFolder")));
            }
            else
            {
                Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalSchema", "mods", "SchemaFolder")));
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Packaged_mod_with_nested_info_json_is_installed_at_the_workshop_root(bool nexus)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-packaged-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"packaged-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Wrapper/Info.json",
                    """{"PackageName":"TestPackage","InstallRule":[{"IsServer":true}]}""");
                CreateEntry(archive, "Wrapper/Content/Test.pak", "pak");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = nexus
                ? service.InstallNexusArchive(File.ReadAllBytes(zip), "Package.zip", 4242)
                : service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal(nexus ? "Nexus" : "ZIP", entry!.Source);
            Assert.Equal("TestPackage", service.GetModInfo(entry.FolderName)?.PackageName);
            Assert.True(File.Exists(Path.Combine(service.WorkshopDir, entry.FolderName, "Content", "Test.pak")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (File.Exists(zip)) File.Delete(zip);
        }
    }

    [Fact]
    public void Syncs_ue4ss_script_mod_when_display_name_differs_from_folder_name()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-ue4ss-sync-{Guid.NewGuid():N}");
        var client = Path.Combine(Path.GetTempPath(), $"pal-ue4ss-client-{Guid.NewGuid():N}");
        try
        {
            var service = new ModService(root, new Logger(verbose: false));
            var scriptDir = Path.Combine(service.CustomUe4ssModsDir, "Palished");
            Directory.CreateDirectory(scriptDir);
            var lua = Path.Combine(scriptDir, "Scripts", "palished.lua");
            Directory.CreateDirectory(Path.GetDirectoryName(lua)!);
            File.WriteAllText(lua, "print('Palished')");

            var entry = new ModEntry
            {
                ModName = "Palished - Custom Minimap and QoL Fixes",
                PackageName = "Palished",
                FolderName = "Palished",
                Source = "UE4SS",
                Enabled = true,
                SyncToLocalClient = true,
            };

            Assert.True(service.SyncToLocalClientPaks(new[] { entry }, client));
            Assert.True(File.Exists(Path.Combine(
                client,
                "Pal",
                "Binaries",
                "Win64",
                "ue4ss",
                "Mods",
                "Palished",
                "Scripts",
                "palished.lua")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(client))
                Directory.Delete(client, recursive: true);
        }
    }

    [Fact]
    public void Nexus_zip_without_info_json_installs_raw_pak_family_as_loose_pak()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-loose-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"nexus-loose-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Content/Paks/~mods/RawMod_P.pak", "pak");
                CreateEntry(archive, "Pal/Content/Paks/~mods/RawMod_P.utoc", "utoc");
                CreateEntry(archive, "Pal/Content/Paks/~mods/RawMod_P.ucas", "ucas");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallNexusArchive(File.ReadAllBytes(zip), "RawMod.zip", 4242);

            Assert.NotNull(entry);
            Assert.Equal("Nexus", entry!.Source);
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "RawMod_P.pak")));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "RawMod_P.utoc")));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "RawMod_P.ucas")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Detects_and_installs_palschema_jsonc_mod_zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-mod-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"palschema-mod-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "BaseCampItemStacker/blueprints/BaseCampItemStacker.jsonc", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);
            Assert.NotNull(entry);
            Assert.Equal("PalSchema", entry!.Source);
            Assert.Equal("BaseCampItemStacker", entry.PackageName);
            Assert.True(entry.TimeInstalled > 0);
            Assert.True(File.Exists(Path.Combine(
                service.CustomUe4ssModsDir,
                "PalSchema",
                "mods",
                "BaseCampItemStacker",
                "blueprints",
                "BaseCampItemStacker.jsonc")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_nexus_zip_when_filename_has_no_extension()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-noext-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"nexus-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "BetterRidingGroundMounts/enabled.txt", "");
                CreateEntry(archive, "BetterRidingGroundMounts/Scripts/main.lua", "main");
                CreateEntry(archive, "BetterRidingGroundMounts/settings.ini", "x=1");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallNexusArchive(File.ReadAllBytes(zip), "BetterRidingGroundMounts", 375);

            Assert.NotNull(entry);
            Assert.Equal("BetterRidingGroundMounts", entry!.ModName);
            Assert.Equal("Nexus", entry.Source);
            Assert.Equal("375", entry.ExternalId);
            Assert.Contains(new ModConfigService(service).Discover(entry),
                path => Path.GetFileName(path) == "settings.ini");
            entry.NexusFileId = 99;
            entry.NexusVersion = "1.2";
            var configPath = Path.Combine(root, "launcher.json");
            new LauncherConfig { ServerRoot = root, Mods = [entry] }.Save(configPath);
            var restored = Assert.Single(LauncherConfig.Load(configPath).Mods);
            Assert.Equal("Nexus", restored.Source);
            Assert.Equal("375", restored.ExternalId);
            Assert.Equal(99, restored.NexusFileId);
            Assert.Equal("1.2", restored.NexusVersion);
            Assert.Contains(new ModConfigService(service).Discover(restored),
                path => Path.GetFileName(path) == "settings.ini");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Detects_palschema_content_from_nexus_archive()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-nexus-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"palschema-nexus-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "BaseCampItemStacker/blueprints/BaseCampItemStacker.jsonc", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallNexusArchive(File.ReadAllBytes(zip), "BaseCampItemStacker.zip", 1999);
            Assert.NotNull(entry);
            Assert.Equal("Nexus", entry!.Source);
            Assert.Equal("1999", entry.ExternalId);
            Assert.Equal("BaseCampItemStacker", entry.PackageName);
            Assert.Contains(new ModConfigService(service).Discover(entry),
                path => path.EndsWith("BaseCampItemStacker.jsonc", StringComparison.OrdinalIgnoreCase));
            var clientRoot = Path.Combine(root, "client");
            Assert.True(service.SyncToLocalClientPaks([entry], clientRoot));
            Assert.True(File.Exists(Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods",
                "PalSchema", "mods", "BaseCampItemStacker", "blueprints", "BaseCampItemStacker.jsonc")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Syncs_palschema_content_from_installed_package_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-sync-{Guid.NewGuid():N}");
        var client = Path.Combine(Path.GetTempPath(), $"pal-palschema-client-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"palschema-sync-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "BaseCampItemStacker/blueprints/BaseCampItemStacker.jsonc", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);
            Assert.NotNull(entry);

            Assert.True(service.SyncToLocalClientPaks(new[] { entry! }, client));
            Assert.True(File.Exists(Path.Combine(
                client,
                "Pal",
                "Binaries",
                "Win64",
                "ue4ss",
                "Mods",
                "PalSchema",
                "mods",
                "BaseCampItemStacker",
                "blueprints",
                "BaseCampItemStacker.jsonc")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(client))
                Directory.Delete(client, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Scan_detects_all_supported_directory_layouts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-refresh-{Guid.NewGuid():N}");
        try
        {
            var server = LauncherConfig.ServerDir(root);
            var loose = Path.Combine(server, "Pal", "Content", "Paks", "~mods");
            var ue4ss = Path.Combine(server, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "NewScript");
            var defaultUe4ss = Path.Combine(server, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "ConsoleCommandsMod");
            var palSchema = Path.Combine(server, "Mods", "PalSchema", "Content", "NewContent");
            var workshop = Path.Combine(server, "Mods", "Workshop", "local-test");
            Directory.CreateDirectory(loose);
            Directory.CreateDirectory(ue4ss);
            Directory.CreateDirectory(Path.Combine(ue4ss, "Scripts"));
            Directory.CreateDirectory(defaultUe4ss);
            Directory.CreateDirectory(Path.Combine(defaultUe4ss, "Scripts"));
            Directory.CreateDirectory(palSchema);
            Directory.CreateDirectory(Path.Combine(palSchema, "blueprints"));
            Directory.CreateDirectory(workshop);
            File.WriteAllText(Path.Combine(loose, "NewPak.pak"), "pak");
            File.WriteAllText(Path.Combine(ue4ss, "enabled.txt"), "");
            File.WriteAllText(Path.Combine(ue4ss, "Scripts", "main.lua"), "main");
            File.WriteAllText(Path.Combine(palSchema, "blueprints", "NewContent.jsonc"), "{}");
            File.WriteAllText(Path.Combine(workshop, "Info.json"), """
                {"PackageName":"WorkshopPackage","IsServer":true}
                """);

            var service = new ModService(root, new Logger(verbose: false));
            var discovered = service.ScanDetectedModEntries();

            Assert.Contains(discovered, entry => entry.Source == "LoosePak" && entry.PackageName == "NewPak");
            Assert.Contains(discovered, entry => entry.Source == "UE4SS" && entry.PackageName == "NewScript");
            Assert.DoesNotContain(discovered, entry => entry.Source == "UE4SS" && entry.PackageName == "ConsoleCommandsMod");
            Assert.Contains(discovered, entry => entry.Source == "PalSchema" && entry.PackageName == "NewContent");
            Assert.Contains(discovered, entry => entry.Source == "Local" && entry.PackageName == "WorkshopPackage");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scan_merges_bundled_pak_and_ue4ss_mod()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-bundled-refresh-{Guid.NewGuid():N}");
        try
        {
            var server = LauncherConfig.ServerDir(root);
            var loose = Path.Combine(server, "Pal", "Content", "Paks", "~mods");
            var ue4ss = Path.Combine(server, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "AntiWaste");
            Directory.CreateDirectory(loose);
            Directory.CreateDirectory(ue4ss);
            Directory.CreateDirectory(Path.Combine(ue4ss, "Scripts"));
            File.WriteAllText(Path.Combine(loose, "AntiWaste_P.pak"), "pak");
            File.WriteAllText(Path.Combine(ue4ss, "enabled.txt"), "");
            File.WriteAllText(Path.Combine(ue4ss, "Scripts", "main.lua"), "main");

            var service = new ModService(root, new Logger(verbose: false));
            var discovered = service.ScanDetectedModEntries();

            Assert.Single(discovered);
            Assert.Equal("LoosePak", discovered[0].Source);
            Assert.Equal("AntiWaste", discovered[0].ModName);
            Assert.Equal("AntiWaste_P", discovered[0].PackageName);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scan_merges_bundled_pak_and_palschema_mod()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-bundled-palschema-refresh-{Guid.NewGuid():N}");
        try
        {
            var server = LauncherConfig.ServerDir(root);
            var loose = Path.Combine(server, "Pal", "Content", "Paks", "~mods");
            var palSchema = Path.Combine(server, "Mods", "PalSchema", "Content", "AntiWaste");
            Directory.CreateDirectory(loose);
            Directory.CreateDirectory(palSchema);
            Directory.CreateDirectory(Path.Combine(palSchema, "blueprints"));
            File.WriteAllText(Path.Combine(loose, "AntiWaste_P.pak"), "pak");
            File.WriteAllText(Path.Combine(palSchema, "blueprints", "AntiWaste.jsonc"), "{}");

            var service = new ModService(root, new Logger(verbose: false));
            var discovered = service.ScanDetectedModEntries();

            Assert.Single(discovered);
            Assert.Equal("LoosePak", discovered[0].Source);
            Assert.Equal("AntiWaste", discovered[0].ModName);
            Assert.Equal("AntiWaste_P", discovered[0].PackageName);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Scan_merges_bundled_pak_and_palschema_mod_when_names_differ()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-bundled-palschema-names-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"bundled-palschema-names-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "PalSchemaContent/blueprints/Feature.jsonc", "{}");
                CreateEntry(archive, "Pal/Content/Paks/~mods/DifferentPakName_P.pak", "pak");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);
            Assert.NotNull(entry);

            var discovered = service.ScanDetectedModEntries();
            Assert.Single(discovered);
            Assert.Equal("ZIP", entry!.Source);
            Assert.Equal("DifferentPakName_P", discovered[0].PackageName);
            Assert.False(string.IsNullOrWhiteSpace(discovered[0].BundleId));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_standalone_ue4ss_script_mod_zip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-better-riding-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"better-riding-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "ue4ss/Mods/BiggerBackpack/enabled.txt", "");
                CreateEntry(archive, "ue4ss/Mods/BiggerBackpack/Scripts/main.lua", "main");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal("BiggerBackpack", entry!.ModName);
            Assert.Equal("UE4SS", entry.Source);
            Assert.True(File.Exists(Path.Combine(
                LauncherConfig.ServerDir(root),
                "Pal",
                "Binaries",
                "Win64",
                "ue4ss",
                "Mods",
                "BiggerBackpack",
                "Scripts",
                "main.lua")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_native_ue4ss_archive_as_client_only_without_server_install()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-native-ue4ss-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"native-ue4ss-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/enabled.txt", "");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/dlls/main.dll", "main");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/Assets/icon.png", "icon");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallLocalModZip(zip));

            Assert.Equal("PalpediaEnhancer", entry.ModName);
            Assert.Equal("UE4SSClientOnly", entry.InstallLayout);
            Assert.True(entry.ClientOnly);
            Assert.False(entry.Enabled);
            var source = Path.Combine(root, "client-only-ue4ss-mods", "PalpediaEnhancer");
            Assert.Equal("main", File.ReadAllText(Path.Combine(source, "dlls", "main.dll")));
            Assert.Equal("icon", File.ReadAllText(Path.Combine(source, "Assets", "icon.png")));
            Assert.True(File.Exists(Path.Combine(source, "enabled.txt")));
            Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalpediaEnhancer")));
            Assert.False(Directory.Exists(Path.Combine(service.Ue4ssModsDir, "PalpediaEnhancer")));

            var unrelatedServerMod = Path.Combine(service.CustomUe4ssModsDir, "ExistingServerMod");
            Directory.CreateDirectory(unrelatedServerMod);
            File.WriteAllText(Path.Combine(unrelatedServerMod, "keep.txt"), "keep");

            Assert.True(service.MoveModEntrySourceToRecycleBin(entry));
            Assert.False(Directory.Exists(source));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(unrelatedServerMod, "keep.txt")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Reimporting_native_ue4ss_mod_does_not_overwrite_managed_source()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-native-ue4ss-duplicate-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"native-ue4ss-duplicate-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/Example/enabled.txt", "");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/Example/dlls/main.dll", "original");
            }
            var service = new ModService(root, new Logger(verbose: false));
            Assert.NotNull(service.InstallLocalModZip(zip));
            var source = Path.Combine(service.ClientOnlyUe4ssModsDir, "Example", "dlls", "main.dll");
            File.WriteAllText(source, "existing");

            var error = Assert.Throws<IOException>(() => service.InstallLocalModZip(zip));

            Assert.Contains("Example", error.Message);
            Assert.Equal("existing", File.ReadAllText(source));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Syncs_native_ue4ss_client_only_mod_with_conflict_protection_and_cleanup()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-native-ue4ss-sync-{Guid.NewGuid():N}");
        var client = Path.Combine(Path.GetTempPath(), $"pal-native-ue4ss-client-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"native-ue4ss-sync-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/enabled.txt", "");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/dlls/main.dll", "main");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/Assets/icon.png", "mod icon");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = Assert.IsType<ModEntry>(service.InstallLocalModZip(zip));
            var clientMod = Path.Combine(client, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "PalpediaEnhancer");
            var existingAsset = Path.Combine(clientMod, "Assets", "icon.png");
            Directory.CreateDirectory(Path.GetDirectoryName(existingAsset)!);
            File.WriteAllText(existingAsset, "client icon");

            Assert.True(service.SyncToLocalClientPaks([entry], client));
            Assert.True(File.Exists(Path.Combine(clientMod, "enabled.txt")));
            Assert.Equal("main", File.ReadAllText(Path.Combine(clientMod, "dlls", "main.dll")));
            Assert.Equal("client icon", File.ReadAllText(existingAsset));

            Assert.True(service.SyncToLocalClientPaks([], client));
            Assert.False(File.Exists(Path.Combine(clientMod, "enabled.txt")));
            Assert.False(File.Exists(Path.Combine(clientMod, "dlls", "main.dll")));
            Assert.Equal("client icon", File.ReadAllText(existingAsset));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(client))
                Directory.Delete(client, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Rejects_native_ue4ss_archive_without_main_dll()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-native-ue4ss-invalid-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"native-ue4ss-invalid-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/enabled.txt", "");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/PalpediaEnhancer/Assets/icon.png", "icon");
            }

            var service = new ModService(root, new Logger(verbose: false));

            Assert.Null(service.InstallLocalModZip(zip));
            Assert.False(Directory.Exists(Path.Combine(root, "client-only-ue4ss-mods")));
            Assert.False(Directory.Exists(Path.Combine(service.CustomUe4ssModsDir, "PalpediaEnhancer")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_bundled_ue4ss_and_pak_mod()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-bundled-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"bundled-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/AntiWaste/enabled.txt", "");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/AntiWaste/Scripts/main.lua", "print('AntiWaste')");
                CreateEntry(archive, "Pal/Content/Paks/~mods/AntiWaste_P.Pak", "pak");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);

            Assert.NotNull(entry);
            Assert.Equal("AntiWaste", entry!.ModName);
            Assert.Equal("AntiWaste_P", entry.FolderName);
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "AntiWaste_P.Pak")));
            Assert.True(File.Exists(Path.Combine(
                LauncherConfig.ServerDir(root),
                "Pal",
                "Binaries",
                "Win64",
                "ue4ss",
                "Mods",
                "AntiWaste",
                "Scripts",
                "main.lua")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Source_aware_removal_finds_palschema_package()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-remove-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"palschema-remove-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "BaseCampItemStacker/blueprints/BaseCampItemStacker.jsonc", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);
            Assert.NotNull(entry);
            Assert.True(service.MoveModEntrySourceToRecycleBin(entry!));

            Assert.False(Directory.Exists(Path.Combine(
                service.CustomUe4ssModsDir,
                "PalSchema",
                "mods",
                "BaseCampItemStacker")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Detects_installed_palschema_package()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-status-{Guid.NewGuid():N}");
        try
        {
            var package = Path.Combine(LauncherConfig.ServerDir(root), "Pal", "Binaries", "Win64",
                "ue4ss", "Mods", "PalSchema");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, "enabled.txt"), "true");

            var service = new ModService(root, new Logger(verbose: false));
            Assert.True(service.PalSchemaInstalled);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Installs_local_mod_zip_and_records_install_time()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-localzip-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"local-mod-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Info.json", """
                    {
                      "PackageName": "TestPackage",
                      "IsServer": true
                    }
                    """);
                CreateEntry(archive, "Content/test.txt", "test");
            }

            var service = new ModService(root, new Logger(verbose: false));
            var entry = service.InstallLocalModZip(zip);
            Assert.NotNull(entry);
            Assert.Equal("ZIP", entry!.Source);
            Assert.Equal("TestPackage", entry.PackageName);
            Assert.True(entry.TimeInstalled > 0);
            Assert.True(Directory.Exists(Path.Combine(LauncherConfig.ServerDir(root), "Mods", "Workshop", entry.FolderName)));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_ue4ss_zip_layout()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-ue4ss-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"ue4ss-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "Pal/Binaries/Win64/dwmapi.dll", "proxy");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/UE4SS.dll", "ue4ss");
                CreateEntry(archive, "Pal/Binaries/Win64/ue4ss/Mods/TestMod/Scripts/main.lua", "test");
            }

            var service = new ModService(root, new Logger(verbose: false));
            Assert.True(service.InstallUe4ssFrameworkZip(zip));
            var win64 = Path.Combine(LauncherConfig.ServerDir(root), "Pal", "Binaries", "Win64");
            Assert.True(File.Exists(Path.Combine(win64, "dwmapi.dll")));
            Assert.True(File.Exists(Path.Combine(win64, "ue4ss", "UE4SS.dll")));
            Assert.True(File.Exists(Path.Combine(win64, "ue4ss", "Mods", "TestMod", "Scripts", "main.lua")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    [Fact]
    public void Installs_palschema_ue4ss_package_layout()
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-palschema-{Guid.NewGuid():N}");
        var zip = Path.Combine(Path.GetTempPath(), $"palschema-{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                CreateEntry(archive, "PalSchema/dlls/main.dll", "dll");
                CreateEntry(archive, "PalSchema/enabled.txt", "true");
                CreateEntry(archive, "PalSchema/mods/Test.json", "{}");
            }

            var service = new ModService(root, new Logger(verbose: false));
            Assert.True(service.InstallPalSchemaFrameworkZip(zip));
            var palSchema = Path.Combine(LauncherConfig.ServerDir(root), "Pal", "Binaries", "Win64",
                "ue4ss", "Mods", "PalSchema");
            Assert.True(File.Exists(Path.Combine(palSchema, "dlls", "main.dll")));
            Assert.True(File.Exists(Path.Combine(palSchema, "enabled.txt")));
            Assert.True(File.Exists(Path.Combine(palSchema, "mods", "Test.json")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (File.Exists(zip))
                File.Delete(zip);
        }
    }

    private static void CreateEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }
}
