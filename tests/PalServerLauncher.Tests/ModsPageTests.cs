using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

namespace PalServerLauncher.Tests;

internal static class ModsPageTestAssertions
{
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
        var cancelled = false;
        var editor = new ModsDialog(new Window(), config, logger, new ModService(config.ServerRoot, logger),
            (_, _) => Task.FromResult(false), _ => Task.FromResult(false),
            () => Task.CompletedTask, () => { }, () => cancelled = true);

        var tabs = Descendants(editor).OfType<TabItem>().Select(tab => tab.Header?.ToString()).ToArray();
        Assert.Contains("Steam Workshop", tabs);
        Assert.Contains("Nexus / ZIP", tabs);
        var workshop = Descendants(editor).OfType<TabItem>()
            .Single(tab => Equals(tab.Header, "Steam Workshop"));
        var workshopButtons = Descendants((DependencyObject)workshop.Content).OfType<Button>().ToList();
        Assert.Contains(workshopButtons, button => Equals(button.Content, "Update all"));
        Assert.Contains(workshopButtons, button => Equals(button.Content, "Rollback"));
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
        Assert.False(editor.HasUnsavedChanges);

        var enable = Descendants(editor).OfType<CheckBox>()
            .Single(box => Equals(box.Content, PalServerLauncher.Localization.Strings.Mods_EnableMods));
        enable.IsChecked = !config.ModsEnabled;
        Assert.True(editor.HasUnsavedChanges);
        Assert.NotEqual(enable.IsChecked, config.ModsEnabled);
        enable.IsChecked = config.ModsEnabled;
        Assert.False(editor.HasUnsavedChanges);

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
            Assert.InRange(library.ActualWidth, Math.Max(700, libraryViewer.ViewportWidth) - 0.1,
                Math.Max(700, libraryViewer.ViewportWidth) + 0.1);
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
        AssertRemoteFileSelectionAndCancellation();
        AssertNexusUpdateUsesSelectedFile(logger, cancel: false);
        AssertNexusUpdateUsesSelectedFile(logger, cancel: true);
        AssertNexusUpdateUsesSelectedFile(logger, cancel: false, mismatch: true);
        AssertFrameworkNexusErrorsAreShown(logger);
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
                Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "mod.pak")));
            }
            else
            {
                Assert.True(success, $"Prompts: {string.Join(" | ", prompts)}; saved: {saved}; paths: {string.Join(", ", handler.Paths)}");
                Assert.True(saved);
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
            Descendants(editor).OfType<Button>().Single(button =>
                AutomationProperties.GetName(button) == PalServerLauncher.Localization.Strings.Mods_RemoteSourceButton)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
        var config = new LauncherConfig
        {
            ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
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
            () => Task.CompletedTask, () => { }, () => { });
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
        }
        finally { owner.Close(); }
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
