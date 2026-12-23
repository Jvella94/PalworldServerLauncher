# Client-only Mods Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a per-mod Client only checkbox that excludes a mod from dedicated-server activation while allowing local-client synchronization.

**Architecture:** Persist a `ClientOnly` flag on `ModEntry`, keep the existing `Enabled` and `SyncToLocalClient` fields, and apply the new selection at the server/client sync call sites. Add the checkbox to the installed-mod list, preserve it in profiles, and document the behavior.

**Tech Stack:** C#/.NET 10, WPF, xUnit, .resx localization.

**Spec:** [2026-12-22-client-only-mods-design.md](../specs/2026-12-22-client-only-mods-design.md)

## Global Constraints

- Preserve current behavior for mods that are not marked client-only.
- Do not redesign mod installation, download settings, or the global local-client sync switch.
- Server activation remains governed by the mod-enabled state, except client-only mods are always excluded.
- Keep the existing **Client** sync checkbox unchanged; client-only mods sync even when it is unchecked.
- When server mods are globally disabled, client-only mods may still sync if local-client sync is enabled.

## Review Focus

- Existing launcher settings without `ClientOnly` load as false — verify with `LauncherConfigTests`.
- Client-only status survives config save/load, clone, and profile export/import, while legacy entries default to false — verify with `LauncherConfigTests` and `ModProfileTests`.
- A client-only mod is never activated on the server, including when its `Enabled` flag is true — verify with `ServerControllerTests`.
- Client-only mods sync with local sync enabled even when server mods are globally disabled — verify with `ServerControllerTests`.
- Non-client-only server and client selection retains existing behavior — verify with `ServerControllerTests`, `LocalClientSyncTests`, and `MainWindowLayoutTests`.

---

### Task 1: Persist the client-only flag

**Files:**
- Modify: `src/PalServerLauncher/Config/ModEntry.cs`
- Test: `tests/PalServerLauncher.Tests/LauncherConfigTests.cs`
- Test: `tests/PalServerLauncher.Tests/ModProfileTests.cs`

**Interfaces:**
- Produces: `ModEntry.ClientOnly` (`bool`, default `false`), copied by `Clone()`.

- [ ] **Step 1: Add failing persistence tests**

Extend config save/load coverage to assert a `ClientOnly = true` mod round-trips and a legacy mod without the field defaults to false; add profile export/import and clone assertions in `ModProfileTests`.

- [ ] **Step 2: Run focused tests and confirm they fail**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~LauncherConfigTests|FullyQualifiedName~ModProfileTests"`
Expected: FAIL because `ClientOnly` does not exist or is not preserved.

- [ ] **Step 3: Add `ClientOnly` to `ModEntry` and `Clone()`**

Use the existing JSON model and profile cloning behavior; leave missing JSON values at the false default.

- [ ] **Step 4: Run focused tests**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~LauncherConfigTests|FullyQualifiedName~ModProfileTests"`
Expected: PASS.

### Task 2: Apply client-only selection during launch sync

**Files:**
- Modify: `src/PalServerLauncher/Core/ServerController.cs`
- Test: `tests/PalServerLauncher.Tests/ServerControllerTests.cs`

**Interfaces:**
- Consumes: `ModEntry.ClientOnly` from Task 1.

- [ ] **Step 1: Add failing launch tests**

Add a test that a client-only mod is absent from `ActiveModList` even if enabled, and a test that its installed pak reaches the configured client when `ModsEnabled` is false and `SyncModsToLocalClient` is true. Retain an ordinary server mod in the activation assertion to prove it still activates. Verify client-only Workshop entries remain download candidates when launch sync is enabled.

- [ ] **Step 2: Run the focused tests and confirm they fail**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~ServerControllerTests"`
Expected: FAIL because client-only mods currently follow server activation and global server-mod gating.

- [ ] **Step 3: Separate server-active and client-sync selection**

In `ServerController`, keep client-only mods eligible for Workshop download when launch sync is enabled, exclude them from server activation, and include them among client-sync candidates regardless of `Enabled` or `SyncToLocalClient`. Preserve the existing global local-client sync setting. When server mods are globally off, sync already-installed client-only sources rather than returning before client sync.

- [ ] **Step 4: Run the focused tests**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~ServerControllerTests"`
Expected: PASS.

### Task 3: Add the checkbox, manual sync behavior, and guide text

**Files:**
- Modify: `src/PalServerLauncher/Views/ModsDialog.cs`
- Modify: `src/PalServerLauncher/Core/ModService.cs`
- Modify: `src/PalServerLauncher/Core/ServerController.cs`
- Modify: `src/PalServerLauncher.Localization/Strings*.resx`
- Modify: `docs/mods.md`
- Test: `tests/PalServerLauncher.Tests/ModsPageTests.cs`
- Test: `tests/PalServerLauncher.Tests/LocalClientSyncTests.cs`
- Test: `tests/PalServerLauncher.Tests/ServerControllerTests.cs`

**Interfaces:**
- Consumes: `ModEntry.ClientOnly` from Task 1.

- [ ] **Step 1: Add failing UI and manual-selection tests**

Extend the mod-page assertions to verify a separate Client only checkbox is presented and saved. Add a local-sync selection test showing a client-only mod is selected even when server-disabled and its ordinary Client checkbox is clear.

- [ ] **Step 2: Run the focused test and confirm it fails**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~MainWindowLayoutTests|FullyQualifiedName~LocalClientSyncTests"`
Expected: FAIL because the dialog has no Client only checkbox or selection behavior.

- [ ] **Step 3: Implement the checkbox and preserve pending-change behavior**

Add a Client only column aligned across row and header grids; save the property, include it in unsaved-change reporting, and include client-only rows in manual client sync. Centralize client-sync selection in `ModService.SelectLocalClientMods(IEnumerable<ModEntry>)` and use it from both the manual and launch paths. Keep the existing Client checkbox independent.

- [ ] **Step 4: Localize and document the feature**

Add resource keys `Mods_ClientOnly` and `Mods_ClientOnlyTip` to all ten resource files using the repository localization workflow. Update the local-client section of `docs/mods.md` to explain that client-only mods are excluded from server activation and synced independently of the Client checkbox.

- [ ] **Step 5: Run focused tests and localization validation**

Run: `dotnet test tests\PalServerLauncher.Tests --filter "FullyQualifiedName~MainWindowLayoutTests|FullyQualifiedName~LocalClientSyncTests|FullyQualifiedName~ServerControllerTests|FullyQualifiedName~LocalizationSmokeTests"`
Run: `pwsh -File scripts\localization.ps1 validate`
Expected: PASS.

### Final verification

- [ ] Run `dotnet build`.
- [ ] Run the focused combined test filter for `LauncherConfigTests`, `ModProfileTests`, `ServerControllerTests`, `LocalClientSyncTests`, `MainWindowLayoutTests`, and `LocalizationSmokeTests`.
- [ ] Run the application with `dotnet run --project src\PalServerLauncher` so the user can review the checkbox in the launcher.
