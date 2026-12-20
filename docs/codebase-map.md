# Codebase Map

## Start Here

- [README.md](../README.md): end-user features and usage.
- [docs/building.md](building.md): build and publish commands.
- [AGENTS.md](../AGENTS.md): repository conventions for contributors and AI agents.

## Runtime Flow

1. `App.xaml.cs` parses command-line flags, migrates legacy layout, initializes logging, loads config, and opens `MainWindow`.
2. `MainWindow.xaml.cs` owns the WPF view, navigation, dialogs, and log presentation.
3. `MainViewModel.cs` exposes UI state and commands and delegates server operations to `ServerController`.
4. `ServerController.cs` coordinates process lifecycle and composes Core services for SteamCMD, health, restarts, backups, updates, Discord, mods, and IPC.
5. `Core/ServerController.cs` callbacks update state and logs; `MainViewModel` marshals them back to the WPF dispatcher.

## Subsystems

| Area | Responsibility | Representative entry point |
| --- | --- | --- |
| `Core/` | Server lifecycle and domain schedulers/services | `ServerController.cs`, `HealthMonitor.cs`, `BackupService.cs` |
| `ViewModels/` | UI state, commands, and model-to-view coordination | `MainViewModel.cs` |
| `Views/` | Code-created dialogs and WPF view helpers | `SettingsDialog.cs`, `ModsDialog.cs` |
| `Config/` | Launcher JSON, INI parsing, setting catalog, validation | `LauncherConfig.cs`, `GameSettingsCatalog.cs` |
| `Rest/` | Palworld REST, Nexus, Workshop, and public-IP clients | `PalworldRestClient.cs`, `NexusModsClient.cs` |
| `Rcon/` | RCON packets, connection, and command history | `RconClient.cs`, `RconHistory.cs` |
| `Logging/` | Rotating logs and UI log filtering/presentation | `Logger.cs`, `LogSearch.cs` |
| `State/` | Managed server lifecycle enum | `ServerState.cs` |
| `Localization/` | English and localized UI/catalog resources | `Strings.resx`, `LauncherLanguages.cs` |
| `tests/PalServerLauncher.Tests/` | xUnit coverage for Core, Config, UI seams, and utilities | `CatalogTextTests.cs`, `ServerControllerTests.cs` |

## Configuration and Data

- `LauncherConfig.cs` serializes launcher settings to `launcher.json`.
- `LauncherConfig.DataRoot` is `<exe>/PalworldServerLauncher/`.
- Runtime data under it includes `logs/`, `backups/`, `server/`, `steamcmd/`, and `LauncherLogs/` according to the active layout.
- `PalWorldSettings.ini` is handled through `GameSettingsService` and `PalworldServerSettings`.
- `ServerState.cs` defines lifecycle states; REST/health/process events drive transitions in `ServerController`.

## Common Change Paths

- Add a server action: implement domain behavior in `Core/`, expose a command or callback through `ServerController` and `MainViewModel`, then add UI wiring and tests.
- Change launcher settings: update `LauncherConfig` and the settings dialog, and add serialization or validation tests.
- Change game settings: update `GameSettingsCatalog` and matching `Strings.resx` keys; catalog English must remain identical to English `Cat_*` resources.
- Add REST or RCON behavior: place transport logic in `Rest/` or `Rcon/`, then integrate it through `ServerController`.
- Add UI text: use `Strings.resx` resources through `CatalogText` or generated `Strings` properties rather than hard-coded text.
