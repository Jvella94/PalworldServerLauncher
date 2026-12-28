using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PalServerLauncher.Localization;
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
    private readonly TextBox _findBox;
    private readonly CheckBox _matchCase;
    private readonly TextBlock _findStatus;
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

        _findBox = Field(string.Empty);
        _findBox.MinWidth = 260;
        _findBox.VerticalContentAlignment = VerticalAlignment.Center;
        _findBox.TextChanged += (_, _) => FindFromSelectionStart();
        _findBox.KeyDown += OnFindBoxKeyDown;
        _matchCase = Check(Strings.ModConfig_Find_MatchCase, false, new Thickness(12, 0, 0, 0));
        _matchCase.Click += (_, _) => FindFromSelectionStart();
        _findStatus = new TextBlock { Foreground = Muted, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var findBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        findBar.Children.Add(new TextBlock { Text = Strings.ModConfig_Find_Label, Foreground = Fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        findBar.Children.Add(_findBox);
        findBar.Children.Add(MakeButton(Strings.ModConfig_Find_Previous, () => FindStep(forward: false)));
        findBar.Children.Add(MakeButton(Strings.ModConfig_Find_Next, () => FindStep(forward: true)));
        findBar.Children.Add(_matchCase);
        findBar.Children.Add(_findStatus);
        Grid.SetRow(findBar, 3);
        grid.Children.Add(findBar);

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
            IsInactiveSelectionHighlightEnabled = true,
        };
        _editor.TextChanged += (_, _) =>
        {
            _dirty = true;
            _status.Text = "Unsaved changes.";
        };
        Grid.SetRow(_editor, 4);
        grid.Children.Add(_editor);

        Grid.SetRow(_status, 5);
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
        Grid.SetRow(buttons, 6);
        grid.Children.Add(buttons);
        Content = grid;
        PreviewKeyDown += OnWindowKeyDown;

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

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_editor.SelectionLength > 0 && !_editor.SelectedText.Contains('\n'))
                _findBox.Text = _editor.SelectedText;
            _findBox.Focus();
            _findBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.F3)
        {
            FindStep(forward: Keyboard.Modifiers != ModifierKeys.Shift);
            e.Handled = true;
        }
    }

    private void OnFindBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            FindStep(forward: Keyboard.Modifiers != ModifierKeys.Shift);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _editor.Focus();
            e.Handled = true;
        }
    }

    // Typing in the find box re-searches from the current match so the selection grows with the query.
    private void FindFromSelectionStart() => SelectMatch(TextFinder.Find(
        _editor.Text, _findBox.Text, _editor.SelectionStart, forward: true, _matchCase.IsChecked == true));

    private void FindStep(bool forward)
    {
        // Step past the current match going forward; going backward, matches must start before it.
        var caret = forward ? _editor.SelectionStart + _editor.SelectionLength : _editor.SelectionStart;
        SelectMatch(TextFinder.Find(_editor.Text, _findBox.Text, caret, forward, _matchCase.IsChecked == true));
    }

    private void SelectMatch(int index)
    {
        var query = _findBox.Text;
        if (string.IsNullOrEmpty(query))
        {
            _findStatus.Text = string.Empty;
            return;
        }
        if (index < 0)
        {
            _findStatus.Text = Strings.ModConfig_Find_NoMatches;
            return;
        }
        _editor.Select(index, query.Length);
        var line = _editor.GetLineIndexFromCharacterIndex(index);
        if (line >= 0)
            _editor.ScrollToLine(line);
        var (position, total) = TextFinder.Count(_editor.Text, query, index, _matchCase.IsChecked == true);
        _findStatus.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.ModConfig_Find_MatchCount, position, total);
    }}
