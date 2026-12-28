using PalServerLauncher.Core;
using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Support;

/// <summary>Shared setup for mod tests.</summary>
internal static class TestMods
{
    /// <summary>A <see cref="ModService"/> rooted at <paramref name="root"/> that logs to <c>root\logs</c>, so a
    /// test's log stays inside its own temp folder instead of the shared launcher log directory.</summary>
    public static ModService Service(string root) =>
        new(root, new Logger(verbose: false, logDirectory: Path.Combine(root, "logs")));
}
