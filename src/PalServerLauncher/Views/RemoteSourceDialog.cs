using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PalServerLauncher.Core;
using PalServerLauncher.Localization;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

public sealed record RemoteSourceSettings(string Url, string TagPrefix, string AssetFilter);

public sealed class RemoteSourceDialog : Window
{
    private readonly TextBox _source;
    private readonly TextBox _tagPrefix;
    private readonly TextBox _assetFilter;
    private readonly TextBlock _error;
    private bool _accepted;

    private RemoteSourceDialog(string value, string tagPrefix, string assetFilter)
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
        AutomationProperties.SetName(_source, Strings.Mods_RemoteSourceTitle);
        root.Children.Add(_source);
        root.Children.Add(new TextBlock
        {
            Text = Strings.Mods_RemoteGitHubFilterHint, Foreground = Theme.TextMuted,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 12, 0, 6),
        });
        _tagPrefix = AddLabeledField(root, Strings.Mods_RemoteTagPrefixLabel, tagPrefix);
        _assetFilter = AddLabeledField(root, Strings.Mods_RemoteAssetFilterLabel, assetFilter);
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
        }        if (_tagPrefix.Text.Trim().Length == 0
            && RemoteModSource.TryParse(value, out var source) && source.Kind == RemoteModSourceKind.GitHub)
            _tagPrefix.Text = RemoteModSource.InferGitHubTagPrefix(source.Url);
        _accepted = true;
        Close();
    }

    private static TextBox AddLabeledField(Panel root, string label, string value)
    {
        root.Children.Add(new TextBlock { Text = label, Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 2) });
        var field = Field(value);
        AutomationProperties.SetName(field, label);
        root.Children.Add(field);
        return field;
    }

    public static RemoteSourceSettings? Show(Window owner, string value, string tagPrefix = "", string assetFilter = "")
    {
        var dialog = new RemoteSourceDialog(value, tagPrefix, assetFilter) { Owner = owner };
        dialog.ShowDialog();
        return dialog._accepted
            ? new RemoteSourceSettings(dialog._source.Text.Trim(), dialog._tagPrefix.Text.Trim(), dialog._assetFilter.Text.Trim())
            : null;
    }
}
