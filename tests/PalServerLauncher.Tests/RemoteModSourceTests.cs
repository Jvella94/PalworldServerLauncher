using PalServerLauncher.Core;
using PalServerLauncher.Config;

namespace PalServerLauncher.Tests;

public class RemoteModSourceTests
{
    [Theory]
    [InlineData("https://www.nexusmods.com/palworld/mods/123", RemoteModSourceKind.Nexus)]
    [InlineData("https://steamcommunity.com/sharedfiles/filedetails/?id=123", RemoteModSourceKind.Steam)]
    [InlineData("https://github.com/example/mod/releases", RemoteModSourceKind.GitHub)]
    [InlineData("https://example.com/mod.zip", RemoteModSourceKind.Direct)]
    [InlineData("https://example.com/download?id=123", RemoteModSourceKind.Direct)]
    public void Recognizes_supported_sources(string url, RemoteModSourceKind expected)
    {
        Assert.True(RemoteModSource.TryParse(url, out var source));
        Assert.Equal(expected, source.Kind);
    }

    [Theory]
    [InlineData("file:///C:/mod.zip")]
    [InlineData("https://user:password@example.com/mod.zip")]
    [InlineData("https://steamcommunity.com/sharedfiles/filedetails/?id=abc")]
    [InlineData("https://github.com/example")]
    public void Rejects_unsafe_or_incomplete_sources(string url)
    {
        Assert.False(RemoteModSource.TryParse(url, out _));
    }

    [Fact]
    public void Alternate_source_disables_automatic_workshop_download_for_original_mod()
    {
        var mod = new ModEntry { WorkshopId = "123", RemoteSourceUrl = "https://example.com/mod.zip" };
        Assert.False(RemoteModSource.UsesWorkshopSync(mod));
        mod.RemoteSourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=123";
        Assert.True(RemoteModSource.UsesWorkshopSync(mod));
        mod.RemoteSourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=456";
        Assert.False(RemoteModSource.UsesWorkshopSync(mod));
    }
}
