using PalServerLauncher.Rest;

namespace PalServerLauncher.Tests;

public class NexusModIdTests
{
    [Theory]
    [InlineData("3786", 3786)]
    [InlineData(" 3786 ", 3786)]
    [InlineData("https://www.nexusmods.com/palworld/mods/3786", 3786)]
    [InlineData("https://nexusmods.com/palworld/mods/3786?tab=files", 3786)]
    [InlineData("nexusmods.com/palworld/mods/3786/", 3786)]
    [InlineData("http://www.nexusmods.com/palworld/mods/3786", 3786)]
    public void Parses_valid_ids(string input, long expected)
    {
        Assert.True(NexusModsClient.TryParseModId(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("notanid")]
    [InlineData("abc3786")]
    [InlineData("https://example.com/palworld/mods/3786")]
    [InlineData("https://www.nexusmods.com/palworld/mods/notanid")]
    [InlineData("https://www.nexusmods.com/palworld/mods/0")]
    [InlineData(null)]
    public void Rejects_invalid_input(string? input)
    {
        Assert.False(NexusModsClient.TryParseModId(input, out var modId));
        Assert.Equal(0, modId);
    }

    [Fact]
    public void Prefers_primary_zip_over_manual_or_other_files()
    {
        var files = new[]
        {
            new NexusModFile(3, "Manual", "1.0", false, 0, Array.Empty<string>()),
            new NexusModFile(2, "OtherFile.rar", "1.0", false, 0, Array.Empty<string>()),
            new NexusModFile(1, "Main.zip", "1.0", true, 0, Array.Empty<string>()),
        };

        var selected = NexusModsClient.SelectInstallFile(files);

        Assert.NotNull(selected);
        Assert.Equal(1, selected!.FileId);
    }

    [Theory]
    [InlineData(10, 11, true)]
    [InlineData(11, 11, false)]
    [InlineData(0, 11, false)]
    [InlineData(10, 0, false)]
    public void Compares_installed_and_latest_nexus_file_ids(long installed, long latest, bool expected)
    {
        Assert.Equal(expected, NexusModsClient.IsUpdateAvailable(installed, latest));
    }
}
