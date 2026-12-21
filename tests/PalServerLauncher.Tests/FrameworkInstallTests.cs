using System.IO.Compression;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests;

public class FrameworkInstallTests
{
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
                : Path.Combine(clientRoot, "Pal", "Binaries", "Win64", "ue4ss", "Mods", "PalSchema", "Content", "SchemaFolder", "blueprints", "Feature.jsonc");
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
                Assert.False(Directory.Exists(Path.Combine(service.PalSchemaContentDir, "SchemaFolder")));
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
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "RawMod_P.pak")));
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "RawMod_P.utoc")));
            Assert.True(File.Exists(Path.Combine(service.LoosePaksDir, "RawMod_P.ucas")));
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
                LauncherConfig.ServerDir(root),
                "Mods",
                "PalSchema",
                "Content",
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
                "PalSchema", "Content", "BaseCampItemStacker", "blueprints", "BaseCampItemStacker.jsonc")));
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
                "Content",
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
            Assert.True(File.Exists(Path.Combine(
                LauncherConfig.ServerDir(root),
                "Pal",
                "Content",
                "Paks",
                "~mods",
                "AntiWaste_P.Pak")));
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
                LauncherConfig.ServerDir(root),
                "Mods",
                "PalSchema",
                "Content",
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
