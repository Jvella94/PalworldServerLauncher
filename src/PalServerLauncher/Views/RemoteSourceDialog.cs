using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Core;
using PalServerLauncher.Localization;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

public sealed class RemoteSourceDialog : Window
{
    private readonly TextBox _source;
    private readonly TextBlock _error;
    private bool _accepted;

    private RemoteSourceDialog(string value)
    {
        Title = Strings.Mods_RemoteSourceTitle;
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        MinWidth = 480;
        var root = new StackPanel { Margin = Metrics.DialogPadding };
        root.Children.Add(new TextBlock
        {
            Text = Strings.Mods_RemoteSourcePrompt, Foreground = Theme.Text,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 10),
        });
        _source = Field(value);
        root.Children.Add(_source);
        _error = new TextBlock
        {
            Foreground = Theme.Error, TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520, Margin = new Thickness(0, 6, 0, 6),
        };
        root.Children.Add(_error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(MakeButton(Strings.Common_Save, Accept));
        buttons.Children.Add(MakeButton(Strings.Common_Cancel, Close));
        root.Children.Add(buttons);
        Content = root;
    }

    private void Accept()
    {
        var value = _source.Text.Trim();
        if (value.Length > 0 && !RemoteModSource.TryParse(value, out _))
        {
            _error.Text = Strings.Mods_RemoteSourceInvalid;
            return;
        }
        _accepted = true;
        Close();
    }

    public static string? Show(Window owner, string value)
    {
        var dialog = new RemoteSourceDialog(value) { Owner = owner };
        dialog.ShowDialog();
        return dialog._accepted ? dialog._source.Text.Trim() : null;
    }
}
