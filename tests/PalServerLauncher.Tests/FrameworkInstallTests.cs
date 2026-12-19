using System.IO.Compression;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests;

public class FrameworkInstallTests
{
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
