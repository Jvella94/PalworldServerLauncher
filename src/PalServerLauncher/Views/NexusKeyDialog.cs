using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Localization;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

internal sealed class NexusKeyDialog : Window
{
    private readonly TextBox _key;
    private bool _accepted;

    private NexusKeyDialog(string value)
    {
        Title = Strings.Mods_NexusKeyTitle;
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        MinWidth = 480;

        var root = new StackPanel { Margin = Metrics.DialogPadding };
        root.Children.Add(new TextBlock
        {
            Text = Strings.Mods_NexusKeyPrompt, Foreground = Theme.Text,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 10),
        });
        _key = Field(value);
        root.Children.Add(_key);
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(MakeButton(Strings.Mods_NexusAccountSettings,
            () => OpenUrl("https://www.nexusmods.com/users/myaccount?tab=api")));
        buttons.Children.Add(MakeButton(Strings.Common_Save, () => { _accepted = true; Close(); }));
        buttons.Children.Add(MakeButton(Strings.Common_Cancel, Close));
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => _key.Focus();
    }

    public static string? Show(Window owner, string value)
    {
        var dialog = new NexusKeyDialog(value) { Owner = owner };
        dialog.ShowDialog();
        return dialog._accepted ? dialog._key.Text.Trim() : null;
    }
}
