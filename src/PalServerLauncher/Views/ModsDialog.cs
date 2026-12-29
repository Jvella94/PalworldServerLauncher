using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PalServerLauncher.Config;
using PalServerLauncher.Core;
using PalServerLauncher.Localization;
using PalServerLauncher.Rest;
using PalServerLauncher.Logging;
using static PalServerLauncher.Views.DarkControls;

namespace PalServerLauncher.Views;

/// <summary>
/// Mod management page. Changes to tracked mods and settings are saved explicitly.
/// </summary>
public sealed class ModsDialog : UserControl
{
    private static readonly Brush RowBorder = Theme.Divider;
    private static readonly Brush GreenFg = Theme.Success;
    private static readonly Brush AmberFg = Theme.Warning;
    private static readonly Brush RedFg = Theme.Error;

    private readonly LauncherConfig _config;
    private readonly Logger _logger;
    private readonly ModService _modService;
    private readonly Func<string, string, Task<bool>> _connectSteam;
    private readonly Func<string, Task<bool>> _checkLogin;
    private readonly Func<Task> _updateWorkshopMods;
    private readonly Func<ModEntry, string, Task>? _updateLinkedWorkshopMod;
    private readonly Window _owner;
    private readonly Action _saved;
    private readonly Action _cancelled;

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
    private readonly TextBlock _ue4ssStatus;
    private readonly TextBlock _palSchemaStatus;
    // Cached rather than re-read, because RefreshWarning runs on every keystroke in the username box. Refreshed
    // wherever the dialog itself can change what's on disk, which is adding a mod and scanning the folder.
    private Ue4ssInstall _ue4ss;
    private bool _customUe4ssLoads;
    private readonly TextBox _customModsDirectory;
    private string _nexusApiKey;
    private readonly TextBox _nexusModId;
    private readonly TextBox _librarySearch;
    private readonly ComboBox _sourceFilter;
    private readonly ComboBox _stateFilter;
    private readonly TextBlock _pendingStatus;
    private readonly TextBlock _operationStatus;
    private readonly List<ModRow> _rows = new();
    private readonly ModConfigService _modConfigService;
    private bool _remoteUpdateInProgress;
    private bool _nexusInstallInProgress;
    internal Func<string, NexusModsClient> NexusClientFactory { get; set; } = key => new NexusModsClient(key);
    internal Action? SaveRemoteUpdate { get; set; }
    internal Action? SaveSettings { get; set; }
    internal Func<string, bool>? ConfirmUnsavedChanges { get; set; }

    private sealed class ModRow
    {
        public required ModEntry Entry;
        public required CheckBox Enabled;
        public required CheckBox SyncLocal;
        public required CheckBox ClientOnly;
        public required TextBlock Name;
        public required TextBlock Installed;
        public required Border Panel;
    }

    public ModsDialog(Window owner, LauncherConfig config, Logger logger, ModService modService, Func<string, string, Task<bool>> connectSteam, Func<string, Task<bool>> checkLogin, Func<Task> updateWorkshopMods, Action saved, Action cancelled, Func<ModEntry, string, Task>? updateLinkedWorkshopMod = null)
    {
        _owner = owner;
        _saved = saved;
        _cancelled = cancelled;
        _config = config;
        _nexusApiKey = config.NexusApiKey.Trim();
        _logger = logger;
        _modService = modService;
        _modConfigService = new ModConfigService(modService);
        _ue4ssStatus = new TextBlock { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        _palSchemaStatus = new TextBlock { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        RefreshUe4ssState();
        _connectSteam = connectSteam;
        _checkLogin = checkLogin;
        _updateWorkshopMods = updateWorkshopMods;
        _updateLinkedWorkshopMod = updateLinkedWorkshopMod;

        var stack = new StackPanel { Margin = new Thickness(0, 0, 8, 16) };
        stack.Children.Add(new TextBlock
        {
            Text = Strings.Mods_Title, Foreground = Fg, FontSize = 18,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8),
        });

        stack.Children.Add(new TextBlock
        {
            Text = Strings.Mods_Disclaimer,
            Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        });

        _modsEnabled = Check(Strings.Mods_EnableMods, config.ModsEnabled);
        _modsEnabled.Checked += (_, _) => RefreshWarning();
        _modsEnabled.Unchecked += (_, _) => RefreshWarning();
        _modsEnabled.Checked += (_, _) => RefreshPendingStatus();
        _modsEnabled.Unchecked += (_, _) => RefreshPendingStatus();
        var syncGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        syncGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        syncGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var serverSync = new StackPanel();
        serverSync.Children.Add(_modsEnabled);
        _syncWorkshopOnLaunch = Check("Sync Workshop mods on server launch", config.SyncWorkshopModsOnLaunch);
        _syncWorkshopOnLaunch.ToolTip = "When on, server starts check Steam Workshop and resync tracked mods. When off, cached server mod files are used without contacting Steam.";
        _syncWorkshopOnLaunch.Checked += (_, _) => RefreshPendingStatus();
        _syncWorkshopOnLaunch.Unchecked += (_, _) => RefreshPendingStatus();
        serverSync.Children.Add(_syncWorkshopOnLaunch);
        Grid.SetColumn(serverSync, 0);

        var localSync = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        _syncModsToLocalClient = Check("Sync selected mods to local client", config.SyncModsToLocalClient);
        _syncModsToLocalClient.ToolTip = "Copies each mod marked Client to a local Palworld install.";
        _syncModsToLocalClient.Checked += (_, _) => RefreshPendingStatus();
        _syncModsToLocalClient.Unchecked += (_, _) => RefreshPendingStatus();
        localSync.Children.Add(_syncModsToLocalClient);
        localSync.Children.Add(new TextBlock
        {
            Text = "Local Palworld client folder",
            Foreground = Muted,
            Margin = new Thickness(0, 6, 0, 2),
        });
        _localClientModsDirectory = Field(config.LocalClientModsDirectory);
        _localClientModsDirectory.ToolTip = "A local Palworld install folder or direct ~mods folder.";
        _localClientModsDirectory.TextChanged += (_, _) => RefreshPendingStatus();
        localSync.Children.Add(_localClientModsDirectory);
        Grid.SetColumn(localSync, 1);

        syncGrid.Children.Add(serverSync);
        syncGrid.Children.Add(localSync);
        syncGrid.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 620;
            Grid.SetColumnSpan(serverSync, narrow ? 2 : 1);
            Grid.SetColumn(localSync, narrow ? 0 : 1);
            Grid.SetColumnSpan(localSync, narrow ? 2 : 1);
            Grid.SetRow(localSync, narrow ? 1 : 0);
            localSync.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
        };
        stack.Children.Add(syncGrid);

        stack.Children.Add(Header("Custom mods directory"));
        stack.Children.Add(new TextBlock
        {
            Text = "Optional source directory override for generic/dropped-in mods. Leave blank to use the server's normal Mods folder.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _customModsDirectory = Field(config.CustomModsDirectory);
        _customModsDirectory.TextChanged += (_, _) => RefreshPendingStatus();
        stack.Children.Add(_customModsDirectory);

        stack.Children.Add(Separator());
        stack.Children.Add(Header("Mod sources"));
        var sourceTabs = new TabControl
        {
            Margin = new Thickness(0, 6, 0, 0),
            Background = Theme.Inset,
            ItemContainerStyle = (Style)Application.Current.FindResource("DarkTabItem"),
        };
        var workshopPanel = new StackPanel { Margin = new Thickness(10) };
        workshopPanel.Children.Add(Header("Steam Workshop"));
        _steamStatus = new TextBlock { Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        workshopPanel.Children.Add(_steamStatus);

        // Build the connect panel first so the "different account" link can reference it (assigned field).
        _connectPanel = new StackPanel();
        _connectPanel.Children.Add(InfoNote(Strings.Mods_SteamAccountNote));
        _username = Field(config.SteamUsername);
        _username.TextChanged += (_, _) => RefreshWarning();
        _username.TextChanged += (_, _) => RefreshPendingStatus();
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
        workshopPanel.Children.Add(_differentAccountLink);
        workshopPanel.Children.Add(_connectPanel);

        // --- Steam Workshop mod add/update controls ---
        workshopPanel.Children.Add(Link(Strings.Mods_BrowsePrefix, "https://steamcommunity.com/app/1623730/workshop/", Strings.Mods_BrowseLinkText, Strings.Mods_BrowseSuffix));
        _addInput = Field("");
        _addButton = ButtonWithTooltip(
            MakeButton(Strings.Mods_AddButton, () => _ = OnAddMod()),
            "Add a Steam Workshop mod by Workshop id or URL.");
        var addRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_addInput, 0);
        _addButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_addButton, 1);
        var scanButton = MakeButton(Strings.Mods_ScanFolderButton, OnScanFolder);
        var openButton = MakeButton(Strings.Mods_OpenModsFolderButton, () => _modService.OpenModsFolder());
        scanButton.ToolTip = "Scan Mods\\Workshop for dropped-in mods with a readable Info.json.";
        openButton.ToolTip = "Open the server's Workshop mods folder in Explorer.";
        addRow.Children.Add(_addInput);
        addRow.Children.Add(_addButton);
        workshopPanel.Children.Add(new TextBlock { Text = Strings.Mods_AddByIdLabel, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) });
        workshopPanel.Children.Add(addRow);
        var workshopActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        workshopActions.Children.Add(scanButton);
        workshopActions.Children.Add(openButton);
        workshopActions.Children.Add(ButtonWithTooltip(MakeButton("Update all", () => _ = OnUpdateAll()),
            "Download enabled Workshop mods now, create rollback snapshots, and resync the server."));
        workshopActions.Children.Add(ButtonWithTooltip(MakeButton("Rollback", OnRollbackMods),
            "Restore the latest pre-update snapshot for tracked Workshop mods."));
        SpaceButtons(workshopActions);
        workshopPanel.Children.Add(workshopActions);

        var profileButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Export profile", OnExportProfile),
            "Save the tracked mod list, enable states, load order, and dependencies to a JSON file."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Import profile", OnImportProfile),
            "Load a previously exported mod profile. This changes the tracked list after confirmation."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_CheckRemoteUpdatesButton, () => _ = OnCheckUpdates()),
            Strings.Mods_RemoteCheckTip));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Refresh directories", OnRefreshDirectories),
            "Discover newly added Workshop, loose Pak, UE4SS, and PalSchema mods from server directories."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton("Sync local client", OnSyncLocalClient),
            "Copy enabled Pak-family mod files into the configured local Palworld ~mods folder."));
        profileButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_ExportClientZipButton, OnExportClientModsZip),
            Strings.Mods_ExportClientZipTip));
        SpaceButtons(profileButtons);
        var nexusPanel = new StackPanel { Margin = new Thickness(10) };
        nexusPanel.Children.Add(new TextBlock
        {
            Text = "Nexus account and downloads",
            Foreground = Fg,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
        });
        nexusPanel.Children.Add(new TextBlock
        {
            Text = Strings.Mods_NexusKeyDescription,
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        var nexusRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        nexusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nexusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _nexusModId = Field("");
        _nexusModId.ToolTip = "Nexus Mods numeric mod id or full mod URL.";
        var nexusInstall = ButtonWithTooltip(MakeButton("Install Nexus mod", () => _ = OnInstallNexusMod()),
            Strings.Mods_NexusInstallTip);
        Grid.SetColumn(_nexusModId, 0);
        Grid.SetColumn(nexusInstall, 1);
        nexusRow.Children.Add(_nexusModId);
        nexusRow.Children.Add(nexusInstall);
        nexusPanel.Children.Add(nexusRow);
        var nexusButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton("Browse Nexus", () => OpenUrl("https://www.nexusmods.com/palworld")),
            "Open the Palworld Nexus Mods catalog in your browser."));
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_NexusKeyButton, OnEditNexusKey),
            Strings.Mods_NexusKeyTip));
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_ValidateNexusKey, () => _ = OnValidateNexusKey()),
            Strings.Mods_ValidateNexusKeyTip));
        nexusButtons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_InstallArchive, OnInstallModZip),
            Strings.Mods_InstallArchiveTip));
        SpaceButtons(nexusButtons);
        nexusPanel.Children.Add(nexusButtons);

        var nexusTab = new TabItem { Header = Strings.Mods_ArchiveSources, Content = nexusPanel };
        sourceTabs.Items.Add(nexusTab);
        nexusTab.Loaded += (_, _) =>
        {
            if (ReferenceEquals(sourceTabs.SelectedItem, nexusTab))
                Dispatcher.BeginInvoke(FocusNexusInput);
        };
        nexusTab.GotFocus += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, nexusTab))
                _nexusModId.Focus();
        };
        sourceTabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Source, sourceTabs) && ReferenceEquals(sourceTabs.SelectedItem, nexusTab) && IsLoaded)
                Dispatcher.BeginInvoke(FocusNexusInput);
        };
        void FocusNexusInput()
        {
            if (ReferenceEquals(sourceTabs.SelectedItem, nexusTab) && nexusTab.IsVisible)
                _nexusModId.Focus();
        }

        var frameworksPanel = new StackPanel { Margin = new Thickness(10) };
        var frameworkActions = new WrapPanel();
        var frameworkUpdates = ButtonWithTooltip(MakeButton("Check for updates", () => _ = OnCheckFrameworkUpdates()),
            "Check Nexus for newer UE4SS and PalSchema primary files.");
        frameworkActions.Children.Add(frameworkUpdates);
        frameworkActions.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_OpenLoosePaksFolderButton, () => _modService.OpenLoosePaksFolder()),
            "Open the loose .pak/.utoc/.ucas mod folder."));
        frameworkActions.Children.Add(ButtonWithTooltip(MakeButton(Strings.Mods_OpenUe4ssFolderButton, OnOpenUe4ss),
            "Open the active UE4SS Mods folder, or report when UE4SS is not installed."));
        frameworkActions.Children.Add(ButtonWithTooltip(MakeButton("Open PalSchema folder", () => _modService.OpenPalSchemaFolder()),
            "Open the PalSchema content folder in Explorer."));
        frameworkActions.Children.Add(ButtonWithTooltip(
            MakeButton(Strings.Mods_FrameworkLogsButton, () => _ = ShowFrameworkLogsAsync()),
            Strings.Mods_FrameworkLogsTip));
        SpaceButtons(frameworkActions);
        frameworksPanel.Children.Add(frameworkActions);
        frameworksPanel.Children.Add(Header("UE4SS"));
        frameworksPanel.Children.Add(new TextBlock
        {
            Text = "Choose one UE4SS installation source. Do not install or load both a Workshop copy and a hand-installed copy.",
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        frameworksPanel.Children.Add(_ue4ssStatus);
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
        ue4ssButtons.Children.Add(ButtonWithTooltip(MakeButton("Remove", OnRemoveUe4ss),
            "Remove a detected hand-installed or deployed UE4SS framework."));
        SpaceButtons(ue4ssButtons);
        frameworksPanel.Children.Add(ue4ssButtons);

        frameworksPanel.Children.Add(Separator());
        frameworksPanel.Children.Add(Header("PalSchema"));
        frameworksPanel.Children.Add(_palSchemaStatus);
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
        palSchemaButtons.Children.Add(ButtonWithTooltip(MakeButton("Remove", OnRemovePalSchema),
            "Remove the PalSchema framework DLLs and content folders."));
        SpaceButtons(palSchemaButtons);
        frameworksPanel.Children.Add(palSchemaButtons);
        sourceTabs.Items.Add(new TabItem { Header = "Frameworks", Content = frameworksPanel });

        sourceTabs.Items.Add(new TabItem { Header = "Steam Workshop", Content = workshopPanel });
        stack.Children.Add(sourceTabs);

        _operationStatus = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            Text = "Ready.",
        };
        stack.Children.Add(_operationStatus);

        _noAccountWarning = Warning(Strings.Mods_NoAccountWarning);
        stack.Children.Add(_noAccountWarning);

        _customUe4ssWarning = Warning(Strings.Mods_CustomUe4ssLocationWarning);
        stack.Children.Add(_customUe4ssWarning);

        stack.Children.Add(Separator());
        stack.Children.Add(Header("Installed Mod Library"));
        stack.Children.Add(profileButtons);
        var libraryControls = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        libraryControls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        libraryControls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        libraryControls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        _librarySearch = Field("");
        _librarySearch.ToolTip = "Search mod name, package, source, or id.";
        _librarySearch.TextChanged += (_, _) => RebuildModList();
        Grid.SetColumn(_librarySearch, 0);
        _sourceFilter = new ComboBox { Margin = new Thickness(8, 0, 0, 0) };
        foreach (var source in new[] { "All sources", "Steam", "Nexus", "ZIP", "RAR", "7Z", "LoosePak", "UE4SS", "PalSchema", "Local" })
            _sourceFilter.Items.Add(source);
        _sourceFilter.SelectedIndex = 0;
        _sourceFilter.SelectionChanged += (_, _) => RebuildModList();
        Grid.SetColumn(_sourceFilter, 1);
        _stateFilter = new ComboBox { Margin = new Thickness(8, 0, 0, 0) };
        foreach (var state in new[] { "Any state", "Enabled", "Disabled", "Client sync" })
            _stateFilter.Items.Add(state);
        _stateFilter.SelectedIndex = 0;
        _stateFilter.SelectionChanged += (_, _) => RebuildModList();
        Grid.SetColumn(_stateFilter, 2);
        libraryControls.Children.Add(_librarySearch);
        libraryControls.Children.Add(_sourceFilter);
        libraryControls.Children.Add(_stateFilter);
        stack.Children.Add(libraryControls);

        var bulk = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        bulk.Children.Add(MakeButton("Enable all", () => SetAllRowsEnabled(true)));
        bulk.Children.Add(MakeButton("Disable all", () => SetAllRowsEnabled(false)));
        SpaceButtons(bulk);
        stack.Children.Add(bulk);

        var library = new StackPanel { MinWidth = 898 };
        library.Children.Add(ListHeader());
        _modListPanel = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        library.Children.Add(_modListPanel);
        var libraryViewer = new ScrollViewer
        {
            Content = library,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        stack.Children.Add(libraryViewer);
        _dependencyStatus = new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = Muted,
            TextWrapping = TextWrapping.Wrap,
            ToolTip = "Shows missing dependencies and dependency cycles for enabled mods.",
        };
        stack.Children.Add(_dependencyStatus);
        _pendingStatus = new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = AmberFg,
            TextWrapping = TextWrapping.Wrap,
        };
        RefreshPendingStatus();

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Common_Save, OnSave),
            "Save mod selections, profiles, and sync settings; changes deploy on the next server start."));
        buttons.Children.Add(ButtonWithTooltip(MakeButton(Strings.Common_Cancel, _cancelled),
            "Discard unsaved mod settings."));
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(_pendingStatus);
        footer.Children.Add(buttons);

        foreach (var entry in config.Mods)
        {
            var editable = entry.Clone();
            if (FindLoosePak(editable) is { } pak)
                editable.Enabled = pak.Enabled;
            _rows.Add(BuildRow(editable));
        }
        RebuildModList();
        ShowSteamState(string.IsNullOrWhiteSpace(config.SteamUsername) ? SteamUi.NotSignedIn : SteamUi.Checking);
        RefreshWarning();
        Loaded += OnFirstLoaded;

        var layout = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var pageViewer = new ScrollViewer
        {
            Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        libraryViewer.PreviewMouseWheel += (_, e) =>
        {
            pageViewer.ScrollToVerticalOffset(pageViewer.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        layout.Children.Add(pageViewer);
        Content = layout;
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        WarnOnUe4ssConflict();
        await CheckLoginOnOpenAsync();
    }

    private async Task OnConnectSteam()
    {
        var username = _username.Text.Trim();
        _logger.Action("Steam Workshop account connection requested.");
        if (username.Length == 0)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_EnterUsernameTitle, Strings.Mods_EnterUsernameBody, Strings.Common_OK);
            return;
        }

        var password = PasswordPromptDialog.Show(_owner, username);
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
            _logger.Info(ok ? "Steam Workshop account connection succeeded." : "Steam Workshop account connection failed.");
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
        _logger.Action(id is null ? "Add mod requested with an invalid Workshop ID." : $"Add mod requested for Workshop ID {id}.");
        if (id is null)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_InvalidIdTitle,
                Strings.Mods_InvalidIdBody, Strings.Common_OK);
            return;
        }
        if (_rows.Any(r => r.Entry.WorkshopId == id))
        {
            ChoiceDialog.Show(_owner, Strings.Mods_AlreadyAddedTitle, Strings.Mods_AlreadyAddedBody, Strings.Common_OK);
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
                        var choice = ChoiceDialog.Show(_owner, Strings.Mods_NotPalworldTitle,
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
            _logger.Info($"Mod {id} added to the mod profile.");
        }
        finally
        {
            _addButton.IsEnabled = true;
            _addButton.Content = Strings.Mods_AddButton;
        }
    }

    private void OnScanFolder()
    {
        _logger.Action("Mod folder scan requested.");
        OnRefreshDirectories();
    }

    private void OnRefreshDirectories()
    {
        var added = 0;
        foreach (var discovered in _modService.ScanDetectedModEntries())
        {
            var alreadyTracked = _rows.Any(row =>
                (discovered.WorkshopId.Length > 0
                    && row.Entry.WorkshopId.Equals(discovered.WorkshopId, StringComparison.OrdinalIgnoreCase))
                || (discovered.PackageName.Length > 0
                    && row.Entry.PackageName.Equals(discovered.PackageName, StringComparison.OrdinalIgnoreCase))
                || (discovered.FolderName.Length > 0
                    && row.Entry.FolderName.Equals(discovered.FolderName, StringComparison.OrdinalIgnoreCase)));
            if (alreadyTracked)
                continue;

            discovered.LoadOrder = _rows.Count;
            discovered.TimeInstalled = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _rows.Add(BuildRow(discovered));
            added++;
        }

        foreach (var row in _rows)
            UpdateModName(row.Name, row.Entry);
        RebuildModList();
        RefreshUe4ssState();
        RefreshFrameworkStatus();
        RefreshWarning();
        RefreshPendingStatus();

        var message = added == 0
            ? "No new mods were found. Existing tracked and discovered mods remain unchanged."
            : $"Discovered {added} new mod(s). Review and save to keep them in the tracked list.";
        _operationStatus.Text = message;
        ChoiceDialog.Show(_owner, "Directory refresh complete", message, Strings.Common_OK);
    }

    private void OnExportProfile()
    {
        _logger.Action("Mod profile export requested.");
        var entries = _rows.Select(row => row.Entry).ToList();
        for (var i = 0; i < entries.Count; i++)
            entries[i].LoadOrder = i;

        var dialog = new SaveFileDialog
        {
            Title = "Export mod profile",
            Filter = "Mod profile (*.json)|*.json",
            FileName = "palworld-mod-profile.json",
        };
        if (dialog.ShowDialog(_owner) != true)
        {
            _logger.Action("Mod profile export canceled.");
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, ModProfileService.Export(
                _modsEnabled.IsChecked == true, entries));
            _logger.Info("Mod profile exported.");
            ChoiceDialog.Show(_owner, "Profile exported", "The mod profile was exported.", Strings.Common_OK);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(_owner, "Export failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnImportProfile()
    {
        _logger.Action("Mod profile import requested.");
        var dialog = new OpenFileDialog
        {
            Title = "Import mod profile",
            Filter = "Mod profile (*.json)|*.json",
            Multiselect = false,
        };
        if (dialog.ShowDialog(_owner) != true)
        {
            _logger.Action("Mod profile import canceled.");
            return;
        }

        try
        {
            if (!ModProfileService.TryImport(File.ReadAllText(dialog.FileName), out var profile, out var error))
            {
                ChoiceDialog.Show(_owner, "Profile could not be imported", error, Strings.Common_OK);
                return;
            }

            _modsEnabled.IsChecked = profile.ModsEnabled;
            _rows.Clear();
            foreach (var mod in profile.Mods.OrderBy(mod => mod.LoadOrder))
                _rows.Add(BuildRow(mod));
            RebuildModList();
            RefreshUe4ssState();
            RefreshWarning();
            _logger.Info("Mod profile imported.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(_owner, "Profile could not be imported", ex.Message, Strings.Common_OK);
        }
    }

    private void OnEditNexusKey()
    {
        var value = NexusKeyDialog.Show(_owner, _nexusApiKey);
        if (value is null)
            return;
        _nexusApiKey = value;
        RefreshPendingStatus();
    }

    private async Task OnValidateNexusKey()
    {
        if (string.IsNullOrWhiteSpace(_nexusApiKey))
        {
            ChoiceDialog.Show(_owner, Strings.Mods_NexusKeyTitle, Strings.Mods_NexusKeyRequired, Strings.Common_OK);
            return;
        }

        try
        {
            using var client = NexusClientFactory(_nexusApiKey);
            var valid = await client.ValidateApiKeyAsync();
            ChoiceDialog.Show(_owner, Strings.Mods_ValidateNexusKey,
                valid ? Strings.Mods_NexusKeyValid : string.Format(Strings.Mods_NexusKeyInvalid, client.LastError),
                Strings.Common_OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_ValidateNexusKey,
                string.Format(Strings.Mods_NexusKeyInvalid, ex.Message), Strings.Common_OK);
        }
    }

    private async Task OnCheckFrameworkUpdates()
    {
        _logger.Action("UE4SS and PalSchema framework update check requested.");
        if (string.IsNullOrWhiteSpace(_nexusApiKey))
        {
            ChoiceDialog.Show(_owner, "Nexus API key required",
                "Enter a Nexus Mods API key to check UE4SS and PalSchema updates.", Strings.Common_OK);
            return;
        }

        try
        {
            var messages = new List<string>();
            using var client = NexusClientFactory(_nexusApiKey);
            await CheckFrameworkUpdate(client, "UE4SS", LauncherConfig.Ue4ssNexusModId,
                _config.Ue4ssNexusFileId, _config.Ue4ssNexusVersion,
                _modService.DetectUe4ss() != Ue4ssInstall.None, messages);
            await CheckFrameworkUpdate(client, "PalSchema", LauncherConfig.PalSchemaNexusModId,
                _config.PalSchemaNexusFileId, _config.PalSchemaNexusVersion,
                _modService.PalSchemaInstalled, messages);
            _config.Save();
            RefreshFrameworkStatus();
            ChoiceDialog.Show(_owner, "Framework update check",
                messages.Count > 0 ? string.Join("\n", messages) : "No framework updates were detected.",
                Strings.Common_OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
            or UnauthorizedAccessException or JsonException or InvalidOperationException or TaskCanceledException)
        {
            ChoiceDialog.Show(_owner, "Framework update check failed", ex.Message, Strings.Common_OK);
        }
    }

    private static async Task CheckFrameworkUpdate(
        NexusModsClient client,
        string name,
        long modId,
        long installedFileId,
        string installedVersion,
        bool manuallyInstalled,
        ICollection<string> messages)
    {
        var files = await client.GetFilesAsync(modId);
        var latest = NexusModsClient.SelectReleaseFiles(files).FirstOrDefault();
        if (latest is null)
        {
            messages.Add($"{name}: Nexus returned no primary file.");
            return;
        }
        if (installedFileId == 0)
        {
            var latestLabel = latest.Version.Length > 0 ? latest.Version : latest.FileId.ToString();
            messages.Add(manuallyInstalled
                ? $"{name}: manual install detected; latest Nexus file is {latestLabel}; exact installed Nexus version could not be identified."
                : $"{name}: latest Nexus file is {latestLabel}; installed Nexus version is unknown.");
        }
        else if (NexusModsClient.IsReleaseUpdateAvailable(installedFileId, installedVersion, files))
        {
            var installedLabel = installedVersion.Length > 0 ? installedVersion : $"file {installedFileId}";
            var latestLabel = latest.Version.Length > 0 ? latest.Version : $"file {latest.FileId}";
            messages.Add($"{name}: update available - installed {installedLabel}, latest {latestLabel}.");
        }
        else
        {
            var latestLabel = latest.Version.Length > 0 ? latest.Version : $"file {latest.FileId}";
            messages.Add($"{name}: up to date ({latestLabel}).");
        }
    }

    private async Task OnCheckUpdates()
    {
        _logger.Action("Mod update check requested.");
        var available = new List<string>();
        var unavailable = new List<string>();
        var checkedCount = 0;
        var hasNexus = !string.IsNullOrWhiteSpace(_nexusApiKey) && _rows.Any(row =>
            RemoteModSource.TryParse(RemoteModSource.GetUrl(row.Entry), out var source)
            && source.Kind == RemoteModSourceKind.Nexus);
        using var nexus = hasNexus ? NexusClientFactory(_nexusApiKey) : null;
        Dictionary<long, long>? nexusUpdates = null;
        var nexusFiles = new Dictionary<long, (IReadOnlyList<NexusModFile> Files, long CheckedAt)>();
        var cacheChanged = false;
        if (nexus is not null)
        {
            try
            {
                var updates = await nexus.GetRecentlyUpdatedModsAsync();
                nexusUpdates = updates.GroupBy(update => update.ModId)
                    .ToDictionary(group => group.Key, group => group.Max(update => update.LatestFileUpdate));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or TaskCanceledException)
            {
                var warning = string.Format(Strings.Mods_NexusUpdateFeedFailed, ex.Message);
                _logger.Info(warning);
                unavailable.Add(warning);
            }
        }

        void SetNexusCheckpoint(ModEntry entry, long modId, long checkedAt)
        {
            entry.NexusUpdateCheckedModId = modId;
            entry.NexusUpdateCheckedAt = checkedAt;
            entry.NexusUpdateCheckedFileId = entry.NexusFileId;
            entry.NexusUpdateCheckedVersion = entry.NexusVersion;
            var original = _config.Mods.FirstOrDefault(mod => ReferenceIdsMatch(mod, entry));
            if (original is null
                || !RemoteModSource.TryParse(RemoteModSource.GetUrl(original), out var originalSource)
                || originalSource.Kind != RemoteModSourceKind.Nexus
                || !NexusModsClient.TryParseModId(originalSource.Url.AbsoluteUri, out var originalModId)
                || originalModId != modId
                || original.NexusFileId != entry.NexusFileId
                || !string.Equals(original.NexusVersion, entry.NexusVersion, StringComparison.Ordinal))
                return;
            original.NexusUpdateCheckedModId = entry.NexusUpdateCheckedModId;
            original.NexusUpdateCheckedAt = entry.NexusUpdateCheckedAt;
            original.NexusUpdateCheckedFileId = entry.NexusUpdateCheckedFileId;
            original.NexusUpdateCheckedVersion = entry.NexusUpdateCheckedVersion;
            cacheChanged = true;
        }

        foreach (var row in _rows)
        {
            var entry = row.Entry;
            var name = ModLabel(entry);
            if (!RemoteModSource.TryParse(RemoteModSource.GetUrl(entry), out var source))
            {
                unavailable.Add(string.Format(Strings.Mods_UpdateNoRemote, name));
                continue;
            }
            try
            {
                switch (source.Kind)
                {
                    case RemoteModSourceKind.Direct:
                        unavailable.Add($"{name}: {Strings.Mods_RemoteDirectManual}");
                        break;
                    case RemoteModSourceKind.Steam:
                    {
                        using var steam = new SteamWorkshopClient();
                        var id = RemoteModSource.GetWorkshopId(source.Url)!;
                        var details = await steam.GetDetailsAsync(id);
                        if (details is null || details.ConsumerAppId != SteamWorkshopClient.PalworldAppId)
                        {
                            unavailable.Add(string.Format(Strings.Mods_UpdateSteamUnavailable, name));
                            break;
                        }
                        checkedCount++;
                        var installed = entry.RemoteUpdated > 0 ? entry.RemoteUpdated
                            : entry.WorkshopId == id ? entry.TimeUpdated : 0;
                        if (installed == 0)
                            available.Add($"{name} (Steam: {Strings.Mods_RemoteUnversioned})");
                        else if (details.TimeUpdated > installed)
                            available.Add($"{name} (Steam)");
                        break;
                    }
                    case RemoteModSourceKind.Nexus:
                    {
                        if (string.IsNullOrWhiteSpace(_nexusApiKey))
                        {
                            unavailable.Add(string.Format(Strings.Mods_UpdateNexusKeyRequired, name));
                            break;
                        }
                        NexusModsClient.TryParseModId(source.Url.AbsoluteUri, out var modId);
                        var now = DateTimeOffset.UtcNow;
                        var latestUpdate = nexusUpdates is not null && nexusUpdates.TryGetValue(modId, out var latest)
                            ? latest : (long?)null;
                        var sameInstalledFile = entry.NexusFileId > 0
                            && entry.NexusUpdateCheckedFileId == entry.NexusFileId
                            && string.Equals(entry.NexusUpdateCheckedVersion, entry.NexusVersion, StringComparison.Ordinal);
                        if (nexusUpdates is not null && sameInstalledFile
                            && !NexusModsClient.ShouldFetchModFiles(modId, entry.NexusUpdateCheckedModId,
                                entry.NexusUpdateCheckedAt, latestUpdate, now))
                        {
                            checkedCount++;
                            break;
                        }
                        if (!nexusFiles.TryGetValue(modId, out var cachedFiles))
                        {
                            var checkedAt = now.ToUnixTimeSeconds() - 1;
                            cachedFiles = (await nexus!.GetFilesAsync(modId), checkedAt);
                            nexusFiles[modId] = cachedFiles;
                        }
                        var files = cachedFiles.Files;
                        var release = NexusModsClient.SelectReleaseFiles(files);
                        if (release.Count == 0)
                        {
                            unavailable.Add(string.Format(Strings.Mods_UpdateNexusUnavailable, name));
                            break;
                        }
                        checkedCount++;
                        if (entry.NexusFileId == 0)
                        {
                            available.Add($"{name} (Nexus: {Strings.Mods_RemoteUnversioned})");
                            SetNexusCheckpoint(entry, modId, 0);
                        }
                        else if (NexusModsClient.IsReleaseUpdateAvailable(entry.NexusFileId, entry.NexusVersion, files))
                        {
                            available.Add($"{name} (Nexus: {entry.NexusVersion} -> {release[0].Version})");
                            SetNexusCheckpoint(entry, modId, 0);
                        }
                        else
                            SetNexusCheckpoint(entry, modId, cachedFiles.CheckedAt);
                        break;
                    }
                    case RemoteModSourceKind.GitHub:
                    {
                        using var github = new GitHubModClient();
                        var release = await github.GetLatestReleaseAsync(source.Url, RemoteModSource.GetGitHubTagPrefix(entry), entry.RemoteAssetFilter);
                        if (release.Files.Count == 0)
                        {
                            unavailable.Add(string.Format(Strings.Mods_RemoteCheckUnavailable, name));
                            break;
                        }
                        checkedCount++;
                        if (string.IsNullOrWhiteSpace(entry.RemoteVersion))
                            available.Add($"{name} (GitHub: {Strings.Mods_RemoteUnversioned})");
                        else if (!entry.RemoteVersion.Equals(release.Version, StringComparison.OrdinalIgnoreCase))
                            available.Add($"{name} (GitHub: {entry.RemoteVersion} -> {release.Version})");
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or TaskCanceledException)
            {
                unavailable.Add($"{string.Format(Strings.Mods_RemoteCheckUnavailable, name)} {ex.Message}");
            }
        }

        if (cacheChanged)
        {
            try
            {
                if (SaveRemoteUpdate is null)
                    _config.SaveOrThrow();
                else
                    SaveRemoteUpdate();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var warning = string.Format(Strings.Mods_NexusUpdateCacheSaveFailed, ex.Message);
                _logger.Error(warning, ex);
                unavailable.Add(warning);
            }
        }

        var message = checkedCount == 0
            ? Strings.Mods_UpdateNoneChecked
            : available.Count == 0
            ? Strings.Mods_UpdateNoneDetected
            : $"{Strings.Mods_RemoteUpdatesFound}\n- {string.Join("\n- ", available)}";
        if (unavailable.Count > 0)
            message += $"\n\n{Strings.Mods_UpdateUnavailableList}\n- {string.Join("\n- ", unavailable)}";
        ChoiceDialog.Show(_owner, "Mod update check", message, Strings.Common_OK);
        RebuildModList();
    }

    private async Task OnUpdateAll()
    {
        _logger.Action("Update all Workshop mods requested.");
        if (ChoiceDialog.Show(_owner, "Update all Workshop mods",
            "Update enabled Steam Workshop mods now and resync their server files?",
            "Update", Strings.Common_Cancel) != 0)
            return;
        try
        {
            await _updateWorkshopMods();
            foreach (var row in _rows)
            {
                var original = _config.Mods.FirstOrDefault(mod => ReferenceIdsMatch(mod, row.Entry));
                if (original is null)
                    continue;
                row.Entry.TimeInstalled = original.TimeInstalled;
                UpdateInstalledDate(row.Installed, row.Entry);
            }
            ChoiceDialog.Show(_owner, "Workshop mods updated",
                "The Workshop update and mod-sync pipeline completed. Review the launcher log for per-mod results.",
                Strings.Common_OK);
        }
        catch (Exception ex)
        {
            ChoiceDialog.Show(_owner, "Workshop update failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnRollbackMods()
    {
        _logger.Action("Workshop mod rollback requested.");
        var available = _rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Entry.WorkshopId))
            .Where(row => _modService.ListModRollbacks(row.Entry.WorkshopId).Count > 0)
            .ToList();
        if (available.Count == 0)
        {
            ChoiceDialog.Show(_owner, "No rollback available",
                "Run Update all once to create rollback snapshots first.", Strings.Common_OK);
            return;
        }
        if (ChoiceDialog.Show(_owner, "Rollback Workshop mods",
            $"Restore the latest snapshot for {available.Count} Workshop mod(s)?",
            "Rollback", Strings.Common_Cancel) != 0)
            return;

        var restored = available.Count(row => _modService.RestoreLatestModRollback(row.Entry.WorkshopId));
        ChoiceDialog.Show(_owner, "Rollback complete",
            $"Restored {restored} of {available.Count} mod(s). Restart the server to apply the files.",
            Strings.Common_OK);
    }

    private void OnSyncLocalClient()
    {
        _logger.Action("Local client mod sync requested.");
        var directory = _localClientModsDirectory.Text.Trim();
        if (directory.Length == 0)
        {
            ChoiceDialog.Show(_owner, "Local client folder is missing",
                "Enter a Palworld install folder or direct ~mods folder first.", Strings.Common_OK);
            return;
        }
        var mods = _rows.Select(row =>
        {
            var mod = row.Entry.Clone();
            mod.Enabled = row.Enabled.IsChecked == true;
            mod.SyncToLocalClient = row.SyncLocal.IsChecked == true;
            mod.ClientOnly = row.ClientOnly.IsChecked == true;
            return mod;
        });
        var selected = ModService.SelectLocalClientMods(mods);
        var ok = _modService.SyncToLocalClientPaks(selected, directory);
        ChoiceDialog.Show(_owner, ok ? "Local client sync complete" : "Local client sync skipped",
            ok
                ? $"Enabled Pak-family mods were synced to {ModService.ResolveLocalClientPaksDirectory(directory)}."
                : Strings.Mods_ClientSyncFailedMessage,
            Strings.Common_OK);
    }

    private void OnExportClientModsZip()
    {
        _logger.Action("Client mods zip export requested.");
        var selected = ModService.SelectLocalClientMods(_rows.Select(row =>
        {
            var mod = row.Entry.Clone();
            mod.Enabled = row.Enabled.IsChecked == true;
            mod.SyncToLocalClient = row.SyncLocal.IsChecked == true;
            mod.ClientOnly = row.ClientOnly.IsChecked == true;
            return mod;
        }));
        if (selected.Count == 0)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_ExportClientZipNoneTitle, Strings.Mods_ExportClientZipNoneMessage, Strings.Common_OK);
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = Strings.Mods_ExportClientZipDialogTitle,
            Filter = "Zip archive (*.zip)|*.zip",
            FileName = "palworld-client-mods.zip",
        };
        if (dialog.ShowDialog(_owner) != true)
        {
            _logger.Action("Client mods zip export canceled.");
            return;
        }
        try
        {
            var files = _modService.ExportClientModsZip(selected, dialog.FileName);
            ChoiceDialog.Show(_owner, Strings.Mods_ExportClientZipDoneTitle,
                string.Format(Strings.Mods_ExportClientZipDoneMessage, selected.Count, files), Strings.Common_OK);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            _logger.Error($"Client mods zip export failed: {ex.Message}", ex);
            ChoiceDialog.Show(_owner, Strings.Mods_ExportClientZipFailedTitle, ex.Message, Strings.Common_OK);
        }
    }

    private void OnImportPalSchemaJson()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import PalSchema JSON content",
            Filter = "JSON content (*.json)|*.json",
            Multiselect = false,
        };
        if (dialog.ShowDialog(_owner) != true)
            return;
        if (!_modService.ImportPalSchemaJson(dialog.FileName))
        {
            ChoiceDialog.Show(_owner, "Import failed",
                "The selected PalSchema JSON file could not be imported.", Strings.Common_OK);
            return;
        }
        ChoiceDialog.Show(_owner, "PalSchema JSON imported",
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
        if (dialog.ShowDialog(_owner) != true)
            return;
        var ok = _modService.InstallUe4ssFrameworkZip(dialog.FileName);
        if (ok)
        {
            _config.Ue4ssNexusFileId = 0;
            _config.Ue4ssNexusVersion = "";
            _config.Ue4ssNexusUploadTimestamp = 0;
            _config.Save();
            RefreshUe4ssState();
            RefreshWarning();
        }
        ChoiceDialog.Show(_owner, ok ? "UE4SS framework installed" : "UE4SS install failed",
            ok ? "The UE4SS framework was extracted into the server files." : "The selected ZIP is not a recognized UE4SS package.",
            Strings.Common_OK);
    }

    private async Task OnInstallUe4ssFramework()
    {
        var modId = LauncherConfig.Ue4ssNexusModId;
        if (string.IsNullOrWhiteSpace(_nexusApiKey))
        {
            ChoiceDialog.Show(_owner, "Nexus API key required",
                "Enter a Nexus Mods API key before downloading UE4SS.", Strings.Common_OK);
            return;
        }

        try
        {
            using var client = NexusClientFactory(_nexusApiKey);
            var files = NexusModsClient.SelectReleaseFiles(await client.GetFilesAsync(modId));
            if (files.Count == 0)
            {
                ChoiceDialog.Show(_owner, "No UE4SS file found",
                    $"Nexus returned no downloadable files for mod {modId}.", Strings.Common_OK);
                return;
            }
            var file = SelectNexusFile(files);
            if (file is null)
                return;
            var link = await client.DownloadFileAsync(modId, file.FileId);
            var archive = link is null ? null : await client.DownloadUrlAsync(link);
            if (archive is null)
            {
                ChoiceDialog.Show(_owner, "UE4SS download failed",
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
                    _config.Ue4ssNexusFileId = file.FileId;
                    _config.Ue4ssNexusVersion = file.Version;
                    _config.Ue4ssNexusUploadTimestamp = file.UploadedTimestamp;
                    _config.Save();
                    RefreshUe4ssState();
                    RefreshWarning();
                }
                ChoiceDialog.Show(_owner, ok ? "UE4SS framework installed" : "UE4SS install failed",
                    ok ? "The UE4SS framework was downloaded and installed." : "The downloaded archive could not be installed.",
                    Strings.Common_OK);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
            or UnauthorizedAccessException or JsonException or InvalidOperationException or TaskCanceledException)
        {
            ChoiceDialog.Show(_owner, "UE4SS install failed", ex.Message, Strings.Common_OK);
        }
    }

    private async Task OnInstallNexusMod()
    {
        if (_nexusInstallInProgress)
            return;
        if (!NexusModsClient.TryParseModId(_nexusModId.Text, out var modId))
        {
            ChoiceDialog.Show(_owner, "Invalid Nexus mod id",
                "Enter a numeric Nexus mod id or a full Nexus Mods mod URL.", Strings.Common_OK);
            return;
        }
        if (string.IsNullOrWhiteSpace(_nexusApiKey))
        {
            ChoiceDialog.Show(_owner, "Nexus API key required",
                "Enter a Nexus Mods API key before installing mod files.", Strings.Common_OK);
            return;
        }
        var tracked = _rows.Where(row => RemoteModSource.TryParse(RemoteModSource.GetUrl(row.Entry), out var source)
            && source.Kind == RemoteModSourceKind.Nexus
            && NexusModsClient.TryParseModId(source.Url.AbsoluteUri, out var existingId) && existingId == modId)
            .Select(row => row.Entry).ToArray();

        _nexusInstallInProgress = true;
        var installedNames = new List<string>();
        try
        {
            using var client = NexusClientFactory(_nexusApiKey);
            var details = await client.GetModAsync(modId);
            var activeFiles = NexusModsClient.SelectActiveFiles(await client.GetFilesAsync(modId));
            var files = NexusModsClient.SelectUntrackedFiles(activeFiles, tracked.Select(entry => entry.NexusFileId));
            if (files.Count == 0)
            {
                if (activeFiles.Count > 0)
                {
                    _operationStatus.Text = Strings.Mods_NexusAllFilesTracked;
                    ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_NexusAllFilesTracked, Strings.Common_OK);
                    return;
                }
                _operationStatus.Text = $"Nexus mod {modId}: no downloadable files returned.";
                ChoiceDialog.Show(_owner, "No Nexus file found",
                    $"Nexus returned no downloadable files for mod {modId}.\n\n{client.LastError}", Strings.Common_OK);
                return;
            }
            var selectedFiles = SelectNexusFiles(files);
            if (selectedFiles is null)
                return;
            var downloads = await client.DownloadFilesAsync(modId, selectedFiles);
            foreach (var (file, fileName, archive) in downloads)
            {
                if (tracked.Length > 0 || installedNames.Count > 0)
                    _modService.ValidateAdditionalNexusArchive(archive, fileName, modId, file.FileId,
                        _rows.Select(row => row.Entry).ToArray());
                var entry = _modService.InstallNexusArchive(archive, fileName, modId, file.FileId);
                if (entry is null)
                {
                    var extension = Path.GetExtension(fileName);
                    throw new InvalidDataException(string.Format(Strings.Mods_NexusUnsupportedFile,
                        string.IsNullOrWhiteSpace(fileName) ? Strings.ServerCmd_UnknownName : Path.GetFileName(fileName),
                        string.IsNullOrWhiteSpace(extension) ? Strings.ServerCmd_UnknownName : extension));
                }
                entry.NexusFileId = file.FileId;
                entry.NexusVersion = file.Version;
                entry.NexusUploadTimestamp = file.UploadedTimestamp;
                entry.ModName = details?.Name.Length > 0
                    ? (files.Count > 1 || tracked.Length > 0 ? $"{details.Name} - {file.Name}" : details.Name)
                    : entry.ModName;
                entry.SyncToLocalClient = false;
                _rows.Add(BuildRow(entry));
                installedNames.Add(entry.ModName);
                RebuildModList();
            }
            ChoiceDialog.Show(_owner, "Nexus mod installed",
                string.Format(Strings.Mods_NexusBatchInstalled, string.Join("\n", installedNames)),
                Strings.Common_OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or TaskCanceledException)
        {
            var message = installedNames.Count == 0 ? ex.Message
                : string.Format(Strings.Mods_NexusPartialInstall, string.Join("\n", installedNames), ex.Message);
            _operationStatus.Text = message;
            ChoiceDialog.Show(_owner, "Nexus install failed", message, Strings.Common_OK);
        }
        finally
        {
            _nexusInstallInProgress = false;
        }
    }

    private NexusModFile? SelectNexusFile(IReadOnlyList<NexusModFile> files)
    {
        if (files.Count == 1)
            return files[0];
        var labels = files.Select(NexusFileLabel).ToArray();
        var selected = RemoteFileDialog.Show(_owner, labels);
        return selected is null ? null : files[selected.Value];
    }

    private IReadOnlyList<NexusModFile>? SelectNexusFiles(IReadOnlyList<NexusModFile> files)
    {
        if (files.Count == 1)
            return [files[0]];
        var selected = RemoteFileDialog.ShowMultiple(_owner, files.Select(NexusFileLabel).ToArray());
        return selected?.Select(index => files[index]).ToArray();
    }

    private static string NexusFileLabel(NexusModFile file) =>
        $"{file.Name}  |  {file.Version}  |  {(string.IsNullOrWhiteSpace(file.FileName) ? file.FileId.ToString() : file.FileName)}";

    private void OnInstallPalSchemaZip()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Install PalSchema framework ZIP",
            Filter = "ZIP archive (*.zip)|*.zip",
            Multiselect = false,
        };
        if (dialog.ShowDialog(_owner) != true)
            return;
        var ok = _modService.InstallPalSchemaFrameworkZip(dialog.FileName);
        if (ok)
        {
            _config.PalSchemaNexusFileId = 0;
            _config.PalSchemaNexusVersion = "";
            _config.PalSchemaNexusUploadTimestamp = 0;
            _config.Save();
            RefreshFrameworkStatus();
        }
        ChoiceDialog.Show(_owner, ok ? "PalSchema framework installed" : "PalSchema install failed",
            ok ? "PalSchema DLL and JSON content were extracted." : "The selected ZIP could not be installed.",
            Strings.Common_OK);
    }

    private void OnInstallModZip()
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Mods_InstallArchive,
            Filter = Strings.Mods_ArchiveFilter,
            Multiselect = false,
        };
        if (dialog.ShowDialog(_owner) != true)
            return;
        ModEntry? entry;
        try
        {
            entry = _modService.InstallLocalModZip(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_ArchiveInstallFailed, ex.Message, Strings.Common_OK);
            return;
        }
        if (entry is null)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_ArchiveInstallFailed,
                Strings.Mods_ArchiveUnrecognized, Strings.Common_OK);
            return;
        }
        _rows.Add(BuildRow(entry));
        RebuildModList();
        RefreshDependencyStatus();
        ChoiceDialog.Show(_owner, Strings.Mods_ArchiveInstallSucceeded,
            string.Format(Strings.Mods_ArchiveInstalledBody, entry.ModName), Strings.Common_OK);
    }

    private async Task OnInstallPalSchemaFramework()
    {
        var modId = LauncherConfig.PalSchemaNexusModId;
        if (string.IsNullOrWhiteSpace(_nexusApiKey))
        {
            ChoiceDialog.Show(_owner, "Nexus API key required",
                "Enter a Nexus Mods API key before installing PalSchema.", Strings.Common_OK);
            return;
        }
        try
        {
            using var client = NexusClientFactory(_nexusApiKey);
            var files = NexusModsClient.SelectActiveFiles(await client.GetFilesAsync(modId));
            if (files.Count == 0)
            {
                ChoiceDialog.Show(_owner, "No PalSchema file found",
                    $"Nexus returned no downloadable files for mod {modId}.", Strings.Common_OK);
                return;
            }
            var file = SelectNexusFile(files);
            if (file is null)
                return;
            var link = await client.DownloadFileAsync(modId, file.FileId);
            var archive = link is null ? null : await client.DownloadUrlAsync(link);
            if (archive is null)
            {
                ChoiceDialog.Show(_owner, "PalSchema download failed",
                    "Nexus did not return an accessible framework archive.", Strings.Common_OK);
                return;
            }
            var temp = Path.Combine(Path.GetTempPath(), $"pal-schema-{Guid.NewGuid():N}.zip");
            try
            {
                File.WriteAllBytes(temp, archive);
                var ok = _modService.InstallPalSchemaFrameworkZip(temp);
                if (ok)
                {
                    _config.PalSchemaNexusFileId = file.FileId;
                    _config.PalSchemaNexusVersion = file.Version;
                    _config.PalSchemaNexusUploadTimestamp = file.UploadedTimestamp;
                    _config.Save();
                    RefreshFrameworkStatus();
                }
                ChoiceDialog.Show(_owner, ok ? "PalSchema framework installed" : "PalSchema install failed",
                    ok ? "The PalSchema framework was downloaded and installed." : "The framework archive could not be installed.",
                    Strings.Common_OK);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
            or UnauthorizedAccessException or JsonException or InvalidOperationException or TaskCanceledException)
        {
            ChoiceDialog.Show(_owner, "PalSchema install failed", ex.Message, Strings.Common_OK);
        }
    }

    private void OnSave()
    {
        _logger.Action("Mod settings save requested.");
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Entry.Enabled = row.Enabled.IsChecked == true;
            row.Entry.ClientOnly = row.ClientOnly.IsChecked == true;
            var current = _config.Mods.FirstOrDefault(mod => ReferenceIdsMatch(mod, row.Entry));
            if (current is not null)
                row.Entry.ForceServerInstall = current.ForceServerInstall;
            row.Entry.SyncToLocalClient = row.SyncLocal.IsChecked == true;
            row.Entry.LoadOrder = i;
        }

        var dependencyErrors = ModProfileService.ValidateModGraph(
            _rows.Select(row => row.Entry).ToList());
        if (dependencyErrors.Count > 0)
        {
            ChoiceDialog.Show(_owner, "Missing mod dependencies",
                string.Join("\n", dependencyErrors.Take(10)), Strings.Common_OK);
        }

        var modsOn = _modsEnabled.IsChecked == true;
        var username = _username.Text.Trim();

        if (_pendingStatus.Text.StartsWith("Unsaved changes:", StringComparison.Ordinal))
        {
            var confirmed = ConfirmUnsavedChanges?.Invoke(_pendingStatus.Text)
                ?? (ChoiceDialog.Show(_owner, "Review mod changes",
                    $"{_pendingStatus.Text}\n\nSave these changes now?",
                    Strings.Common_Save, Strings.Common_Cancel) == 0);
            if (!confirmed)
                return;
        }

        // Make going without a Workshop connection a deliberate choice, not a silent skip at launch.
        var needsAccount = modsOn && username.Length == 0
            && _rows.Any(r => r.Entry.Enabled && r.Entry.WorkshopId.Length > 0);
        if (needsAccount)
        {
            var choice = ChoiceDialog.Show(_owner, Strings.Mods_NoAccountTitle,
                Strings.Mods_NoAccountSaveBody, Strings.Mods_SaveAnyway, Strings.Common_Cancel);
            if (choice != 0)
                return;
        }

        WarnOnUe4ssConflict();

        try
        {
            _modService.ReconcileManagedModComponents(_rows.Select(row => row.Entry).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_ChangeModFailedTitle, ex.Message, Strings.Common_OK);
            return;
        }

        _config.ModsEnabled = modsOn;
        _config.SteamUsername = username;
        _config.SyncWorkshopModsOnLaunch = _syncWorkshopOnLaunch.IsChecked == true;
        _config.SyncModsToLocalClient = _syncModsToLocalClient.IsChecked == true;
        _config.LocalClientModsDirectory = _localClientModsDirectory.Text.Trim();
        _config.CustomModsDirectory = _customModsDirectory.Text.Trim();
        _config.NexusApiKey = _nexusApiKey;
        _modService.SetCustomModsDirectory(_config.CustomModsDirectory);
        _config.Mods = _rows.Select(r => r.Entry).ToList();
        if (SaveSettings is null)
            _config.Save();
        else
            SaveSettings();
        _logger.Info($"Mod settings saved. Mods={modsOn}, trackedMods={_rows.Count}, localSync={_config.SyncModsToLocalClient}, NexusKeyConfigured={!string.IsNullOrWhiteSpace(_config.NexusApiKey)}.");
        _saved();
    }

    private ModRow BuildRow(ModEntry entry)
    {
        var enabled = new CheckBox { IsChecked = entry.Enabled, VerticalAlignment = VerticalAlignment.Center, Foreground = Fg, Margin = new Thickness(0, 0, 6, 0) };
        enabled.Checked += (_, _) => RefreshWarning();
        enabled.Checked += (_, _) => RefreshDependencyStatus();
        enabled.Checked += (_, _) => RefreshPendingStatus();
        enabled.Unchecked += (_, _) => RefreshWarning();
        enabled.Unchecked += (_, _) => RefreshDependencyStatus();
        enabled.Unchecked += (_, _) => RefreshPendingStatus();

        var name = new TextBlock { Foreground = Fg, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0) };
        UpdateModName(name, entry);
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
                Text = entry.Source.Length > 0 ? entry.Source : Strings.Mods_LocalLabel,
                Foreground = Muted, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(6, 0, 6, 0), ToolTip = pkgTip,
            };
        }
        var syncLocal = new CheckBox
        {
            IsChecked = entry.SyncToLocalClient,
            Foreground = Fg,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Include this mod in local Palworld client synchronization.",
        };
        syncLocal.Checked += (_, _) => RefreshPendingStatus();
        syncLocal.Unchecked += (_, _) => RefreshPendingStatus();
        var clientOnly = new CheckBox
        {
            IsChecked = entry.ClientOnly,
            Foreground = Fg,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Strings.Mods_ClientOnlyTip,
        };
        AutomationProperties.SetName(clientOnly, Strings.Mods_ClientOnly);
        clientOnly.Unchecked += (_, _) =>
        {
            if (!entry.EffectiveLayout.Equals("UE4SSClientOnly", StringComparison.OrdinalIgnoreCase))
                return;
            clientOnly.IsChecked = true;
            ChoiceDialog.Show(_owner,
                Strings.Mods_ClientOnlyServerWarningTitle,
                string.Format(Strings.Mods_ClientOnlyServerWarningBody, Strings.Mods_ClientOnly),
                Strings.Common_OK);
        };
        // "On" means enabled on the server, and Sync means copied from the server set. Neither applies to a
        // client-only mod, so both are cleared and locked (Enabled is saved as false). The backend only ever reads
        // Enabled together with !ClientOnly, but saving true would silently enable the mod on the server if
        // client-only were later unticked. The previous choices come back when client-only is unticked.
        AutomationProperties.SetName(enabled, Strings.Mods_ColOn);
        bool? enabledBeforeClientOnly = null, syncBeforeClientOnly = null;
        void ApplyClientOnlyLock(bool initial)
        {
            var isClientOnly = clientOnly.IsChecked == true;
            if (isClientOnly)
            {
                if (!initial)
                {
                    enabledBeforeClientOnly = enabled.IsChecked;
                    syncBeforeClientOnly = syncLocal.IsChecked;
                }
                enabled.IsChecked = false;
                syncLocal.IsChecked = false;
            }
            else if (enabledBeforeClientOnly is not null)
            {
                enabled.IsChecked = enabledBeforeClientOnly;
                syncLocal.IsChecked = syncBeforeClientOnly;
                enabledBeforeClientOnly = syncBeforeClientOnly = null;
            }
            enabled.IsEnabled = !isClientOnly;
            syncLocal.IsEnabled = !isClientOnly;
        }
        ApplyClientOnlyLock(initial: true);
        clientOnly.Checked += (_, _) => ApplyClientOnlyLock(initial: false);
        clientOnly.Unchecked += (_, _) => ApplyClientOnlyLock(initial: false);
        clientOnly.Checked += (_, _) => RefreshPendingStatus();
        clientOnly.Unchecked += (_, _) => RefreshPendingStatus();

        var configFiles = _modConfigService.Discover(entry);
        var editConfig = MakeButton("Cfg", () => OpenModConfig(entry));
        editConfig.Width = 36;
        editConfig.MinWidth = 36;
        editConfig.Margin = new Thickness(6, 0, 6, 0);
        editConfig.IsEnabled = configFiles.Count > 0;
        editConfig.ToolTip = configFiles.Count > 0
            ? $"Edit {configFiles.Count} detected mod config file(s)."
            : "No common mod config files were detected.";

        var remoteSource = new Button
        {
            Content = RemoteModSource.TryParse(RemoteModSource.GetUrl(entry), out _) ? "\uE71B" : "\uE897",
        };
        remoteSource.Click += (_, _) =>
        {
            EditRemoteSource(entry);
            remoteSource.Content = RemoteModSource.TryParse(RemoteModSource.GetUrl(entry), out _) ? "\uE71B" : "\uE897";
        };
        remoteSource.FontFamily = new FontFamily("Segoe MDL2 Assets");
        remoteSource.FontSize = Metrics.FontIcon;
        remoteSource.Width = 36;
        remoteSource.Padding = new Thickness(0);
        AutomationProperties.SetName(remoteSource, Strings.Mods_RemoteSourceButton);
        remoteSource.ToolTip = Strings.Mods_RemoteSourceTip;
        remoteSource.MinWidth = 0;
        remoteSource.Margin = new Thickness(2);
        var remoteUpdate = MakeButton("\uE72C", () => _ = UpdateRemoteModAsync(entry));
        remoteUpdate.FontFamily = new FontFamily("Segoe MDL2 Assets");
        remoteUpdate.FontSize = Metrics.FontIcon;
        remoteUpdate.Width = 36;
        remoteUpdate.Padding = new Thickness(0);
        AutomationProperties.SetName(remoteUpdate, Strings.Mods_RemoteUpdateButton);
        remoteUpdate.ToolTip = Strings.Mods_RemoteUpdateTip;
        remoteUpdate.MinWidth = 0;
        remoteUpdate.Margin = new Thickness(2);

        var openFiles = MakeButton(Strings.Mods_FilesButton, () => OpenModFiles(entry));
        openFiles.ToolTip = Strings.Mods_FilesTip;
        openFiles.MinWidth = 0;
        openFiles.Margin = new Thickness(2);
        var logs = MakeButton(Strings.Mods_LogButton, () => _ = ShowModLogsAsync(entry));
        logs.ToolTip = Strings.Mods_LogTip;
        logs.MinWidth = 0;
        logs.Margin = new Thickness(2);

        var remove = CloseButton(() => DeleteRow(entry), Strings.Mods_DeleteModTip, squareSize: 24);
        remove.Margin = new Thickness(6, 0, 0, 0);

        var installed = new TextBlock
        {
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        UpdateInstalledDate(installed, entry);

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
        // All columns except name are fixed so the header Grid and the row Grids compute identical column
        // positions (an Auto column that differs between them, like the remove button, would misalign the rest).
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });                      // checkbox
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star), MinWidth = 180, MaxWidth = 320 }); // name
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });                       // id
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });                       // order
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });                       // local sync
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });                       // client only
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });                       // installed
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });                       // config
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });                       // source
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });                       // update
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });                       // logs
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });                       // files
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });                       // remove
        Grid.SetColumn(enabled, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(idCell, 2);
        Grid.SetColumn(order, 3);
        Grid.SetColumn(syncLocal, 4);
        Grid.SetColumn(clientOnly, 5);
        Grid.SetColumn(installed, 6);
        Grid.SetColumn(editConfig, 7);
        Grid.SetColumn(remoteSource, 8);
        Grid.SetColumn(remoteUpdate, 9);
        Grid.SetColumn(logs, 10);
        Grid.SetColumn(openFiles, 11);
        Grid.SetColumn(remove, 12);
        grid.Children.Add(enabled);
        grid.Children.Add(name);
        grid.Children.Add(idCell);
        grid.Children.Add(order);
        grid.Children.Add(syncLocal);
        grid.Children.Add(clientOnly);
        grid.Children.Add(installed);
        grid.Children.Add(editConfig);
        grid.Children.Add(remoteSource);
        grid.Children.Add(remoteUpdate);
        grid.Children.Add(logs);
        grid.Children.Add(openFiles);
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
            SyncLocal = syncLocal,
            ClientOnly = clientOnly,
            Name = name,
            Installed = installed,
            Panel = border,
        };
    }

    private async Task ShowModLogsAsync(ModEntry entry)
    {
        try
        {
            var directory = Path.GetDirectoryName(_logger.FilePath)!;
            async Task<ModLogSnapshot> Load()
            {
                var result = await Task.Run(() => ModLogSearch.FindForViewer(directory, entry, GetFrameworkLogPaths()));
                return new ModLogSnapshot(result.Lines.Select(line => line.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    result.Lines, result.Errors);
            }
            var snapshot = await Load();
            new ModLogViewer(_owner, Strings.Mods_LogButton, string.Format(Strings.Mods_LogResults, ModLabel(entry)),
                Strings.Mods_LogNoResults, Strings.Mods_LogFailed, snapshot, Load, _logger).ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error(Strings.Mods_LogFailed, ex);
            ChoiceDialog.Show(_owner, Strings.Mods_LogFailed, ex.Message, Strings.Common_OK);
        }
    }

    private string[] GetFrameworkLogPaths() =>
    [
        Path.Combine(_modService.CustomUe4ssDir, "UE4SS.log"),
        Path.Combine(Path.GetDirectoryName(_modService.Ue4ssModsDir)!, "UE4SS.log"),
    ];

    private async Task ShowFrameworkLogsAsync()
    {
        try
        {
            async Task<ModLogSnapshot> Load()
            {
                var logs = await Task.Run(() => ModLogSearch.ReadFrameworkLogs(GetFrameworkLogPaths()));
                var lines = new List<ModLogLine>();
                foreach (var log in logs.Where(log => !log.ReadFailed))
                {
                    using var reader = new StringReader(log.Content);
                    while (reader.ReadLine() is { } line)
                        lines.Add(new ModLogLine(log.Path, line));
                }
                return new ModLogSnapshot(logs.Where(log => !log.ReadFailed).Select(log => log.Path).ToArray(),
                    lines, logs.Where(log => log.ReadFailed).ToArray());
            }
            var snapshot = await Load();
            new ModLogViewer(_owner, Strings.Mods_FrameworkLogsButton, Strings.Mods_FrameworkLogsResults,
                Strings.Mods_FrameworkLogsNoResults, Strings.Mods_FrameworkLogsFailed, snapshot, Load, _logger)
                .ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error(Strings.Mods_FrameworkLogsFailed, ex);
            ChoiceDialog.Show(_owner, Strings.Mods_FrameworkLogsFailed, ex.Message, Strings.Common_OK);
        }
    }

    private void EditRemoteSource(ModEntry entry)
    {
        var oldUrl = RemoteModSource.GetUrl(entry);
        var oldPrefix = entry.RemoteTagPrefix;
        var result = RemoteSourceDialog.Show(_owner, oldUrl, entry.RemoteTagPrefix, entry.RemoteAssetFilter);
        if (result is null)
            return;
        var urlChanged = !result.Url.Equals(oldUrl, StringComparison.Ordinal)
            && !result.Url.Equals(entry.RemoteSourceUrl, StringComparison.Ordinal);
        if (!urlChanged
            && result.TagPrefix.Equals(entry.RemoteTagPrefix, StringComparison.Ordinal)
            && result.AssetFilter.Equals(entry.RemoteAssetFilter, StringComparison.Ordinal))
            return;
        if (urlChanged)
            entry.RemoteSourceUrl = result.Url;
        entry.RemoteTagPrefix = result.TagPrefix;
        entry.RemoteAssetFilter = result.AssetFilter;
        if (!oldUrl.Equals(RemoteModSource.GetUrl(entry), StringComparison.OrdinalIgnoreCase)
            || !oldPrefix.Equals(entry.RemoteTagPrefix, StringComparison.OrdinalIgnoreCase))
        {
            entry.RemoteVersion = "";
            entry.RemoteFileName = "";
            entry.RemoteUpdated = 0;
            entry.NexusFileId = 0;
            entry.NexusVersion = "";
            entry.NexusUploadTimestamp = 0;
        }

        RefreshPendingStatus();
    }

    private LoosePakMods.LoosePakMod? FindLoosePak(ModEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.WorkshopId))
            return null;
        var name = string.IsNullOrWhiteSpace(entry.FolderName) ? entry.PackageName : entry.FolderName;
        return _modService.ScanLoosePaks().FirstOrDefault(pak =>
            pak.BaseName.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateModName(TextBlock text, ModEntry entry)
    {
        var tooltip = entry.ModName;
        var loosePak = FindLoosePak(entry);
        if (loosePak is not null)
        {
            var latest = loosePak.Files.SelectMany(file => new[]
                {
                    Path.Combine(_modService.StagedLoosePaksDir, file),
                    Path.Combine(_modService.LoosePaksDir, file),
                })
                .Where(File.Exists)
                .Select(file => (DateTime?)File.GetLastWriteTime(file))
                .Max();
            tooltip = string.Format(Strings.Mods_LoosePakLastModified, entry.ModName,
                latest?.ToString("g") ?? Strings.Mods_LoosePakTimeUnavailable);
        }
        text.Text = entry.ModName;
        text.ToolTip = tooltip;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.TextWrapping = TextWrapping.NoWrap;
    }

    /// <summary>
    /// Installs a downloaded update. If a PalSchema update would overwrite JSON files that differ from the installed
    /// copy, asks before replacing them, because those files are often the mod itself rather than user settings.
    /// </summary>
    /// <returns><c>false</c> when the user declined to replace changed PalSchema files.</returns>
    private async Task<bool> InstallRemoteArchiveAsync(ModEntry entry, byte[] archive, string fileName)
    {
        try
        {
            await Task.Run(() => _modService.UpdateExistingModArchive(entry, archive, fileName));
            return true;
        }
        catch (PalSchemaConfigChangedException changed)
        {
            const int shown = 8;
            var files = string.Join("\n", changed.ChangedFiles.Take(shown).Select(file => "  " + file));
            if (changed.ChangedFiles.Count > shown)
                files += "\n  " + string.Format(Strings.Mods_PalSchemaReplaceMore, changed.ChangedFiles.Count - shown);
            if (ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle,
                    string.Format(Strings.Mods_PalSchemaReplacePrompt, ModLabel(entry), files),
                    Strings.Mods_PalSchemaReplaceButton, Strings.Common_Cancel) != 0)
                return false;
            await Task.Run(() => _modService.UpdateExistingModArchive(entry, archive, fileName, replacePalSchemaConfig: true));
            return true;
        }
    }
    private async Task UpdateRemoteModAsync(ModEntry entry)
    {
        if (HasUnsavedChanges)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_RemoteSaveFirst, Strings.Common_OK);
            return;
        }
        if (_remoteUpdateInProgress)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_RemoteBusy, Strings.Common_OK);
            return;
        }
        if (!RemoteModSource.TryParse(RemoteModSource.GetUrl(entry), out var source))
        {
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_RemoteMissing, Strings.Common_OK);
            return;
        }
        var original = _config.Mods.FirstOrDefault(mod => ReferenceIdsMatch(mod, entry));
        if (original is null)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_RemoteSaveFirst, Strings.Common_OK);
            return;
        }
        if (ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle,
                string.Format(Strings.Mods_RemoteUpdateConfirm, ModLabel(entry)),
                Strings.Mods_RemoteUpdateButton, Strings.Common_Cancel) != 0)
            return;

        _remoteUpdateInProgress = true;
        IsEnabled = false;
        _operationStatus.Text = Strings.Mods_RemoteUpdating;
        var installed = false;
        try
        {
            switch (source.Kind)
            {
                case RemoteModSourceKind.Nexus:
                {
                    if (string.IsNullOrWhiteSpace(_nexusApiKey))
                        throw new InvalidOperationException(string.Format(Strings.Mods_UpdateNexusKeyRequired, ModLabel(entry)));
                    if (!NexusModsClient.TryParseModId(source.Url.AbsoluteUri, out var modId))
                        throw new InvalidDataException(Strings.Mods_RemoteMissing);
                    using var client = NexusClientFactory(_nexusApiKey);
                    var files = NexusModsClient.SelectReleaseFiles(await client.GetFilesAsync(modId));
                    if (files.Count == 0)
                        throw new InvalidDataException($"{Strings.Mods_RemoteNoFiles} {client.LastError}");
                    var file = SelectNexusFile(files);
                    if (file is null)
                        return;
                    var link = await client.DownloadFileAsync(modId, file.FileId);
                    if (link is null)
                        throw new IOException(client.LastError);
                    var archive = await client.DownloadUrlAsync(link);
                    if (archive is null)
                        throw new IOException(client.LastError);
                    var fileName = string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName;
                    if (!await InstallRemoteArchiveAsync(entry, archive, fileName))
                        return;
                    installed = true;
                    entry.NexusFileId = file.FileId;
                    entry.NexusVersion = file.Version;
                    entry.NexusUploadTimestamp = file.UploadedTimestamp;
                    break;
                }
                case RemoteModSourceKind.GitHub:
                {
                    using var github = new GitHubModClient();
                    var release = await github.GetLatestReleaseAsync(source.Url, RemoteModSource.GetGitHubTagPrefix(entry), entry.RemoteAssetFilter);
                    if (release.Files.Count == 0)
                        throw new InvalidDataException(Strings.Mods_RemoteNoFiles);
                    var selected = release.Files.Count == 1 ? 0
                        : RemoteFileDialog.Show(_owner, release.Files.Select(file => $"{file.Name}  |  {release.Version}").ToArray());
                    if (selected is null)
                        return;
                    var file = release.Files[selected.Value];
                    var archive = await DownloadRemoteFileAsync(file.Url);
                    if (!await InstallRemoteArchiveAsync(entry, archive, file.Name))
                        return;
                    installed = true;
                    entry.RemoteVersion = release.Version;
                    entry.RemoteFileName = file.Name;
                    break;
                }
                case RemoteModSourceKind.Direct:
                {
                    var fileName = Path.GetFileName(Uri.UnescapeDataString(source.Url.AbsolutePath));
                    var archive = await DownloadRemoteFileAsync(source.Url);
                    if (!await InstallRemoteArchiveAsync(entry, archive, fileName))
                        return;
                    installed = true;
                    break;
                }
                case RemoteModSourceKind.Steam:
                {
                    if (_updateLinkedWorkshopMod is null)
                        throw new InvalidOperationException(Strings.Mods_RemoteSteamUnavailable);
                    var id = RemoteModSource.GetWorkshopId(source.Url)
                        ?? throw new InvalidDataException(Strings.Mods_RemoteMissing);
                    using var steam = new SteamWorkshopClient();
                    var details = await steam.GetDetailsAsync(id);
                    if (details is null || details.ConsumerAppId != SteamWorkshopClient.PalworldAppId)
                        throw new InvalidDataException(Strings.Mods_RemoteUnsupportedSteam);
                    await _updateLinkedWorkshopMod(entry, id);
                    installed = true;
                    entry.RemoteUpdated = details.TimeUpdated;
                    if (entry.WorkshopId == id)
                        entry.TimeUpdated = details.TimeUpdated;
                    break;
                }
            }
            original.TimeInstalled = entry.TimeInstalled;
            original.NexusFileId = entry.NexusFileId;
            original.NexusVersion = entry.NexusVersion;
            original.NexusUploadTimestamp = entry.NexusUploadTimestamp;
            original.RemoteVersion = entry.RemoteVersion;
            original.RemoteFileName = entry.RemoteFileName;
            original.RemoteUpdated = entry.RemoteUpdated;
            original.TimeUpdated = entry.TimeUpdated;
            var installedCell = _rows.First(row => ReferenceEquals(row.Entry, entry)).Installed;
            UpdateInstalledDate(installedCell, entry);
            if (SaveRemoteUpdate is null)
                _config.SaveOrThrow();
            else
                SaveRemoteUpdate();
            _operationStatus.Text = Strings.Mods_RemoteUpdateSuccess;
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteSourceTitle, Strings.Mods_RemoteUpdateSuccess, Strings.Common_OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or JsonException or TaskCanceledException)
        {
            var message = installed ? $"{Strings.Mods_RemoteSaveFailed}\n\n{ex.Message}" : ex.Message;
            if (!installed && entry.TimeInstalled != original.TimeInstalled)
            {
                original.TimeInstalled = entry.TimeInstalled;
                UpdateInstalledDate(_rows.First(row => ReferenceEquals(row.Entry, entry)).Installed, entry);
                try
                {
                    if (SaveRemoteUpdate is null)
                        _config.SaveOrThrow();
                    else
                        SaveRemoteUpdate();
                }
                catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
                {
                    _logger.Error(Strings.Mods_RemoteSaveFailed, saveError);
                    message += $"\n\n{Strings.Mods_RemoteSaveFailed}\n\n{saveError.Message}";
                }
            }
            _operationStatus.Text = Strings.Mods_RemoteUpdateFailed;
            _logger.Info($"{Strings.Mods_RemoteUpdateFailed}: {ex.Message}");
            ChoiceDialog.Show(_owner, Strings.Mods_RemoteUpdateFailed, message, Strings.Common_OK);
        }
        finally
        {
            _remoteUpdateInProgress = false;
            IsEnabled = true;
            if (_operationStatus.Text == Strings.Mods_RemoteUpdating)
                _operationStatus.Text = Strings.Mods_RemoteCancelled;
        }
    }

    private static void UpdateInstalledDate(TextBlock text, ModEntry entry)
    {
        text.Text = entry.TimeInstalled > 0
            ? DateTimeOffset.FromUnixTimeSeconds(entry.TimeInstalled).ToLocalTime().ToString("yyyy-MM-dd")
            : "Unknown";
        text.ToolTip = entry.TimeInstalled > 0
            ? $"Installed {DateTimeOffset.FromUnixTimeSeconds(entry.TimeInstalled).ToLocalTime():g}"
            : "Installation time is not known for this existing mod.";
    }

    private static async Task<byte[]> DownloadRemoteFileAsync(Uri url)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PalworldServerLauncher");
        var bytes = await http.GetByteArrayAsync(url);
        if (bytes.Length == 0)
            throw new InvalidDataException(Strings.Mods_RemoteEmptyFile);
        return bytes;
    }

    private void OpenModConfig(ModEntry entry)
    {
        var files = _modConfigService.Discover(entry);
        if (files.Count == 0)
        {
            ChoiceDialog.Show(_owner, "No mod config detected",
                "This mod has no recognized config file in Lua, TOML, INI, CFG, JSON/JSONC, YAML, XML, properties, or key/value text formats.",
                Strings.Common_OK);
            return;
        }
        ModConfigEditorDialog.Show(_owner, _modConfigService, files);
        RefreshPendingStatus();
    }

    private void RebuildModList()
    {
        _modListPanel.Children.Clear();
        var visible = GetFilteredRows();
        if (_rows.Count == 0)
        {
            _modListPanel.Children.Add(new TextBlock
            {
                Text = Strings.Mods_EmptyList,
                Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }
        if (visible.Count == 0)
        {
            _modListPanel.Children.Add(new TextBlock
            {
                Text = "No mods match the current search or filters.",
                Foreground = Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }
        for (var index = 0; index < visible.Count; index++)
        {
            var row = visible[index];
            row.Panel.Background = index % 2 == 1 ? Theme.Inset : Brushes.Transparent;
            _modListPanel.Children.Add(row.Panel);
        }
        RefreshDependencyStatus();
        RefreshPendingStatus();
    }

    private List<ModRow> GetFilteredRows()
    {
        var search = _librarySearch?.Text.Trim() ?? "";
        var source = _sourceFilter?.SelectedIndex > 0
            ? (_sourceFilter.SelectedItem as string)?.Replace("All sources", "") ?? ""
            : "";
        var state = _stateFilter?.SelectedIndex > 0
            ? _stateFilter.SelectedItem as string ?? ""
            : "";

        return _rows.Where(row =>
        {
            var entry = row.Entry;
            var haystack = string.Join(" ", entry.ModName, entry.PackageName, entry.Source,
                entry.WorkshopId, entry.ExternalId, entry.FolderName, entry.Note);
            if (search.Length > 0 && haystack.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            if (source.Length > 0)
            {
                if (source.Equals("Steam", StringComparison.OrdinalIgnoreCase)
                    && entry.WorkshopId.Length == 0)
                    return false;
                if (!source.Equals("Steam", StringComparison.OrdinalIgnoreCase)
                    && !entry.Source.Equals(source, StringComparison.OrdinalIgnoreCase)
                    && !entry.EffectiveLayout.Equals(source, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (state == "Enabled" && row.Enabled.IsChecked != true)
                return false;
            if (state == "Disabled" && row.Enabled.IsChecked == true)
                return false;
            if (state == "Client sync" && row.SyncLocal.IsChecked != true && row.ClientOnly.IsChecked != true)
                return false;
            return true;
        }).ToList();
    }

    private void SetAllRowsEnabled(bool enabled)
    {
        foreach (var row in GetFilteredRows().Where(row => row.ClientOnly.IsChecked != true))
            row.Enabled.IsChecked = enabled;
        RefreshWarning();
        RefreshDependencyStatus();
        RefreshPendingStatus();
    }

    private void RefreshPendingStatus()
    {
        if (_pendingStatus is null)
            return;
        var enabled = _rows.Count(row => row.Enabled.IsChecked == true || row.ClientOnly.IsChecked == true);
        var clientSync = _rows.Count(row => row.SyncLocal.IsChecked == true || row.ClientOnly.IsChecked == true);
        var pending = new List<string>();

        if (_modsEnabled?.IsChecked != _config.ModsEnabled)
            pending.Add(_modsEnabled?.IsChecked == true ? "mods enabled" : "mods disabled");
        if (_syncModsToLocalClient?.IsChecked != _config.SyncModsToLocalClient)
            pending.Add("local sync setting changed");
        if (_syncWorkshopOnLaunch?.IsChecked != _config.SyncWorkshopModsOnLaunch)
            pending.Add("launch sync setting changed");
        if ((_username?.Text.Trim() ?? "") != _config.SteamUsername)
            pending.Add("Steam account changed");
        if ((_localClientModsDirectory?.Text.Trim() ?? "") != _config.LocalClientModsDirectory)
            pending.Add("local client folder changed");
        if ((_customModsDirectory?.Text.Trim() ?? "") != _config.CustomModsDirectory)
            pending.Add("custom mods directory changed");
        if (_nexusApiKey != _config.NexusApiKey)
            pending.Add("Nexus API key changed");

        foreach (var row in _rows)
        {
            var original = _config.Mods.FirstOrDefault(mod => ReferenceIdsMatch(mod, row.Entry));
            if (original is null)
            {
                pending.Add($"add {ModLabel(row.Entry)}");
                continue;
            }
            // Enable and sync are forced off while a mod stays client-only, so a stored value from 1.7.0
            // (which saved Enabled = true) is not a change the user made.
            var stillClientOnly = original.ClientOnly && row.ClientOnly.IsChecked == true;
            if (!stillClientOnly && original.Enabled != (row.Enabled.IsChecked == true))
                pending.Add($"{ModLabel(row.Entry)} enable state");
            if (!stillClientOnly && original.SyncToLocalClient != (row.SyncLocal.IsChecked == true))
                pending.Add($"{ModLabel(row.Entry)} client sync");
            if (original.ClientOnly != (row.ClientOnly.IsChecked == true))
                pending.Add($"{ModLabel(row.Entry)} client only");
            if (!string.Equals(original.RemoteSourceUrl, row.Entry.RemoteSourceUrl, StringComparison.Ordinal)
                || !string.Equals(original.RemoteTagPrefix, row.Entry.RemoteTagPrefix, StringComparison.Ordinal)
                || !string.Equals(original.RemoteAssetFilter, row.Entry.RemoteAssetFilter, StringComparison.Ordinal))
                pending.Add($"{ModLabel(row.Entry)} {Strings.Mods_RemoteChanged}");
        }
        foreach (var original in _config.Mods)
        {
            if (!_rows.Any(row => ReferenceIdsMatch(original, row.Entry)))
                pending.Add($"remove {ModLabel(original)}");
        }
        if (_rows.Count == _config.Mods.Count
            && _rows.Where((row, index) => !ReferenceIdsMatch(_config.Mods[index], row.Entry)).Any())
            pending.Add("load order changed");

        _pendingStatus.Foreground = pending.Count > 0 ? AmberFg : GreenFg;
        _pendingStatus.Text = pending.Count > 0
            ? $"Unsaved changes: {string.Join(", ", pending.Take(8))}{(pending.Count > 8 ? $" (+{pending.Count - 8} more)" : "")}."
            : $"No pending changes. {enabled} enabled, {clientSync} selected for local client sync.";
    }

    public bool HasUnsavedChanges => _pendingStatus.Text.StartsWith("Unsaved changes:", StringComparison.Ordinal);

    private static bool ReferenceIdsMatch(ModEntry left, ModEntry right)
    {
        if (left.WorkshopId.Length > 0 || right.WorkshopId.Length > 0)
            return left.WorkshopId.Equals(right.WorkshopId, StringComparison.OrdinalIgnoreCase);
        if (left.Source.Equals("PalSchema", StringComparison.OrdinalIgnoreCase)
            || right.Source.Equals("PalSchema", StringComparison.OrdinalIgnoreCase))
            return left.Source.Equals(right.Source, StringComparison.OrdinalIgnoreCase)
                && left.PackageName.Equals(right.PackageName, StringComparison.OrdinalIgnoreCase);
        return left.Source.Equals(right.Source, StringComparison.OrdinalIgnoreCase)
            && left.FolderName.Equals(right.FolderName, StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Open the mod's files in Explorer, asking which folder to open when it has several.</summary>
    private void OpenModFiles(ModEntry entry)
    {
        var directories = _modService.GetModDirectories(entry);
        if (directories.Count == 0)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_FilesButton, Strings.Mods_FilesNotFound, Strings.Common_OK);
            return;
        }
        var target = directories[0];
        if (directories.Count > 1)
        {
            var labels = directories.Select(dir => dir.Label).Append(Strings.Common_Cancel).ToArray();
            var detail = string.Join(Environment.NewLine, directories.Select(dir => $"{dir.Label}: {dir.Path}"));
            var choice = ChoiceDialog.ShowWithDetail(_owner, Strings.Mods_FilesButton, Strings.Mods_FilesChooseDirectory, detail, null, labels);
            if (choice < 0 || choice >= directories.Count)
                return;
            target = directories[choice];
        }
        _modService.OpenModDirectory(target.Path);
    }

    /// <summary>Confirm, then delete the mod's source and drop it from the list. The server clears its
    /// deployed copy on the next restart.</summary>
    private void DeleteRow(ModEntry entry)
    {
        if (ChoiceDialog.Show(_owner, Strings.Mods_DeleteTitle,
            string.Format(Strings.Mods_DeleteBody, ModLabel(entry)), Strings.Mods_DeleteButton, Strings.Common_Cancel) != 0)
            return;
        try
        {
            if (!_modService.MoveModEntrySourceToRecycleBin(entry))
            {
                ChoiceDialog.Show(_owner, Strings.Mods_DeleteFailedTitle,
                    Strings.Mods_RemoveFilesFailedBody, Strings.Common_OK);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ChoiceDialog.Show(_owner, Strings.Mods_DeleteFailedTitle,
                string.Format(Strings.Mods_RemoveFilesFailedDetail, ex.Message), Strings.Common_OK);
            return;
        }
        _rows.RemoveAll(r => ReferenceEquals(r.Entry, entry));
        RebuildModList();
        RefreshWarning();
        RefreshPendingStatus();
    }

    /// <summary>The folder under Mods\Workshop for this entry: the WorkshopId for a downloaded mod, else the
    /// scanned FolderName for a dropped-in one.</summary>
    private static string FolderOf(ModEntry entry) => entry.WorkshopId.Length > 0 ? entry.WorkshopId : entry.FolderName;

    private static string ModLabel(ModEntry entry) =>
        entry.ModName.Length > 0 ? entry.ModName
        : entry.WorkshopId.Length > 0 ? entry.WorkshopId
        : entry.FolderName.Length > 0 ? entry.FolderName
        : Strings.Mods_ThisModFallback;

    private void RefreshUe4ssState()
    {
        _ue4ss = _modService.DetectUe4ss();
        _customUe4ssLoads = _modService.CustomUe4ssLoads;
        RefreshFrameworkStatus();
    }

    private void RefreshFrameworkStatus()
    {
        _ue4ssStatus.Text = _ue4ss switch
        {
            Ue4ssInstall.Workshop => "UE4SS: Installed via Steam Workshop",
            Ue4ssInstall.Custom when _config.Ue4ssNexusFileId > 0 => Strings.Mods_Ue4ssInstalledViaNexus,
            Ue4ssInstall.Custom => "UE4SS: Installed manually",
            Ue4ssInstall.Both => "UE4SS: Conflict - two installations detected",
            _ => "UE4SS: Not installed",
        };
        if (_ue4ss is Ue4ssInstall.Custom or Ue4ssInstall.Both && _config.Ue4ssNexusFileId > 0)
            _ue4ssStatus.Text += $"; Nexus {(_config.Ue4ssNexusVersion.Length > 0 ? _config.Ue4ssNexusVersion : "file " + _config.Ue4ssNexusFileId)}";
        else if (_ue4ss == Ue4ssInstall.Custom)
            _ue4ssStatus.Text += "; manual install detected";

        _palSchemaStatus.Text = _modService.PalSchemaInstalled
            ? "PalSchema: Installed"
            : "PalSchema: Not installed";
        if (_config.PalSchemaNexusFileId > 0)
            _palSchemaStatus.Text += $"; Nexus {(_config.PalSchemaNexusVersion.Length > 0 ? _config.PalSchemaNexusVersion : "file " + _config.PalSchemaNexusFileId)}";
        else if (_modService.PalSchemaInstalled)
            _palSchemaStatus.Text += "; manual install detected";
    }

    private void OnRemoveUe4ss()
    {
        if (ChoiceDialog.Show(_owner, "Remove UE4SS",
            "Remove detected UE4SS framework files? This may stop UE4SS script mods from loading.",
            "Remove", Strings.Common_Cancel) != 0)
            return;
        var removed = _modService.RemoveUe4ssFramework();
        if (removed)
        {
            _config.Ue4ssNexusFileId = 0;
            _config.Ue4ssNexusVersion = "";
            _config.Ue4ssNexusUploadTimestamp = 0;
            _config.Save();
        }
        RefreshUe4ssState();
        _operationStatus.Text = removed
            ? "UE4SS framework files removed."
            : "UE4SS removal failed or no framework files were found.";
        ChoiceDialog.Show(_owner, removed ? "UE4SS removed" : "UE4SS not removed",
            _operationStatus.Text, Strings.Common_OK);
    }

    private void OnRemovePalSchema()
    {
        if (ChoiceDialog.Show(_owner, "Remove PalSchema",
            "Remove the PalSchema framework DLLs and framework/content folders?",
            "Remove", Strings.Common_Cancel) != 0)
            return;
        var removed = _modService.RemovePalSchemaFramework();
        if (removed)
        {
            _config.PalSchemaNexusFileId = 0;
            _config.PalSchemaNexusVersion = "";
            _config.PalSchemaNexusUploadTimestamp = 0;
            _config.Save();
        }
        RefreshFrameworkStatus();
        _operationStatus.Text = removed
            ? "PalSchema framework files removed."
            : "PalSchema removal failed or no framework files were found.";
        ChoiceDialog.Show(_owner, removed ? "PalSchema removed" : "PalSchema not removed",
            _operationStatus.Text, Strings.Common_OK);
    }

    /// <summary>Two live copies of UE4SS crash the server on launch. Shown when the panel opens and again on Save,
    /// which is the last point the launcher sees before the user starts the server.</summary>
    private void WarnOnUe4ssConflict()
    {
        if (_ue4ss == Ue4ssInstall.Both)
            ChoiceDialog.Show(_owner, Strings.Mods_Ue4ssConflictTitle, Strings.Mods_Ue4ssLocationConflictBody, Strings.Common_OK);
    }

    private void OnOpenUe4ss()
    {
        if (!_modService.OpenUe4ssModsFolder())
            ChoiceDialog.Show(_owner, Strings.Mods_Ue4ssNotInstalledTitle,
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

    private static void SpaceButtons(WrapPanel panel)
    {
        foreach (var button in panel.Children.OfType<Button>())
            button.Margin = new Thickness(0, 0, 8, 6);
    }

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
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star), MinWidth = 180, MaxWidth = 320 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        AddHeaderCell(grid, 0, Strings.Mods_ColOn);
        AddHeaderCell(grid, 1, Strings.Mods_ColName);
        AddHeaderCell(grid, 2, Strings.Mods_ColId);
        var orderHeader = new TextBlock
        {
            Text = "Order",
            Foreground = Muted,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetColumn(orderHeader, 3);
        grid.Children.Add(orderHeader);
        var syncHeader = new TextBlock
        {
            Text = "Client",
            Foreground = Muted,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = "Include this mod in local Palworld client synchronization.",
        };
        Grid.SetColumn(syncHeader, 4);
        grid.Children.Add(syncHeader);
        var clientOnlyHeader = new TextBlock
        {
            Text = Strings.Mods_ClientOnly,
            Foreground = Muted,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = Strings.Mods_ClientOnlyTip,
        };
        Grid.SetColumn(clientOnlyHeader, 5);
        grid.Children.Add(clientOnlyHeader);
        AddHeaderCell(grid, 6, "Installed");
        AddHeaderCell(grid, 7, "Config");
        AddHeaderCell(grid, 8, Strings.Mods_RemoteSourceButton);
        AddHeaderCell(grid, 9, Strings.Mods_RemoteUpdateButton);
        AddHeaderCell(grid, 10, Strings.Mods_LogButton);
        AddHeaderCell(grid, 11, Strings.Mods_FilesButton);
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
