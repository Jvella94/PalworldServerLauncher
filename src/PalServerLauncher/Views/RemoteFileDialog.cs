using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Localization;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

public sealed class RemoteFileDialog : Window
{
    private readonly ListBox? _files;
    private readonly List<CheckBox> _fileChecks = new();
    private IReadOnlyList<int>? _selection;

    internal RemoteFileDialog(IReadOnlyList<string> files, bool multiple = false)
    {
        Title = Strings.Mods_RemoteSelectTitle;
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        MinWidth = 480;
        var root = new StackPanel { Margin = Metrics.DialogPadding };
        root.Children.Add(new TextBlock
        {
            Text = multiple ? Strings.Mods_NexusSelectMultiplePrompt : Strings.Mods_RemoteSelectPrompt, Foreground = Theme.Text,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        if (multiple)
        {
            var choices = new StackPanel();
            for (var i = 0; i < files.Count; i++)
            {
                var check = Check(files[i], i == 0, new Thickness(4, 4, 4, 4));
                _fileChecks.Add(check);
                choices.Children.Add(check);
            }
            root.Children.Add(new ScrollViewer
            {
                Content = choices, MinWidth = 440, MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            });
        }
        else
        {
            _files = new ListBox { MinHeight = 100, MaxHeight = 320, MinWidth = 440 };
            foreach (var file in files)
                _files.Items.Add(file);
            _files.SelectedIndex = 0;
            root.Children.Add(_files);
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        buttons.Children.Add(MakeButton(Strings.Mods_RemoteDownload, () =>
        {
            var selected = GetSelectedIndices();
            if (selected.Count == 0)
                return;
            _selection = selected;
            Close();
        }));
        buttons.Children.Add(MakeButton(Strings.Common_Cancel, Close));
        root.Children.Add(buttons);
        Content = root;
    }

    public static int? Show(Window owner, IReadOnlyList<string> files)
    {
        var dialog = new RemoteFileDialog(files) { Owner = owner };
        dialog.ShowDialog();
        return dialog._selection is { Count: > 0 } selection ? selection[0] : null;
    }

    public static IReadOnlyList<int>? ShowMultiple(Window owner, IReadOnlyList<string> files)
    {
        var dialog = new RemoteFileDialog(files, multiple: true) { Owner = owner };
        dialog.ShowDialog();
        return dialog._selection;
    }

    internal IReadOnlyList<int> GetSelectedIndices() => _files is not null
        ? _files.SelectedIndex < 0 ? [] : [_files.SelectedIndex]
        : _fileChecks.Select((check, index) => (check, index))
            .Where(item => item.check.IsChecked == true).Select(item => item.index).ToArray();
}
