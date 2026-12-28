using PalServerLauncher.Core;
using PalServerLauncher.Config;

namespace PalServerLauncher.Tests.Backend.Mods;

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

    [Fact]
    public void Recovers_nexus_source_from_launcher_installed_folder()
    {
        var mod = new ModEntry { Source = "Local", FolderName = "nexus-123" };
        Assert.Equal("https://www.nexusmods.com/palworld/mods/123", RemoteModSource.GetUrl(mod));
    }

    [Theory]
    [InlineData("nexus-0")]
    [InlineData("nexus-other")]
    [InlineData("other-123")]
    public void Does_not_guess_a_nexus_source_without_a_valid_mod_id(string folder)
    {
        var mod = new ModEntry { Source = "Local", FolderName = folder };
        Assert.Equal("", RemoteModSource.GetUrl(mod));
    }

    [Fact]
    public void Explicit_source_takes_precedence_over_nexus_folder()
    {
        var mod = new ModEntry
        {
            Source = "Local", FolderName = "nexus-123", RemoteSourceUrl = "https://example.com/mod.zip",
        };
        Assert.Equal("https://example.com/mod.zip", RemoteModSource.GetUrl(mod));
    }

    [Theory]
    [InlineData("https://github.com/Jvella94/PalworldMods/releases/tag/FasterMountsPS-v1.0.0", "FasterMountsPS-")]
    [InlineData("https://github.com/o/r/releases/tag/Better-Capture-v1.2", "Better-Capture-")]
    [InlineData("https://github.com/o/r/releases/tag/BetterCapture_1.2", "BetterCapture_")]
    [InlineData("https://github.com/o/r/releases/tag/mod%20name-2.0.1-beta", "mod name-")]
    [InlineData("https://github.com/o/r/releases/tag/v2.0", "")]
    [InlineData("https://github.com/o/r/releases/tag/2.0", "")]
    [InlineData("https://github.com/o/r/releases/tag/nightly", "")]
    [InlineData("https://github.com/o/r/releases", "")]
    [InlineData("https://github.com/o/r", "")]
    public void Infers_github_tag_prefix_from_release_tag_urls(string url, string expected)
        => Assert.Equal(expected, RemoteModSource.InferGitHubTagPrefix(new Uri(url)));

    [Fact]
    public void Saved_tag_prefix_wins_over_the_url_tag()
    {
        var entry = new ModEntry { RemoteSourceUrl = "https://github.com/o/r/releases/tag/FasterMountsPS-v1.0.0" };
        Assert.Equal("FasterMountsPS-", RemoteModSource.GetGitHubTagPrefix(entry));
        entry.RemoteTagPrefix = "Other-";
        Assert.Equal("Other-", RemoteModSource.GetGitHubTagPrefix(entry));
    }
}