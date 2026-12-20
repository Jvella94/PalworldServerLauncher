using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Logging;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

/// <summary>Browse, preview, and restore launcher-created world backups.</summary>
public sealed class BackupRestoreDialog : Window
{
    private readonly BackupService _backupService;
    private readonly Logger _logger;
    private readonly bool _serverRunning;
    private readonly ListBox _list = new();
    private readonly TextBlock _preview;
    private readonly Button _restoreButton;
    private readonly List<BackupService.BackupInfo> _backups;

    private BackupRestoreDialog(LauncherConfig config, Logger logger, bool serverRunning)
    {
        _backupService = new BackupService(config, logger);
        _logger = logger;
        _serverRunning = serverRunning;
        _backups = _backupService.ListBackups().ToList();

        Title = "Restore Backup";
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 760;
        Height = 500;
        ShowInTaskbar = false;

        var root = new Grid { Margin = Metrics.DialogPadding };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

        var left = new StackPanel();
        left.Children.Add(Header("Available backups"));
        _list.BorderBrush = FieldBorder;
        _list.Background = FieldBg;
        _list.Foreground = Fg;
        _list.Height = 340;
        _list.SelectionChanged += (_, _) => RefreshPreview();
        foreach (var backup in _backups)
            _list.Items.Add(backup);
        _list.DisplayMemberPath = "FileName";
        left.Children.Add(_list);
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        var right = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        right.Children.Add(Header("Preview"));
        _preview = new TextBlock
        {
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 180,
        };
        right.Children.Add(_preview);

        var actions = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 12, 0, 0) };
        _restoreButton = ButtonWithTooltip(MakeButton("Restore selected", () => _ = RestoreSelectedAsync()),
            "Replace the stopped server's save and restore config with the selected backup.");
        _restoreButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        actions.Children.Add(_restoreButton);
        var open = ButtonWithTooltip(MakeButton("Open backup folder", OpenBackupFolder),
            "Open the configured backup folder in Explorer.");
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        actions.Children.Add(open);
        right.Children.Add(actions);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        if (_backups.Count > 0)
            _list.SelectedIndex = 0;
        RefreshPreview();
        Content = root;
    }

    public static void Show(Window? owner, LauncherConfig config, Logger logger, bool serverRunning)
    {
        var dialog = new BackupRestoreDialog(config, logger, serverRunning) { Owner = owner };
        dialog.ShowDialog();
    }

    private void RefreshPreview()
    {
        if (_list.SelectedItem is not BackupService.BackupInfo backup)
        {
            _preview.Text = "No backup selected.";
            _restoreButton.IsEnabled = false;
            return;
        }
        _restoreButton.IsEnabled = !_serverRunning;
        var size = backup.SizeBytes < 1024 * 1024
            ? $"{backup.SizeBytes / 1024d:F0} KB"
            : $"{backup.SizeBytes / 1024d / 1024d:F1} MB";
        _preview.Text =
            $"{backup.FileName}\n\n" +
            $"Created: {backup.CreatedUtc.ToLocalTime():g}\n" +
            $"Size: {size}\n" +
            $"Save entries: {backup.SaveEntryCount}\n" +
            $"PalWorldSettings.ini: {(backup.HasPalWorldSettings ? "included" : "missing")}\n" +
            $"GameUserSettings.ini: {(backup.HasGameUserSettings ? "included" : "missing")}\n\n" +
            (_serverRunning
                ? "Stop the server before restoring."
                : "A safety backup of the current world is created before restore.");
    }

    private async Task RestoreSelectedAsync()
    {
        _logger.Action("Backup restore selected.");
        if (_serverRunning)
        {
            ChoiceDialog.Show(this, "Server is running",
                "Stop the server before restoring a backup.", "OK");
            return;
        }
        if (_list.SelectedItem is not BackupService.BackupInfo backup)
            return;
        if (ChoiceDialog.Show(this, "Restore this backup?",
            $"Restore:\n{backup.FileName}\n\nThe current save is replaced. A safety backup is created first.",
            "Restore", "Cancel") != 0)
        {
            _logger.Action($"Restore canceled for backup {backup.FileName}.");
            return;
        }

        var safety = await _backupService.BackupNowAsync(BackupReason.Manual, rest: null, serverRunning: false);
        var result = _backupService.RestoreBackup(backup.Path);
        if (!result.Success)
        {
            _logger.Error($"Backup restore failed for {backup.FileName}: {result.Error}");
            ChoiceDialog.Show(this, "Restore failed", result.Error, "OK");
            return;
        }
        var message = "The backup was restored.";
        if (!string.IsNullOrWhiteSpace(safety))
            message += $"\n\nSafety backup:\n{Path.GetFileName(safety)}";
        _logger.Info($"Backup {backup.FileName} restored.");
        if (!string.IsNullOrWhiteSpace(result.ReplacedSaveSafetyPath))
            message += $"\n\nPrevious save folder:\n{result.ReplacedSaveSafetyPath}";
        ChoiceDialog.Show(this, "Restore complete", message, "OK");
        RefreshPreview();
    }

    private void OpenBackupFolder()
    {
        var dir = _backupService.BackupDirectory;
        _logger.Action($"Open backup folder requested: {dir}");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private static Button ButtonWithTooltip(Button button, string tooltip)
    {
        button.ToolTip = tooltip;
        return button;
    }
}
