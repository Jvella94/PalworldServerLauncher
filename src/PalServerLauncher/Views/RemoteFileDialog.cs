using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Localization;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

public sealed class RemoteFileDialog : Window
{
    private readonly ListBox _files;
    private int? _selection;

    private RemoteFileDialog(IReadOnlyList<string> files)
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
            Text = Strings.Mods_RemoteSelectPrompt, Foreground = Theme.Text,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        _files = new ListBox { MinHeight = 100, MaxHeight = 320, MinWidth = 440, SelectedIndex = 0 };
        foreach (var file in files)
            _files.Items.Add(file);
        _files.SelectedIndex = 0;
        root.Children.Add(_files);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        buttons.Children.Add(MakeButton(Strings.Mods_RemoteDownload, () =>
        {
            if (_files.SelectedIndex < 0)
                return;
            _selection = _files.SelectedIndex;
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
        return dialog._selection;
    }
}
