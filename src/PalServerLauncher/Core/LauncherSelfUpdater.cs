using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace PalServerLauncher.Core;

/// <summary>Downloads a release zip, stages the new exe beside the running one, and hands off to a small
/// script that swaps the files once this process exits, then relaunches the launcher.</summary>
public static class LauncherSelfUpdater
{
    public const string ExeName = "PalworldServerLauncher.exe";

    /// <summary>Downloads and stages the update. Returns the staged exe path.</summary>
    public static async Task<string> StageAsync(Uri zipUrl, string currentExe, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(currentExe) ?? throw new InvalidOperationException("Unknown launcher folder.");
        var zipPath = Path.Combine(Path.GetTempPath(), $"PalworldServerLauncher-update-{Guid.NewGuid():N}.zip");
        var staged = Path.Combine(dir, ExeName + ".new");
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
                using var response = await http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(zipPath);
                await response.Content.CopyToAsync(file, ct).ConfigureAwait(false);
            }
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException($"The update package has no {ExeName}.");
            entry.ExtractToFile(staged, overwrite: true);
            return staged;
        }
        finally
        {
            try { File.Delete(zipPath); } catch (IOException) { }
        }
    }

    /// <summary>Starts a hidden script that waits for <paramref name="pid"/> to exit, replaces the exe and relaunches it.
    /// The caller must shut the app down right after.</summary>
    public static void LaunchSwap(string stagedExe, string currentExe, int pid)
    {
        var script = Path.Combine(Path.GetTempPath(), $"PalworldServerLauncher-update-{Guid.NewGuid():N}.cmd");
        File.WriteAllText(script, BuildScript(stagedExe, currentExe, pid));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        });
    }

    internal static string BuildScript(string stagedExe, string currentExe, int pid) => $"""
        @echo off
        :wait
        tasklist /FI "PID eq {pid}" 2>nul | find "{pid}" >nul && (timeout /t 1 /nobreak >nul & goto wait)
        set tries=0
        :swap
        move /y "{stagedExe}" "{currentExe}" >nul 2>&1 && goto run
        set /a tries+=1
        if %tries% lss 20 (timeout /t 1 /nobreak >nul & goto swap)
        :run
        start "" "{currentExe}"
        del "%~f0"
        """;
}
