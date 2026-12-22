using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using PalServerLauncher.Localization;
using PalServerLauncher.Logging;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

internal sealed record ModLogSnapshot(
    IReadOnlyList<string> Sources,
    IReadOnlyList<ModLogLine> Lines,
    IReadOnlyList<FrameworkLogReadResult> Errors);

internal sealed class ModLogViewer : Window
{
    private readonly Func<Task<ModLogSnapshot>> _load;
    private readonly Logger _logger;
    private readonly string _emptyMessage;
    private readonly string _failureMessage;
    private readonly ComboBox _source = new() { Tag = "source", Width = 210 };
    private readonly ComboBox _level = new() { Tag = "level", Width = 130 };
    private readonly TextBox _search = new() { Tag = "search", MinWidth = 170, ToolTip = Strings.ModLog_Search };
    private readonly RichTextBox _output;
    private readonly Button _refresh;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private ModLogSnapshot _snapshot;

    internal ModLogViewer(Window owner, string title, string description, string emptyMessage,
        string failureMessage, ModLogSnapshot initial, Func<Task<ModLogSnapshot>> load, Logger logger)
    {
        Owner = owner;
        Title = title;
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 1000;
        Height = 680;
        MinWidth = 640;
        MinHeight = 350;
        ShowInTaskbar = false;
        _load = load;
        _logger = logger;
        _emptyMessage = emptyMessage;
        _failureMessage = failureMessage;
        _snapshot = initial;

        var root = new DockPanel { Margin = Metrics.DialogPadding };
        var top = new StackPanel();
        top.Children.Add(new TextBlock
        {
            Text = description, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _source.Margin = new Thickness(0, 0, 8, 6);
        _level.Margin = new Thickness(0, 0, 8, 6);
        filters.Children.Add(_source);
        filters.Children.Add(_level);
        var searchPanel = new DockPanel { Width = 310, Margin = new Thickness(0, 0, 0, 6) };
        var searchLabel = new TextBlock
        {
            Text = Strings.ModLog_Search, Foreground = Theme.Text,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        DockPanel.SetDock(searchLabel, Dock.Left);
        searchPanel.Children.Add(searchLabel);
        searchPanel.Children.Add(_search);
        filters.Children.Add(searchPanel);
        top.Children.Add(filters);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0) };
        _refresh = MakeButton(Strings.ServerCmd_Refresh, () => _ = RefreshAsync());
        buttons.Children.Add(_refresh);
        buttons.Children.Add(MakeButton(Strings.ServerCmd_Close, Close));
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        _output = new RichTextBox
        {
            IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Theme.Sunken, Foreground = Theme.LogText,
            BorderBrush = Theme.FieldBorder, BorderThickness = new Thickness(1),
            FontFamily = new FontFamily("Consolas"), FontSize = Metrics.FontCaption,
        };
        root.Children.Add(_output);
        Content = root;

        _level.Items.Add(Strings.ModLog_AllLevels);
        _level.Items.Add(Strings.ModLog_Error);
        _level.Items.Add(Strings.ModLog_Warning);
        _level.Items.Add(Strings.ModLog_Info);
        _level.Items.Add(Strings.ModLog_Other);
        _level.SelectedIndex = 0;
        PopulateSources();
        _source.SelectionChanged += (_, _) =>
        {
            _source.ToolTip = SelectedSource() ?? Strings.ModLog_AllSources;
            Render();
        };
        _level.SelectionChanged += (_, _) => Render();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Render(); };
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        Closed += (_, _) => _searchTimer.Stop();
        Render();
    }

    private void PopulateSources()
    {
        var selected = SelectedSource();
        _source.Items.Clear();
        _source.Items.Add(Strings.ModLog_AllSources);
        foreach (var source in _snapshot.Sources)
            _source.Items.Add(new ComboBoxItem { Content = source, ToolTip = source });
        var previous = _source.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Content as string, selected, StringComparison.OrdinalIgnoreCase));
        _source.SelectedItem = previous ?? _source.Items[0];
        _source.ToolTip = SelectedSource() ?? Strings.ModLog_AllSources;
    }

    private string? SelectedSource() => (_source.SelectedItem as ComboBoxItem)?.Content as string;

    private async Task RefreshAsync()
    {
        _refresh.IsEnabled = false;
        try
        {
            _snapshot = await _load();
            PopulateSources();
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error(_failureMessage, ex);
            ChoiceDialog.Show(this, _failureMessage, ex.Message, Strings.Common_OK);
        }
        finally
        {
            _refresh.IsEnabled = true;
        }
    }

    private void Render()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        var buffer = new StringBuilder();
        Brush? bufferedBrush = null;
        void Flush()
        {
            if (buffer.Length == 0)
                return;
            paragraph.Inlines.Add(new Run(buffer.ToString()) { Foreground = bufferedBrush });
            buffer.Clear();
        }
        void AddLine(string text, Brush brush)
        {
            if (bufferedBrush != brush)
            {
                Flush();
                bufferedBrush = brush;
            }
            buffer.AppendLine(text);
        }
        foreach (var error in _snapshot.Errors)
            AddLine($"--- {error.Path} ---{Environment.NewLine}{_failureMessage} {error.Content}", Theme.Error);

        var selectedSource = SelectedSource();
        ModLogLevel? selectedLevel = _level.SelectedIndex switch
        {
            1 => ModLogLevel.Error,
            2 => ModLogLevel.Warning,
            3 => ModLogLevel.Info,
            4 => ModLogLevel.Other,
            _ => null,
        };
        string? lastSource = null;
        var visibleLines = 0;
        var renderedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in _snapshot.Lines)
        {
            if (selectedSource is not null && !string.Equals(selectedSource, line.Path, StringComparison.OrdinalIgnoreCase))
                continue;
            var level = ModLogSearch.Classify(line.Text);
            if (selectedLevel is not null && selectedLevel != level)
                continue;
            if (!line.Text.Contains(_search.Text, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(lastSource, line.Path, StringComparison.OrdinalIgnoreCase))
            {
                AddLine($"--- {line.Path} ---", Theme.TextMuted);
                lastSource = line.Path;
                renderedSources.Add(line.Path);
            }
            AddLine(line.Text, level switch
            {
                ModLogLevel.Error => Theme.Error,
                ModLogLevel.Warning => Theme.Warning,
                ModLogLevel.Info => Theme.LogText,
                _ => Theme.LogDim,
            });
            visibleLines++;
        }
        if (_snapshot.Sources.Count == 0 && _snapshot.Errors.Count == 0)
            AddLine(_emptyMessage, Theme.TextMuted);
        else if (visibleLines == 0 && (_source.SelectedIndex > 0 || _level.SelectedIndex > 0 || _search.Text.Length > 0))
            AddLine(Strings.ModLog_NoMatches, Theme.TextMuted);
        else if (_source.SelectedIndex == 0 && _level.SelectedIndex == 0 && _search.Text.Length == 0)
            foreach (var source in _snapshot.Sources.Where(source => !renderedSources.Contains(source)))
                AddLine($"--- {source} ---", Theme.TextMuted);
        Flush();
        _output.Document = new FlowDocument(paragraph) { PagePadding = new Thickness(6) };
    }
}
