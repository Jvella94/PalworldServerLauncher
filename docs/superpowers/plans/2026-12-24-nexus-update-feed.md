# Nexus Remote Update Feed Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Speed up repeated Nexus mod update checks by using Nexus's recently-updated-mods feed and persisted per-mod checkpoints.

**Architecture:** Add a typed Nexus V1 client call for `/v1/games/palworld/mods/updated.json?period=1m`. Persist the checked Nexus mod and installed-file identity with the last successful full check time on each `ModEntry`; do full per-mod checks on the initial scan and when a checkpoint is at least 28 days old, otherwise fetch files only when the feed reports a newer file update. Do not advance checkpoints for feed-only skips or available updates. If the feed fails, preserve current behavior by checking each Nexus mod individually and surfacing the feed failure.

**Tech Stack:** C#, .NET 10 Windows/WPF, `System.Text.Json`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-24-nexus-update-feed-design.md`

## Global Constraints

- Preserve the current update-detection behavior, including finding releases older than the feed's rolling window.
- Keep Steam, GitHub, and direct-source behavior unchanged.
- Do not add parallel requests, downloads, or UI progress redesign in this change.
- If the shared feed request fails, fall back to the existing per-mod file checks and show the usual per-mod availability/error results.
- Keep update-check state in the existing launcher config serialization.

## Review Focus

- A missing or mismatched cached Nexus mod ID must trigger a files lookup — test the initial scan and changed linked mod ID.
- A checkpoint at least 28 days old must trigger a files lookup — test the stale boundary with a fixed clock.
- A feed entry with a newer `latest_file_update` must trigger a files lookup, while an absent/unchanged entry with a fresh checkpoint must not — test both choices and resulting API request counts.
- A failed or malformed feed must not be interpreted as “no updates” — test full per-mod fallback and a visible failure message.
- Non-Nexus sources must retain their current behavior and must not depend on the Nexus feed — test a check containing no eligible Nexus entries.

---

### Task 1: Nexus updated-mods API client

**Files:**
- Modify: `src/PalServerLauncher/Rest/NexusModsClient.cs`
- Test: `tests/PalServerLauncher.Tests/NexusModIdTests.cs`

**Interfaces:**
- Produces `NexusModUpdate(long ModId, long LatestFileUpdate)`.
- Produces `Task<IReadOnlyList<NexusModUpdate>> GetRecentlyUpdatedModsAsync(CancellationToken ct = default)`.
- The method sends the configured API key to `GET https://api.nexusmods.com/v1/games/palworld/mods/updated.json?period=1m`, parses the JSON array, and throws on unsuccessful HTTP responses or invalid feed JSON so callers can use the safe fallback.

- [x] **Step 1: Add failing client tests** for the endpoint path, API-key header, multiple `mod_id`/`latest_file_update` entries, unsuccessful HTTP status, and malformed JSON.
- [x] **Step 2: Run the focused tests and confirm they fail** because the feed model and method do not exist.

Run: `dotnet test --filter "FullyQualifiedName~NexusModIdTests"`

- [x] **Step 3: Implement the feed record and client method** in `NexusModsClient.cs`, using the existing `GetApiAsync` and cancellation-token patterns.
- [x] **Step 4: Run the focused tests and confirm they pass.**

Run: `dotnet test --filter "FullyQualifiedName~NexusModIdTests"`

Expected: Nexus client tests pass.

### Task 2: Checkpointed update orchestration and documentation

**Files:**
- Modify: `src/PalServerLauncher/Config/ModEntry.cs`
- Modify: `src/PalServerLauncher/Rest/NexusModsClient.cs`
- Modify: `src/PalServerLauncher/Views/ModsDialog.cs`
- Test: `tests/PalServerLauncher.Tests/NexusModIdTests.cs`
- Test: `tests/PalServerLauncher.Tests/ModsPageTests.cs`
- Modify: `docs/mods.md`

**Interfaces:**
- Adds `NexusUpdateCheckedModId`, `NexusUpdateCheckedAt`, `NexusUpdateCheckedFileId`, and `NexusUpdateCheckedVersion` to `ModEntry`; `NexusUpdateCheckedAt` is a UTC Unix timestamp, and the properties are copied by `Clone()`.
- Adds `NexusModsClient.ShouldFetchModFiles(long modId, long checkedModId, long checkedAt, long? latestFileUpdate, DateTimeOffset now)` so cache, age, and feed decisions can be tested deterministically. It returns true for an absent/mismatched checkpoint, a checkpoint at least 28 days old, or a feed timestamp newer than the checkpoint.
- `ModsDialog.OnCheckUpdates` uses one shared Nexus client/feed request for eligible Nexus entries, reuses the existing files/release comparison for required lookups, and persists checkpoints only when a file lookup confirms the installed file is current.

- [x] **Step 1: Add failing checkpoint-policy tests** for missing/mismatched IDs, fresh unchanged entries, newer feed timestamps, and the one-month stale boundary using a fixed `now`.
- [x] **Step 2: Run the focused policy tests and confirm they fail.**

Run: `dotnet test --filter "FullyQualifiedName~NexusModIdTests"`

- [x] **Step 3: Add the checkpoint properties and policy helper**, including copying the properties in `ModEntry.Clone()`.
- [x] **Step 4: Run the focused policy tests and confirm they pass.**

Run: `dotnet test --filter "FullyQualifiedName~NexusModIdTests"`

- [x] **Step 5: Add WPF integration tests** proving that no eligible Nexus entries means no feed request, one shared feed request skips a fresh unchanged Nexus mod, a newer feed entry triggers only that mod's files request and reports an update, and failed or malformed feeds fall back to per-mod checks with the failure shown.
- [x] **Step 6: Run the focused UI and client test suites and confirm they fail for the missing orchestration behavior.**

Run: `dotnet test --filter "FullyQualifiedName~MainWindowLayoutTests|FullyQualifiedName~NexusModIdTests"`

- [x] **Step 7: Integrate feed-based selection into `OnCheckUpdates`**, preserving existing Steam/GitHub/direct handling, full checks for uncached/stale entries, per-mod error reporting, and fallback when feed retrieval/parsing fails.
- [x] **Step 8: Update `docs/mods.md`** to describe the initial full scan and faster subsequent checks, including the periodic full refresh for stale checkpoints.
- [x] **Step 9: Run focused tests, build, and diff validation.**

Run:
- `dotnet test --filter "FullyQualifiedName~MainWindowLayoutTests|FullyQualifiedName~NexusModIdTests"`
- `dotnet build`
- `git diff --check`

Expected: focused tests pass, the project builds, and `git diff --check` reports no whitespace errors.

- [x] **Step 10: Run the launcher for user review.**

Run: `dotnet run --project src\PalServerLauncher`

Expected: the WPF launcher starts successfully and remains available for review.
