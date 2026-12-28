# Repository Instructions

## Project

- Windows-only WPF application targeting .NET 10 (`net10.0-windows`, `win-x64`).
- Main executable: `PalworldServerLauncher.exe`.
- Application source: `src/PalServerLauncher/`.
- Localization class library: `src/PalServerLauncher.Localization/`.
- Tests: `tests/PalServerLauncher.Tests/`.

## Efficient Lookup

- Start with the [codebase map](docs/codebase-map.md) for runtime flow, source ownership, data paths, and change
  routes. Verify implementation details in the linked source before changing behavior.
- Before implementing a change, follow the complete-slice workflow and project-specific checks in the
  [agent development guide](docs/agent-development-guide.md).
- Use the focused user guide for product workflows: [FAQ](docs/FAQ.md), [mods](docs/mods.md),
  [Discord](docs/discord-bot-setup.md), or [advanced usage](docs/advanced-usage.md).
- Use [building from source](docs/building.md) for local build/test commands. Keep this file focused on
  contributor conventions; put architecture pointers in the codebase map rather than duplicating them here.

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
- Add focused xUnit tests under the matching concern folder in `tests/PalServerLauncher.Tests/` (`Backend/<Area>` or `Ui`),
  with a namespace that matches the folder. See the test layout in the [codebase map](docs/codebase-map.md).
- Preserve `InternalsVisibleTo` in `PalServerLauncher.csproj` for test seams; do not expose internals unnecessarily.

## Verification

- Run the smallest relevant test filter for localized behavior or a single subsystem, for example
  `dotnet test --filter "FullyQualifiedName~PalServerLauncher.Tests.Backend.Mods"`. Backend-only changes don't need the `Ui` tests
  until the final full run.
- Run `dotnet test` after cross-cutting changes or changes to shared config/catalog text.
- Run `dotnet build` before completion when source or project metadata changed.
- Existing runtime directories, build output, and server data are not source changes.
