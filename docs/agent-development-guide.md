# Agent Development Guide

Use this guide for every code change. It complements the [codebase map](codebase-map.md), which remains the source index for runtime flow, ownership, data paths, and change routes. Verify details in current source; this guide and prior sessions are navigation aids, not substitutes for tracing behavior.

## Default workflow

1. Read the repository [instructions](../AGENTS.md), the [codebase map](codebase-map.md), and the focused user guide for the affected workflow.
2. Inspect the current implementation, its callers and consumers, related tests, and the working-tree status. Preserve unrelated edits.
3. Trace the requested behavior end to end before editing. Follow inputs into the owning service and state/configuration, then follow results and events back to the UI and any other consumers. Search all relevant reads and writes, not only the first matching method.
4. List every dependent part of the change: domain behavior, controller/view-model/UI, persistence and compatibility, localization, tests, user documentation, and diagnostics or logging as applicable.
5. Implement the complete requested slice in the existing ownership boundaries. Do not stop at a small visible change if the behavior is not wired through its full lifecycle. Ask when product semantics are genuinely ambiguous; otherwise follow the established behavior and patterns.
6. Run focused verification for each affected area, then the broader checks required below. Review the final diff for omissions and unrelated changes.

## Project-specific checks

### UI and server behavior

- Keep server lifecycle and domain logic in `Core`; keep WPF presentation in `Views` and `MainWindow`; keep bindable state and command orchestration in `MainViewModel`.
- For a new server operation, trace the full route: domain implementation, `ServerController` integration, view-model command/state, UI wiring, and focused tests.
- Trace both directions: determine what invokes the operation and all places that consume its result or events. Controller and logger events may arrive off the UI thread; UI updates must use the WPF dispatcher. Keep dialog decisions in the presentation layer.
- Surface failures through the existing user-facing or logging path. Avoid silent fallback behavior and broad catches.
- WPF tests may create windows or dialogs. Follow existing test seams and avoid unnecessarily showing, activating, or taking focus from windows during automated tests.

### Settings and runtime data

- Distinguish launcher preferences (`LauncherConfig`, serialized in `launcher.json`) from game settings (`GameSettingsService` and `Config/`, written to `PalWorldSettings.ini`). Update the owning model/service, UI, validation, and tests together.
- Keep runtime data rooted according to `LauncherConfig.DataRoot` and the owning service. Preserve compatibility with existing data layouts and settings; for game INI changes, preserve unknown keys and existing content where the parser/writer supports it.
- Check every reader and writer affected by a model or setting change, including import, sync, migration, update, backup, and restore paths where applicable.

### Localization and documentation

- Put new or changed user-visible text in `src/PalServerLauncher.Localization/Strings.resx` and use the existing `CatalogText`/generated `Strings` patterns. Update relevant catalog entries and locale resources as required; do not replace localized UI with hard-coded strings.
- Validate localization changes with `pwsh -File scripts\localization.ps1 validate` and run the relevant localization tests.
- Update the focused user guide when user workflows, behavior, or options change. Update the codebase map only when source ownership, runtime flow, data paths, or change routes change; do not duplicate full workflows there.

### Tests and completion

- Add focused xUnit coverage under `tests/PalServerLauncher.Tests/` for behavior introduced or fixed. Prefer the narrowest existing subsystem test filter first.
- Run `dotnet test` for cross-cutting changes or changes to shared configuration/catalog text. Run `dotnet build` when source or project metadata changes.
- After code changes, run the app with `dotnet run --project src\PalServerLauncher` so the user can review the result. If the app cannot be run in the current environment, report that limitation explicitly.
- Run `git diff --check`, inspect the final diff, and confirm the request is complete across all dependent layers. Report verification commands and any checks that could not be run.

For exact build commands and additional test guidance, see [building from source](building.md). For ownership and common change routes, see the [codebase map](codebase-map.md).
