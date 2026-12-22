using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests;

public class LoggerTests
{
    [Fact]
    public void Trace_is_verbose_only_and_uses_a_trace_tag()
    {
        var quietDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var verboseDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var quiet = new Logger(verbose: false, logDirectory: quietDirectory);
            LogEntry? quietEntry = null;
            quiet.LineForUi += entry => quietEntry = entry;
            quiet.Trace("Navigated to Logs.");
            Assert.Null(quietEntry);
            Assert.DoesNotContain("Navigated to Logs.", File.ReadAllText(quiet.FilePath));

            var verbose = new Logger(verbose: true, logDirectory: verboseDirectory);
            LogEntry? verboseEntry = null;
            verbose.LineForUi += entry => verboseEntry = entry;
            verbose.Trace("Navigated to Logs.");

            Assert.NotNull(verboseEntry);
            Assert.Equal(LogLevel.Trace, verboseEntry.Level);
            Assert.Equal("TRACE", LogEntry.TagFor(LogChannel.General, LogLevel.Trace));
            Assert.Contains("Navigated to Logs.", File.ReadAllText(verbose.FilePath));
        }
        finally
        {
            if (Directory.Exists(quietDirectory))
                Directory.Delete(quietDirectory, recursive: true);
            if (Directory.Exists(verboseDirectory))
                Directory.Delete(verboseDirectory, recursive: true);
        }
    }

    [Fact]
    public void Action_writes_to_the_file_and_ui_log()
    {
        var logDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new Logger(verbose: false, logDirectory: logDirectory);
            LogEntry? uiEntry = null;
            logger.LineForUi += entry => uiEntry = entry;

            logger.Action("Backup location changed.");

            Assert.NotNull(uiEntry);
            Assert.Equal("UI action: Backup location changed.", uiEntry.Text);
            Assert.Contains("UI action: Backup location changed.", File.ReadAllText(logger.FilePath));
        }
        finally
        {
            if (Directory.Exists(logDirectory))
                Directory.Delete(logDirectory, recursive: true);
        }
    }

    [Fact]
    public void Logger_can_write_to_an_isolated_log_directory()
    {
        var logDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new Logger(verbose: false, logDirectory: logDirectory);
            logger.Action("isolated log entry");

            Assert.Equal(logDirectory, Path.GetDirectoryName(logger.FilePath));
            Assert.Contains("isolated log entry", File.ReadAllText(logger.FilePath));
        }
        finally
        {
            if (Directory.Exists(logDirectory))
                Directory.Delete(logDirectory, recursive: true);
        }
    }

    [Fact]
    public void EchoToConsole_writes_lines_to_stdout()
    {
        var original = Console.Out;
        var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            var logger = new Logger(verbose: false, echoToConsole: true);
            logger.Info("cli status line");

            var text = captured.ToString();
            Assert.Contains("cli status line", text);
            Assert.Contains("[INFO", text); // includes the formatted tag
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public void Without_echo_nothing_goes_to_stdout()
    {
        var original = Console.Out;
        var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            var logger = new Logger(verbose: false, echoToConsole: false);
            logger.Info("should not appear on stdout");

            Assert.DoesNotContain("should not appear on stdout", captured.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }
}
