using PalServerLauncher.Core;

namespace PalServerLauncher.Tests.Backend.Mods;

public class ModConfigServiceTests
{
    [Theory]
    [InlineData("config.ini", true)]
    [InlineData("settings.cfg", true)]
    [InlineData("mod.toml", true)]
    [InlineData("config.lua", true)]
    [InlineData("settings.json", true)]
    [InlineData("settings.jsonc", true)]
    [InlineData("main.lua", false)]
    [InlineData("Info.json", false)]
    [InlineData("enabled.txt", false)]
    [InlineData("README.md", false)]
    public void Recognizes_common_mod_config_names(string fileName, bool expected)
    {
        var path = Path.Combine(Path.GetTempPath(), fileName);
        Assert.Equal(expected, ModConfigService.IsConfigCandidate(path));
    }

    [Fact]
    public void Recognizes_key_value_text_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pal-config-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "Enabled=true\nMaxDistance=500\n");
        try
        {
            Assert.True(ModConfigService.IsConfigCandidate(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_and_save_preserves_utf8_bom()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mod-{Guid.NewGuid():N}.ini");
        File.WriteAllText(path, "Enabled=true\n", new System.Text.UTF8Encoding(true));
        var modService = new ModService(Path.GetTempPath(), TestLogger());
        var service = new ModConfigService(modService);
        try
        {
            Assert.True(ModConfigService.TryRead(path, out var text, out var hasBom, out _, out var readError));
            Assert.True(hasBom);
            Assert.Equal("Enabled=true\n", text);
            Assert.True(service.Save(path, "Enabled=false\n", out var saveError), saveError);

            Assert.True(ModConfigService.TryRead(path, out text, out hasBom, out _, out readError));
            Assert.True(hasBom);
            Assert.Equal("Enabled=false\n", text);
            Assert.Single(Directory.EnumerateFiles(Path.GetTempPath(), Path.GetFileName(path) + "*.bak"));
        }
        finally
        {
            foreach (var backup in Directory.EnumerateFiles(Path.GetTempPath(), Path.GetFileName(path) + "*.bak"))
                File.Delete(backup);
            File.Delete(path);
        }
    }

    private static PalServerLauncher.Logging.Logger TestLogger() =>
        new(false);
}
