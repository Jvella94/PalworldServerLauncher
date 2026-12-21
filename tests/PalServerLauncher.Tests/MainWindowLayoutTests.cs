using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using PalServerLauncher.Config;
using PalServerLauncher.Localization;
using PalServerLauncher.Logging;
using PalServerLauncher.ViewModels;

namespace PalServerLauncher.Tests;

public class MainWindowLayoutTests
{
    [Fact]
    public void Main_window_pages_and_dashboard_adapt_without_repeating_status()
    {
        RunOnSta(() =>
        {
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var config = new LauncherConfig
            {
                ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            };
            var logDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var logger = new Logger(verbose: false, logDirectory: logDirectory);
            var window = new MainWindow(logger, config);

            try
            {
                var failures = new List<string>();
                void Check(bool condition, string message)
                {
                    if (!condition)
                        failures.Add(message);
                }

                var settings = (FrameworkElement)window.FindName("SettingsPage")!;
                var logs = (FrameworkElement)window.FindName("LogsPage")!;
                Check(settings.Visibility == Visibility.Collapsed, "Overview shows settings.");
                Check(logs.Visibility == Visibility.Collapsed, "Overview shows full logs.");

                ((Button)window.FindName("NavSettings")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.Visibility == Visibility.Visible, "Settings navigation does not show settings.");
                Check(logs.Visibility == Visibility.Collapsed, "Settings navigation also shows full logs.");

                ((Button)window.FindName("NavLogs")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.Visibility == Visibility.Collapsed, "Logs navigation also shows settings.");
                Check(logs.Visibility == Visibility.Visible, "Logs navigation does not show full logs.");

                ((Button)window.FindName("NavOverview")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var overviewCards = (Panel)window.FindName("OverviewCards")!;
                var viewModel = (MainViewModel)window.DataContext;
                Check(settings.Visibility == Visibility.Collapsed && logs.Visibility == Visibility.Collapsed,
                    "Returning to Overview leaves another page visible.");
                Check(overviewCards.Children.Count == 3, "Overview does not have exactly three summary cards.");
                Check(Descendants(overviewCards).OfType<TextBlock>()
                    .Count(text => BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path == "NextBackup") == 1,
                    "Overview repeats the next-backup summary.");
                Check(!Descendants((DependencyObject)window.FindName("StatusBar")!)
                    .OfType<TextBlock>().Any(text =>
                        BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path == "StateText"),
                    "Overview repeats server state in the status bar.");
                Check(window.FindName("PrimaryActionButton") is Button,
                    "The primary server action is not available on Overview.");
                var moreActions = window.FindName("MoreActionsButton") as Button;
                Check(moreActions?.ContextMenu?.Items.OfType<MenuItem>()
                    .Any(item => Equals(item.Header, Strings.Main_CheckForUpdate)) == true,
                    "Maintenance actions are not available in the secondary actions menu.");
                if (moreActions?.ContextMenu is { } menu)
                {
                    moreActions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(menu.IsOpen, "The secondary actions menu does not open from its button.");
                    menu.IsOpen = false;
                }
                Check(window.FindName("ForceShutdownButton") is Button forceShutdown
                    && Equals(forceShutdown.Background, Theme.Danger),
                    "Force shutdown is not visibly distinguished as a dangerous action.");

                var mainContent = (FrameworkElement)window.FindName("MainContent")!;
                mainContent.Measure(new Size(900, 600));
                mainContent.Arrange(new Rect(0, 0, 900, 600));
                mainContent.UpdateLayout();
                var wideOverviewCardWidth = overviewCards.Children.OfType<Border>().First().ActualWidth;
                Check(wideOverviewCardWidth >= 280,
                    $"Overview card width is {wideOverviewCardWidth} at wide size.");

                var overviewPage = (FrameworkElement)window.FindName("OverviewPage")!;
                var overviewMetrics = window.FindName("OverviewMetrics") as UniformGrid;
                Check(overviewMetrics?.Columns == 4, "Overview metrics do not fit in one row at wide size.");
                var overviewText = Descendants(overviewPage).OfType<TextBlock>().ToList();
                foreach (var (property, value) in new[]
                {
                    ("Cpu", "24%"),
                    ("Memory", "1.5 GB"),
                    ("Fps", "60"),
                    ("Uptime", "2h 30m"),
                })
                {
                    var metric = overviewText.SingleOrDefault(text =>
                        BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path == property);
                    Check(metric?.Text == "-", $"Overview does not show unavailable {property} as '-'.");
                    typeof(MainViewModel).GetProperty(property)!.SetValue(viewModel, value);
                    Check(metric?.Text == value, $"Overview does not show the current {property} value.");
                }

                var viewAllLogs = Descendants(overviewPage).OfType<Button>()
                    .SingleOrDefault(button => Equals(button.Content, Strings.Main_ViewAllLogs));
                Check(viewAllLogs is not null, "Overview has no View all logs button.");
                if (viewAllLogs is not null)
                {
                    Check(viewAllLogs.ActualWidth < overviewPage.ActualWidth / 2,
                        $"View all logs is stretched to {viewAllLogs.ActualWidth}.");
                    Check(viewAllLogs.TranslatePoint(new Point(viewAllLogs.ActualWidth, 0), overviewPage).X
                        >= overviewPage.ActualWidth - 2,
                        "View all logs is not aligned to the right edge.");
                    viewAllLogs.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(logs.Visibility == Visibility.Visible, "View all logs does not navigate to Logs.");
                    Check(overviewPage.Visibility == Visibility.Collapsed, "Overview remains visible on Logs.");
                    ((Button)window.FindName("NavOverview")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                mainContent.Measure(new Size(580, 450));
                mainContent.Arrange(new Rect(0, 0, 580, 450));
                mainContent.UpdateLayout();
                var overviewCardWidth = overviewCards.Children.OfType<Border>().First().ActualWidth;
                Check(overviewCardWidth >= 250,
                    $"Overview card width is {overviewCardWidth}; MainContent={mainContent.ActualWidth}, columns={((UniformGrid)overviewCards).Columns}.");
                Check(overviewMetrics?.Columns == 2, "Overview metrics do not wrap at narrow size.");

                ((Button)window.FindName("NavSettings")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                mainContent.UpdateLayout();
                var settingsViewport = window.FindName("SettingsPage") as ScrollViewer;
                Check(settingsViewport is not null, "Settings page has no scrollable viewport.");
                if (settingsViewport is not null)
                {
                    settingsViewport.Measure(new Size(580, 450));
                    settingsViewport.Arrange(new Rect(0, 0, 580, 450));
                    settingsViewport.UpdateLayout();
                    var cards = Descendants(settingsViewport).OfType<Panel>()
                        .Single(panel => panel.Children.OfType<Border>().Count() == 3);
                    var settingsCardWidth = cards.Children.OfType<Border>().Min(border => border.ActualWidth);
                    Check(settingsCardWidth >= 250,
                        $"Settings card width is {settingsCardWidth}; MainContent={mainContent.ActualWidth}, columns={((UniformGrid)cards).Columns}, panel={cards.ActualWidth}/{cards.Visibility}, viewport={settingsViewport.ActualWidth}/{settingsViewport.ActualHeight}.");
                    settingsViewport.Height = 120;
                    settingsViewport.Measure(new Size(580, 120));
                    settingsViewport.Arrange(new Rect(0, 0, 580, 120));
                    settingsViewport.UpdateLayout();
                    Check(settingsViewport.ScrollableHeight > 0,
                        $"Settings cannot scroll: extent={settingsViewport.ExtentHeight}, viewport={settingsViewport.ViewportHeight}, scroll={settingsViewport.ScrollableHeight}.");
                }

                ((Button)window.FindName("NavLogs")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var generalList = (ListBox)window.FindName("GeneralList")!;
                var filterBox = (TextBox)window.FindName("LogFilterBox")!;
                viewModel.LogGeneral.Clear();
                viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "needle match"));
                viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "other entry"));

                filterBox.Text = "needle";
                var resultSummary = window.FindName("LogResultSummary") as TextBlock;
                var emptyState = window.FindName("LogEmptyState") as TextBlock;
                Check(generalList.Items.Count == 1, "The log filter does not return the matching entry.");
                Check(resultSummary?.Text == string.Format(Strings.Main_LogResultSummary, 1, 2),
                    "Matching log results are not summarized.");

                filterBox.Text = "no-such-entry";
                Check(generalList.Items.Count == 0, "The log filter retains nonmatching entries.");
                Check(resultSummary?.Text == string.Format(Strings.Main_LogResultSummary, 0, 2),
                    "A zero-result filter has no clear result summary.");
                Check(emptyState?.Text == Strings.Main_LogNoMatches,
                    "A zero-result filter has no localized empty-state message.");
                Check(emptyState?.Visibility == Visibility.Visible,
                    "A zero-result filter has no empty state.");

                filterBox.Clear();
                Check(emptyState?.Visibility == Visibility.Collapsed,
                    "The empty state remains after clearing the filter.");
                for (var index = 0; index < 40; index++)
                    viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, $"line {index}"));

                var logsPage = (FrameworkElement)window.FindName("LogsPage")!;
                logsPage.Measure(new Size(580, 450));
                logsPage.Arrange(new Rect(0, 0, 580, 450));
                logsPage.UpdateLayout();
                generalList.ApplyTemplate();
                window.HookLogScroll(generalList);
                window.UpdateLayout();
                var logScroller = FindVisualDescendant<ScrollViewer>(generalList);
                var jumpButton = (Button)window.FindName("JumpToLatestButton")!;
                var pendingCount = window.FindName("PendingLogCountText") as TextBlock;
                Check(logScroller?.ScrollableHeight > 0, "The active log tab does not expose a scrollable history.");
                Check(pendingCount is not null, "The jump-to-latest control does not show a pending-line count.");
                if (logScroller is not null)
                {
                    DrainDispatcher();
                    logScroller.ScrollToBottom();
                    DrainDispatcher();
                    logScroller.ScrollToVerticalOffset(0);
                    DrainDispatcher();
                    Check(jumpButton.Visibility == Visibility.Visible,
                        "Scrolling away from the latest line does not pause tail following.");
                    var readingOffset = logScroller.VerticalOffset;
                    viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "arrived while reading"));
                    DrainDispatcher();
                    Check(Math.Abs(logScroller.VerticalOffset - readingOffset) < 0.1,
                        "A new line moves the user's paused log position.");
                    Check(pendingCount?.Text == Strings.Main_LogNewLine,
                        "New lines are not counted while following is paused.");
                    viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "another line while reading"));
                    DrainDispatcher();
                    Check(pendingCount?.Text == string.Format(Strings.Main_LogNewLines, 2),
                        "Multiple pending lines are not summarized.");

                    jumpButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    DrainDispatcher();
                    Check(jumpButton.Visibility == Visibility.Collapsed,
                        "Jumping to the latest line does not resume following.");
                    Check(pendingCount?.Text == Strings.Main_JumpToLatest,
                        "Jumping to the latest line does not clear the pending count.");

                    logScroller.ScrollToVerticalOffset(0);
                    DrainDispatcher();
                    viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "line arrives while returning to tail"));
                    logScroller.ScrollToBottom();
                    DrainDispatcher();
                    Check(jumpButton.Visibility == Visibility.Collapsed
                        && pendingCount?.Text == Strings.Main_JumpToLatest,
                        "A concurrent extent change leaves tail-follow paused after the user reaches the latest line.");

                    logScroller.ScrollToVerticalOffset(0);
                    DrainDispatcher();
                    viewModel.LogGeneral.Add(new LogEntry(DateTime.UtcNow, LogChannel.General, LogLevel.Info, "pending before filter"));
                    DrainDispatcher();
                    filterBox.Text = "line";
                    DrainDispatcher();
                    Check(pendingCount?.Text == Strings.Main_JumpToLatest
                        && jumpButton.Visibility == Visibility.Collapsed,
                        "Changing the filter leaves stale pending-line state.");
                }

                Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
                ModsPageTestAssertions.AssertEmbeddedEditor(logger);
            }
            finally
            {
                window.Close();
                app.Shutdown();
                if (Directory.Exists(logDirectory))
                    Directory.Delete(logDirectory, recursive: true);
            }
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static T? FindVisualDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match)
            return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            if (FindVisualDescendant<T>(VisualTreeHelper.GetChild(parent, index)) is { } descendant)
                return descendant;
        return null;
    }

    private static void DrainDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
