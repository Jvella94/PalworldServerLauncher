using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Localization;
using PalServerLauncher.Rest;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

/// <summary>
/// Manage Palworld's built-in Steam Workshop server mods: a master toggle, an optional Steam sign-in for
/// downloading Workshop items, and a list of tracked mods (Workshop ids the launcher downloads plus dropped-in
/// mods the user placed in Mods\Workshop themselves). Mutates the config in place and returns true if the user
/// saved; mods deploy on the next server start/restart. Built in code to match the other dark dialogs.
/// </summary>
public sealed class ModsDialog : Window
{
    private static readonly Brush RowBorder = Theme.Divider;
    private static readonly Brush GreenFg = Theme.Success;
    private static readonly Brush AmberFg = Theme.Warning;
    private static readonly Brush RedFg = Theme.Error;
    private static readonly Brush InsetBg = Theme.Inset;

    private readonly LauncherConfig _config;
    private readonly ModService _modService;
    private readonly Func<string, string, Task<bool>> _connectSteam;
    private readonly Func<string, Task<bool>> _checkLogin;
    private readonly Action<string> _restoreOriginalInfo;
    private readonly Func<Task> _updateWorkshopMods;
    private bool _saved;

    private readonly CheckBox _modsEnabled;
    private readonly CheckBox _syncWorkshopOnLaunch;
    private readonly CheckBox _syncModsToLocalClient;
    private readonly TextBox _localClientModsDirectory;
    private readonly TextBox _username;
    private readonly TextBlock _steamStatus;
    private readonly Button _connectButton;
    private readonly TextBlock _differentAccountLink;
    private readonly StackPanel _connectPanel;
    private readonly TextBox _addInput;
    private readonly Button _addButton;
    private readonly StackPanel _modListPanel;
    private readonly TextBlock _dependencyStatus;
    private readonly Border _noAccountWarning;
    private readonly Border _customUe4ssWarning;
    // Cached rather than re-read, because RefreshWarning runs on every keystroke in the username box. Refreshed
    // wherever the dialog itself can change what's on disk, which is adding a mod and scanning the folder.
    private Ue4ssInstall _ue4ss;
    private bool _customUe4ssLoads;
    private readonly StackPanel _loosePakPanel;
    private readonly TextBox _customModsDirectory;
    private readonly TextBox _nexusApiKey;
    private readonly TextBox _nexusModId;
    private readonly List<ModRow> _rows = new();

    private sealed class ModRow
    {
        public required ModEntry Entry;
        public required CheckBox Enabled;
        public required TextBox Name;
        public required TextBox Note;
        public required CheckBox Force;
        public required CheckBox SyncLocal;
        public required FrameworkElement Panel;
    }

    private ModsDialog(LauncherConfig config, ModService modService, Func<string, string, Task<bool>> connectSteam, Func<string, Task<bool>> checkLogin, Action<string> restoreOriginalInfo, Func<Task> updateWorkshopMods)
    {
        _config = config;
        _modService = modService;
        RefreshUe4ssState();
        _connectSteam = connectSteam;
        _checkLogin = checkLogin;
        _restoreOriginalInfo = restoreOriginalInfo;
        _updateWorkshopMods = updateWorkshopMods;

        Title = Strings.Mods_Title;
        Background = Theme.Window;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 920;
        Height = 760;
        ShowInTaskbar = false;

        var stack = new StackPanel { Margin = new Thickness(18) };

        stack.Children.Add(new TextBlock
        {
            Text = Strings.Mods_Disclaimer,
            Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        });

        _modsEnabled = Check(Strings.Mods_EnableMods, config.ModsEnabled);
        _modsEnabled.Checked += (_, _) => RefreshWarning();
        _modsEnabled.Unchecked += (_, _) => RefreshWarning();
        var syncGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var serverSync = new StackPanel();
        serverSync.Children.Add(_modsEnabled);
        _syncWorkshopOnLaunch = Check("Sync Workshop mods on server launch", config.SyncWorkshopModsOnLaunch);
        _syncWorkshopOnLaunch.ToolTip = "When on, server starts check Steam Workshop and resync tracked mods. When off, cached server mod files are used without contacting Steam.";
        serverSync.Children.Add(_syncWorkshopOnLaunch);
        Grid.SetColumn(serverSync, 0);

        var localSync = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        _syncModsToLocalClient = Check("Sync selected mods to local client", config.SyncModsToLocalClient);
        _syncModsToLocalClient.ToolTip = "Copies each mod marked Client to a local Palworld install.";
        localSync.Children.Add(_syncModsToLocalClient);
        localSync.Children.Add(new TextBlock
        {
            Text = "Local Palworld client folder",
            Foreground = Muted,
            Margin = new Thickness(0, 6, 0, 2),
        });
        _localClientModsDirectory = Field(config.LocalClientModsDirectory);
        _localClientModsDirectory.ToolTip = "A local Palworld install folder or direct ~mods folder.";
        localSync.Children.Add(_localClientModsDirectory);
        Grid.SetColumn(localSync, 1);

        syncGrid.Children.Add(serverSync);
        syncGrid.Children.Add(localSync);
        stack.Children.Add(syncGrid);

        // --- Steam account (stateful: checking / signed-in / not-signed-in) ---
        stack.Children.Add(Header(Strings.Mods_SteamAccountHeader));
        _steamStatus = new TextBlock { Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(_steamStatus);

        // Build the connect panel first so the "different account" link can reference it (assigned field).
        _connectPanel = new StackPanel();
        _connectPanel.Children.Add(InfoNote(Strings.Mods_SteamAccountNote));
        _username = Field(config.SteamUsername);
        _username.TextChanged += (_, _) => RefreshWarning();
        _connectButton = ButtonWithTooltip(
            MakeButton(Strings.Mods_ConnectButton, () => _ = OnConnectSteam()),
            "Sign in to Steam with Steam Guard. The password is not stored or written to logs.");
        var connectRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        connectRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        connectRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_username, 0);
        _connectButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_connectButton, 1);
        connectRow.Children.Add(_username);
        connectRow.Children.Add(_connectButton);
        _connectPanel.Children.Add(connectRow);

        _differentAccountLink = LinkButton(Strings.Mods_DifferentAccountLink, () => _connectPanel.Visibility = Visibility.Visible);
        stack.Children.Add(_differentAccountLink);
        stack.Children.Add(_connectPanel);

        // --- Steam Workshop mods ---
        stack.Children.Add(Header(Strings.Mods_WorkshopHeader));
        stack.Children.Add(Link(Strings.Mods_BrowsePrefix, "https://steamcommunity.com/app/1623730/workshop/", Strings.Mods_BrowseLinkText, Strings.Mods_BrowseSuffix));
        _addInput = Field("");
        _addButton = ButtonWithTooltip(
            MakeButton(Strings.Mods_AddButton, () => _ = OnAddMod()),
            "Add a Steam Workshop mod by Workshop id or URL.");
        var addRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_addInput, 0);
        _addButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_addButton, 1);
        var scanButton = MakeButton(Strings.Mods_ScanFolderButton, OnScanFolder);
        var openButton = MakeButton(Strings.Mods_OpenModsFolderButton, () => _modService.OpenModsFolder());
        scanButton.ToolTip = "Scan Mods\\Workshop for dropped-in mods with a readable Info.json.";
        openButton.ToolTip = "Open the server's Workshop mods folder in Explorer.";
        var folderButtons = new StackPanel { Orientation = Orientation.Horizontal };
        scanButton.Margin = new Thickness(8, 0, 0, 0);
        openButton.Margin = new Thickness(8, 0, 0, 0);
        folderButtons.Children.Add(scanButton);
        folderButtons.Children.Add(openButton);
        Grid.SetColumn(folderButtons, 2);
        addRow.Children.Add(_addInput);
        addRow.Children.Add(_addButton);
        addRow.Children.Add(folderButtons);
        stack.Children.Add(new TextBlock { Text = Strings.Mods_AddByIdLabel, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) });
        stack.Children.Add(addRow);

        var profileButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Export profile", OnExportProfile),
            "Save the tracked mod list, enable states, load order, and dependencies to a JSON file."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Import profile", OnImportProfile),
            "Load a previously exported mod profile. This changes the tracked list after confirmation."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Check updates", () => _ = OnCheckUpdates()),
            "Query Steam Workshop metadata for available updates without downloading or changing mods."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Update all", () => _ = OnUpdateAll()),
            "Download enabled Workshop mods now, create rollback snapshots, and resync the server."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Rollback", OnRollbackMods),
            "Restore the latest pre-update snapshot for tracked Workshop mods."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Sync local client", OnSyncLocalClient),
            "Copy enabled Pak-family mod files into the configured local Palworld ~mods folder."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Install ZIP", OnInstallModZip),
            "Install a mod from a local ZIP archive."));
        stack.Children.Add(profileButtons);

        stack.Children.Add(Header("Custom mods directory"));
        stack.Children.Add(new TextBlock
        {
            Text = "Optional source directory override. Leave blank to use the server's normal Mods folder.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _customModsDirectory = Field(config.CustomModsDirectory);
        stack.Children.Add(_customModsDirectory);

        stack.Children.Add(Header("Nexus Mods"));
        stack.Children.Add(new TextBlock
        {
            Text = "Optional API key for Nexus. The launcher uses it only for Nexus catalog requests.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _nexusApiKey = Field(config.NexusApiKey);
        stack.Children.Add(_nexusApiKey);
        var nexusRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        nexusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nexusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _nexusModId = Field("");
        _nexusModId.ToolTip = "Nexus Mods numeric mod id or full mod URL.";
        var nexusInstall = ButtonWithTooltip(MakeButton("Install Nexus mod", () => _ = OnInstallNexusMod()),
            "Download and install the primary file for a Nexus Mods Palworld mod id or URL.");
        Grid.SetColumn(_nexusModId, 0);
        Grid.SetColumn(nexusInstall, 1);
        nexusRow.Children.Add(_nexusModId);
        nexusRow.Children.Add(nexusInstall);
        stack.Children.Add(nexusRow);
        var nexusButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton("Browse Nexus", () => OpenUrl("https://www.nexusmods.com/palworld")),
            "Open the Palworld Nexus Mods catalog in your browser."));
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton("Nexus API setup", () => OpenUrl("https://www.nexusmods.com/users/myaccount?tab=api")),
            "Open Nexus Mods account API settings."));
        stack.Children.Add(nexusButtons);

        stack.Children.Add(Header("UE4SS"));
        stack.Children.Add(new TextBlock
        {
            Text = "Choose one UE4SS installation source. Do not install or load both a Workshop copy and a hand-installed copy.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        var ue4ssButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton("Download and install", () => _ = OnInstallUe4ssFramework()),
            "Download and install UE4SS Nexus mod 2237."));
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton("Subscribe on Steam",
            () => OpenUrl("https://steamcommunity.com/workshop/browse/?appid=1623730&searchtext=UE4SS&browsesort=trend&section=readytouseitems")),
            "Search the Palworld Steam Workshop for UE4SS and subscribe through Steam."));
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton("Download from Nexus",
            () => OpenUrl("https://www.nexusmods.com/palworld/mods/2237")),
            "Open the UE4SS Nexus Mods page."));
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton("Install ZIP", OnInstallUe4ssZip),
            "Install a downloaded UE4SS framework ZIP."));
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_OpenUe4ssFolderButton, OnOpenUe4ss),
            "Open the active UE4SS Mods folder, or report when UE4SS is not installed."));
        stack.Children.Add(ue4ssButtons);

        stack.Children.Add(Header("PalSchema"));
        var palSchemaButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Download and install", () => _ = OnInstallPalSchemaFramework()),
            "Download and install PalSchema Nexus mod 2361."));
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Subscribe on Steam",
            () => OpenUrl("https://steamcommunity.com/workshop/browse/?appid=1623730&searchtext=PalSchema&browsesort=trend&section=readytouseitems")),
            "Search the Palworld Steam Workshop for PalSchema."));
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Download from Nexus",
            () => OpenUrl("https://www.nexusmods.com/palworld/mods/2361")),
            "Open the PalSchema Nexus Mods page."));
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Install ZIP", OnInstallPalSchemaZip),
            "Install a downloaded PalSchema framework ZIP containing PalSchema DLL and JSON content."));
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Import JSON content", OnImportPalSchemaJson),
            "Copy a PalSchema JSON content file into the PalSchema Content folder."));
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Open PalSchema folder", () => _modService.OpenPalSchemaFolder()),
            "Open the PalSchema content folder in Explorer."));
        stack.Children.Add(palSchemaButtons);

        _noAccountWarning = Warning(Strings.Mods_NoAccountWarning);
        stack.Children.Add(_noAccountWarning);

        _customUe4ssWarning = Warning(Strings.Mods_CustomUe4ssWarning);
        stack.Children.Add(_customUe4ssWarning);

        stack.Children.Add(ListHeader());
        _modListPanel = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        stack.Children.Add(_modListPanel);
        _dependencyStatus = new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            ToolTip = "Shows missing dependencies and dependency cycles for enabled mods.",
        };
        stack.Children.Add(_dependencyStatus);

        // --- Loose .pak mods (a separate mechanism: raw paks in ~mods, toggled by rename) ---
        stack.Children.Add(Separator());
        stack.Children.Add(Header(Strings.Mods_LoosePakHeader));
        stack.Children.Add(new TextBlock
        {
            Text = Strings.Mods_LoosePakDescription,
            Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2),
        });
        _loosePakPanel = new StackPanel();
        stack.Children.Add(new Border
        {
            Child = _loosePakPanel, Background = InsetBg, BorderBrush = FieldBorder, BorderThickness = new Thickness(1),
            CornerRadius = Metrics.Radius, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 6, 0, 0),
        });
        var looseButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var openLoose = MakeButton(Strings.Mods_OpenLoosePaksFolderButton, () => _modService.OpenLoosePaksFolder());
        openLoose.ToolTip = "Open the loose .pak/.utoc/.ucas mod folder.";
        openLoose.Margin = new Thickness(0);
        looseButtons.Children.Add(openLoose);
        looseButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_RescanButton, RebuildLoosePakList),
            "Rescan the loose Pak-folder for enabled and disabled .pak mod sets."));
        looseButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_OpenUe4ssFolderButton, OnOpenUe4ss),
            "Open the active UE4SS Mods folder, or report when UE4SS is not installed."));
        stack.Children.Add(looseButtons);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Common_Save, OnSave),
            "Save mod selections, profiles, and sync settings; changes deploy on the next server start."));
        buttons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Common_Cancel, Close),
            "Close the Mods window without saving changes."));
        stack.Children.Add(buttons);

        foreach (var entry in config.Mods)
            _rows.Add(BuildRow(entry.Clone()));
        RebuildModList();
        RebuildLoosePakList();
        ShowSteamState(string.IsNullOrWhiteSpace(config.SteamUsername) ? SteamUi.NotSignedIn : SteamUi.Checking);
        RefreshWarning();
        Loaded += async (_, _) =>
        {
            WarnOnUe4ssConflict();
            await CheckLoginOnOpenAsync();
        };

        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    public static bool Show(Window? owner, LauncherConfig config, ModService modService, Func<string, string, Task<bool>> connectSteam, Func<string, Task<bool>> checkLogin, Action<string> restoreOriginalInfo, Func<Task> updateWorkshopMods)
    {
        var dialog = new ModsDialog(config, modService, connectSteam, checkLogin, restoreOriginalInfo, updateWorkshopMods) { Owner = owner };
        dialog.ShowDialog();
        return dialog._saved;
    }

    private async Task OnConnectSteam()
    {
        var username = _username.Text.Trim();
        if (username.Length == 0)
        {
            ChoiceDialog.Show(this, Strings.Mods_EnterUsernameTitle, Strings.Mods_EnterUsernameBody, Strings.Common_OK);
            return;
        }

        var password = PasswordPromptDialog.Show(this, username);
        if (password is null)
            return; // user cancelled the password prompt, leave the connect panel as-is

        _connectButton.IsEnabled = false;
        _connectButton.Content = Strings.Mods_ConnectingButton;
        _steamStatus.Visibility = Visibility.Visible;
        _steamStatus.Foreground = Muted;
        _steamStatus.Text = Strings.Mods_SteamCmdWindowOpened;
        try
        {
            var ok = await _connectSteam(username, password);
            ShowSteamState(ok ? SteamUi.SignedIn : SteamUi.NotSignedIn,
                ok ? null : Strings.Mods_ConfirmSignInFailed);
        }
        catch (Exception ex)
        {
            ShowSteamState(SteamUi.NotSignedIn, string.Format(Strings.Mods_SignInFailed, ex.Message), error: true);
        }
        finally
        {
            _connectButton.IsEnabled = true;
            _connectButton.Content = Strings.Mods_ConnectButton;
            RefreshWarning();
        }
    }

    /// <summary>On open, if a username is set, verify the cached session in the background and show a real
    /// signed-in / not-signed-in status, so the user isn't left guessing whether a past sign-in still holds.</summary>
    private async Task CheckLoginOnOpenAsync()
    {
        var username = _username.Text.Trim();
        if (username.Length == 0)
            return; // no account -> already showing the connect panel
        ShowSteamState(SteamUi.Checking);
        try
        {
            var signedIn = await _checkLogin(username);
            ShowSteamState(signedIn ? SteamUi.SignedIn : SteamUi.NotSignedIn,
                signedIn ? null : Strings.Mods_SavedSignInInvalid);
        }
        catch (Exception ex)
        {
            ShowSteamState(SteamUi.NotSignedIn, string.Format(Strings.Mods_CheckSignInFailed, ex.Message), error: true);
        }
    }

    private enum SteamUi { Checking, SignedIn, NotSignedIn }

    /// <summary>Drive the Steam account section. Checking: just a status line. Signed in: a green line plus a
    /// "different account" link, connect UI hidden. Not signed in: the connect panel, with an optional message.</summary>
    private void ShowSteamState(SteamUi state, string? message = null, bool error = false)
    {
        switch (state)
        {
            case SteamUi.Checking:
                _steamStatus.Visibility = Visibility.Visible;
                _steamStatus.Foreground = Muted;
                _steamStatus.Text = Strings.Mods_CheckingSignIn;
                _differentAccountLink.Visibility = Visibility.Collapsed;
                _connectPanel.Visibility = Visibility.Collapsed;
                break;
            case SteamUi.SignedIn:
                _steamStatus.Visibility = Visibility.Visible;
                _steamStatus.Foreground = GreenFg;
                _steamStatus.Text = Strings.Mods_SignedIn;
                _differentAccountLink.Visibility = Visibility.Visible;
                _connectPanel.Visibility = Visibility.Collapsed;
                break;
            default: // NotSignedIn
                // Amber for the ambiguous "couldn't confirm / not signed in", red for a definite error.
                _steamStatus.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
                _steamStatus.Foreground = error ? RedFg : AmberFg;
                _steamStatus.Text = message ?? "";
                _differentAccountLink.Visibility = Visibility.Collapsed;
                _connectPanel.Visibility = Visibility.Visible;
                break;
        }
    }

    private async Task OnAddMod()
    {
        var id = WorkshopId.TryParse(_addInput.Text);
        if (id is null)
        {
            ChoiceDialog.Show(this, Strings.Mods_InvalidIdTitle,
                Strings.Mods_InvalidIdBody, Strings.Common_OK);
            return;
        }
        if (_rows.Any(r => r.Entry.WorkshopId == id))
        {
            ChoiceDialog.Show(this, Strings.Mods_AlreadyAddedTitle, Strings.Mods_AlreadyAddedBody, Strings.Common_OK);
            return;
        }

        _addButton.IsEnabled = false;
        _addButton.Content = Strings.Mods_AddingButton;
        try
        {
            var name = "";
            long timeUpdated = 0;
            using (var client = new SteamWorkshopClient())
            {
                var details = await client.GetDetailsAsync(id, default);
                if (details is not null)
                {
                    if (details.ConsumerAppId != SteamWorkshopClient.PalworldAppId)
                    {
                        var choice = ChoiceDialog.Show(this, Strings.Mods_NotPalworldTitle,
                            string.Format(Strings.Mods_NotPalworldBody, details.ConsumerAppId, SteamWorkshopClient.PalworldAppId),
                            Strings.Mods_AddAnyway, Strings.Common_Cancel);
                        if (choice != 0)
                            return;
                    }
                    name = details.Title;
                    timeUpdated = details.TimeUpdated;
                }
            }
            _rows.Add(BuildRow(new ModEntry
            {
                WorkshopId = id,
                ModName = name,
                Enabled = true,
                TimeUpdated = timeUpdated,
                TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            }));
            _addInput.Text = "";
            RebuildModList();
            RefreshUe4ssState(); // the mod just downloaded may BE UE4SS, which turns a hand install into a conflict
            RefreshWarning();
        }
        finally
        {
            _addButton.IsEnabled = true;
            _addButton.Content = Strings.Mods_AddButton;
        }
    }

    private void OnScanFolder()
    {
        var added = 0;
        var skipped = 0;
        foreach (var mod in _modService.ScanInstalledMods())
        {
            var alreadyTracked = _rows.Any(r =>
                (r.Entry.WorkshopId.Length > 0 && r.Entry.WorkshopId == mod.FolderId)
                || (mod.PackageName.Length > 0 && r.Entry.PackageName == mod.PackageName));
            if (alreadyTracked)
                continue;
            if (!mod.HasInfo || mod.PackageName.Length == 0)
            {
                skipped++;
                continue;
            }
            // Found on disk, so track it as a local mod (empty WorkshopId, the launcher won't try to download it).
            _rows.Add(BuildRow(new ModEntry
            {
                WorkshopId = "",
                FolderName = mod.FolderId,
                ModName = mod.FolderId,
                PackageName = mod.PackageName,
                Dependencies = mod.Dependencies?.ToList() ?? new List<string>(),
                Enabled = true,
                LoadOrder = _rows.Count,
                TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            }));
            added++;
        }
        RebuildModList();
        RefreshUe4ssState();
        RefreshWarning();

        var message = added == 0 ? Strings.Mods_ScanNoneFound : string.Format(Strings.Mods_ScanAdded, added);
        if (skipped > 0)
            message += string.Format(Strings.Mods_ScanSkipped, skipped);
        ChoiceDialog.Show(this, Strings.Mods_ScanTitle, message, Strings.Common_OK);
    }

    private void OnExportProfile()
    {
        var entries = _rows.Select(row => row.Entry).ToList();
        for (var i = 0; i < entries.Count; i++)
            entries[i].LoadOrder = i;

        var dialog = new SaveFileDialog
        {
            Title = "Export mod profile",
            Filter = "Mod profile (*.json)|*.json",
            FileName = "palworld-mod-profile.json",
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, ModProfileService.Export(
                _modsEnabled.IsChecked == true, entries));
            ChoiceDialog.Show(this, "Profile exported", "The mod profile was exported.", Strings.Common_OK);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, "Export failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnImportProfile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import mod profile",
            Filter = "Mod profile (*.json)|*.json",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            if (!ModProfileService.TryImport(File.ReadAllText(dialog.FileName), out var profile, out var error))
            {
                ChoiceDialog.Show(this, "Profile could not be imported", error, Strings.Common_OK);
                return;
            }

            _modsEnabled.IsChecked = profile.ModsEnabled;
            _rows.Clear();
            foreach (var mod in profile.Mods.OrderBy(mod => mod.LoadOrder))
                _rows.Add(BuildRow(mod));
            RebuildModList();
            RefreshUe4ssState();
            RefreshWarning();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, "Profile could not be imported", ex.Message, Strings.Common_OK);
        }
    }

    private async Task OnCheckUpdates()
    {
        var workshopMods = _rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Entry.WorkshopId))
            .ToList();
        if (workshopMods.Count == 0)
        {
            ChoiceDialog.Show(this, "No Workshop mods", "There are no Steam Workshop mods to check.", Strings.Common_OK);
            return;
        }

        var available = new List<string>();
        var unavailable = 0;
        using var client = new SteamWorkshopClient();
        foreach (var row in workshopMods)
        {
            var details = await client.GetDetailsAsync(row.Entry.WorkshopId);
            if (details is null)
            {
                unavailable++;
                continue;
            }
            if (row.Entry.TimeUpdated > 0 && details.TimeUpdated > row.Entry.TimeUpdated)
                available.Add(row.Entry.ModName.Length > 0 ? row.Entry.ModName : row.Entry.WorkshopId);
            row.Entry.TimeUpdated = details.TimeUpdated;
            if (row.Entry.ModName.Length == 0)
                row.Entry.ModName = details.Title;
        }

        var message = available.Count == 0
            ? "No updates were detected."
            : $"Updates detected:\n- {string.Join("\n- ", available)}";
        if (unavailable > 0)
            message += $"\n\nCould not check {unavailable} mod(s).";
        ChoiceDialog.Show(this, "Workshop update check", message, Strings.Common_OK);
        RebuildModList();
    }

    private async Task OnUpdateAll()
    {
        if (ChoiceDialog.Show(this, "Update all Workshop mods",
            "Update enabled Steam Workshop mods now and resync their server files?",
            "Update", Strings.Common_Cancel) != 0)
            return;
        try
        {
            await _updateWorkshopMods();
            ChoiceDialog.Show(this, "Workshop mods updated",
                "The Workshop update and mod-sync pipeline completed. Review the launcher log for per-mod results.",
                Strings.Common_OK);
        }
        catch (Exception ex)
        {
            ChoiceDialog.Show(this, "Workshop update failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnRollbackMods()
    {
        var available = _rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Entry.WorkshopId))
            .Where(row => _modService.ListModRollbacks(row.Entry.WorkshopId).Count > 0)
            .ToList();
        if (available.Count == 0)
        {
            ChoiceDialog.Show(this, "No rollback available",
                "Run Update all once to create rollback snapshots first.", Strings.Common_OK);
            return;
        }
        if (ChoiceDialog.Show(this, "Rollback Workshop mods",
            $"Restore the latest snapshot for {available.Count} Workshop mod(s)?",
            "Rollback", Strings.Common_Cancel) != 0)
            return;

        var restored = available.Count(row => _modService.RestoreLatestModRollback(row.Entry.WorkshopId));
        ChoiceDialog.Show(this, "Rollback complete",
            $"Restored {restored} of {available.Count} mod(s). Restart the server to apply the files.",
            Strings.Common_OK);
    }

    private void OnSyncLocalClient()
    {
        var directory = _localClientModsDirectory.Text.Trim();
        if (directory.Length == 0)
        {
            ChoiceDialog.Show(this, "Local client folder is missing",
                "Enter a Palworld install folder or direct ~mods folder first.", Strings.Common_OK);
            return;
        }
        var enabled = _rows
            .Where(row => row.Enabled.IsChecked == true)
            .Where(row => row.SyncLocal.IsChecked == true)
            .Select(row => row.Entry)
            .ToList();
        var ok = _modService.SyncToLocalClientPaks(enabled, directory);
        ChoiceDialog.Show(this, ok ? "Local client sync complete" : "Local client sync skipped",
            ok
                ? $"Enabled Pak-family mods were synced to {ModService.ResolveLocalClientPaksDirectory(directory)}."
                : "No local client folder was configured.",
            Strings.Common_OK);
    }

    private void OnImportPalSchemaJson()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import PalSchema JSON content",
            Filter = "JSON content (*.json)|*.json",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        if (!_modService.ImportPalSchemaJson(dialog.FileName))
        {
            ChoiceDialog.Show(this, "Import failed",
                "The selected PalSchema JSON file could not be imported.", Strings.Common_OK);
            return;
        }
        ChoiceDialog.Show(this, "PalSchema JSON imported",
            "The file was copied into the PalSchema Content folder.", Strings.Common_OK);
    }

    private void OnInstallUe4ssZip()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Install UE4SS framework ZIP",
            Filter = "ZIP archive (*.zip)|*.zip",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var ok = _modService.InstallUe4ssFrameworkZip(dialog.FileName);
        if (ok)
        {
            RefreshUe4ssState();
            RefreshWarning();
        }
        ChoiceDialog.Show(this, ok ? "UE4SS framework installed" : "UE4SS install failed",
            ok ? "The UE4SS framework was extracted into the server files." : "The selected ZIP is not a recognized UE4SS package.",
            Strings.Common_OK);
    }

    private async Task OnInstallUe4ssFramework()
    {
        var modId = LauncherConfig.Ue4ssNexusModId;
        if (string.IsNullOrWhiteSpace(_nexusApiKey.Text))
        {
            ChoiceDialog.Show(this, "Nexus API key required",
                "Enter a Nexus Mods API key before downloading UE4SS.", Strings.Common_OK);
            return;
        }

        try
        {
            using var client = new NexusModsClient(_nexusApiKey.Text.Trim());
            var files = await client.GetFilesAsync(modId);
            var file = files.FirstOrDefault(f => f.IsPrimary) ?? files.FirstOrDefault();
            if (file is null)
            {
                ChoiceDialog.Show(this, "No UE4SS file found",
                    $"Nexus returned no downloadable files for mod {modId}.", Strings.Common_OK);
                return;
            }
            var link = await client.DownloadFileAsync(modId, file.FileId);
            var archive = link is null ? null : await client.DownloadUrlAsync(link);
            if (archive is null)
            {
                ChoiceDialog.Show(this, "UE4SS download failed",
                    "Nexus did not return an accessible UE4SS archive.", Strings.Common_OK);
                return;
            }

            var temp = Path.Combine(Path.GetTempPath(), $"ue4ss-{Guid.NewGuid():N}.zip");
            try
            {
                File.WriteAllBytes(temp, archive);
                var ok = _modService.InstallUe4ssFrameworkZip(temp);
                if (ok)
                {
                    RefreshUe4ssState();
                    RefreshWarning();
                }
                ChoiceDialog.Show(this, ok ? "UE4SS framework installed" : "UE4SS install failed",
                    ok ? "The UE4SS framework was downloaded and installed." : "The downloaded archive could not be installed.",
                    Strings.Common_OK);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, "UE4SS install failed", ex.Message, Strings.Common_OK);
        }
    }

    private async Task OnInstallNexusMod()
    {
        if (!NexusModsClient.TryParseModId(_nexusModId.Text, out var modId))
        {
            ChoiceDialog.Show(this, "Invalid Nexus mod id",
                "Enter a numeric Nexus mod id or a full Nexus Mods mod URL.", Strings.Common_OK);
            return;
        }
        if (string.IsNullOrWhiteSpace(_nexusApiKey.Text))
        {
            ChoiceDialog.Show(this, "Nexus API key required",
                "Enter a Nexus Mods API key before installing mod files.", Strings.Common_OK);
            return;
        }

        try
        {
            using var client = new NexusModsClient(_nexusApiKey.Text.Trim());
            var details = await client.GetModAsync(modId);
            var files = await client.GetFilesAsync(modId);
            var file = files.FirstOrDefault(f => f.IsPrimary) ?? files.FirstOrDefault();
            if (file is null)
            {
                ChoiceDialog.Show(this, "No Nexus file found",
                    $"Nexus returned no downloadable files for mod {modId}.", Strings.Common_OK);
                return;
            }
            var link = await client.DownloadFileAsync(modId, file.FileId);
            if (link is null)
            {
                ChoiceDialog.Show(this, "Download link unavailable",
                    "Nexus did not return a download link. Check the API key and Nexus server permissions.",
                    Strings.Common_OK);
                return;
            }
            var archive = await client.DownloadUrlAsync(link);
            if (archive is null)
            {
                ChoiceDialog.Show(this, "Nexus download failed",
                    $"Could not download {file.Name}.", Strings.Common_OK);
                return;
            }
            var entry = _modService.InstallNexusArchive(archive, file.Name, modId);
            if (entry is null)
            {
                ChoiceDialog.Show(this, "Unsupported Nexus file",
                    "Only ZIP archives and loose .pak/.utoc/.ucas files are supported.", Strings.Common_OK);
                return;
            }
            entry.ModName = details?.Name.Length > 0 ? details.Name : entry.ModName;
            entry.SyncToLocalClient = false;
            _rows.Add(BuildRow(entry));
            RebuildModList();
            ChoiceDialog.Show(this, "Nexus mod installed",
                $"{entry.ModName} was installed. Enable it and save to apply it.",
                Strings.Common_OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, "Nexus install failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnInstallPalSchemaZip()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Install PalSchema framework ZIP",
            Filter = "ZIP archive (*.zip)|*.zip",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var ok = _modService.InstallPalSchemaFrameworkZip(dialog.FileName);
        ChoiceDialog.Show(this, ok ? "PalSchema framework installed" : "PalSchema install failed",
            ok ? "PalSchema DLL and JSON content were extracted." : "The selected ZIP could not be installed.",
            Strings.Common_OK);
    }

    private void OnInstallModZip()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Install mod ZIP",
            Filter = "ZIP mod archives (*.zip)|*.zip",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var entry = _modService.InstallLocalModZip(dialog.FileName);
        if (entry is null)
        {
            ChoiceDialog.Show(this, "ZIP mod install failed",
                "The selected archive could not be recognized as a Palworld mod.", Strings.Common_OK);
            return;
        }
        _rows.Add(BuildRow(entry));
        RebuildModList();
        RefreshDependencyStatus();
        ChoiceDialog.Show(this, "ZIP mod installed",
            $"{entry.ModName} was installed. Enable it and save to apply it.", Strings.Common_OK);
    }

    private async Task OnInstallPalSchemaFramework()
    {
        var modId = LauncherConfig.PalSchemaNexusModId;
        if (string.IsNullOrWhiteSpace(_nexusApiKey.Text))
        {
            ChoiceDialog.Show(this, "Nexus API key required",
                "Enter a Nexus Mods API key before installing PalSchema.", Strings.Common_OK);
            return;
        }
        using var client = new NexusModsClient(_nexusApiKey.Text.Trim());
        var files = await client.GetFilesAsync(modId);
        var file = files.FirstOrDefault(f => f.IsPrimary) ?? files.FirstOrDefault();
        if (file is null)
        {
            ChoiceDialog.Show(this, "No PalSchema file found",
                $"Nexus returned no downloadable files for mod {modId}.", Strings.Common_OK);
            return;
        }
        var link = await client.DownloadFileAsync(modId, file.FileId);
        var archive = link is null ? null : await client.DownloadUrlAsync(link);
        if (archive is null)
        {
            ChoiceDialog.Show(this, "PalSchema download failed",
                "Nexus did not return an accessible framework archive.", Strings.Common_OK);
            return;
        }
        var temp = Path.Combine(Path.GetTempPath(), $"pal-schema-{Guid.NewGuid():N}.zip");
        try
        {
            File.WriteAllBytes(temp, archive);
            var ok = _modService.InstallPalSchemaFrameworkZip(temp);
            ChoiceDialog.Show(this, ok ? "PalSchema framework installed" : "PalSchema install failed",
                ok ? "The PalSchema framework was downloaded and installed." : "The framework archive could not be installed.",
                Strings.Common_OK);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private void OnSave()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            // On an un-force (was forced, now not), restore the author's original Info.json so the leftover
            // injected IsServer doesn't linger on disk. row.Entry still holds the pre-save Force state here.
            var nowForced = row.Force.IsChecked == true;
            if (row.Entry.ForceServerInstall && !nowForced && row.Entry.WorkshopId.Length > 0)
                _restoreOriginalInfo(row.Entry.WorkshopId);

            row.Entry.Enabled = row.Enabled.IsChecked == true;
            row.Entry.ModName = row.Name.Text.Trim();
            row.Entry.Note = row.Note.Text.Trim();
            row.Entry.ForceServerInstall = nowForced;
            row.Entry.SyncToLocalClient = row.SyncLocal.IsChecked == true;
            row.Entry.LoadOrder = i;
        }

        var dependencyErrors = ModProfileService.ValidateModGraph(
            _rows.Select(row => row.Entry).ToList());
        if (dependencyErrors.Count > 0)
        {
            ChoiceDialog.Show(this, "Missing mod dependencies",
                string.Join("\n", dependencyErrors.Take(10)), Strings.Common_OK);
        }

        var modsOn = _modsEnabled.IsChecked == true;
        var username = _username.Text.Trim();

        // Make going without a Workshop connection a deliberate choice, not a silent skip at launch.
        var needsAccount = modsOn && username.Length == 0
            && _rows.Any(r => r.Entry.Enabled && r.Entry.WorkshopId.Length > 0);
        if (needsAccount)
        {
            var choice = ChoiceDialog.Show(this, Strings.Mods_NoAccountTitle,
                Strings.Mods_NoAccountSaveBody, Strings.Mods_SaveAnyway, Strings.Common_Cancel);
            if (choice != 0)
                return;
        }

        WarnOnUe4ssConflict();

        _config.ModsEnabled = modsOn;
        _config.SteamUsername = username;
        _config.SyncWorkshopModsOnLaunch = _syncWorkshopOnLaunch.IsChecked == true;
        _config.SyncModsToLocalClient = _syncModsToLocalClient.IsChecked == true;
        _config.LocalClientModsDirectory = _localClientModsDirectory.Text.Trim();
        _config.CustomModsDirectory = _customModsDirectory.Text.Trim();
        _config.NexusApiKey = _nexusApiKey.Text.Trim();
        _modService.SetCustomModsDirectory(_config.CustomModsDirectory);
        _config.Mods = _rows.Select(r => r.Entry).ToList();
        _config.Save();
        _saved = true;
        Close();
    }

    private ModRow BuildRow(ModEntry entry)
    {
        var enabled = new CheckBox { IsChecked = entry.Enabled, VerticalAlignment = VerticalAlignment.Center, Foreground = Fg, Margin = new Thickness(0, 0, 6, 0) };
        enabled.Checked += (_, _) => RefreshWarning();
        enabled.Checked += (_, _) => RefreshDependencyStatus();
        enabled.Unchecked += (_, _) => RefreshWarning();
        enabled.Unchecked += (_, _) => RefreshDependencyStatus();

        var name = RowField(entry.ModName);
        var pkgTip = entry.PackageName.Length > 0 ? string.Format(Strings.Mods_PackageTip, entry.PackageName) : Strings.Mods_PackageUnresolvedTip;
        FrameworkElement idCell;
        if (entry.WorkshopId.Length > 0)
        {
            var idLink = new Hyperlink(new Run(entry.WorkshopId))
            {
                NavigateUri = new Uri($"https://steamcommunity.com/sharedfiles/filedetails/?id={entry.WorkshopId}"),
                Foreground = LinkFg,
            };
            idLink.RequestNavigate += (_, e) => { OpenUrl(e.Uri.AbsoluteUri); e.Handled = true; };
            idCell = new TextBlock(idLink)
            {
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0), ToolTip = Strings.Mods_OpenWorkshopPageTip + pkgTip,
            };
        }
        else
        {
            idCell = new TextBlock
            {
                Text = Strings.Mods_LocalLabel, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(6, 0, 6, 0), ToolTip = pkgTip,
            };
        }
        var note = RowField(entry.Note);

        // Force server install is only meaningful for downloaded Workshop mods (a clean cache copy to restore
        // from). For a dropped-in local mod, the user owns the files directly, so the box is disabled.
        var isLocal = entry.WorkshopId.Length == 0;
        var force = new CheckBox
        {
            IsChecked = entry.ForceServerInstall, IsEnabled = !isLocal, Foreground = Fg,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = isLocal ? Strings.Mods_ForceLocalTip : Strings.Mods_ForceHeaderTip,
        };
        // Click fires only on user interaction (not the programmatic IsChecked above), so init doesn't warn.
        // Forcing implies enabling (a forced mod must be in ActiveModList to deploy). Un-forcing disables the
        // mod, because a client-only mod can't run on a dedicated server, so the server drops its UE4SS entry
        // (modname : 0) on the next start and the leftover files sit inert until the mod is removed.
        force.Click += (_, _) =>
        {
            if (force.IsChecked == true)
            {
                if (ChoiceDialog.Show(this, Strings.Mods_ForceWarnTitle, Strings.Mods_ForceWarnBody,
                        Strings.Mods_ForceWarnAccept, Strings.Common_Cancel) != 0)
                {
                    force.IsChecked = false; // cancelled -> revert the check
                    return;
                }
                enabled.IsChecked = true;
            }
            else
            {
                enabled.IsChecked = false;
            }
        };

        var syncLocal = new CheckBox
        {
            IsChecked = entry.SyncToLocalClient,
            Foreground = Fg,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Include this mod in local Palworld client synchronization.",
        };

        var remove = CloseButton(() => DeleteRow(entry), Strings.Mods_DeleteModTip, squareSize: 24);
        remove.Margin = new Thickness(6, 0, 0, 0);

        var installed = new TextBlock
        {
            Text = entry.TimeInstalled > 0
                ? DateTimeOffset.FromUnixTimeSeconds(entry.TimeInstalled).ToLocalTime().ToString("yyyy-MM-dd")
                : "Unknown",
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = entry.TimeInstalled > 0
                ? $"Installed {DateTimeOffset.FromUnixTimeSeconds(entry.TimeInstalled).ToLocalTime():g}"
                : "Installation time is not known for this existing mod.",
        };

        var up = MakeButton("▲", () => MoveRow(entry, -1));
        up.ToolTip = "Move this mod earlier in load order.";
        up.Width = 24;
        up.MinWidth = 24;
        up.Margin = new Thickness(0);
        var down = MakeButton("▼", () => MoveRow(entry, 1));
        down.ToolTip = "Move this mod later in load order.";
        down.Width = 24;
        down.MinWidth = 24;
        down.Margin = new Thickness(2, 0, 0, 0);
        var order = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        order.Children.Add(up);
        order.Children.Add(down);

        var grid = new Grid();
        // All columns except name/note are fixed so the header Grid and the row Grids compute identical column
        // positions (an Auto column that differs between them, like the remove button, would misalign the rest).
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });                      // checkbox
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });  // name
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });                       // id
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });   // note
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });                       // force
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });                       // order
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });                       // local sync
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });                       // installed
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });                       // remove
        Grid.SetColumn(enabled, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(idCell, 2);
        Grid.SetColumn(note, 3);
        Grid.SetColumn(force, 4);
        Grid.SetColumn(order, 5);
        Grid.SetColumn(syncLocal, 6);
        Grid.SetColumn(installed, 7);
        Grid.SetColumn(remove, 8);
        grid.Children.Add(enabled);
        grid.Children.Add(name);
        grid.Children.Add(idCell);
        grid.Children.Add(note);
        grid.Children.Add(force);
        grid.Children.Add(order);
        grid.Children.Add(syncLocal);
        grid.Children.Add(installed);
        grid.Children.Add(remove);

        var border = new Border
        {
            Child = grid, BorderBrush = RowBorder, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 4, 0, 4),
        };
        return new ModRow
        {
            Entry = entry,
            Enabled = enabled,
            Name = name,
            Note = note,
            Force = force,
            SyncLocal = syncLocal,
            Panel = border,
        };
    }

    private void RebuildModList()
    {
        _modListPanel.Children.Clear();
        if (_rows.Count == 0)
        {
            _modListPanel.Children.Add(new TextBlock
            {
                Text = Strings.Mods_EmptyList,
                Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }
        foreach (var row in _rows)
            _modListPanel.Children.Add(row.Panel);
        RefreshDependencyStatus();
    }

    private void RefreshDependencyStatus()
    {
        if (_dependencyStatus is null)
            return;
        var mods = _rows.Select(row => row.Entry).ToList();
        foreach (var row in _rows)
        {
            row.Entry.Enabled = row.Enabled.IsChecked == true;
        }
        var errors = ModProfileService.ValidateModGraph(mods);
        if (errors.Count == 0)
        {
            _dependencyStatus.Foreground = GreenFg;
            _dependencyStatus.Text = "Dependencies: OK";
        }
        else
        {
            _dependencyStatus.Foreground = AmberFg;
            _dependencyStatus.Text = "Dependency warnings:\n- " + string.Join("\n- ", errors);
        }
    }

    private void MoveRow(ModEntry entry, int offset)
    {
        var index = _rows.FindIndex(row => ReferenceEquals(row.Entry, entry));
        var target = index + offset;
        if (index < 0 || target < 0 || target >= _rows.Count)
            return;
        (_rows[index], _rows[target]) = (_rows[target], _rows[index]);
        for (var i = 0; i < _rows.Count; i++)
            _rows[i].Entry.LoadOrder = i;
        RebuildModList();
    }

    /// <summary>Confirm, then delete the mod's source folder and drop it from the list. The server clears its
    /// deployed copy on the next restart. The file delete is best-effort, a failure still removes the row.</summary>
    private void DeleteRow(ModEntry entry)
    {
        if (ChoiceDialog.Show(this, Strings.Mods_DeleteTitle,
            string.Format(Strings.Mods_DeleteBody, ModLabel(entry)), Strings.Mods_DeleteButton, Strings.Common_Cancel) != 0)
            return;
        try
        {
            if (!_modService.MoveModFolderToRecycleBin(FolderOf(entry)))
            {
                ChoiceDialog.Show(this, "Mod is not available",
                    "The mod folder could not be found or moved to the Recycle Bin.", Strings.Common_OK);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, Strings.Mods_DeleteFailedTitle,
                string.Format(Strings.Mods_DeleteFailedBody, ex.Message), Strings.Common_OK);
        }
        _rows.RemoveAll(r => ReferenceEquals(r.Entry, entry));
        RebuildModList();
        RefreshWarning();
    }

    /// <summary>The folder under Mods\Workshop for this entry: the WorkshopId for a downloaded mod, else the
    /// scanned FolderName for a dropped-in one.</summary>
    private static string FolderOf(ModEntry entry) => entry.WorkshopId.Length > 0 ? entry.WorkshopId : entry.FolderName;

    private static string ModLabel(ModEntry entry) =>
        entry.ModName.Length > 0 ? entry.ModName
        : entry.WorkshopId.Length > 0 ? entry.WorkshopId
        : entry.FolderName.Length > 0 ? entry.FolderName
        : Strings.Mods_ThisModFallback;

    /// <summary>Rescan the loose-paks folder and rebuild its toggle list.</summary>
    private void RebuildLoosePakList()
    {
        _loosePakPanel.Children.Clear();
        var mods = _modService.ScanLoosePaks();
        if (mods.Count == 0)
        {
            _loosePakPanel.Children.Add(new TextBlock
            {
                Text = Strings.Mods_LoosePakEmpty,
                Foreground = Muted, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        foreach (var mod in mods)
        {
            var count = mod.Files.Count;
            var check = new CheckBox
            {
                Content = string.Format(count == 1 ? Strings.Mods_LoosePakLabelSingular : Strings.Mods_LoosePakLabelPlural, mod.BaseName, count),
                IsChecked = mod.Enabled, Foreground = Fg, Margin = new Thickness(0, 4, 0, 0),
            };
            // Click fires only on user interaction, not the programmatic IsChecked above, so there's no toggle loop.
            check.Click += (_, _) => ToggleLoosePak(mod, check.IsChecked == true);
            _loosePakPanel.Children.Add(check);
        }
    }

    /// <summary>Enable/disable a loose pak by renaming its files, then rescan (the file names just changed).</summary>
    private void ToggleLoosePak(LoosePakMods.LoosePakMod mod, bool enable)
    {
        try
        {
            _modService.SetLoosePakEnabled(mod, enable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(this, Strings.Mods_ChangeModFailedTitle,
                string.Format(enable ? Strings.Mods_EnablePakFailed : Strings.Mods_DisablePakFailed, mod.BaseName, ex.Message), Strings.Common_OK);
        }
        Dispatcher.BeginInvoke(RebuildLoosePakList);
    }

    private void RefreshUe4ssState()
    {
        _ue4ss = _modService.DetectUe4ss();
        _customUe4ssLoads = _modService.CustomUe4ssLoads;
    }

    /// <summary>Two live copies of UE4SS crash the server on launch. Shown when the panel opens and again on Save,
    /// which is the last point the launcher sees before the user starts the server.</summary>
    private void WarnOnUe4ssConflict()
    {
        if (_ue4ss == Ue4ssInstall.Both)
            ChoiceDialog.Show(this, Strings.Mods_Ue4ssConflictTitle, Strings.Mods_Ue4ssConflictBody, Strings.Common_OK);
    }

    private void OnOpenUe4ss()
    {
        if (!_modService.OpenUe4ssModsFolder())
            ChoiceDialog.Show(this, Strings.Mods_Ue4ssNotInstalledTitle,
                $"{Strings.Mods_Ue4ssNotInstalledBody}\n\n{Strings.Mods_Ue4ssNotInstalledManual}", Strings.Common_OK);
    }

    private static Border Separator() => new()
    {
        Height = 1, Background = Theme.Divider, Margin = new Thickness(0, 18, 0, 0),
    };

    private void RefreshWarning()
    {
        var needsAccount = _modsEnabled.IsChecked == true
            && string.IsNullOrWhiteSpace(_username.Text)
            && _rows.Any(r => r.Enabled.IsChecked == true && r.Entry.WorkshopId.Length > 0);
        _noAccountWarning.Visibility = needsAccount ? Visibility.Visible : Visibility.Collapsed;

        // A hand-installed UE4SS reads its own Mods folder, but the SERVER deploys Workshop mods into
        // Mods\NativeMods\UE4SS\Mods regardless, so enabled Workshop mods silently never load. Warned per mod
        // list rather than per mod: a mod that hasn't been downloaded yet has no Info.json to read a rule Type
        // from, and that fresh-add case is exactly when the user needs telling. Requires the hand install to
        // actually load, since a disabled one means no UE4SS is running and the banner's reason would be wrong.
        var customOnly = _modsEnabled.IsChecked == true
            && _ue4ss == Ue4ssInstall.Custom && _customUe4ssLoads
            && _rows.Any(r => r.Enabled.IsChecked == true);
        _customUe4ssWarning.Visibility = customOnly ? Visibility.Visible : Visibility.Collapsed;
    }

    // --- small dark-theme builders (mirrors DiscordDialog) ---
    private static Button ButtonWithTooltip(Button button, string tooltip)
    {
        button.ToolTip = tooltip;
        return button;
    }

    private static TextBox RowField(string value) => new()
    {
        Text = value, Background = FieldBg, Foreground = Fg, BorderBrush = FieldBorder,
        Padding = new Thickness(4, 3, 4, 3), CaretBrush = Caret, VerticalAlignment = VerticalAlignment.Center,
    };

    private static CheckBox Check(string text, bool value) => new()
    {
        Content = text, IsChecked = value, Foreground = Fg, Margin = new Thickness(0, 6, 0, 0),
    };

    // A neutral grey info box, deliberately DISTINCT from the amber DarkControls.Note. Named InfoNote (not
    // Note) so it doesn't shadow / get mistaken for the shared amber one.
    private static Border InfoNote(string text) => new()
    {
        Background = Theme.Inset,
        Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 6, 0, 0),
        Child = new TextBlock { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap },
    };

    private static Border Warning(string text) => new()
    {
        Background = Theme.BannerBg,
        Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed,
        Child = new TextBlock { Text = text, Foreground = Theme.BannerFg, TextWrapping = TextWrapping.Wrap },
    };

    private static Grid ListHeader()
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        // Column widths MUST match BuildRow's grid exactly, so the headers line up over the row cells.
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        AddHeaderCell(grid, 0, Strings.Mods_ColOn);
        AddHeaderCell(grid, 1, Strings.Mods_ColName);
        AddHeaderCell(grid, 2, Strings.Mods_ColId);
        AddHeaderCell(grid, 3, Strings.Mods_ColNote);
        var forceHeader = new TextBlock
        {
            Text = Strings.Mods_ColForce, Foreground = Muted, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(6, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = Strings.Mods_ForceHeaderTip,
        };
        Grid.SetColumn(forceHeader, 4);
        grid.Children.Add(forceHeader);
        var orderHeader = new TextBlock
        {
            Text = "Order",
            Foreground = Muted,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(orderHeader, 5);
        grid.Children.Add(orderHeader);
        var syncHeader = new TextBlock
        {
            Text = "Client",
            Foreground = Muted,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = "Include this mod in local Palworld client synchronization.",
        };
        Grid.SetColumn(syncHeader, 6);
        grid.Children.Add(syncHeader);
        AddHeaderCell(grid, 7, "Installed");
        return grid;
    }

    private static void AddHeaderCell(Grid grid, int column, string text)
    {
        var cell = new TextBlock { Text = text, Foreground = Muted, FontWeight = FontWeights.SemiBold, Margin = new Thickness(column == 0 ? 0 : 6, 0, 6, 0) };
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    private static TextBlock Link(string prefix, string url, string linkText, string suffix)
    {
        var block = new TextBlock { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        block.Inlines.Add(prefix);
        var link = new Hyperlink(new Run(linkText)) { NavigateUri = new Uri(url), Foreground = LinkFg };
        link.RequestNavigate += (_, e) => { OpenUrl(e.Uri.AbsoluteUri); e.Handled = true; };
        block.Inlines.Add(link);
        block.Inlines.Add(suffix);
        return block;
    }

    /// <summary>A clickable text link that runs an action (not a URL), for in-dialog affordances.</summary>
    private static TextBlock LinkButton(string text, Action onClick)
    {
        var block = new TextBlock { Margin = new Thickness(0, 4, 0, 0) };
        var link = new Hyperlink(new Run(text)) { Foreground = LinkFg };
        link.Click += (_, _) => onClick();
        block.Inlines.Add(link);
        return block;
    }
}
