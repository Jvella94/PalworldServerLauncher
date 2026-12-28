using PalServerLauncher.Core;
using Xunit;

namespace PalServerLauncher.Tests.Backend.App;

public class LauncherUpdateCheckerTests
{
    [Theory]
    [InlineData("v1.6.0", "1.5.1", true)]
    [InlineData("1.5.1", "1.5.1", false)]
    [InlineData("v1.5.0", "1.5.1", false)]
    [InlineData("v2.0", "1.9.9", true)]
    [InlineData("v1.5.2-beta", "1.5.1", true)]
    [InlineData("garbage", "1.5.1", false)]
    [InlineData("v1.6.0", "?", false)]
    public void IsNewer_ComparesVersions(string latest, string current, bool expected) =>
        Assert.Equal(expected, LauncherUpdateChecker.IsNewer(latest, current));

    [Fact]
    public void Parse_ReturnsReleaseWhenNewer()
    {
        var json = """{"tag_name":"v1.6.0","html_url":"https://github.com/Jvella94/PalworldServerLauncher/releases/tag/v1.6.0"}""";
        var r = LauncherUpdateChecker.Parse(json, "1.5.1");
        Assert.NotNull(r);
        Assert.Equal("1.6.0", r!.Version);
        Assert.Null(LauncherUpdateChecker.Parse(json, "1.6.0"));
    }

    [Fact]
    public void Parse_RejectsInvalidPayload() =>
        Assert.Null(LauncherUpdateChecker.Parse("""{"tag_name":"v9.0.0"}""", "1.0.0"));

    [Fact]
    public void Parse_PicksLauncherZipAsset()
    {
        var json = """{"tag_name":"v1.6.0","html_url":"https://github.com/Jvella94/PalworldServerLauncher/releases/tag/v1.6.0","assets":[{"name":"notes.txt","browser_download_url":"https://x/notes.txt"},{"name":"PalworldServerLauncher-v1.6.0.zip","browser_download_url":"https://github.com/dl/PalworldServerLauncher-v1.6.0.zip"}]}""";
        Assert.Equal("https://github.com/dl/PalworldServerLauncher-v1.6.0.zip", LauncherUpdateChecker.Parse(json, "1.5.1")!.Download!.ToString());
    }

    [Fact]
    public void SwapScript_WaitsForPidThenReplacesAndRelaunches()
    {
        var s = LauncherSelfUpdater.BuildScript(@"C:\L\PalworldServerLauncher.exe.new", @"C:\L\PalworldServerLauncher.exe", 4242);
        Assert.Contains("PID eq 4242", s);
        Assert.Contains("""move /y "C:\L\PalworldServerLauncher.exe.new" "C:\L\PalworldServerLauncher.exe" """.TrimEnd(), s);
        Assert.Contains("""start "" "C:\L\PalworldServerLauncher.exe" """.TrimEnd(), s);
    }
}
