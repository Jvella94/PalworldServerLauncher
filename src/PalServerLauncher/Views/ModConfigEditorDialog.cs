using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Core;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

/// <summary>Edit a mod's supported text configuration file while preserving its encoding and comments.</summary>
public sealed class ModConfigEditorDialog : Window
{
    private readonly ModConfigService _service;
    private readonly ComboBox _filePicker;
    private readonly TextBox _editor;
    private readonly TextBlock _status;
    private readonly IReadOnlyList<string> _files;
    private bool _dirty;

    private ModConfigEditorDialog(ModConfigService service, IReadOnlyList<string> files)
    {
        _service = service;
        _files = files;
        Title = "Edit Mod Config";
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 980;
        Height = 760;
        MinWidth = 760;
        MinHeight = 620;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;

        var grid = new Grid { Margin = new Thickness(18) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = Header("Mod config file");
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var description = new TextBlock
        {
            Text = "Supported common formats: Lua, TOML, INI, CFG, JSON/JSONC, YAML, XML, properties, and key/value text.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetRow(description, 1);
        grid.Children.Add(description);

        _filePicker = new ComboBox { Margin = new Thickness(0, 8, 0, 8) };
        foreach (var file in files)
            _filePicker.Items.Add(Path.GetFileName(file));
        _filePicker.SelectedIndex = 0;
        _filePicker.SelectionChanged += (_, _) => LoadSelectedFile();
        Grid.SetRow(_filePicker, 2);
        grid.Children.Add(_filePicker);

        _status = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
        };

        _editor = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
        };
        _editor.TextChanged += (_, _) =>
        {
            _dirty = true;
            _status.Text = "Unsaved changes.";
        };
        Grid.SetRow(_editor, 3);
        grid.Children.Add(_editor);

        Grid.SetRow(_status, 4);
        grid.Children.Add(_status);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        buttons.Children.Add(MakeButton("Open folder", OpenSelectedFolder));
        buttons.Children.Add(MakeButton("Save", SaveSelectedFile));
        buttons.Children.Add(MakeButton("Close", Close));
        Grid.SetRow(buttons, 5);
        grid.Children.Add(buttons);
        Content = grid;

        LoadSelectedFile();
    }

    public static bool Show(Window? owner, ModConfigService service, IReadOnlyList<string> files)
    {
        if (files.Count == 0)
            return false;
        var dialog = new ModConfigEditorDialog(service, files) { Owner = owner };
        dialog.ShowDialog();
        return dialog._dirty;
    }

    private void LoadSelectedFile()
    {
        if (_filePicker is null || _filePicker.SelectedIndex < 0)
            return;
        var path = _files[_filePicker.SelectedIndex];
        if (!ModConfigService.TryRead(path, out var text, out _, out _, out var error))
        {
            _status.Text = $"Could not read file: {error}";
            return;
        }
        _editor.Text = text;
        _dirty = false;
        _status.Text = path;
    }

    private void SaveSelectedFile()
    {
        if (_filePicker.SelectedIndex < 0)
            return;
        var path = _files[_filePicker.SelectedIndex];
        if (!_service.Save(path, _editor.Text, out var error))
        {
            ChoiceDialog.Show(this, "Save failed", $"Could not save the mod config:\n\n{error}", "OK");
            return;
        }
        _dirty = true;
        _status.Text = $"Saved {path} (a timestamped backup was created).";
    }

    private void OpenSelectedFolder()
    {
        if (_filePicker.SelectedIndex < 0)
            return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{_files[_filePicker.SelectedIndex]}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ChoiceDialog.Show(this, "Could not open folder", ex.Message, "OK");
        }
    }
}
