using PalServerLauncher.Config;
using PalServerLauncher.ViewModels;

namespace PalServerLauncher.Tests.Backend.UiState;

public class ModCountSummaryTests
{
    [Fact]
    public void Counts_server_only_client_sync_and_client_only_mods()
    {
        var mods = new[]
        {
            new ModEntry { Enabled = true },
            new ModEntry { Enabled = true, SyncToLocalClient = true },
            new ModEntry { Enabled = false, ClientOnly = true },
            new ModEntry { Enabled = false, SyncToLocalClient = true },
        };

        // Client-only counts as enabled even when its server flag is off; disabled sync mods are not counted.
        Assert.Equal("3 / 1 / 1 / 1 / 4", MainViewModel.FormatModCounts(mods));
    }
}
