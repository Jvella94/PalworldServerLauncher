using PalServerLauncher.Core;
using PalServerLauncher.Tests.Support;

namespace PalServerLauncher.Tests.Backend.Lifecycle;

public class ProcessScannerTests
{
    [Fact]
    public void ExpectedExePath_builds_console_server_path()
    {
        var path = ProcessScanner.ExpectedExePath(@"D:\Palworld");
        Assert.Equal(@"D:\Palworld\PalServer\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe", path);
    }

    /// <summary>The exe path has to follow a pre-1.1.0 install's own folder name, or the launcher would decide
    /// nothing is installed and offer to download a whole server next to the one already there.</summary>
    [Fact]
    public void ExpectedExePath_follows_a_legacy_install_folder()
    {
        using var tempDir = new TempDirectory("pal_scan", create: false);
        var root = tempDir.Path;
        Directory.CreateDirectory(Path.Combine(root, "palworlddedicatedserver"));
        Assert.Equal(
            Path.Combine(root, "palworlddedicatedserver", "Pal", "Binaries", "Win64", "PalServer-Win64-Shipping-Cmd.exe"),
            ProcessScanner.ExpectedExePath(root));
    }

    [Theory]
    [InlineData(@"D:\Palworld\server\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe")] // nested path
    [InlineData(@"d:\palworld\SERVER\x.exe")]                                                // case-insensitive
    public void IsUnder_true_for_paths_inside_the_root(string path) =>
        Assert.True(ProcessScanner.IsUnder(path, @"D:\Palworld"));

    [Fact]
    public void IsUnder_respects_folder_boundary_no_prefix_bleed()
    {
        // A sibling folder that shares a name prefix must NOT match (multi-server safety).
        Assert.False(ProcessScanner.IsUnder(
            @"D:\Palworld2\server\x.exe",
            @"D:\Palworld"));
    }

    [Fact]
    public void FindManagedServer_returns_null_when_none_running()
    {
        // No Palworld server under a bogus root -> null (and must not throw).
        var found = ProcessScanner.FindManagedServer(@"Z:\no\such\root");
        Assert.Null(found);
    }

    [Fact]
    public void ClassifyServerPath_managed_when_under_root()
    {
        Assert.Equal(ProcessScanner.ServerOwnership.Managed, ProcessScanner.ClassifyServerPath(
            @"D:\Palworld\PalworldDedicatedServer\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe", @"D:\Palworld"));
    }

    [Fact]
    public void ClassifyServerPath_managed_is_case_insensitive()
    {
        Assert.Equal(ProcessScanner.ServerOwnership.Managed,
            ProcessScanner.ClassifyServerPath(@"d:\palworld\SERVER\x.exe", @"D:\Palworld"));
    }

    /// <summary>A sibling that shares a name prefix is a different install, so Foreign, not Managed
    /// (multi-server safety).</summary>
    [Theory]
    [InlineData(@"C:\OtherServers\Palworld\x.exe")] // outside the root
    [InlineData(@"D:\Palworld2\server\x.exe")]      // prefix sibling, not under the root
    public void ClassifyServerPath_foreign_when_not_under_root(string path) =>
        Assert.Equal(ProcessScanner.ServerOwnership.Foreign, ProcessScanner.ClassifyServerPath(path, @"D:\Palworld"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ClassifyServerPath_unreadable_when_path_blank(string? exePath)
    {
        // MainModule unreadable (e.g. the process is elevated), so we can neither confirm it's ours nor attach.
        Assert.Equal(ProcessScanner.ServerOwnership.Unreadable, ProcessScanner.ClassifyServerPath(exePath, @"D:\Palworld"));
    }

    [Fact]
    public void DescribeTerminate_killed_succeeds_logged_as_info()
    {
        var report = ProcessScanner.DescribeTerminate(ProcessScanner.TerminateResult.Killed, 4242, error: null);
        Assert.True(report.Succeeded);
        Assert.False(report.IsError);
        Assert.Contains("4242", report.LogMessage);
    }

    [Fact]
    public void DescribeTerminate_already_gone_succeeds_and_says_so()
    {
        // A recycled/exited pid is not a failure: the goal (that server not running) is already met, so Start proceeds.
        var report = ProcessScanner.DescribeTerminate(ProcessScanner.TerminateResult.AlreadyGone, 4242, error: null);
        Assert.True(report.Succeeded);
        Assert.False(report.IsError);
        Assert.Contains("already gone", report.LogMessage);
    }

    [Fact]
    public void DescribeTerminate_failed_aborts_and_logs_error_with_reason()
    {
        var report = ProcessScanner.DescribeTerminate(ProcessScanner.TerminateResult.Failed, 4242, "Access is denied");
        Assert.False(report.Succeeded);
        Assert.True(report.IsError);
        Assert.Contains("4242", report.LogMessage);
        Assert.Contains("Access is denied", report.LogMessage);
    }
}
