using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Localization;
using PalServerLauncher.Logging;
using PalServerLauncher.State;
using PalServerLauncher.ViewModels;
using PalServerLauncher.Views;

namespace PalServerLauncher.Tests.Ui;

public class MainWindowLayoutTests
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [Fact]
    public void Resizable_detail_dialog_expands_with_native_window_resizing()
    {
        RunOnSta(() =>
        {
            var dialog = new ChoiceDialog("title", "message", "details", null, ["OK"], resizable: true)
            {
                Opacity = 0,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 100,
                Top = 100,
            };
            try
            {
                dialog.Show();
                DrainDispatcher();
                var handle = new WindowInteropHelper(dialog).Handle;
                var detail = Descendants(dialog).OfType<TextBox>().Single();
                var originalDetailHeight = detail.ActualHeight;
                Assert.True(GetWindowRect(handle, out var rect));
                var middleY = (rect.Top + rect.Bottom) / 2;
                IntPtr HitTest(int x) => SendMessage(handle, 0x0084, IntPtr.Zero,
                    new IntPtr((middleY << 16) | (x & 0xffff)));
                Assert.Equal(new IntPtr(10), HitTest(rect.Left + 1));
                Assert.Equal(new IntPtr(11), HitTest(rect.Right - 2));
                var middleX = (rect.Left + rect.Right) / 2;
                IntPtr HitTestVertical(int y) => SendMessage(handle, 0x0084, IntPtr.Zero,
                    new IntPtr((y << 16) | (middleX & 0xffff)));
                Assert.Equal(new IntPtr(12), HitTestVertical(rect.Top + 1));
                Assert.Equal(new IntPtr(15), HitTestVertical(rect.Bottom - 2));
                Assert.True(SetWindowPos(handle, IntPtr.Zero, 0, 0, rect.Right - rect.Left + 200,
                    rect.Bottom - rect.Top + 100, 0x0002 | 0x0004 | 0x0010));
                DrainDispatcher();
                Assert.True(GetWindowRect(handle, out var resized));
                Assert.True(resized.Right - resized.Left >= rect.Right - rect.Left + 190);
                Assert.True(resized.Bottom - resized.Top >= rect.Bottom - rect.Top + 90,
                    $"Window height did not increase: {rect.Bottom - rect.Top} -> {resized.Bottom - resized.Top}");
                var pixelToDip = PresentationSource.FromVisual(dialog)!.CompositionTarget!.TransformFromDevice.M22;
                Assert.True(detail.ActualHeight >= originalDetailHeight + 80 * pixelToDip,
                    $"Detail height did not increase: {originalDetailHeight} -> {detail.ActualHeight}");
            }
            finally { dialog.Close(); }
        });
    }

    [Fact]
    public void Resizable_detail_dialog_expands_its_detail_area_with_width()
    {
        RunOnSta(() =>
        {
            var dialog = new ChoiceDialog("title", "message", "details", null, ["OK"], resizable: true);
            try
            {
                var detail = Descendants(dialog).OfType<TextBox>().Single();
                var content = (FrameworkElement)dialog.Content;
                content.Measure(new Size(650, 400));
                content.Arrange(new Rect(0, 0, 650, 400));
                content.UpdateLayout();
                var initialWidth = detail.ActualWidth;
                content.Measure(new Size(1000, 400));
                content.Arrange(new Rect(0, 0, 1000, 400));
                content.UpdateLayout();
                Assert.True(detail.ActualWidth > initialWidth + 200,
                    $"Detail width did not grow: {initialWidth} -> {detail.ActualWidth}");
                Assert.Equal(ResizeMode.CanResize, dialog.ResizeMode);
            }
            finally { dialog.Close(); }
        });
    }

    private static void AssertModLibraryReadability()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var logger = new Logger(verbose: false, logDirectory: Path.Combine(root, "logs"));
        var longName = "keep " + new string('W', 500);
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(root, "server"),
            Mods =
            [
                new ModEntry { ModName = "keep first", WorkshopId = "1" },
                new ModEntry { ModName = "other", WorkshopId = "2" },
                new ModEntry { ModName = longName, WorkshopId = "3" },
            ],
        };
        var owner = new Window();
        try
        {
            var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            var search = Descendants(editor).OfType<TextBox>()
                .Single(box => Equals(box.ToolTip, "Search mod name, package, source, or id."));
            var name = Descendants(editor).OfType<TextBlock>().Single(text => text.Text == longName);
            var row = (Grid)name.Parent;
            var panel = (StackPanel)((Border)row.Parent).Parent;
            var header = Descendants(editor).OfType<Grid>()
                .Single(grid => grid.Children.OfType<TextBlock>()
                    .Any(text => text.Text == PalServerLauncher.Localization.Strings.Mods_ColName));

            void AssertStripes()
            {
                var rows = panel.Children.OfType<Border>().ToArray();
                Assert.True(rows.Length >= 2);
                Assert.NotEqual(rows[0].Background, rows[1].Background);
                if (rows.Length > 2)
                    Assert.Equal(rows[0].Background, rows[2].Background);
            }

            AssertStripes();
            search.Text = "keep";
            Assert.Equal(2, panel.Children.Count);
            AssertStripes();
            search.Text = "";
            var firstRow = (Grid)((Border)panel.Children[0]).Child;
            firstRow.Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                .Single(button => Equals(button.Content, "▼"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains(Descendants(panel.Children[0]).OfType<TextBlock>(), text => text.Text == "other");
            AssertStripes();

            foreach (var width in new[] { 600d, 1600d })
            {
                editor.Measure(new Size(width, 600));
                editor.Arrange(new Rect(0, 0, width, 600));
                editor.UpdateLayout();
                Assert.InRange(row.ColumnDefinitions[1].ActualWidth, 180, 320);
                Assert.Equal(header.ColumnDefinitions[1].ActualWidth, row.ColumnDefinitions[1].ActualWidth, 1);
            }
            Assert.Equal(TextTrimming.CharacterEllipsis, name.TextTrimming);
            Assert.Equal(longName, name.ToolTip);
        }
        finally
        {
            owner.Close();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Nexus_file_picker_allows_multiple_independent_selections()
    {
        RunOnSta(() =>
        {
            var dialog = new RemoteFileDialog(["Fishing Instant Catch", "Fishing Instant Respawn"], multiple: true);
            try
            {
                var checks = Descendants(dialog).OfType<CheckBox>().ToArray();
                Assert.Equal(2, checks.Length);
                Assert.Equal(new[] { 0 }, dialog.GetSelectedIndices());
                checks[1].IsChecked = true;
                Assert.Equal(new[] { 0, 1 }, dialog.GetSelectedIndices());
                checks[0].IsChecked = false;
                Assert.Equal(new[] { 1 }, dialog.GetSelectedIndices());
                checks[1].IsChecked = false;
                Assert.Empty(dialog.GetSelectedIndices());
            }
            finally { dialog.Close(); }
        });
    }

    [Fact]
    public void Main_window_pages_and_dashboard_adapt_without_repeating_status()
    {
        RunOnSta(() =>
        {
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SuppressWindowVisibility(app);

            var config = new LauncherConfig
            {
                ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
                ModsEnabled = true,
                Mods = [new ModEntry { ModName = "One", Enabled = true },
                    new ModEntry { ModName = "Two", Enabled = false }],
            };
            var serverSettingsPath = PalServerLauncher.Core.ServerController.PalWorldSettingsPathFor(config.ServerRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(serverSettingsPath)!);
            File.WriteAllText(serverSettingsPath,
                "[/Script/Pal.PalGameWorldSettings]\nOptionSettings=(RCONEnabled=True,RCONPort=25575,AdminPassword=\"test\")");
            var logDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var logger = new Logger(verbose: false, logDirectory: logDirectory);
            var window = new MainWindow(logger, config);
            var viewModel = (MainViewModel)window.DataContext;

            try
            {
                AssertModLibraryReadability();
                ModsPageTestAssertions.AssertUncheckingClientOnlyForNativeUe4ssShowsWarning(logger);
                Assert.Equal(0d, window.Opacity);
                var failures = new List<string>();
                var modsMetric = (TextBlock)window.FindName("ConfiguredModsMetric")!;
                Assert.NotNull(modsMetric);
                Assert.Equal("1 / 1 / 0 / 0 / 2", viewModel.ConfiguredModsSummary);
                config.Mods[1].Enabled = true;
                viewModel.ApplyModSettings();
                Assert.Equal("2 / 2 / 0 / 0 / 2", viewModel.ConfiguredModsSummary);
                config.ModsEnabled = false;
                viewModel.ApplyModSettings();
                Assert.Contains("2 / 2 / 0 / 0 / 2", viewModel.ConfiguredModsSummary);
                Assert.Contains("off", viewModel.ConfiguredModsSummary);
                config.ModsEnabled = true;
                viewModel.ApplyModSettings();
                void Check(bool condition, string message)
                {
                    if (!condition)
                        failures.Add(message);
                }

                var settings = (FrameworkElement)window.FindName("SettingsPage")!;
                var logs = (FrameworkElement)window.FindName("LogsPage")!;
                var serverPage = (FrameworkElement)window.FindName("ServerPage")!;
                Check(settings.Visibility == Visibility.Collapsed, "Overview shows settings.");
                Check(logs.Visibility == Visibility.Collapsed, "Overview shows full logs.");

                ((Button)window.FindName("NavServer")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var serverViewport = (ScrollViewer)serverPage;
                serverViewport.Measure(new Size(580, 120));
                serverViewport.Arrange(new Rect(0, 0, 580, 120));
                serverViewport.UpdateLayout();
                Check(serverViewport.ScrollableHeight > 0, "Server commands cannot be reached by scrolling the Server page.");

                var serverCommands = Descendants(serverViewport).OfType<ServerCommandsDialog>().Single();
                var commandHeaders = Descendants(serverCommands).OfType<TextBlock>().ToList();
                var announceHeader = commandHeaders.Single(text => text.Text == Strings.ServerCmd_HeaderAnnounce);
                var playersHeader = commandHeaders.Single(text => text.Text == Strings.ServerCmd_HeaderPlayers);
                var unbanHeader = commandHeaders.Single(text => text.Text == Strings.ServerCmd_HeaderUnban);

                serverViewport.Measure(new Size(860, 600));
                serverViewport.Arrange(new Rect(0, 0, 860, 600));
                serverViewport.UpdateLayout();
                var wideAnnounce = announceHeader.TranslatePoint(new Point(), serverCommands);
                var widePlayers = playersHeader.TranslatePoint(new Point(), serverCommands);
                Check(widePlayers.X > wideAnnounce.X + 250 && Math.Abs(widePlayers.Y - wideAnnounce.Y) < 20,
                    "At wide sizes, player controls are not grouped beside the other commands.");

                serverViewport.Measure(new Size(380, 300));
                serverViewport.Arrange(new Rect(0, 0, 380, 300));
                serverViewport.UpdateLayout();
                serverViewport.InvalidateMeasure();
                serverViewport.Measure(new Size(380, 300));
                serverViewport.Arrange(new Rect(0, 0, 380, 300));
                var narrowUnban = unbanHeader.TranslatePoint(new Point(), serverCommands);
                var narrowPlayers = playersHeader.TranslatePoint(new Point(), serverCommands);
                Check(narrowPlayers.Y > narrowUnban.Y && Math.Abs(narrowPlayers.X - narrowUnban.X) < 20,
                    $"At narrow sizes, command groups do not stack without overlap: unban={narrowUnban}, players={narrowPlayers}.");
                foreach (var label in new[] { Strings.ServerCmd_Send, Strings.ServerCmd_Unban, Strings.ServerCmd_Refresh })
                {
                    var button = Descendants(serverCommands).OfType<Button>().Single(item => Equals(item.Content, label));
                    var rightEdge = button.TranslatePoint(new Point(button.ActualWidth, 0), serverCommands).X;
                    Check(rightEdge <= serverCommands.ActualWidth,
                        $"The {label} button is clipped at narrow sizes.");
                }

                ((Button)window.FindName("NavSettings")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.Visibility == Visibility.Visible, "Settings navigation does not show settings.");
                Check(logs.Visibility == Visibility.Collapsed, "Settings navigation also shows full logs.");
                var settingsCards = (Panel)window.FindName("SettingsCards")!;
                Check(Descendants(settings).OfType<Button>()
                    .Any(button => Equals(button.Content, Strings.LauncherSettings_Title)),
                    "Launcher Settings is no longer accessible from the Settings page.");
                Check(!Descendants(settings).OfType<Button>()
                    .Any(button => Equals(button.Content, Strings.Main_ServerCommands)),
                    "Settings still contains the server commands button.");

                Check(serverPage is ScrollViewer, "Server page has no scrollable viewport.");
                var serverCommandsPanel = Descendants(serverPage).OfType<ServerCommandsDialog>().SingleOrDefault();
                Check(serverCommandsPanel is not null,
                    "Server commands are not embedded directly on the Server page.");
                Check(!Descendants(serverPage).OfType<Button>()
                    .Any(button => Equals(button.Content, Strings.Main_ServerCommands)),
                    "Server page still opens a separate server commands window.");
                if (serverCommandsPanel is not null)
                {
                    var commandTabs = Descendants(serverCommandsPanel).OfType<TabControl>().Single();
                    var rconTerminal = Descendants(serverCommandsPanel).OfType<TextBox>()
                        .SingleOrDefault(box => box.IsReadOnly && box.FontFamily.Source == "Consolas");
                    var restSend = Descendants(serverCommandsPanel).OfType<Button>()
                        .Single(button => Equals(button.Content, Strings.ServerCmd_Send));
                    var rconSend = Descendants(serverCommandsPanel).OfType<Button>()
                        .Single(button => Equals(button.ToolTip, Strings.ServerCmd_Send));
                    Check(commandTabs.Items.Count == 2, "Configured RCON does not appear alongside REST commands.");
                    Check(rconTerminal?.VerticalScrollBarVisibility == ScrollBarVisibility.Auto,
                        "RCON output no longer scrolls independently.");
                    Check(!restSend.IsEnabled, "REST commands are enabled while the server/REST API is unavailable.");
                    Check(!rconSend.IsEnabled, "RCON commands are enabled while the server is stopped.");

                    typeof(MainViewModel).GetProperty(nameof(MainViewModel.State))!
                        .SetValue(viewModel, ServerState.Healthy);
                    Check(rconSend.IsEnabled, "RCON does not enable when the server starts.");
                    Check(!restSend.IsEnabled, "REST commands enable without a connected REST API.");

                    typeof(MainViewModel).GetProperty(nameof(MainViewModel.State))!
                        .SetValue(viewModel, ServerState.Stopped);
                    Check(!rconSend.IsEnabled, "RCON remains enabled after the server stops.");

                    File.WriteAllText(serverSettingsPath,
                        "[/Script/Pal.PalGameWorldSettings]\nOptionSettings=(RCONEnabled=False)");
                    typeof(MainWindow).GetMethod("RefreshServerCommandsState",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(window, null);
                    Check(commandTabs.Items.Count == 1, "Disabling RCON in server settings leaves its tab visible.");

                    File.WriteAllText(serverSettingsPath,
                        "[/Script/Pal.PalGameWorldSettings]\nOptionSettings=(RCONEnabled=True,RCONPort=25575,AdminPassword=\"test\")");
                    typeof(MainWindow).GetMethod("RefreshServerCommandsState",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(window, null);
                    Check(commandTabs.Items.Count == 2, "Enabling RCON in server settings does not restore its tab.");
                }

                ((Button)window.FindName("NavLogs")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(settings.Visibility == Visibility.Collapsed, "Logs navigation also shows settings.");
                Check(logs.Visibility == Visibility.Visible, "Logs navigation does not show full logs.");

                ((Button)window.FindName("NavOverview")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var overviewCards = (Panel)window.FindName("OverviewCards")!;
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
                var checkForUpdate = window.FindName("CheckForUpdateButton") as Button;
                Check(checkForUpdate is not null && Equals(checkForUpdate.Content, Strings.Main_CheckForUpdate)
                    && Equals(checkForUpdate.ToolTip, Strings.Main_CheckForUpdateTip)
                    && checkForUpdate.IsEnabled == viewModel.CanCheckForUpdate,
                    "Overview does not expose the enabled Check Updates action.");
                var fileIntegrity = window.FindName("FileIntegrityButton") as Button;
                Check(fileIntegrity is not null && Equals(fileIntegrity.Content, Strings.Main_ValidateFiles)
                    && BindingOperations.GetBinding(fileIntegrity, Button.CommandProperty)?.Path?.Path
                        == nameof(MainViewModel.ValidateFilesCommand),
                    "Overview does not expose File Integrity using the existing validation command.");
                Check(window.FindName("MoreActionsButton") is null,
                    "Overview still contains the More Actions button.");
                Check(window.FindName("ForceShutdownButton") is Button forceShutdown
                    && forceShutdown.Visibility == Visibility.Visible
                    && Equals(forceShutdown.Background, Theme.Danger),
                    "Force shutdown is not always visible and distinguished as a dangerous action.");

                var mainContent = (FrameworkElement)window.FindName("MainContent")!;
                mainContent.Measure(new Size(900, 600));
                mainContent.Arrange(new Rect(0, 0, 900, 600));
                mainContent.UpdateLayout();
                var wideOverviewCardWidth = overviewCards.Children.OfType<Border>().First().ActualWidth;
                Check(wideOverviewCardWidth >= 280,
                    $"Overview card width is {wideOverviewCardWidth} at wide size.");
                var serverSummaryCards = window.FindName("ServerSummaryCards") as UniformGrid;
                Check(serverSummaryCards?.Columns == 2, "Server controls and world save do not sit side by side at wide sizes.");

                ((Button)window.FindName("NavSettings")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var settingsViewport = (ScrollViewer)window.FindName("SettingsPage")!;
                settingsViewport.Measure(new Size(900, 600));
                settingsViewport.Arrange(new Rect(0, 0, 900, 600));
                settingsViewport.UpdateLayout();
                var restartCard = window.FindName("RestartSettingsCard") as Border;
                var backupCard = window.FindName("BackupSettingsCard") as Border;
                var miscCard = window.FindName("MiscSettingsCard") as Border;
                if (restartCard is not null && backupCard is not null && miscCard is not null)
                {
                    var wideRestart = restartCard.TranslatePoint(new Point(), settingsCards);
                    var wideBackup = backupCard.TranslatePoint(new Point(), settingsCards);
                    Check(Math.Abs(wideRestart.Y - wideBackup.Y) < 20 && wideBackup.X > wideRestart.X + 200,
                        $"At wide sizes, Restart and Backup cards are not side by side: Restart={wideRestart}, Backup={wideBackup}.");
                    Check(miscCard.TranslatePoint(new Point(), settingsCards).Y > wideRestart.Y
                        && miscCard.ActualWidth >= settingsCards.ActualWidth - 1,
                        "At wide sizes, the Misc card does not span the row below Restart and Backup.");
                }
                else
                {
                    Check(false, "Settings layout cards do not expose the expected named sections.");
                }
                ((Button)window.FindName("NavOverview")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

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
                Check(serverSummaryCards?.Columns == 1, "Server controls and world save do not stack at narrow sizes.");

                ((Button)window.FindName("NavSettings")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                mainContent.UpdateLayout();
                settingsViewport.Measure(new Size(580, 450));
                settingsViewport.Arrange(new Rect(0, 0, 580, 450));
                settingsViewport.UpdateLayout();
                if (restartCard is not null && backupCard is not null && miscCard is not null)
                {
                    var narrowRestart = restartCard.TranslatePoint(new Point(), settingsCards);
                    var narrowBackup = backupCard.TranslatePoint(new Point(), settingsCards);
                    var narrowMisc = miscCard.TranslatePoint(new Point(), settingsCards);
                    Check(narrowBackup.Y > narrowRestart.Y && narrowMisc.Y > narrowBackup.Y,
                        $"At narrow sizes, Settings cards do not stack: Restart={narrowRestart}, Backup={narrowBackup}, Misc={narrowMisc}.");
                }
                var cards = Descendants(settingsViewport).OfType<Panel>()
                    .Single(panel => panel.Children.OfType<Border>().Count() == 3);
                var settingsCardWidth = cards.Children.OfType<Border>().Min(border => border.ActualWidth);
                Check(settingsCardWidth >= 250,
                    $"Settings card width is {settingsCardWidth}; MainContent={mainContent.ActualWidth}, panel={cards.ActualWidth}/{cards.Visibility}, viewport={settingsViewport.ActualWidth}/{settingsViewport.ActualHeight}.");
                settingsViewport.Height = 120;
                settingsViewport.Measure(new Size(580, 120));
                settingsViewport.Arrange(new Rect(0, 0, 580, 120));
                settingsViewport.UpdateLayout();
                Check(settingsViewport.ScrollableHeight > 0,
                    $"Settings cannot scroll: extent={settingsViewport.ExtentHeight}, viewport={settingsViewport.ViewportHeight}, scroll={settingsViewport.ScrollableHeight}.");

                ((Button)window.FindName("NavLogs")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var generalList = (ListBox)window.FindName("GeneralList")!;
                var filterBox = (TextBox)window.FindName("LogFilterBox")!;
                var levelSelector = Assert.IsType<ComboBox>(window.FindName("LogLevelSelector"));
                Assert.Equal(LogLevel.Info, levelSelector.SelectedValue);
                levelSelector.SelectedValue = LogLevel.Debug;
                Assert.Equal(LogLevel.Debug, logger.MinimumLevel);
                logger.Debug("selector enables debug");
                DrainDispatcher();
                Assert.Contains(viewModel.LogGeneral, entry => entry.Text == "selector enables debug");
                levelSelector.SelectedValue = LogLevel.Error;
                logger.Info("selector suppresses info");
                DrainDispatcher();
                Assert.DoesNotContain(viewModel.LogGeneral, entry => entry.Text == "selector suppresses info");
                Assert.Contains(viewModel.LogGeneral, entry => entry.Text == "selector enables debug");
                levelSelector.SelectedValue = LogLevel.Info;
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
                if (Directory.Exists(config.ServerRoot))
                    Directory.Delete(config.ServerRoot, recursive: true);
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

    private static void SuppressWindowVisibility(Application app)
    {
        foreach (var windowType in typeof(MainWindow).Assembly.GetTypes()
                     .Where(type => type.IsSubclassOf(typeof(Window)) && !type.IsAbstract)
                     .Append(typeof(Window)))
        {
            var basedOn = app.TryFindResource(windowType) as Style;
            var style = new Style(windowType, basedOn);
            style.Setters.Add(new Setter(Window.OpacityProperty, 0d));
            style.Setters.Add(new Setter(Window.ShowActivatedProperty, false));
            app.Resources[windowType] = style;
        }
    }
}
