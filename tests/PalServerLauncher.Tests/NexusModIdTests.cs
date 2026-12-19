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
}
