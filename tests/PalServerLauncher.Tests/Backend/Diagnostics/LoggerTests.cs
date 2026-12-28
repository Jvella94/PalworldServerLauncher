using PalServerLauncher.Logging;

namespace PalServerLauncher.Tests.Backend.Diagnostics;

public class LoggerTests
{
    [Theory]
    [InlineData(LogLevel.Error, false, false, false)]
    [InlineData(LogLevel.Info, true, false, false)]
    [InlineData(LogLevel.Debug, true, true, false)]
    [InlineData(LogLevel.Trace, true, true, true)]
    public void Recording_level_controls_launcher_messages_but_not_external_streams(
        LogLevel level, bool info, bool debug, bool trace)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new Logger(verbose: false, logDirectory: directory);
            var entries = new List<LogEntry>();
            logger.LineForUi += entries.Add;
            logger.MinimumLevel = level;

            logger.Error("error");
            logger.Info("info");
            logger.Debug("debug");
            logger.Trace("trace");
            logger.Server("server");
            logger.SteamCmd("steam");
            logger.Chat("chat");
            logger.PlayerJoin("player");

            var messages = entries.Select(entry => entry.Text).ToArray();
            Assert.Contains("error", messages);
            Assert.Equal(info, messages.Contains("info"));
            Assert.Equal(debug, messages.Contains("debug"));
            Assert.Equal(trace, messages.Contains("trace"));
            Assert.Contains("server", messages);
            Assert.Contains("steam", messages);
            Assert.Contains("chat", messages);
            Assert.Contains("player", messages);
            var file = File.ReadAllText(logger.FilePath);
            Assert.Equal(info, file.Contains("]   info"));
            Assert.Equal(debug, file.Contains("]  debug"));
            Assert.Equal(trace, file.Contains("]  trace"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Changing_recording_level_takes_effect_immediately()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var logger = new Logger(verbose: false, logDirectory: directory);
            var entries = new List<LogEntry>();
            logger.LineForUi += entries.Add;
            logger.Debug("before");
            logger.MinimumLevel = LogLevel.Debug;
            logger.Debug("during");
            logger.MinimumLevel = LogLevel.Info;
            logger.Debug("after");

            Assert.Equal(new[] { "during" }, entries.Select(entry => entry.Text));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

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
