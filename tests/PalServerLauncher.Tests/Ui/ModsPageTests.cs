using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using PalServerLauncher.Rest;
using PalServerLauncher.Views;

namespace PalServerLauncher.Tests.Ui;

internal static class ModsPageTestAssertions
{
    internal static void AssertUncheckingClientOnlyForNativeUe4ssShowsWarning(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-ui-client-only-{Guid.NewGuid():N}");
        var config = new LauncherConfig
        {
            ServerRoot = root,
            Mods =
            [
                new ModEntry
                {
                    ModName = "PalpediaEnhancer",
                    FolderName = "PalpediaEnhancer",
                    Source = "ZIP",
                    InstallLayout = "UE4SSClientOnly",
                    ClientOnly = true,
                },
            ],
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(root, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { });
        owner.Content = editor;
        owner.Show();

        var clientOnly = Descendants(editor).OfType<CheckBox>()
            .Single(box => Equals(box.ToolTip, PalServerLauncher.Localization.Strings.Mods_ClientOnlyTip));
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(2);
        string? warning = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault() is { } dialog)
            {
                warning = Descendants(dialog).OfType<TextBlock>().First().Text;
                dialog.Close();
                frame.Continue = false;
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try
        {
            timer.Start();
            clientOnly.IsChecked = false;
            if (warning is null)
                Dispatcher.PushFrame(frame);
            Assert.Equal(
                string.Format(
                    PalServerLauncher.Localization.Strings.Mods_ClientOnlyServerWarningBody,
                    PalServerLauncher.Localization.Strings.Mods_ClientOnly),
                warning);
            Assert.True(clientOnly.IsChecked);
        }
        finally
        {
            timer.Stop();
            owner.Close();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    internal static void AssertEmbeddedEditor(Logger logger)
    {
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            Mods =
            [
                new ModEntry { WorkshopId = "1", ModName = "First" },
                new ModEntry { WorkshopId = "2", ModName = "Second", LoadOrder = 1 },
            ],
        };
        var modService = new ModService(config.ServerRoot, logger);
        var cancelled = false;
        var owner = new Window();
        new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();
        var editor = new ModsDialog(owner, config, logger, modService,
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => cancelled = true);

        var tabs = Descendants(editor).OfType<TabItem>().Select(tab => tab.Header?.ToString()).ToArray();
        Assert.Equal(new[] { PalServerLauncher.Localization.Strings.Mods_ArchiveSources, "Frameworks", "Steam Workshop" }, tabs);
        var workshop = Descendants(editor).OfType<TabItem>()
            .Single(tab => Equals(tab.Header, "Steam Workshop"));
        var workshopButtons = Descendants((DependencyObject)workshop.Content).OfType<Button>().ToList();
        Assert.Contains(workshopButtons, button => Equals(button.Content, "Update all"));
        Assert.Contains(workshopButtons, button => Equals(button.Content, "Rollback"));
        Assert.Same(workshopButtons.Single(button => Equals(button.Content, "Update all")).Parent,
            workshopButtons.Single(button => Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_ScanFolderButton)).Parent);
        var nexus = Descendants(editor).OfType<TabItem>()
            .Single(tab => Equals(tab.Header, PalServerLauncher.Localization.Strings.Mods_ArchiveSources));
        Assert.Contains("*.7z", PalServerLauncher.Localization.Strings.Mods_ArchiveFilter);
        Assert.Contains(Descendants(editor).OfType<ComboBox>(), combo => combo.Items.Contains("7Z"));
        Assert.Contains(Descendants((DependencyObject)nexus.Content).OfType<Button>(),
            button => Equals(button.Content, "Validate API Key"));
        Assert.DoesNotContain(Descendants((DependencyObject)nexus.Content).OfType<TextBlock>(),
            text => text.Text == "Custom mods directory");
        var frameworksTab = Descendants(editor).OfType<TabItem>().Single(tab => Equals(tab.Header, "Frameworks"));
        var frameworkButtons = Descendants((DependencyObject)frameworksTab.Content).OfType<Button>().ToArray();
        var updateFrameworks = frameworkButtons.Single(button => Equals(button.Content, "Check for updates"));
        var removePalSchema = frameworkButtons.Last(button => Equals(button.Content, "Remove"));
        Assert.NotSame(updateFrameworks.Parent, removePalSchema.Parent);
        Assert.Same(updateFrameworks.Parent, ((StackPanel)frameworksTab.Content).Children[0]);
        var openLoose = frameworkButtons.Single(button =>
            Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_OpenLoosePaksFolderButton));
        Assert.Same(updateFrameworks.Parent, openLoose.Parent);
        Assert.Same(updateFrameworks.Parent, frameworkButtons.Single(button =>
            Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_OpenUe4ssFolderButton)).Parent);
        Assert.Same(updateFrameworks.Parent, frameworkButtons.Single(button =>
            Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_FrameworkLogsButton)).Parent);
        Assert.Same(updateFrameworks.Parent, frameworkButtons.Single(button =>
            Equals(button.Content, "Open PalSchema folder")).Parent);
        Assert.DoesNotContain(Descendants(editor).OfType<Button>(), button =>
            Equals(button.Content, "Enable client sync") || Equals(button.Content, "Disable client sync"));
        var libraryHeaderGrid = Descendants(editor).OfType<Grid>()
            .Single(grid => grid.Children.OfType<TextBlock>()
                .Any(text => Equals(text.Text, PalServerLauncher.Localization.Strings.Mods_ColName)));
        Assert.Contains(libraryHeaderGrid.Children.OfType<TextBlock>(),
            text => Equals(text.Text, PalServerLauncher.Localization.Strings.Mods_RemoteSourceButton));
        Assert.Contains(libraryHeaderGrid.Children.OfType<TextBlock>(),
            text => Equals(text.Text, PalServerLauncher.Localization.Strings.Mods_RemoteUpdateButton));
        var remoteCheck = Descendants(editor).OfType<Button>()
            .SingleOrDefault(button => Equals(button.Content, "Check remote updates"));
        Assert.NotNull(remoteCheck);
        var libraryHeader = Descendants(editor).OfType<TextBlock>()
            .Single(text => Equals(text.Text, "Installed Mod Library"));
        var librarySearch = Descendants(editor).OfType<TextBox>()
            .Single(box => Equals(box.ToolTip, "Search mod name, package, source, or id."));
        editor.Measure(new Size(950, 550));
        editor.Arrange(new Rect(0, 0, 950, 550));
        editor.UpdateLayout();
        Assert.True(libraryHeader.TranslatePoint(new Point(), editor).Y
            < remoteCheck!.TranslatePoint(new Point(), editor).Y);
        Assert.True(remoteCheck.TranslatePoint(new Point(), editor).Y
            < librarySearch.TranslatePoint(new Point(), editor).Y);
        AssertRemoteSourceIcons(logger);
        AssertModLogAction(editor, logger, modService.CustomUe4ssDir);
        AssertFrameworkLogViewer(editor, modService);
        var benchmarkLines = Enumerable.Range(0, 20000)
            .Select(index => new ModLogLine("large.log", $"[info] line {index}")).ToArray();
        var benchmarkSnapshot = new ModLogSnapshot(["large.log"], benchmarkLines, []);
        var benchmark = new ModLogViewer(owner, "benchmark", "", "", "", benchmarkSnapshot,
            () => Task.FromResult(benchmarkSnapshot), logger);
        try
        {
            var largeOutput = Descendants(benchmark).OfType<RichTextBox>().Single();
            var largeText = new TextRange(largeOutput.Document.ContentStart, largeOutput.Document.ContentEnd).Text;
            Assert.Contains("[info] line 0", largeText);
            Assert.Contains("[info] line 19999", largeText);
            Assert.InRange(largeOutput.Document.Blocks.OfType<Paragraph>().Single().Inlines.Count, 1, 5);
        }
        finally { benchmark.Close(); }
        Assert.False(editor.HasUnsavedChanges);

        var enable = Descendants(editor).OfType<CheckBox>()
            .Single(box => Equals(box.Content, PalServerLauncher.Localization.Strings.Mods_EnableMods));
        enable.IsChecked = !config.ModsEnabled;
        Assert.True(editor.HasUnsavedChanges);
        Assert.NotEqual(enable.IsChecked, config.ModsEnabled);
        enable.IsChecked = config.ModsEnabled;
        Assert.False(editor.HasUnsavedChanges);

        var firstModName = Descendants(editor).OfType<TextBlock>()
            .Single(text => text.Text.StartsWith("First", StringComparison.Ordinal));
        var firstModRow = (Grid)firstModName.Parent;
        var clientOnly = firstModRow.Children.OfType<CheckBox>()
            .Single(box => Equals(box.ToolTip, PalServerLauncher.Localization.Strings.Mods_ClientOnlyTip));
        Assert.False(clientOnly.IsChecked);
        var serverOn = Descendants(firstModRow).OfType<CheckBox>()
            .Single(box => AutomationProperties.GetName(box) == PalServerLauncher.Localization.Strings.Mods_ColOn);
        Assert.True(serverOn.IsChecked);
        // Client-only clears and locks "On" (enabled on the server), and unticking it restores the previous choice.
        clientOnly.IsChecked = true;
        Assert.False(serverOn.IsChecked);
        Assert.False(serverOn.IsEnabled);
        clientOnly.IsChecked = false;
        Assert.True(serverOn.IsChecked);
        Assert.True(serverOn.IsEnabled);
        Assert.False(editor.HasUnsavedChanges);
        clientOnly.IsChecked = true;
        Assert.True(editor.HasUnsavedChanges);
        editor.ConfirmUnsavedChanges = _ => true;
        editor.SaveSettings = () => { };
        Descendants(editor).OfType<Button>()
            .Single(button => Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(config.Mods[0].ClientOnly);
        Assert.False(config.Mods[0].Enabled);

        Assert.DoesNotContain(Descendants(editor).OfType<CheckBox>(),
            box => Equals(box.ToolTip, PalServerLauncher.Localization.Strings.Mods_ForceHeaderTip));
        Assert.DoesNotContain(Descendants(editor).OfType<TextBox>(),
            text => text.Text == "First" || text.Text == "Second");
        Assert.DoesNotContain(Descendants(editor).OfType<TextBlock>(),
            text => text.Text == PalServerLauncher.Localization.Strings.Mods_ColNote
                 || text.Text == PalServerLauncher.Localization.Strings.Mods_ColForce);

        var moveUp = Descendants(editor).OfType<Button>()
            .Where(button => Equals(button.Content, "▲")).Last();
        moveUp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(editor.HasUnsavedChanges);
        Assert.Equal("1", config.Mods[0].WorkshopId);

        var cancel = Descendants(editor).OfType<Button>()
            .Single(button => Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Cancel));
        var viewer = Descendants(editor).OfType<ScrollViewer>()
            .Single(scroll => scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto);
        var actions = (WrapPanel)Descendants(editor).OfType<Button>()
            .Single(button => Equals(button.Content, "Refresh directories")).Parent;
        var serverSync = (StackPanel)enable.Parent;
        var localSync = (StackPanel)Descendants(editor).OfType<TextBlock>()
            .Single(text => text.Text == "Local Palworld client folder").Parent;
        var libraryViewer = Descendants(editor).OfType<ScrollViewer>()
            .Single(scroll => scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto);
        var sourceTabs = Descendants(editor).OfType<TabControl>().Single();
        double? wideActionsHeight = null;
        foreach (var (width, height) in new[] { (950d, 550d), (500d, 300d), (360d, 550d), (950d, 550d) })
        {
            editor.Measure(new Size(width, height));
            editor.Arrange(new Rect(0, 0, width, height));
            editor.UpdateLayout();
            var content = (FrameworkElement)viewer.Content;
            var contentWidth = content.ActualWidth + content.Margin.Left + content.Margin.Right;
            Assert.InRange(contentWidth, viewer.ViewportWidth - 0.1, viewer.ViewportWidth + 0.1);
            Assert.Equal(width < 620 ? 1 : 0, Grid.GetRow(localSync));
            Assert.Equal(width < 620 ? 2 : 1, Grid.GetColumnSpan(serverSync));
            if (width < 620)
                Assert.True(libraryViewer.ScrollableWidth > 0);
            else
                Assert.InRange(libraryViewer.ScrollableWidth, 0, 0.1);
            var library = (FrameworkElement)libraryViewer.Content;
            Assert.InRange(library.ActualWidth, Math.Max(842, libraryViewer.ViewportWidth) - 0.1,
                Math.Max(842, libraryViewer.ViewportWidth) + 0.1);
            foreach (TabItem tab in sourceTabs.Items)
            {
                var position = tab.TranslatePoint(new Point(), sourceTabs);
                Assert.InRange(position.X + tab.ActualWidth, 0, sourceTabs.ActualWidth + 0.1);
            }
            if (width == 360)
            {
                for (var index = 0; index < sourceTabs.Items.Count; index++)
                {
                    sourceTabs.SelectedIndex = index;
                    editor.Measure(new Size(width, height));
                    editor.Arrange(new Rect(0, 0, width, height));
                    editor.UpdateLayout();
                    var tab = (TabItem)sourceTabs.Items[index];
                    foreach (var panel in Descendants((DependencyObject)tab.Content).OfType<WrapPanel>())
                    {
                        foreach (Button button in panel.Children.OfType<Button>())
                        {
                            var position = button.TranslatePoint(new Point(), panel);
                            Assert.InRange(position.X + button.ActualWidth, 0, panel.ActualWidth + 0.1);
                        }
                    }
                }
                sourceTabs.SelectedIndex = 0;
            }
            foreach (Button button in actions.Children)
            {
                var position = button.TranslatePoint(new Point(), actions);
                Assert.InRange(position.X + button.ActualWidth, 0, actions.ActualWidth + 0.1);
            }
            if (width == 950)
                wideActionsHeight ??= actions.ActualHeight;
            else
                Assert.True(actions.ActualHeight > wideActionsHeight);
            var cancelPosition = cancel.TranslatePoint(new Point(), editor);
            Assert.True(cancel.ActualHeight > 0);
            Assert.InRange(cancelPosition.Y + cancel.ActualHeight, 0, height);
        }
        Assert.True(viewer.ScrollableHeight > 0);
        libraryViewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent,
        });
        editor.UpdateLayout();
        Assert.True(viewer.VerticalOffset > 0);
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(cancelled);
        AssertUnavailableUpdatesAreNamed(logger);
        AssertRemoteLinkRemainsUnsavedUntilPageSave(logger);
        AssertNexusSourceIsPrefilled(logger);
        AssertRemoteFileSelectionAndCancellation();
        AssertNexusUpdateUsesSelectedFile(logger, cancel: false);
        AssertNexusUpdateUsesSelectedFile(logger, cancel: true);
        AssertNexusUpdateUsesSelectedFile(logger, cancel: false, mismatch: true);
        AssertUnsupportedNexusFileShowsType(logger, "glass", PalServerLauncher.Localization.Strings.ServerCmd_UnknownName);
        AssertNexusArchiveInstalls(logger, "glass.rar");
        AssertNexusArchiveInstalls(logger, "glass.7z");
        AssertFrameworkNexusErrorsAreShown(logger);
        AssertUe4ssSourceStatus(logger);
        AssertLoosePakShowsLatestModification(logger);
        AssertLoosePakSelectionIsAppliedOnSave(logger);
        AssertMissingPakCanBeRemovedAndSaved(logger);
        AssertNexusKeyModalEditsPendingSettings(logger);
        AssertNexusRemoteUpdateFeedIsUsed(logger);
        AssertNexusRemoteUpdateFeedCachesThirtyMods(logger);
        AssertNexusRemoteUpdateFeedFallback(logger, HttpStatusCode.ServiceUnavailable, "{}");
        AssertNexusRemoteUpdateFeedFallback(logger, HttpStatusCode.OK, "{");
        owner.Close();
    }

    private static void AssertUnsupportedNexusFileShowsType(Logger logger, string fileName, string expectedType)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var root = Path.Combine(Path.GetTempPath(), $"pal-ui-nexus-type-{Guid.NewGuid():N}");
        using var http = new HttpClient(new NexusInstallHandler(fileName));
        var config = new LauncherConfig { ServerRoot = root, NexusApiKey = "test-key" };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(root, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
        };
        owner.Content = editor;
        owner.Show();
        var frame = new DispatcherFrame();
        string? message = null;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault() is { } dialog)
            {
                message = Descendants(dialog).OfType<TextBlock>().First().Text;
                dialog.Close();
                frame.Continue = false;
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try
        {
            Descendants(editor).OfType<TextBox>().Single(box =>
                Equals(box.ToolTip, "Nexus Mods numeric mod id or full mod URL.")).Text = "123";
            timer.Start();
            Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Install Nexus mod"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (message is null)
                Dispatcher.PushFrame(frame);
            Assert.NotNull(message);
            Assert.Contains(fileName, message);
            Assert.Contains($"\nFile type from filename: {expectedType}", message);
        }
        finally
        {
            timer.Stop();
            owner.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private sealed class NexusInstallHandler(string fileName) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.Equals("/glass", StringComparison.Ordinal)
                && (fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)
                    || fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(File.ReadAllBytes(
                        Path.Combine(AppContext.BaseDirectory, "TestData",
                            fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)
                                ? "ExampleRar5Solid.rar"
                                : "Example7z.7z"))),
                });
            var content = path.EndsWith("/files.json", StringComparison.Ordinal)
                ? $$"""{"files":[{"file_id":1,"name":"Glass","file_name":"{{fileName}}","is_primary":true}]}"""
                : path.EndsWith("/download_link.json", StringComparison.Ordinal)
                    ? """[{"URI":"https://download.example.test/glass"}]"""
                    : path.EndsWith("/123.json", StringComparison.Ordinal)
                        ? """{"name":"Glass"}"""
                        : "unsupported content";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) });
        }
    }

    private static void AssertNexusArchiveInstalls(Logger logger, string fileName)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var root = Path.Combine(Path.GetTempPath(), $"pal-ui-nexus-archive-{Guid.NewGuid():N}");
        using var http = new HttpClient(new NexusInstallHandler(fileName));
        var config = new LauncherConfig { ServerRoot = root, NexusApiKey = "test-key" };
        var service = new ModService(root, logger);
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, service,
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
        };
        owner.Content = editor;
        owner.Show();
        var frame = new DispatcherFrame();
        string? title = null;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault() is { } dialog)
            {
                title = dialog.Title;
                dialog.Close();
                frame.Continue = false;
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try
        {
            Descendants(editor).OfType<TextBox>().Single(box =>
                Equals(box.ToolTip, "Nexus Mods numeric mod id or full mod URL.")).Text = "123";
            timer.Start();
            Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Install Nexus mod"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (title is null)
                Dispatcher.PushFrame(frame);
            Assert.Equal("Nexus mod installed", title);
            Assert.Equal("new pak", File.ReadAllText(Path.Combine(service.StagedLoosePaksDir, "Example.pak")).Trim());
        }
        finally
        {
            timer.Stop();
            owner.Close();
            if (Directory.Exists(root)) Directory.Delete(root, true);
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private static void AssertMissingPakCanBeRemovedAndSaved(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var config = new LauncherConfig
        {
            ServerRoot = root,
            Mods = [new ModEntry { ModName = "MissingPak", FolderName = "MissingPak", Source = "LoosePak" }],
        };
        var owner = new Window { ShowInTaskbar = false };
        var saved = false;
        var editor = new ModsDialog(owner, config, logger, new ModService(root, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => saved = true, () => { })
        {
            SaveSettings = () => { },
        };
        owner.Content = editor;
        owner.Show();
        try
        {
            var unexpectedDialog = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault() is not { } dialog)
                    return;
                var confirm = Descendants(dialog).OfType<Button>().FirstOrDefault(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_DeleteButton));
                if (confirm is null)
                {
                    unexpectedDialog = true;
                    dialog.Close();
                }
                else
                    confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            try
            {
                Descendants(editor).OfType<Button>()
                    .Single(button => Equals(button.ToolTip, PalServerLauncher.Localization.Strings.Mods_DeleteModTip))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { timer.Stop(); }
            Assert.False(unexpectedDialog);
            Assert.True(editor.HasUnsavedChanges);

            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<ChoiceDialog>().Single();
                Descendants(dialog).OfType<Button>().Single(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            Descendants(editor).OfType<Button>().Single(button =>
                Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.True(saved);
            Assert.Empty(config.Mods);
        }
        finally
        {
            owner.Close();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertModLogAction(ModsDialog editor, Logger logger, string ue4ssDirectory)
    {
        logger.Server("First: test mod error");
        Directory.CreateDirectory(ue4ssDirectory);
        var frameworkLog = Path.Combine(ue4ssDirectory, "UE4SS.log");
        File.WriteAllText(frameworkLog, "[Lua] [First] runtime mod loaded");
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var frame = new DispatcherFrame();
        string? details = null;
        Exception? inspectionError = null;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<ModLogViewer>().FirstOrDefault(window => window.IsLoaded);
            if (dialog is not null)
            {
                try
                {
                    Assert.Equal(0d, dialog.Opacity);
                    var output = Descendants(dialog).OfType<RichTextBox>().Single();
                    details = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
                }
                catch (Exception ex) { inspectionError = ex; }
                finally { dialog.Close(); frame.Continue = false; }
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try
        {
            timer.Start();
            Descendants(editor).OfType<Button>()
                .First(button => Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_LogButton))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.PushFrame(frame);
            if (inspectionError is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inspectionError).Throw();
            Assert.NotNull(details);
            Assert.Contains("First: test mod error", details);
            Assert.Contains("[Lua] [First] runtime mod loaded", details);
        }
        finally
        {
            timer.Stop();
            SynchronizationContext.SetSynchronizationContext(oldContext);
            File.Delete(frameworkLog);
            Directory.Delete(ue4ssDirectory);
        }
    }

    private static void AssertFrameworkLogViewer(ModsDialog editor, ModService modService)
    {
        var workshopUe4ssDirectory = Path.GetDirectoryName(modService.Ue4ssModsDir)!;
        var customLog = Path.Combine(modService.CustomUe4ssDir, "UE4SS.log");
        var workshopLog = Path.Combine(workshopUe4ssDirectory, "UE4SS.log");
        Directory.CreateDirectory(modService.CustomUe4ssDir);
        Directory.CreateDirectory(workshopUe4ssDirectory);
        File.WriteAllText(customLog, "[error] custom framework line\n[info] custom ready");
        File.WriteAllText(workshopLog, "[warning] Workshop framework line");
        try
        {
            var detail = CaptureFrameworkLogDialog(editor, dialog =>
            {
                var output = Descendants(dialog).OfType<RichTextBox>().Single();
                var source = Descendants(dialog).OfType<ComboBox>()
                    .Single(box => Equals(box.Tag, "source"));
                var level = Descendants(dialog).OfType<ComboBox>()
                    .Single(box => Equals(box.Tag, "level"));
                var search = Descendants(dialog).OfType<TextBox>()
                    .Single(box => Equals(box.Tag, "search"));
                var runs = output.Document.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToArray();
                Assert.Same(Theme.Error, runs.Single(run => run.Text.Contains("custom framework line")).Foreground);
                Assert.Same(Theme.Warning, runs.Single(run => run.Text.Contains("Workshop framework line")).Foreground);
                source.SelectedIndex = 1;
                var filtered = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
                Assert.Contains("custom framework line", filtered);
                Assert.DoesNotContain("Workshop framework line", filtered);
                level.SelectedIndex = 1;
                filtered = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
                Assert.Contains("custom framework line", filtered);
                Assert.DoesNotContain("custom ready", filtered);
                search.Text = "not";
                search.Text = "not present";
                WaitForLogText(output, PalServerLauncher.Localization.Strings.ModLog_NoMatches);
                filtered = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
                Assert.DoesNotContain("custom framework line", filtered);
                Assert.Contains(PalServerLauncher.Localization.Strings.ModLog_NoMatches, filtered);
                search.Text = "";
                WaitForLogText(output, "custom framework line");

                File.AppendAllText(customLog, "\n[error] newly added");
                var refresh = Descendants(dialog).OfType<Button>().Single(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.ServerCmd_Refresh));
                var wait = new DispatcherFrame();
                var timeout = DateTime.UtcNow.AddSeconds(5);
                var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                poll.Tick += (_, _) =>
                {
                    if (refresh.IsEnabled || DateTime.UtcNow > timeout)
                        wait.Continue = false;
                };
                try
                {
                    refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    poll.Start();
                    Dispatcher.PushFrame(wait);
                    filtered = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
                    Assert.Contains("newly added", filtered);
                    Assert.DoesNotContain("Workshop framework line", filtered);
                    Assert.Equal(1, source.SelectedIndex);
                    Assert.Equal(1, level.SelectedIndex);
                }
                finally { poll.Stop(); }
                source.SelectedIndex = 0;
                level.SelectedIndex = 0;
            });
            Assert.Contains(customLog, detail);
            Assert.Contains("[error] custom framework line", detail);
            Assert.Contains(workshopLog, detail);
            Assert.Contains("[warning] Workshop framework line", detail);

            File.Delete(customLog);
            File.Delete(workshopLog);
            detail = CaptureFrameworkLogDialog(editor);
            Assert.Contains(PalServerLauncher.Localization.Strings.Mods_FrameworkLogsNoResults, detail);

            File.WriteAllText(customLog, "[PalSchema] readable output");
            Directory.CreateDirectory(workshopLog);
            detail = CaptureFrameworkLogDialog(editor);
            Assert.Contains("[PalSchema] readable output", detail);
            Assert.Contains(workshopLog, detail);
            Assert.Contains(PalServerLauncher.Localization.Strings.Mods_FrameworkLogsFailed, detail);
        }
        finally
        {
            Directory.Delete(modService.CustomUe4ssDir, recursive: true);
            Directory.Delete(workshopUe4ssDirectory, recursive: true);
        }
    }

    private static void WaitForLogText(RichTextBox output, string text)
    {
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var actual = new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text;
            if (actual.Contains(text, StringComparison.Ordinal) || DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try { timer.Start(); Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.Contains(text, new TextRange(output.Document.ContentStart, output.Document.ContentEnd).Text);
    }

    private static string CaptureFrameworkLogDialog(ModsDialog editor, Action<ModLogViewer>? inspect = null)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var frame = new DispatcherFrame();
        string? details = null;
        Exception? inspectionError = null;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<ModLogViewer>().FirstOrDefault(window => window.IsLoaded);
            if (dialog is not null)
            {
                try
                {
                    inspect?.Invoke(dialog);
                    details = string.Join(Environment.NewLine,
                        Descendants(dialog).OfType<TextBlock>().Select(text => text.Text)
                            .Concat(Descendants(dialog).OfType<TextBox>().Select(text => text.Text))
                            .Concat(Descendants(dialog).OfType<RichTextBox>()
                                .Select(box => new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text)));
                }
                catch (Exception ex) { inspectionError = ex; }
                finally { dialog.Close(); frame.Continue = false; }
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
        };
        try
        {
            timer.Start();
            Descendants(editor).OfType<Button>()
                .Single(button => Equals(button.Content,
                    PalServerLauncher.Localization.Strings.Mods_FrameworkLogsButton))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.PushFrame(frame);
            if (inspectionError is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inspectionError).Throw();
            Assert.NotNull(details);
            return details!;
        }
        finally
        {
            timer.Stop();
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private static void AssertLoosePakSelectionIsAppliedOnSave(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var config = new LauncherConfig
        {
            ServerRoot = root,
            Mods = [new ModEntry { ModName = "Example", FolderName = "Example", Source = "Nexus", ExternalId = "123", Enabled = true }],
        };
        var service = new ModService(root, logger);
        try
        {
            Directory.CreateDirectory(service.LoosePaksDir);
            var pak = Path.Combine(service.LoosePaksDir, "Example.pak");
            var companion = Path.Combine(service.LoosePaksDir, "Example.utoc");
            var unrelated = Path.Combine(service.LoosePaksDir, "Other.pak");
            File.WriteAllText(pak, "pak");
            File.WriteAllText(companion, "utoc");
            File.WriteAllText(unrelated, "other");

            void ChangeSelection(bool value, bool save, bool? clientOnly = null)
            {
                var owner = new Window { ShowInTaskbar = false };
                var saved = false;
                var cancelled = false;
                var editor = new ModsDialog(owner, config, logger, service,
                    (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                    () => Task.CompletedTask, () => saved = true, () => cancelled = true)
                {
                    SaveSettings = () => { },
                };
                owner.Content = editor;
                owner.Show();
                try
                {
                    var name = Descendants(editor).OfType<TextBlock>()
                        .Single(text => text.Text.StartsWith("Example", StringComparison.Ordinal));
                    var row = (Grid)name.Parent;
                    var enabled = row.Children.OfType<CheckBox>().Single(check => Grid.GetColumn(check) == 0);
                    var wasDeployed = File.Exists(pak);
                    enabled.IsChecked = value;
                    if (clientOnly is not null)
                        row.Children.OfType<CheckBox>().Single(check => Grid.GetColumn(check) == 5).IsChecked = clientOnly.Value;
                    Assert.Equal(wasDeployed, File.Exists(pak));
                    if (save)
                        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                        {
                            var dialog = Application.Current.Windows.OfType<ChoiceDialog>().Single();
                            Descendants(dialog).OfType<Button>().Single(button =>
                                Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
                                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }));
                    Descendants(editor).OfType<Button>().Single(button =>
                        Equals(button.Content, save ? PalServerLauncher.Localization.Strings.Common_Save
                            : PalServerLauncher.Localization.Strings.Common_Cancel))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(save, saved);
                    Assert.Equal(!save, cancelled);
                }
                finally { owner.Close(); }
            }

            ChangeSelection(false, save: true);
            Assert.False(config.Mods[0].Enabled);
            Assert.False(File.Exists(pak));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.utoc")));
            Assert.True(File.Exists(unrelated));

            ChangeSelection(true, save: false);
            Assert.False(config.Mods[0].Enabled);
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));

            ChangeSelection(true, save: true);
            Assert.True(config.Mods[0].Enabled);
            Assert.True(File.Exists(pak));
            Assert.True(File.Exists(companion));
            Assert.True(File.Exists(unrelated));

            ChangeSelection(true, save: true, clientOnly: true);
            Assert.True(config.Mods[0].ClientOnly);
            Assert.False(File.Exists(pak));
            Assert.False(File.Exists(companion));
            Assert.True(File.Exists(Path.Combine(service.StagedLoosePaksDir, "Example.pak")));
            Assert.True(File.Exists(unrelated));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertNexusKeyModalEditsPendingSettings(Logger logger)
    {
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            NexusApiKey = "old-test-key",
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { });
        owner.Content = editor;
        owner.Show();
        try
        {
            var input = Descendants(editor).OfType<TextBox>()
                .Single(box => Equals(box.ToolTip, "Nexus Mods numeric mod id or full mod URL."));
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(input.IsKeyboardFocused);
            var tabs = Descendants(editor).OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            tabs.SelectedIndex = 0;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(input.IsKeyboardFocused);
            Assert.DoesNotContain(Descendants(editor).OfType<TextBox>(), box => box.Text == "old-test-key");
            var edit = Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Nexus API key"));
            string? observed = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<NexusKeyDialog>().Single();
                var input = Descendants(dialog).OfType<TextBox>().Single();
                observed = input.Text;
                input.Text = "new-test-key";
                Descendants(dialog).OfType<Button>().Single(button => Equals(button.Content, "Save"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("old-test-key", observed);
            Assert.True(editor.HasUnsavedChanges);
            Assert.Equal("old-test-key", config.NexusApiKey);

            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<NexusKeyDialog>().Single();
                var input = Descendants(dialog).OfType<TextBox>().Single();
                observed = input.Text;
                input.Text = "discarded-test-key";
                Descendants(dialog).OfType<Button>().Single(button => Equals(button.Content, "Cancel"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("new-test-key", observed);
            Assert.Equal("old-test-key", config.NexusApiKey);
            Assert.True(editor.HasUnsavedChanges);
        }
        finally { owner.Close(); }
    }

    private static void AssertLoosePakShowsLatestModification(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var config = new LauncherConfig
        {
            ServerRoot = root,
            Mods = [new ModEntry { ModName = "Example", FolderName = "Example", Source = "LoosePak", Enabled = true }],
        };
        var service = new ModService(root, logger);
        try
        {
            Directory.CreateDirectory(service.LoosePaksDir);
            var oldFile = Path.Combine(service.LoosePaksDir, "Example.pak.disabled");
            var newFile = Path.Combine(service.LoosePaksDir, "Example.utoc.disabled");
            File.WriteAllText(oldFile, "");
            File.WriteAllText(newFile, "");
            File.SetLastWriteTimeUtc(oldFile, new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(newFile, new DateTime(2024, 4, 5, 14, 30, 0, DateTimeKind.Utc));

            var owner = new Window { ShowInTaskbar = false };
            var editor = new ModsDialog(owner, config, logger, service,
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            owner.Content = editor;
            owner.Show();
            try
            {
                var label = Descendants(editor).OfType<TextBlock>()
                    .Single(text => text.Text.StartsWith("Example", StringComparison.Ordinal));
                Assert.Equal("Example", label.Text);
                Assert.Contains(File.GetLastWriteTime(newFile).ToString("g"), label.ToolTip.ToString());
                var row = (Grid)label.Parent;
                var enabled = row.Children.OfType<CheckBox>().Single(check => Grid.GetColumn(check) == 0);
                Assert.False(enabled.IsChecked);
                File.SetLastWriteTimeUtc(newFile, new DateTime(2025, 6, 7, 11, 0, 0, DateTimeKind.Utc));
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                    Application.Current.Windows.OfType<ChoiceDialog>().Single().Close()));
                Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Refresh directories"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Example", label.Text);
                Assert.Contains(File.GetLastWriteTime(newFile).ToString("g"), label.ToolTip.ToString());
                Assert.False(enabled.IsChecked);
            }
            finally { owner.Close(); }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertNexusSourceIsPrefilled(Logger logger)
    {
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            Mods = [new ModEntry { ModName = "Example", FolderName = "Example", Source = "Nexus", ExternalId = "123", NexusFileId = 456 }],
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { });
        owner.Content = editor;
        owner.Show();
        try
        {
            string? observed = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<RemoteSourceDialog>().Single();
                observed = Descendants(dialog).OfType<TextBox>().Single().Text;
                Descendants(dialog).OfType<Button>().Single(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            var sourceButton = Descendants(editor).OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == PalServerLauncher.Localization.Strings.Mods_RemoteSourceButton);
            Assert.Equal("\uE71B", sourceButton.Content);
            sourceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("\uE71B", sourceButton.Content);
            Assert.Equal("https://www.nexusmods.com/palworld/mods/123", observed);
            Assert.False(editor.HasUnsavedChanges);
            Assert.Equal(456, config.Mods[0].NexusFileId);
        }
        finally { owner.Close(); }
    }

    private static void AssertUe4ssSourceStatus(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var config = new LauncherConfig { ServerRoot = root, Ue4ssNexusFileId = 123, Ue4ssNexusVersion = "4.0" };
        var service = new ModService(root, logger);
        try
        {
            Directory.CreateDirectory(service.CustomUe4ssDir);
            File.WriteAllText(service.CustomUe4ssLoaderPath, "");
            var editor = new ModsDialog(new Window(), config, logger, service,
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            var status = Descendants(editor).OfType<TextBlock>().Single(text => text.Text.StartsWith("UE4SS:"));
            Assert.Contains("Nexus", status.Text);
            Assert.DoesNotContain("manually", status.Text, StringComparison.OrdinalIgnoreCase);

            config.Ue4ssNexusFileId = 0;
            editor = new ModsDialog(new Window(), config, logger, service,
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            status = Descendants(editor).OfType<TextBlock>().Single(text => text.Text.StartsWith("UE4SS:"));
            Assert.Contains("manually", status.Text, StringComparison.OrdinalIgnoreCase);

            config.Ue4ssNexusFileId = 123;
            Directory.CreateDirectory(service.Ue4ssModsDir);
            editor = new ModsDialog(new Window(), config, logger, service,
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            status = Descendants(editor).OfType<TextBlock>().Single(text => text.Text.StartsWith("UE4SS:"));
            Assert.Contains("Conflict", status.Text);

            Directory.Delete(service.CustomUe4ssDir, recursive: true);
            Directory.Delete(service.Ue4ssModsDir, recursive: true);
            editor = new ModsDialog(new Window(), config, logger, service,
                (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
                () => Task.CompletedTask, () => { }, () => { });
            status = Descendants(editor).OfType<TextBlock>().Single(text => text.Text.StartsWith("UE4SS:"));
            Assert.Contains("Not installed", status.Text);
            Assert.DoesNotContain("Nexus", status.Text);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertFrameworkNexusErrorsAreShown(Logger logger)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        using var http = new HttpClient(new MalformedNexusHandler());
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            NexusApiKey = "test-key",
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
        };
        owner.Content = editor;
        owner.Show();
        try
        {
            var frameworks = Descendants(editor).OfType<TabItem>().Single(tab => Equals(tab.Header, "Frameworks"));
            var buttons = Descendants((DependencyObject)frameworks.Content).OfType<Button>().ToArray();
            var actions = buttons.Where(button => Equals(button.Content, "Download and install"))
                .Concat(buttons.Where(button => Equals(button.Content, "Check for updates"))).ToArray();
            Assert.Equal(3, actions.Length);
            foreach (var action in actions)
            {
                string? message = null;
                var frame = new DispatcherFrame();
                var deadline = DateTime.UtcNow.AddSeconds(2);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) =>
                {
                    if (Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault() is { } dialog)
                    {
                        message = Descendants(dialog).OfType<TextBlock>().First().Text;
                        dialog.Close();
                        frame.Continue = false;
                    }
                    if (DateTime.UtcNow > deadline)
                        frame.Continue = false;
                };
                try
                {
                    timer.Start();
                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.PushFrame(frame);
                }
                finally { timer.Stop(); }
                Assert.False(string.IsNullOrWhiteSpace(message), $"No Nexus error was shown for {action.ToolTip}.");
            }
        }
        finally
        {
            owner.Close();
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private sealed class MalformedNexusHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{") });
    }

    private static void AssertNexusUpdateUsesSelectedFile(Logger logger, bool cancel, bool mismatch = false)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var root = Path.Combine(Path.GetTempPath(), $"pal-ui-nexus-{Guid.NewGuid():N}");
        var config = new LauncherConfig
        {
            ServerRoot = root,
            NexusApiKey = "test-key",
            Mods = [new ModEntry
            {
                ModName = "Example", FolderName = "example", PackageName = "Example",
                Source = "Nexus", ExternalId = "123", NexusFileId = 1, NexusVersion = "1.0",
                TimeInstalled = 946684800,
            }],
        };
        var service = new ModService(root, logger);
        var folder = Path.Combine(service.WorkshopDir, "example");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Info.json"), """{"PackageName":"Example"}""");
        File.WriteAllText(Path.Combine(folder, "mod.pak"), "old");
        var handler = new NexusUpdateHandler(mismatch);
        using var http = new HttpClient(handler);
        var owner = new Window { ShowInTaskbar = false };
        var saved = false;
        var editor = new ModsDialog(owner, config, logger, service,
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
            SaveRemoteUpdate = () => saved = true,
        };
        owner.Content = editor;
        owner.Show();
        var frame = new DispatcherFrame();
        var confirmed = false;
        var selected = false;
        var success = false;
        var failure = false;
        var prompts = new List<string>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var fileDialog = Application.Current.Windows.OfType<RemoteFileDialog>().FirstOrDefault();
            if (fileDialog is not null && !selected)
            {
                selected = true;
                if (cancel)
                    fileDialog.Close();
                else
                {
                    Descendants(fileDialog).OfType<ListBox>().Single().SelectedIndex = 1;
                    Descendants(fileDialog).OfType<Button>().Single(button =>
                        Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_RemoteDownload))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            var choice = Application.Current.Windows.OfType<ChoiceDialog>().FirstOrDefault();
            if (choice is not null)
            {
                prompts.Add(Descendants(choice).OfType<TextBlock>().First().Text);
                if (!confirmed)
                {
                    confirmed = true;
                    Descendants(choice).OfType<Button>().Single(button =>
                        Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_RemoteUpdateButton))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    success = Descendants(choice).OfType<TextBlock>().First().Text ==
                        PalServerLauncher.Localization.Strings.Mods_RemoteUpdateSuccess;
                    failure = choice.Title == PalServerLauncher.Localization.Strings.Mods_RemoteUpdateFailed;
                    choice.Close();
                    frame.Continue = false;
                }
            }
            if (DateTime.UtcNow > deadline)
                frame.Continue = false;
            if (cancel && selected && editor.IsEnabled)
                frame.Continue = false;
        };
        try
        {
            timer.Start();
            Descendants(editor).OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == PalServerLauncher.Localization.Strings.Mods_RemoteUpdateButton)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!success && !failure && !(cancel && selected && editor.IsEnabled) && DateTime.UtcNow <= deadline)
                Dispatcher.PushFrame(frame);
            Assert.True(confirmed);
            Assert.True(selected, $"Prompts: {string.Join(" | ", prompts)}; paths: {string.Join(", ", handler.Paths)}; status: {string.Join(" | ", Descendants(editor).OfType<TextBlock>().Select(block => block.Text).Where(text => text.Contains("update", StringComparison.OrdinalIgnoreCase)))}; windows: {string.Join(", ", Application.Current.Windows.Cast<Window>().Select(window => window.Title))}");
            if (cancel || mismatch)
            {
                Assert.False(saved);
                if (cancel)
                    Assert.Null(handler.LinkPath);
                else
                    Assert.True(failure);
                Assert.Equal(1, config.Mods[0].NexusFileId);
                Assert.Equal(946684800, config.Mods[0].TimeInstalled);
                Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "mod.pak")));
            }
            else
            {
                Assert.True(success, $"Prompts: {string.Join(" | ", prompts)}; saved: {saved}; paths: {string.Join(", ", handler.Paths)}");
                Assert.True(saved);
                Assert.True(config.Mods[0].TimeInstalled > 946684800);
                Assert.Contains(Descendants(editor).OfType<TextBlock>(), text =>
                    text.Text == DateTimeOffset.FromUnixTimeSeconds(config.Mods[0].TimeInstalled).ToLocalTime().ToString("yyyy-MM-dd"));
                Assert.Equal(22, config.Mods[0].NexusFileId);
                Assert.Equal("2.0", config.Mods[0].NexusVersion);
                Assert.Equal("/v1/games/palworld/mods/123/files/22/download_link.json", handler.LinkPath);
                Assert.Equal("new", File.ReadAllText(Path.Combine(folder, "mod.pak")));
            }
        }
        finally
        {
            timer.Stop();
            owner.Close();
            if (Directory.Exists(root)) Directory.Delete(root, true);
            SynchronizationContext.SetSynchronizationContext(oldContext);
        }
    }

    private sealed class NexusUpdateHandler(bool mismatch) : HttpMessageHandler
    {
        public string? LinkPath;
        public readonly List<string> Paths = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path.EndsWith("/files.json", StringComparison.Ordinal))
                return Task.FromResult(Json("""
                    {"files":[
                      {"file_id":21,"name":"Main","file_name":"main.zip","version":"2.0","is_primary":true,"uploaded_timestamp":2,"category_name":"MAIN"},
                      {"file_id":22,"name":"Alternative","file_name":"alternate.zip","version":"2.0","is_primary":false,"uploaded_timestamp":2,"category_name":"OPTIONAL"}
                    ]}
                    """));
            if (path.EndsWith("/download_link.json", StringComparison.Ordinal))
            {
                LinkPath = path;
                return Task.FromResult(Json("""[{"URI":"https://download.example.test/alternate.zip"}]"""));
            }
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("Info.json").Open(), Encoding.UTF8))
                    writer.Write(mismatch ? """{"PackageName":"Other"}""" : """{"PackageName":"Example"}""");
                using (var writer = new StreamWriter(zip.CreateEntry("mod.pak").Open(), Encoding.UTF8))
                    writer.Write("new");
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(buffer.ToArray()) });
        }

        private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
            { Content = new StringContent(content) };
    }

    private static void AssertRemoteFileSelectionAndCancellation()
    {
        var owner = new Window { ShowInTaskbar = false };
        owner.Show();
        try
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<RemoteFileDialog>().Single();
                Descendants(dialog).OfType<ListBox>().Single().SelectedIndex = 1;
                Descendants(dialog).OfType<Button>().Single(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.Mods_RemoteDownload))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            Assert.Equal(1, RemoteFileDialog.Show(owner, ["Main 2.0", "Alternative 2.0"]));
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                Application.Current.Windows.OfType<RemoteFileDialog>().Single().Close()));
            Assert.Null(RemoteFileDialog.Show(owner, ["Main 2.0", "Alternative 2.0"]));
        }
        finally { owner.Close(); }
    }

    private static void AssertRemoteLinkRemainsUnsavedUntilPageSave(Logger logger)
    {
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            Mods = [new ModEntry { ModName = "Local", FolderName = "Local", Source = "Local" }],
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { });
        owner.Content = editor;
        owner.Show();
        try
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<RemoteSourceDialog>().Single();
                Descendants(dialog).OfType<TextBox>().Single().Text = "https://example.com/mod.zip";
                Descendants(dialog).OfType<Button>().Single(button =>
                    Equals(button.Content, PalServerLauncher.Localization.Strings.Common_Save))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            var sourceButton = Descendants(editor).OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == PalServerLauncher.Localization.Strings.Mods_RemoteSourceButton);
            Assert.Equal("\uE897", sourceButton.Content);
            sourceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("\uE71B", sourceButton.Content);
            Assert.True(editor.HasUnsavedChanges);
            Assert.Equal("", config.Mods[0].RemoteSourceUrl);
            string? warning = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<ChoiceDialog>().Single();
                warning = Descendants(dialog).OfType<TextBlock>().First().Text;
                dialog.Close();
            }));
            Descendants(editor).OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == PalServerLauncher.Localization.Strings.Mods_RemoteUpdateButton)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(PalServerLauncher.Localization.Strings.Mods_RemoteSaveFirst, warning);
        }
        finally { owner.Close(); }
    }

    private static void AssertRemoteSourceIcons(Logger logger)
    {
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            Mods =
            [
                new ModEntry { ModName = "Derived", WorkshopId = "123" },
                new ModEntry { ModName = "Missing", Source = "Local" },
                new ModEntry { ModName = "Invalid", Source = "Local", RemoteSourceUrl = "http://example.com/mod.zip" },
            ],
        };
        var editor = new ModsDialog(new Window(), config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { });
        var sourceButtons = Descendants(editor).OfType<Button>()
            .Where(button => AutomationProperties.GetName(button)
                == PalServerLauncher.Localization.Strings.Mods_RemoteSourceButton)
            .ToArray();
        var updateButtons = Descendants(editor).OfType<Button>()
            .Where(button => AutomationProperties.GetName(button)
                == PalServerLauncher.Localization.Strings.Mods_RemoteUpdateButton)
            .ToArray();

        Assert.Equal(3, sourceButtons.Length);
        Assert.Equal(1, sourceButtons.Count(button => Equals(button.Content, "\uE71B")));
        Assert.Equal(2, sourceButtons.Count(button => Equals(button.Content, "\uE897")));
        Assert.All(sourceButtons, button =>
            Assert.Equal(PalServerLauncher.Localization.Strings.Mods_RemoteSourceTip, button.ToolTip));
        Assert.Equal(3, updateButtons.Length);
        Assert.All(updateButtons, button =>
        {
            Assert.Equal("\uE72C", button.Content);
            Assert.Equal(PalServerLauncher.Localization.Strings.Mods_RemoteUpdateTip, button.ToolTip);
        });
    }

    private static void AssertUnavailableUpdatesAreNamed(Logger logger)
    {
        var handler = new NexusRemoteCheckHandler(HttpStatusCode.OK, "[]");
        using var http = new HttpClient(handler);
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            NexusApiKey = "test-key",
            Mods =
            [
                new ModEntry { ModName = "LooseOnly", FolderName = "LooseOnly", Source = "LoosePak" },
                new ModEntry { ModName = "UnlinkedNexus", FolderName = "UnlinkedNexus", Source = "Nexus", ExternalId = "0" },
                new ModEntry { ModName = "DirectMod", FolderName = "DirectMod", Source = "Local", RemoteSourceUrl = "https://example.com/mod.zip" },
            ],
        };
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
        };
        owner.Content = editor;
        owner.Show();
        try
        {
            string? message = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<ChoiceDialog>().Single();
                message = Descendants(dialog).OfType<TextBlock>().First().Text;
                dialog.Close();
            }));
            Descendants(editor).OfType<Button>().Single(button => Equals(button.Content, "Check remote updates"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(message);
            Assert.Contains("LooseOnly", message);
            Assert.Contains("UnlinkedNexus", message);
            Assert.Contains("DirectMod", message);
            Assert.Contains(PalServerLauncher.Localization.Strings.Mods_RemoteDirectManual, message);
            Assert.Contains("no remote source available", message);
            Assert.DoesNotContain("API key required", message);
            Assert.Contains("No mods could be checked", message);
            Assert.Empty(handler.RequestedPaths);
        }
        finally { owner.Close(); }
    }

    private static void AssertNexusRemoteUpdateFeedIsUsed(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-feed-{Guid.NewGuid():N}");
        var now = DateTimeOffset.UtcNow;
        var checkedAt = now.AddMinutes(-5).ToUnixTimeSeconds();
        var feedUpdateAt = now.AddMinutes(1).ToUnixTimeSeconds();
        var feedJson = $"[{{\"mod_id\":124,\"latest_file_update\":{feedUpdateAt}}}]";
        var handler = new NexusRemoteCheckHandler(HttpStatusCode.OK, feedJson, new Dictionary<long, string>
        {
            [124] = $$"""{"files":[{"file_id":22,"name":"Main.zip","version":"2.0","is_primary":true,"uploaded_timestamp":{{feedUpdateAt}},"category_name":"MAIN"}]}""",
            [125] = """{"files":[{"file_id":30,"name":"Main.zip","version":"1.0","is_primary":true,"uploaded_timestamp":1700000000,"category_name":"MAIN"}]}""",
        });
        using var http = new HttpClient(handler);
        var config = new LauncherConfig
        {
            ServerRoot = root,
            NexusApiKey = "test-key",
            Mods =
            [
                NexusRemoteEntry("UnchangedMod", 123, 123, checkedAt, 11, "1.0"),
                NexusRemoteEntry("ChangedMod", 124, 124, checkedAt, 11, "1.0"),
                NexusRemoteEntry("InitialMod", 125, 0, 0, 30, "1.0"),
            ],
        };
        var saved = false;

        try
        {
            var message = RunNexusRemoteUpdateCheck(config, logger, http, () => saved = true);

            Assert.Equal(1, handler.FeedRequestCount);
            Assert.Equal(new long[] { 124, 125 }, handler.FileRequests);
            Assert.Contains("ChangedMod", message);
            Assert.DoesNotContain("UnchangedMod (Nexus", message);
            Assert.True(saved);
            Assert.Equal(123, config.Mods[0].NexusUpdateCheckedModId);
            Assert.Equal(checkedAt, config.Mods[0].NexusUpdateCheckedAt);
            Assert.Equal(124, config.Mods[1].NexusUpdateCheckedModId);
            Assert.Equal(0, config.Mods[1].NexusUpdateCheckedAt);
            Assert.Equal(125, config.Mods[2].NexusUpdateCheckedModId);
            Assert.True(config.Mods[2].NexusUpdateCheckedAt > 0);

            var repeated = RunNexusRemoteUpdateCheck(config, logger, http, () => saved = true);
            Assert.Contains("ChangedMod", repeated);
            Assert.Equal(new long[] { 124, 125, 124 }, handler.FileRequests);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertNexusRemoteUpdateFeedFallback(Logger logger, HttpStatusCode feedStatus, string feedJson)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-feed-fallback-{Guid.NewGuid():N}");
        var checkedAt = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
        var handler = new NexusRemoteCheckHandler(feedStatus, feedJson, new Dictionary<long, string>
        {
            [126] = """{"files":[{"file_id":31,"name":"Main.zip","version":"1.0","is_primary":true,"uploaded_timestamp":1700000000,"category_name":"MAIN"}]}""",
        });
        using var http = new HttpClient(handler);
        var config = new LauncherConfig
        {
            ServerRoot = root,
            NexusApiKey = "test-key",
            Mods = [NexusRemoteEntry("FallbackMod", 126, 126, checkedAt, 31, "1.0")],
        };

        try
        {
            var message = RunNexusRemoteUpdateCheck(config, logger, http);

            Assert.Equal(1, handler.FeedRequestCount);
            Assert.Equal(new long[] { 126 }, handler.FileRequests);
            Assert.Contains("Nexus update feed", message);
            Assert.True(config.Mods[0].NexusUpdateCheckedAt > checkedAt);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertNexusRemoteUpdateFeedCachesThirtyMods(Logger logger)
    {
        var root = Path.Combine(Path.GetTempPath(), $"pal-nexus-feed-many-{Guid.NewGuid():N}");
        var configPath = Path.Combine(root, "launcher.json");
        var entries = Enumerable.Range(1, 30)
            .Select(id => NexusRemoteEntry($"Mod{id}", id, 0, 0, id, "1.0"))
            .ToList();
        var responses = Enumerable.Range(1, 30).ToDictionary(
            id => (long)id,
            id => $$"""{"files":[{"file_id":{{id}},"name":"Main.zip","version":"1.0","is_primary":true,"uploaded_timestamp":1700000000,"category_name":"MAIN"}]}""");
        var handler = new NexusRemoteCheckHandler(HttpStatusCode.OK, "[]", responses);
        using var http = new HttpClient(handler);
        var config = new LauncherConfig { ServerRoot = root, NexusApiKey = "test-key", Mods = entries };

        try
        {
            RunNexusRemoteUpdateCheck(config, logger, http, () => config.SaveOrThrow(configPath));
            Assert.Equal(30, handler.FileRequests.Count);
            Assert.Equal(1, handler.FeedRequestCount);
            var reloaded = LauncherConfig.Load(configPath);
            Assert.Equal(30, reloaded.Mods.Count);
            RunNexusRemoteUpdateCheck(reloaded, logger, http, () => reloaded.SaveOrThrow(configPath));
            Assert.Equal(30, handler.FileRequests.Count);
            Assert.Equal(2, handler.FeedRequestCount);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static string RunNexusRemoteUpdateCheck(
        LauncherConfig config, Logger logger, HttpClient http, Action? save = null)
    {
        var owner = new Window { ShowInTaskbar = false };
        var editor = new ModsDialog(owner, config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => { })
        {
            NexusClientFactory = key => new NexusModsClient(key, http, http),
            SaveRemoteUpdate = save ?? (() => { }),
        };
        owner.Content = editor;
        owner.Show();

        try
        {
            string? message = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = Application.Current.Windows.OfType<ChoiceDialog>().Single();
                message = Descendants(dialog).OfType<TextBlock>().First().Text;
                dialog.Close();
            }));
            Descendants(editor).OfType<Button>()
                .Single(button => Equals(button.Content, "Check remote updates"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(message);
            return message!;
        }
        finally { owner.Close(); }
    }

    private static ModEntry NexusRemoteEntry(
        string name, long modId, long checkedModId, long checkedAt, long fileId, string version) => new()
    {
        ModName = name,
        FolderName = name,
        Source = "Nexus",
        ExternalId = modId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        RemoteSourceUrl = $"https://www.nexusmods.com/palworld/mods/{modId}",
        NexusFileId = fileId,
        NexusVersion = version,
        NexusUpdateCheckedModId = checkedModId,
        NexusUpdateCheckedAt = checkedAt,
        NexusUpdateCheckedFileId = fileId,
        NexusUpdateCheckedVersion = version,
    };

    private sealed class NexusRemoteCheckHandler(
        HttpStatusCode feedStatus,
        string feedJson,
        IReadOnlyDictionary<long, string>? fileResponses = null) : HttpMessageHandler
    {
        public readonly List<string> RequestedPaths = new();
        public readonly List<long> FileRequests = new();
        public int FeedRequestCount => RequestedPaths.Count(path => path.EndsWith("/mods/updated.json", StringComparison.Ordinal));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            RequestedPaths.Add(path);
            if (path.EndsWith("/mods/updated.json", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(feedStatus) { Content = new StringContent(feedJson) });
            if (path.EndsWith("/files.json", StringComparison.Ordinal))
            {
                var modId = long.Parse(path.Split('/')[^2], System.Globalization.CultureInfo.InvariantCulture);
                FileRequests.Add(modId);
                var json = fileResponses is not null && fileResponses.TryGetValue(modId, out var response)
                    ? response
                    : """{"files":[]}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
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
}
