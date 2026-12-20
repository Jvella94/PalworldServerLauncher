using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PalServerLauncher;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using PalServerLauncher.Views;

namespace PalServerLauncher.Tests;

public class ModsPageTests
{
    [Fact]
    public void Embedded_editor_exposes_workshop_and_keeps_changes_unsaved_until_cancelled()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();
                var config = new LauncherConfig
                {
                    ServerRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
                    Mods =
                    [
                        new ModEntry { WorkshopId = "1", ModName = "First" },
                        new ModEntry { WorkshopId = "2", ModName = "Second", LoadOrder = 1 },
                    ],
                };
                var logger = new Logger(verbose: false);
                var cancelled = false;
                var editor = new ModsDialog(new Window(), config, logger, new ModService(config.ServerRoot, logger),
                    (_, _) => Task.FromResult(false), _ => Task.FromResult(false), _ => { },
                    () => Task.CompletedTask, () => { }, () => cancelled = true);

                var tabs = Descendants(editor).OfType<TabItem>().Select(tab => tab.Header?.ToString()).ToArray();
                Assert.Contains("Steam Workshop", tabs);
                Assert.Contains("Nexus / ZIP", tabs);
                Assert.False(editor.HasUnsavedChanges);

                var enable = Descendants(editor).OfType<CheckBox>()
                    .Single(box => Equals(box.Content, PalServerLauncher.Localization.Strings.Mods_EnableMods));
                enable.IsChecked = !config.ModsEnabled;
                Assert.True(editor.HasUnsavedChanges);
                Assert.NotEqual(enable.IsChecked, config.ModsEnabled);
                enable.IsChecked = config.ModsEnabled;
                Assert.False(editor.HasUnsavedChanges);

                var force = Descendants(editor).OfType<CheckBox>()
                    .First(box => Equals(box.ToolTip, PalServerLauncher.Localization.Strings.Mods_ForceHeaderTip));
                force.IsChecked = true;
                Assert.True(editor.HasUnsavedChanges);
                force.IsChecked = false;
                Assert.False(editor.HasUnsavedChanges);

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
