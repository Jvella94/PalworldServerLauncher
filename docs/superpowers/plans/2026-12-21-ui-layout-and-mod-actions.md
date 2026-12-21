# UI Layout and Mod Actions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reduce Settings vertical space, expose update and integrity actions on Overview, and make Mods actions match their current functions.

**Architecture:** Reflow the existing WPF Settings cards responsively and reuse the existing Overview handlers and commands. Keep mod operations unchanged while moving library-wide actions beside the library and making per-mod source/update actions compact and identifiable.

**Tech Stack:** .NET 10 WPF, C#, XAML, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-21-ui-layout-and-mod-actions-design.md`

## Global Constraints

- Retain the existing WPF look and behavior.
- Stack Settings cards on narrow windows; use two columns when space permits.
- Preserve existing update handler, file-validation command, enablement, and mod-operation semantics.
- Keep user-visible text in the localization project.

## Review Focus

- At the narrow Settings breakpoint, cards must stack without clipping; test both sides of the responsive breakpoint in `MainWindowLayoutTests`.
- The direct Overview actions must retain their current handler/command behavior and the More Actions menu must be absent; test their bindings and presence.
- Launcher Settings must remain accessible after removing its only current entry point; test its button on the Settings page.
- Missing or invalid mod sources must display the unknown-source icon, while supported/derived sources display the known-source icon; test both in the Mods UI assertion.
- Icon buttons must retain accessible names and tooltips; assert both in the Mods UI test.
- Moving library-wide actions must not detach them from their existing handlers; test the renamed check action in the Mods UI assertion.

---

### Task 1: Reflow Settings and expose Overview actions

**Files:**
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher/MainWindow.xaml.cs`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`

**Interfaces:**
- Consumes: `OnCheckForUpdate`, `MainViewModel.ValidateFilesCommand`, existing button labels, and `UpdateResponsiveColumns()`.
- Produces: a named responsive `SettingsCards` grid and named `CheckForUpdateButton` / `FileIntegrityButton` controls; remove `MoreActionsButton` and its now-unused click handler.

- [ ] **Step 1: Update the layout test first**

Update `Main_window_pages_and_dashboard_adapt_without_repeating_status` to measure the Settings layout at wide and narrow content widths. Assert the Restart and Backup cards share a row when wide, all three cards stack when narrow, and the Misc card spans the wide row. Assert Settings retains a Launcher Settings button. Assert Overview exposes Check Updates and File Integrity with the existing handler/command and contains no More Actions button/menu.

- [ ] **Step 2: Run the focused test and confirm it fails**

Run: `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~MainWindowLayoutTests`
Expected: FAIL on the new responsive layout and direct-action assertions.

- [ ] **Step 3: Implement the responsive Settings grid**

Replace the single-column `UniformGrid` with a `Grid`. At `MainContent.ActualWidth >= 780`, place Restart and Backup cards side by side and make Misc span both columns; below that threshold, stack them in one column. Update `UpdateResponsiveColumns()` to apply the layout.

- [ ] **Step 4: Add Overview actions and remove More Actions**

Add direct Check Updates and File Integrity buttons to the existing Overview action bar, binding to `OnCheckForUpdate` and `ValidateFilesCommand` respectively. Reuse existing localized labels, tooltips, and Check Updates enablement. Remove the More Actions button/context menu and the unused `OnOpenMoreActions` handler. Preserve the Launcher Settings entry by adding a button to the Settings page that invokes the existing `OnOpenLauncherSettings` handler.

- [ ] **Step 5: Run the focused test and confirm it passes**

Run: `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~MainWindowLayoutTests`
Expected: PASS, including wide/narrow layout and Overview action assertions.

### Task 2: Align Mods actions with current functions

**Files:**
- Modify: `src/PalServerLauncher/Views/ModsDialog.cs`
- Modify: `src/PalServerLauncher.Localization/Strings*.resx`
- Test: `tests/PalServerLauncher.Tests/ModsPageTests.cs`

**Interfaces:**
- Consumes: `RemoteModSource.GetUrl`, `RemoteModSource.TryParse`, existing mod actions and localized tooltips.
- Produces: a localized `Mods_CheckRemoteUpdatesButton` label; library-wide actions adjacent to the Installed Mod Library; icon buttons with accessible names and tooltips for per-mod Source and Update.

- [ ] **Step 1: Add focused UI assertions first**

In `ModsPageTestAssertions.AssertEmbeddedEditor`, assert the remote-check action is named “Check remote updates” and appears with the Installed Mod Library controls. Assert the library header names its Source and Update columns. For a recognized or derived source, assert the Source button has the known-source icon; for missing and invalid sources, assert the unknown-source icon. Assert both icon buttons retain their localized accessible names and tooltips.

- [ ] **Step 2: Run the focused UI test and confirm it fails**

Run: `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~MainWindowLayoutTests`
Expected: FAIL on the new button placement, label, icon, or accessibility assertions.

- [ ] **Step 3: Relocate and clarify library-wide actions**

Move the existing profile action panel to directly follow the Installed Mod Library heading, before its search and filters. Replace the hard-coded “Check updates” label with `Strings.Mods_CheckRemoteUpdatesButton` and add that key to the invariant and all satellite `Strings*.resx` files; preserve key parity, existing action handlers, and tooltips. Label the row columns “Source” and “Update” to match the actions they contain.

- [ ] **Step 4: Add per-mod Source and Update icons**

Use compact MDL2 glyph buttons in `BuildRow`. Choose the known-source glyph only when `RemoteModSource.TryParse(RemoteModSource.GetUrl(entry), out _)` succeeds; otherwise use the distinct unknown-source glyph. Give Update its refresh glyph. Set `AutomationProperties.Name` from the existing localized button labels and retain the existing localized tooltips. Keep the Source and Update header and row column widths aligned. Update test selectors to use the accessible name rather than glyph content.

- [ ] **Step 5: Run the focused UI test and confirm it passes**

Run: `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~MainWindowLayoutTests`
Expected: PASS, including the Mods UI assertions and existing mod update behavior checks.

### Task 3: Verify the integrated UI and launch for review

**Files:**
- Verify: all files changed in Tasks 1–2.

- [ ] **Step 1: Build the application**

Run: `dotnet build`
Expected: build succeeds without XAML, binding, or localization compilation errors.

- [ ] **Step 2: Run the full test suite**

Run: `dotnet test`
Expected: all tests pass.

- [ ] **Step 3: Launch the application for review**

Run: `dotnet run --project src\PalServerLauncher`
Expected: the WPF app starts and remains available to review Settings, Overview, and Mods.
