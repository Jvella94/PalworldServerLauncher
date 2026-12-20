# Codebase Context Documentation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add concise, maintainable repository context for contributors and future AI sessions.

**Architecture:** Keep agent-specific commands and invariants in a root `AGENTS.md`; keep a human-readable subsystem map in `docs/codebase-map.md`. Link both from existing root documentation only if a clear existing contents section warrants it.

**Tech Stack:** Markdown, C# 14/.NET 10, WPF, xUnit.

**Spec:** Approved conversation on 2026-12-20: balanced detail for both contributor context and future AI sessions.

## Global Constraints

- Windows-only: target .NET 10 `net10.0-windows` and `win-x64`.
- WPF UI behavior belongs in `MainWindow`/`Views`; application orchestration belongs in `MainViewModel`; server operations belong in `Core/ServerController` and adjacent Core services.
- Keep instructions concise; do not duplicate user-facing documentation already in `README.md` and `docs/*.md`.
- Do not invent build commands: use the commands verified in `docs/building.md`.
- Use repository-relative Markdown links.
- No commit unless the human partner requests one.

## Review Focus

- **Stale build command:** `dotnet test` must cover the solution and `dotnet build` must match `docs/building.md`.
- **Misplaced subsystem guidance:** AGENTS instructions must point UI orchestration, server control, configuration, and tests to their actual directories.
- **Broken relative links:** every Markdown link must resolve from the file containing it.
- **Unclear ownership:** the map must distinguish presentation (`Views`, XAML), state (`ViewModels`), server operations (`Core`), config, REST/RCON, logging, localization, and tests.
- **Token waste:** both files should use short tables and lists, with no repeated prose or end-user feature detail.

---

### Task 1: Add AI-oriented repository instructions

**Files:**
- Create: `AGENTS.md`

**Interfaces:**
- Consumes: repository structure under `src/PalServerLauncher`, `tests/PalServerLauncher.Tests`, and `docs/building.md`.
- Produces: a concise root instruction file future AI agents can load before changing code.

- [ ] **Step 1: Create `AGENTS.md` with this exact section structure**

Include these headings and no unrelated sections:

```text
# Repository Instructions
## Project
## Layout
## Build and Test
## Change Conventions
## Working Areas
## Verification
```

- [ ] **Step 2: Document project facts**

State that this is a Windows WPF launcher, the app target is `net10.0-windows`, the executable is `PalworldServerLauncher.exe`, and source is split between `src/PalServerLauncher` and `src/PalServerLauncher.Localization`.

- [ ] **Step 3: Add build and test commands**

Use exactly these commands:

```powershell
dotnet build
dotnet test
dotnet run --project src\PalServerLauncher
dotnet publish src\PalServerLauncher -c Release
```

- [ ] **Step 4: Add change ownership guidance**

Direct UI and dialogs to `MainWindow.xaml.cs`/`Views`, app state and commands to `ViewModels/MainViewModel.cs`, server lifecycle and schedulers to `Core/ServerController.cs` and `Core`, configuration to `Config`, network APIs to `Rest` and `Rcon`, logs to `Logging`, and localized strings to `src/PalServerLauncher.Localization/Strings.resx`.

- [ ] **Step 5: Add verification guidance**

Require the smallest relevant test project or test class for behavioral changes, and `dotnet build` plus `dotnet test` for cross-cutting changes. Preserve the `InternalsVisibleTo` test arrangement rather than exposing internals for unrelated reasons.

### Task 2: Add the subsystem codebase map

**Files:**
- Create: `docs/codebase-map.md`

**Interfaces:**
- Consumes: `AGENTS.md` for shared conventions and repository paths.
- Produces: a balanced subsystem map for quick human or AI orientation.

- [ ] **Step 1: Create `docs/codebase-map.md` with this exact section structure**

```text
# Codebase Map
## Start Here
## Runtime Flow
## Subsystems
## Configuration and Data
## Tests
## Common Change Paths
```

- [ ] **Step 2: Document startup flow**

Explain that `App.xaml.cs` handles command-line branches and initialization, `MainWindow.xaml.cs` owns the WPF view and navigation, and `MainViewModel.cs` connects UI commands and state to `ServerController`.

- [ ] **Step 3: Add a subsystem table**

Include rows for `Core`, `ViewModels`, `Views`, `Config`, `Rest`, `Rcon`, `Logging`, `State`, `Localization`, and `tests`. For each row, name its responsibility and one representative entry point.

- [ ] **Step 4: Document configuration and data paths**

Explain that `LauncherConfig` owns persisted launcher settings and that runtime data such as logs, backups, server files, and SteamCMD files live in the launcher data layout. Point to `LauncherConfig.cs`, `ServerState.cs`, and the existing data-layout documentation if it exists.

- [ ] **Step 5: Add common change paths**

Add concise examples for adding a server action, changing settings, editing UI text, adding a REST/RCON operation, and adding a test.

### Task 3: Verify the documentation

**Files:**
- Verify: `AGENTS.md`
- Verify: `docs/codebase-map.md`

- [ ] **Step 1: Check formatting and scope**

Confirm both files are under about 150 lines combined, contain no secret values or runtime-generated paths, and contain no duplicated end-user feature documentation.

- [ ] **Step 2: Verify repository-relative links**

Resolve every relative Markdown link in both files against the repository; a missing target fails verification.

- [ ] **Step 3: Verify commands and ownership paths**

Compare commands with `docs/building.md` and representative path names with actual files under `src/PalServerLauncher` and `tests/PalServerLauncher.Tests`.

- [ ] **Step 4: Run a documentation-only verification**

Run:

```powershell
git --no-pager diff --check
git --no-pager diff --stat
git --no-pager status --short
```

Expected: no whitespace errors; only the approved documentation files plus this plan appear in status.
