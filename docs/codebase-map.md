# Codebase Map

Use this page to find the source of truth before tracing implementation. User workflows belong in the linked
guides; if this map conflicts with code, follow the code and update the map.

## Start Here

- [README](../README.md): product overview, setup, privacy, and links to user guides.
- [AGENTS.md](../AGENTS.md): contributor conventions and build/test expectations.
- [Building from source](building.md): Windows/.NET setup and common commands.
- [FAQ](FAQ.md), [mod guide](mods.md), [Discord setup](discord-bot-setup.md), and [advanced usage](advanced-usage.md):
  end-user workflows.
- [Roadmap](../Roadmap.md): candidate future work; not a complete feature inventory.

## Runtime Flow

1. [App.xaml.cs](../src/PalServerLauncher/App.xaml.cs) parses launcher flags, migrates legacy data, initializes
   logging, and handles headless install/stop branches before opening the GUI. Normal startup loads
   [LauncherConfig](../src/PalServerLauncher/Config/LauncherConfig.cs), applies UI culture, and creates the main
   window.
2. [MainWindow.xaml.cs](../src/PalServerLauncher/MainWindow.xaml.cs) builds the WPF presentation and dialogs.
   [MainViewModel.cs](../src/PalServerLauncher/ViewModels/MainViewModel.cs) owns bindable UI state and commands,
   creates [ServerController](../src/PalServerLauncher/Core/ServerController.cs), starts its schedulers/services,
   and attaches to an already-running managed server when present.
3. `ServerController` owns the managed process and coordinates startup/adoption, updates, health, backups,
   scheduled restarts, mods, Discord, and launcher IPC. Domain services live beside it in `Core/`.
4. Controller and logger events may arrive off the UI thread; `MainViewModel` marshals UI changes through the WPF
   dispatcher. Dialog decisions stay in `Views`/`MainWindow`, not in Core.

Headless `--install-server`, `--stop-server`, and `--kill-server` paths are handled in `App.xaml.cs`; stop
argument parsing and validation are in [StopRequest.cs](../src/PalServerLauncher/Core/StopRequest.cs). The
complete user-facing flag behavior is in [advanced usage](advanced-usage.md).

## Source Ownership

| Area | Owns | Start with |
| --- | --- | --- |
| App startup | Flags, single-instance behavior, culture, window creation, shutdown | `App.xaml.cs` |
| WPF presentation | Main window, navigation, dialogs, view interaction | `MainWindow.xaml.cs`, `Views/` |
| UI state/orchestration | Bindable state, commands, controller coordination | `ViewModels/MainViewModel.cs` |
| Server domain | Process lifecycle, SteamCMD, health, updates, backups, schedules, mods, Discord, IPC | `Core/ServerController.cs`, related `Core/` services |
| Launcher/game config | JSON settings, game INI, validation, settings catalog, mod metadata | `Config/LauncherConfig.cs`, `Config/` |
| Network clients | Palworld REST, Workshop/Nexus/GitHub/Check-Host clients | `Rest/` |
| RCON | Packets, connection, command history/transcript | `Rcon/` |
| Logs | File/console sinks, UI channels, search and presentation | `Logging/` |
| Lifecycle state | Managed-server state values | `State/ServerState.cs` |
| UI/catalog text | Strongly typed resources and translated strings | `src/PalServerLauncher.Localization/Strings.resx` |
| Automated tests | xUnit tests for services, config, UI seams, and utilities | `tests/PalServerLauncher.Tests/` |

## Configuration and Runtime Data

- Default data root: `<launcher directory>\PalworldServerLauncher\` (`LauncherConfig.DataRoot`).
- `launcher.json` stores launcher preferences. `ServerRoot` is configurable and defaults to the data root.
- New server installs use `PalServer\`; existing legacy installs may remain in
  `PalworldDedicatedServer\`. `LauncherConfig.ServerDir` resolves the existing folder.
- `steamcmd\`, default `backups\`, and launcher session logs under `LauncherLogs\` are rooted at `ServerRoot`
  or `DataRoot` as defined by their owning services. A custom backup path can override the default.
- Tracked loose Pak originals live under `<ServerRoot>\managed-loose-paks\`; the launcher records its server
  deployments in `<ServerRoot>\.palworld-server-paks.json`.
- The game settings file is under the server install at
  `Pal\Saved\Config\WindowsServer\PalWorldSettings.ini`; `GameSettingsService` and `Config/` own its read/write
  behavior. It is not the same file as launcher preferences.
- `LauncherConfig.MigrateLegacyLayout` moves recognized legacy data into the default data root at startup.

## Common Change Routes

- Add a server operation: implement domain behavior in `Core/`, expose it through `ServerController` and
  `MainViewModel`, wire the UI in `MainWindow`/`Views`, then add focused tests.
- Change launcher preferences: update `LauncherConfig`, the relevant settings UI, and serialization/validation
  tests.
- Change Palworld INI behavior: use `GameSettingsService` and `Config/`; preserve unknown keys and existing
  file content where the current parser/writer supports it.
- Add a game-setting catalog entry: update `GameSettingsCatalog` and matching English `Cat_*` text in the
  localization project; catalog/resource parity is covered by localization tests.
- Add REST/RCON behavior: put protocol/client work in `Rest/` or `Rcon/`, then integrate it through Core.
- Add visible text: use `Strings.resx` resources through `CatalogText`/generated `Strings`, not hard-coded UI
  text. Translated `.resx` files are separate resources.
- Update user instructions: start from the matching guide linked above; keep implementation details here as
  source pointers rather than duplicating long workflows.

## Build, Test, and Maintenance Commands

Run from the repository root in PowerShell:

```powershell
dotnet build
dotnet test
dotnet run --project src\PalServerLauncher
dotnet publish src\PalServerLauncher -c Release
pwsh -File scripts\localization.ps1 validate
```

For a focused xUnit run, pass a filter, for example:
`dotnet test --filter "FullyQualifiedName~ServerControllerTests"`.

Tests are grouped by concern. Each folder under `tests/PalServerLauncher.Tests/` has a matching namespace, so a
`FullyQualifiedName~` filter can select any level of the tree:

| Folder / namespace suffix | Covers | Filter |
| --- | --- | --- |
| `Backend` | Everything that does not create WPF windows | `FullyQualifiedName~PalServerLauncher.Tests.Backend` |
| `Backend/Mods` | Mod install, update, bundles, Pak store, UE4SS/PalSchema, client sync, Workshop/Nexus/GitHub sources | `FullyQualifiedName~PalServerLauncher.Tests.Backend.Mods` |
| `Backend/Lifecycle` | Server lifecycle, restarts, announcements, SteamCMD, updates, backups, worlds, monitoring | `FullyQualifiedName~PalServerLauncher.Tests.Backend.Lifecycle` |
| `Backend/Settings` | Launcher config, game INI parsing, settings catalog/validation, profiles | `FullyQualifiedName~PalServerLauncher.Tests.Backend.Settings` |
| `Backend/Diagnostics` | Logging, log search/pruning/presentation, file tailing, crash reports | `FullyQualifiedName~PalServerLauncher.Tests.Backend.Diagnostics` |
| `Backend/Networking` | RCON, REST models, Discord, IPC, port checks | `FullyQualifiedName~PalServerLauncher.Tests.Backend.Networking` |
| `Backend/App` | App info, launcher self-update, localization smoke tests, shortcuts, version formatting | `FullyQualifiedName~PalServerLauncher.Tests.Backend.App` |
| `Backend/UiState` | View-model logic that runs without creating windows | `FullyQualifiedName~PalServerLauncher.Tests.Backend.UiState` |
| `Ui` | WPF windows, pages, and dialogs (STA) | `FullyQualifiedName~PalServerLauncher.Tests.Ui` |

Shared test helpers live in `Support/` (namespace `PalServerLauncher.Tests.Support`, no tests of its own): use
`TempDirectory` for scratch folders instead of `Path.GetTempPath()` + GUID + `try/finally`, `TestMods.Service(root)`
for a `ModService` that logs inside its temp root, and `UiTree.Descendants` (via `using static`) to walk a WPF
logical tree. Prefer one `[Theory]` with an `[InlineData]` row per case over near-identical `[Fact]`s.

Run the narrowest branch for your change, the `Backend` branch for cross-cutting backend changes, and the full
suite before completion. Do not use folder names that match production namespaces (`Core`, `Config`, `Logging`,
`Rest`, `Rcon`, `State`, `Views`, `ViewModels`), because they would hide those namespaces inside test code. Also avoid `Server` and `Logs`, which `.gitignore` excludes as runtime folders.

`scripts/localization.ps1` manages and validates the ten resource files. `scripts/find-broken-pak.ps1` is a
server-side diagnostic for isolating a loose pak that prevents startup; usage and prerequisites are in the
[mod guide](mods.md#loose-pak-utoc-and-ucas-mods).
