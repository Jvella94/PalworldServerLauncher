# Launcher UI Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restructure the launcher UI into a concise, responsive Overview with clear navigation, dedicated configuration/log pages, safer action hierarchy, and useful log feedback.

**Architecture:** Keep the existing WPF window and view model, reorganize its XAML page regions, and make navigation/layout decisions in `MainWindow`. Add only the minimum UI state needed for log result counts and pending new lines; keep server behavior unchanged.

**Tech Stack:** WPF, C#, .NET 10, xUnit, existing localization `.resx` resources.

**Spec:** `docs/superpowers/specs/2026-12-20-launcher-ui-redesign-design.md`

## Global Constraints

- The application is Windows-only WPF targeting `net10.0-windows` and `win-x64`.
- Keep UI behavior in `MainWindow`/`Views`, state and command coordination in `MainViewModel`, and user-visible text in `PalServerLauncher.Localization`.
- Maintain key parity across all existing `.resx` satellite resources.
- Preserve existing server operations and safety checks.

## Review Focus

- Narrow window and constrained-height layouts must keep primary actions, page content, and navigation reachable; test at the minimum supported width and a short window height.
- Long localized labels must not overlap or clip action buttons and navigation groups; exercise the narrow-width WPF layout with longer localized content.
- A filter with zero matches must show an explicit empty state and accurate result count; test both empty and matching queries.
- New log entries while the user is scrolled up must not move their reading position and must increment the pending-line affordance; test tail-follow and paused-follow states.
- Returning to the log tail or changing the active filter must reset stale pending-line state; test both transitions.

---

### Task 1: Restructure the Overview and page navigation

**Files:**
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher/MainWindow.xaml.cs`
- Modify: `src/PalServerLauncher.Localization/Strings*.resx`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`

**Interfaces:**
- Consumes: Existing `MainViewModel.NavigationSection`, server status/player/next-action properties, and existing navigation handlers.
- Produces: A distinct Overview surface, dedicated Settings and Logs page visibility, grouped navigation headings, and localized labels for any new controls.

- [ ] **Step 1: Add failing WPF layout tests** using an STA thread, initialized `App`, `Logger`, and a temporary `LauncherConfig`; assert Overview does not display settings or full log tabs, Settings displays configuration but not full logs, Logs displays log tabs, and navigating between destinations updates the visible page.
- [ ] **Step 2: Run the focused test** with `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~MainWindowLayoutTests`; confirm the new layout assertions fail against the current combined Overview.
- [ ] **Step 3: Reorganize the window shell** so Overview contains the concise dashboard and five-entry recent-activity preview, Settings owns configuration cards, and Logs owns the full log tabs and controls. Group sidebar links under localized Server, Operations, and Configuration headings; localize the existing hard-coded Monitoring and Setup Health labels; keep each destination reachable.
- [ ] **Step 4: Run the focused test** and verify page visibility and navigation behavior pass.

### Task 2: Establish status hierarchy and responsive layout

**Files:**
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher/MainWindow.xaml.cs`
- Modify: `src/PalServerLauncher.Localization/Strings*.resx`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`

**Interfaces:**
- Consumes: The pages and controls created in Task 1.
- Produces: Responsive overview/settings grid column counts and a single presentation of each key server status.

- [ ] **Step 1: Add failing layout assertions** for status/next-backup duplication and for card/settings column counts at the default size, a narrow supported width, and a short height.
- [ ] **Step 2: Run the focused test** and confirm the duplicate/status and narrow-layout assertions fail.
- [ ] **Step 3: Consolidate dashboard signals** to server state, players, and next scheduled task; keep one prominent primary action and place maintenance actions in a secondary group. Set a usable minimum window size and adapt card/settings columns to available width.
- [ ] **Step 4: Run the focused test** and verify the overview and settings remain reachable without clipping at all tested sizes.

### Task 3: Improve log-filter and follow-tail feedback

**Files:**
- Modify: `src/PalServerLauncher/MainWindow.xaml`
- Modify: `src/PalServerLauncher/MainWindow.xaml.cs`
- Modify: `src/PalServerLauncher.Localization/Strings*.resx`
- Test: `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs`

**Interfaces:**
- Consumes: Existing shared log filter, per-tab follow-tail state, and `JumpToLatestButton`.
- Produces: Current-tab match feedback, a no-results state, and a pending-new-lines count that resets when the user returns to the tail or changes the filter.

- [ ] **Step 1: Add failing STA UI tests** for matching/zero-result filter feedback, pending-line count while scrolled up, no auto-scroll while paused, and pending-count reset on jump-to-latest/filter change.
- [ ] **Step 2: Run the focused tests** and confirm the new log feedback assertions fail.
- [ ] **Step 3: Add localized result/empty-state text** and update follow-tail handling to count new entries only for a paused log, display the count for the active tab, and clear stale counts on filter changes and jump-to-latest.
- [ ] **Step 4: Run the focused tests** and verify the user stays at the same scroll position until explicitly returning to the tail.

### Task 4: Verify localization and application integration

**Files:**
- Modify: `src/PalServerLauncher.Localization/Strings.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.de.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.es.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.fr.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.ja.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.ko.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.pt-BR.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.ru.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.zh-Hans.resx`
- Modify: `src/PalServerLauncher.Localization/Strings.zh-Hant.resx`
- Test: `tests/PalServerLauncher.Tests/LocalizationSmokeTests.cs`

**Interfaces:**
- Consumes: All newly introduced resource keys from Tasks 1 and 3.
- Produces: Matching resource keys and format placeholders in every supported culture.

- [ ] **Step 1: Add resource-parity assertions** for new UI text and format placeholders if existing smoke coverage does not exercise them.
- [ ] **Step 2: Run `dotnet test tests\PalServerLauncher.Tests --filter FullyQualifiedName~LocalizationSmokeTests`** and confirm a missing key or placeholder mismatch fails.
- [ ] **Step 3: Add the corresponding translations** to each satellite resource file and ensure all UI markup references generated `Strings` properties rather than new hard-coded labels.
- [ ] **Step 4: Run the focused localization tests**, then run `dotnet build` and `dotnet test`.
