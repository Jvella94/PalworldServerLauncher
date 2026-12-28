using System.IO;
using System.Threading;

namespace PalServerLauncher.Tests.Support;

/// <summary>
/// A unique scratch folder under the system temp directory, deleted on dispose. Replaces the hand-rolled
/// <c>Path.GetTempPath()</c> + GUID + <c>try/finally Directory.Delete</c> pattern. Cleanup retries briefly and then
/// gives up silently: a file still held by a pipe, a watcher or antivirus must not turn a passing test into a
/// failure, and the OS temp cleaner removes what's left.
/// </summary>
internal sealed class TempDirectory : IDisposable
{
    /// <param name="prefix">Readable name for the folder, so a leftover is traceable to its test.</param>
    /// <param name="create">Create the folder now. Pass false when the code under test must create it.</param>
    public TempDirectory(string prefix = "pal-test", bool create = true)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        if (create)
            Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>Combine segments under this folder.</summary>
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public static implicit operator string(TempDirectory directory) => directory.Path;

    public override string ToString() => Path;

    public void Dispose()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * (attempt + 1));
            }
        }
    }
}
