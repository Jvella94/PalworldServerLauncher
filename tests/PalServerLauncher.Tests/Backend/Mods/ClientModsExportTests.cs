using System.IO.Compression;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Tests.Support;

namespace PalServerLauncher.Tests.Backend.Mods;

public class ClientModsExportTests
{
    [Fact]
    public void Export_zip_uses_palworld_root_layout_for_paks_and_ue4ss()
    {
        using var tempDir = new TempDirectory("pal-test", create: false);
        var root = tempDir.Path;
        var service = TestMods.Service(root);
        Directory.CreateDirectory(service.LoosePaksDir);
        File.WriteAllText(Path.Combine(service.LoosePaksDir, "Example.pak"), "pak");
        var ue4ssMod = Path.Combine(service.ClientOnlyUe4ssModsDir, "ClientScript", "Scripts");
        Directory.CreateDirectory(ue4ssMod);
        File.WriteAllText(Path.Combine(ue4ssMod, "main.lua"), "lua");
        var pak = new ModEntry { FolderName = "Example", PackageName = "Example", Enabled = true, SyncToLocalClient = true };
        var script = new ModEntry { FolderName = "ClientScript", InstallLayout = "UE4SSClientOnly", ClientOnly = true };
        var serverOnly = new ModEntry { FolderName = "ServerOnly", Enabled = true };
        service.ReconcileManagedModComponents([pak, script, serverOnly]);
        var zip = Path.Combine(root, "client-mods.zip");

        var files = service.ExportClientModsZip(ModService.SelectLocalClientMods([pak, script, serverOnly]), zip);

        using var archive = ZipFile.OpenRead(zip);
        var entries = archive.Entries.Where(e => e.Name.Length > 0)
            .Select(e => e.FullName.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, files);
        Assert.Contains("Pal/Content/Paks/~mods/Example.pak", entries);
        Assert.Contains("Pal/Binaries/Win64/ue4ss/Mods/ClientScript/Scripts/main.lua", entries);
        Assert.DoesNotContain(entries, e => e.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }
}
