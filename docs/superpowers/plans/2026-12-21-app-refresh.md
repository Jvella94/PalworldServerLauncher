# Application Refresh Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extend the existing WPF launcher with trace navigation logs, Nexus update checks, simplified settings UI, labeled monitoring graphs, and missing-`info.json` pak support.

**Architecture:** Reuse the existing logger, view model, XAML, Mods dialog, Nexus REST client, and pure loose-pak grouping logic. Keep network/update work in the existing UI action methods and keep process/config behavior unchanged.

**Tech Stack:** C#/.NET 10, WPF, xUnit, Nexus REST API, existing Steam/Nexus clients.

**Spec:** `docs/superpowers/specs/2026-12-21-app-refresh-design.md`

## Global Constraints
- Windows-only WPF targeting `net10.0-windows`, `win-x64`.
- Keep server lifecycle logic in `Core`, presentation in `Views` and `MainWindow`, and UI orchestration in `MainViewModel`.
- Keep settings serialization in `LauncherConfig`.
- Add focused xUnit tests under `tests/PalServerLauncher.Tests/`.
- Preserve existing behavior outside the requested changes.

## Review Focus
- Trace navigation entries must not be written as normal INFO/UI action lines; test with `Logger.Trace`.
- Nexus checks must handle missing API keys and missing file metadata without crashing or falsely reporting an update.
- Compact mode removal must not leave config properties or UI bindings that break layout/tests.
- Monitoring labels must remain readable and nonnegative for empty, one-sample, zero, and large values.
- Missing `info.json` for loose or ZIP `.pak` files must remain a supported, non-fatal import path.

---

### Task 1: Add Trace Navigation Logging

**Files:**
- Modify: `src/PalServerLauncher/Logging/LogEntry.cs`
- Modify: `src/PalServerLauncher/Logging/Logger.cs`
- Modify: `src/PalServerLauncher/Theme.cs`
- Modify: `src/PalServerLauncher/ViewModels/MainViewModel.cs`
- Test: `tests/PalServerLauncher.Tests/LoggerTests.cs`

**Interfaces:**
- Produces: `LogLevel.Trace`
- Produces: `Logger.Trace(string message)`
- Consumes: navigation section normalized by `NavigationSection`

- [ ] **Step 1: Add failing trace logger tests**
  Add assertions that `Trace` entries use the `TRACE` tag and are emitted only when verbose mode is enabled.

- [ ] **Step 2: Run `dotnet test --filter LoggerTests` and verify it fails**
  Expected: `LogLevel.Trace` or `Logger.Trace` is missing.

- [ ] **Step 3: Implement the trace level and navigation call**
  Add `Trace` to `LogLevel`; map it to `TRACE`; add `Logger.Trace` equivalent to `Debug` verbose filtering; change navigation logging from `_logger.Action` to `_logger.Trace`.

- [ ] **Step 4: Run `dotnet test --filter LoggerTests`**
  Expected: all logger tests pass.

### Task 2: Add Nexus Mod Update Checking

**Files:**
- Modify: `src/PalServerLauncher/Views/ModsDialog.cs`
- Modify: `src/PalServerLauncher/Rest/NexusModsClient.cs` if needed
- Test: `tests/PalServerLauncher.Tests/NexusModIdTests.cs`
- Test: `tests/PalServerLauncher.Tests/ModsPageTests.cs`

**Interfaces:**
- Consumes: `_rows`, `_nexusApiKey`, `NexusModsClient.GetFilesAsync`, `NexusModsClient.SelectInstallFile`
- Produces: existing `OnCheckUpdates` result with Nexus entries included

- [ ] **Step 1: Add/update tests for Nexus file selection and update comparison**
  Add a test that a changed primary file ID is considered an update and an unchanged file ID is up to date.

- [ ] **Step 2: Run targeted Nexus tests and verify they fail**
  Run `dotnet test --filter "NexusModIdTests|ModsPageTests"`.

- [ ] **Step 3: Implement Nexus update branch**
  Reuse `OnCheckUpdates`; for tracked Nexus entries with `ExternalId`, require the API key, query files, select the install file, and compare `NexusFileId`/installed metadata to the latest file. Report missing keys, missing files, unknown installed file IDs, available updates, and up-to-date entries distinctly.

- [ ] **Step 4: Run targeted Nexus tests**
  Expected: Nexus and Mods page tests pass.

### Task 3: Remove Compact Mode and Arrange Settings Panels

**Files:**
- Modify: `src/PalServerLauncher/Config/LauncherConfig.cs`
- Modify: `src/PalServerLauncher/ViewModels/MainViewModel.cs`
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher.Localization/Strings.resx`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`
- Test: `tests/PalServerLauncher.Tests/LauncherConfigTests.cs`

**Interfaces:**
- Removes: `CompactMode`, `ShowConfigBoxes`, and compact-mode UI/XAML bindings
- Preserves: `SettingsPage` scrollable `UniformGrid` with three columns

- [ ] **Step 1: Add layout/config assertions that compact mode is absent**
  Assert settings remains visible in settings navigation and no `CompactMode` UI binding/property remains reachable.

- [ ] **Step 2: Run targeted layout/config tests and verify failure**
  Run `dotnet test --filter "MainWindowLayoutTests|LauncherConfigTests"`.

- **Step 3: Remove compact mode and normalize settings layout**
  Remove the config property and view-model properties/bindings. Remove the collapse toggle row and remove `ShowConfigBoxes`; keep the three `UniformGrid` settings cards.

- [ ] **Step 4: Run targeted layout/config tests**
  Expected: settings page and existing three-card layout tests pass.

### Task 4: Add Monitoring Graph Axis Numbers

**Files:**
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher/MainWindow.xaml.cs`
- Test: `tests/PalServerLauncher.Tests/HealthMonitorTests.cs`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`

**Interfaces:**
- Produces: `DrawMetric(Canvas canvas, double[] values, double maximum, string unit)`
- Numeric axis values are rendered inside each canvas at 0%, 25%, 50%, 75%, and 100%.

- [ ] **Step 1: Add a test for graph rendering inputs**
  Assert the monitoring layout exposes the three canvases and no graph crashes with one, zero, or zero-valued samples.

- [ ] **Step 2: Run targeted monitoring/layout tests and verify baseline**
  Run `dotnet test --filter "HealthMonitorTests|MainWindowLayoutTests"`.

- [ ] **Step 3: Implement labeled axes**
  Reserve an axis gutter in `DrawMetric`, draw muted 25% grid lines, and add left-side labels from 0 to the supplied maximum. Use FPS 0-100, CPU 0-100%, memory 0-rounded-max MiB.

- [ ] **Step 4: Run targeted monitoring/layout tests**
  Expected: monitoring and layout tests pass.

### Task 5: Support Missing `info.json` for Pak Files

**Files:**
- Modify: `src/PalServerLauncher/Core/ModService.cs`
- Modify: `src/PalServerLauncher/Core/LoosePakMods.cs` if needed
- Modify: `src/PalServerLauncher/Core/ServerController.cs` if needed
- Test: `tests/PalServerLauncher.Tests/LoosePakModsTests.cs`
- Test: `tests/PalServerLauncher.Tests/FrameworkInstallTests.cs`
- Test: `tests/PalServerLauncher.Tests/ModProfileTests.cs`

**Interfaces:**
- Preserves: `LoosePakMods.IsPakFamily` and `Scan`
- Preserves: `ModService.InstallNexusArchive`
- Behavior: missing `info.json` is not an error for loose pak family or Nexus direct pak downloads

- [ ] **Step 1: Add missing-info Nexus/loose pak tests**
  Add tests that loose `.pak/.utoc/.ucas` files scan and Nexus direct `.pak` installs return `Source == "Nexus"` with no `PackageName` requirement.

- [ ] **Step 2: Run targeted mod tests and verify failure where applicable**
  Run `dotnet test --filter "LoosePakModsTests|FrameworkInstallTests|ModProfileTests"`.

- [ ] **Step 3: Implement missing-info handling**
  Ensure loose pak discovery does not require/read `info.json`; for Nexus ZIP imports with only pak-family files and no `info.json`, preserve existing bundled UE4SS/PalSchema detection and otherwise install raw pak-family files into the loose-paks directory or tracked Nexus entry. Do not synthesize package activation data.

- [ ] **Step 4: Run targeted mod tests**
  Expected: loose, Nexus, profile, and framework install tests pass.

### Task 6: Full Verification

**Files:**
- Modify only as required by verification failures

- [ ] **Step 1: Run `dotnet build`**
  Expected: build succeeds for the Windows WPF project.

- [ ] **Step 2: Run `dotnet test`**
  Expected: full test suite passes.

- [ ] **Step 3: Review the diff**
  Inspect changed files for unintended config removal, localized text, or unrelated edits.
