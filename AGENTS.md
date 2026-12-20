# Repository Instructions

## Project

- Windows-only WPF application targeting .NET 10 (`net10.0-windows`, `win-x64`).
- Main executable: `PalworldServerLauncher.exe`.
- Application source: `src/PalServerLauncher/`.
- Localization class library: `src/PalServerLauncher.Localization/`.
- Tests: `tests/PalServerLauncher.Tests/`.

## Layout

- `App.xaml.cs`: startup flags, command-line branches, single-instance handling, app shutdown, and first-window setup.
- `MainWindow.xaml.cs` and `Views/`: WPF windows, dialogs, navigation, and control behavior.
- `ViewModels/MainViewModel.cs`: UI state, commands, and coordination with `ServerController`.
- `Core/ServerController.cs` and `Core/`: server lifecycle, SteamCMD, updates, backups, restarts, health, Discord, mods, and IPC.
- `Config/`: persisted launcher settings, game-setting metadata, validation, and INI access.
- `Rest/` and `Rcon/`: external REST and RCON clients.
- `Logging/`: rotating logs and UI log channels.
- `State/`: server lifecycle state.
- `Localization/Strings.resx`: invariant English UI and catalog text.

## Build and Test

```powershell
dotnet build
dotnet test
dotnet run --project src\PalServerLauncher
dotnet publish src\PalServerLauncher -c Release
```

Pass launcher flags after `--`, for example:

```powershell
dotnet run --project src\PalServerLauncher -- --console
```

## Change Conventions

- Keep server process and lifecycle logic in `Core`; keep WPF presentation in `Views` and `MainWindow`.
- Keep UI state and command orchestration in `MainViewModel`; do not move dialog/result behavior into Core unless it is intrinsically server-domain logic.
- Keep settings serialization in `LauncherConfig`, game INI parsing in `Config/GameSettingsService` and `Config/`, and runtime data under `LauncherConfig.DataRoot`.
- Add or change user-visible strings in the localization project, normally `Strings.resx`; localized `.resx` files are separate translations.
- Add focused xUnit tests under `tests/PalServerLauncher.Tests/`.
- Preserve `InternalsVisibleTo` in `PalServerLauncher.csproj` for test seams; do not expose internals unnecessarily.

## Verification

- Run the smallest relevant test filter for localized behavior or a single subsystem.
- Run `dotnet test` after cross-cutting changes or changes to shared config/catalog text.
- Run `dotnet build` before completion when source or project metadata changed.
- Existing runtime directories, build output, and server data are not source changes.
