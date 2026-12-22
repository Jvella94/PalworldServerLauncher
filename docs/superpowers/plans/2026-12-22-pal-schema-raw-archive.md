# PalSchema Archive Layout Support Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Install the supplied standalone raw PalSchema archive and the complete multi-package PalSchema archive while keeping both manageable from one bundled entry.

**Architecture:** Extend the shared PalSchema archive installer to preserve package directories already under `Mods/PalSchema/mods`, returning one entry with all package identifiers for multi-package archives. Keep the standalone `raw` fallback that maps recognized JSON/JSONC files to `blueprints`; make bundle-aware config discovery, client sync, and removal handle every identifier.

**Tech Stack:** .NET 10, C#, xUnit, WPF launcher.

**Spec:** `docs/superpowers/specs/2026-12-22-pal-schema-raw-archive-design.md`

## Global Constraints

- Keep current `blueprints` package behavior and unrelated archive-format behavior unchanged.
- Do not accept arbitrary JSON/JSONC elsewhere in an archive as a PalSchema mod.
- Map recognized standalone `raw` content to the runtime-required `blueprints` directory.
- Preserve complete `Mods/PalSchema/mods/<package>` trees, including `raw` and translation files.
- Track multiple package directories from one archive as one bundled entry and manage all components together.

## Review Focus

- JSON/JSONC beneath an unrelated directory must remain unsupported; test that `InstallLocalModZip` returns null.
- A standalone `raw` JSONC package must retain its package name, filename, and content under runtime `blueprints`; the supplied archive-shape test covers this.
- A complete runtime-tree archive must preserve both package folders and their translations and produce one bundled entry; test the supplied two-package layout.
- Bundle config discovery, client sync, and removal must include every component; test each outcome against both package directories.
- If an archive also contains Pak or UE4SS files, extending the bundle must retain all PalSchema package identifiers; test both Pak and UE4SS bundle paths.
- Existing `blueprints` archives and the shared Nexus import path must remain valid; run the importer test class.

---

### Task 1: Support standalone and prepackaged PalSchema archives

**Files:**
- Modify: `src/PalServerLauncher/Core/ModService.cs` — detect and install both archive layouts, record bundle identifiers, and handle all identifiers during sync and removal.
- Modify: `src/PalServerLauncher/Core/ModConfigService.cs` — discover config files from every bundle component.
- Modify: `tests/PalServerLauncher.Tests/FrameworkInstallTests.cs` — test raw normalization, prepackaged multi-package imports, bundling, sync, and removal.
- Modify: `docs/mods.md` — document both supported archive layouts.

**Interfaces:**
- Consumes: `ModService.InstallLocalModZip(string zipPath)`, `ModService.RecordModBundle`, `ModService.GetBundleIdentifiers`, and the existing PalSchema runtime roots.
- Produces: One `ModEntry` for an archive; when multiple package folders are installed, its `BundleId` identifies every component so discovery, config editing, sync, and removal address all of them.

- [x] **Step 1: Add a failing test for the standalone raw archive**

Add `Installs_palschema_raw_jsonc_archive_to_the_runtime_blueprints_folder`. Install `SoloArenaRewardModifier/raw/solo_arena_reward_modifier.jsonc`, then assert the returned package name and that unchanged content is discoverable under `CustomUe4ssModsDir/PalSchema/mods/SoloArenaRewardModifier/blueprints/`.

- [x] **Step 2: Run the standalone raw test and confirm the missing-layout failure**

Run: `dotnet test tests\PalServerLauncher.Tests\PalServerLauncher.Tests.csproj --filter "FullyQualifiedName~Installs_palschema_raw_jsonc_archive_to_the_runtime_blueprints_folder"`

Expected: Initially failed because the importer returned null; passed after standalone raw normalization was implemented.

- [x] **Step 3: Add a regression test excluding unrelated JSONC**

Add `Unrelated_jsonc_archive_is_not_installed_as_palschema` with `SoloArenaRewardModifier/config/solo_arena_reward_modifier.jsonc`; assert the import returns null.

- [x] **Step 4: Run the exclusion and existing-blueprints tests**

Run: `dotnet test tests\PalServerLauncher.Tests\PalServerLauncher.Tests.csproj --filter "FullyQualifiedName~Unrelated_jsonc_archive_is_not_installed_as_palschema|FullyQualifiedName~Installs_palschema_archive_with_a_root_blueprints_folder"`

Expected: Both pass; the JSONC exclusion passes before and after the raw-format change.

- [x] **Step 5: Add a failing integration test for the full bundled lifecycle**

Add a test with these ZIP entries:
`Mods/PalSchema/mods/ZZZ_MelwenMods - Better Lucky Pals/raw/betterlucky_passive.jsonc`,
`Mods/PalSchema/mods/ZZZ_MelwenMods - Better Lucky Pals/translations/en/betterlucky_text.jsonc`, and
`Mods/PalSchema/mods/ZZZ_MelwenMods - Permanent Surgery Implants BLP Patch/translations/en/blppatch_luckyimplant_en.jsonc`.
Assert the files are preserved under the active runtime root, the returned entry contains a bundle ID, and `ScanDetectedModEntries` yields one grouped entry. Assert config discovery includes all three files, local-client sync copies all three paths, and removing the entry removes both server package directories.

Add `Bundled_palschema_archive_with_pak_keeps_all_package_identifiers` for Pak bundles both with and without a UE4SS script directory; assert both PalSchema identifiers survive and removal clears every component.

- [x] **Step 6: Run the new integration test and confirm it fails**

Run: `dotnet test tests\PalServerLauncher.Tests\PalServerLauncher.Tests.csproj --filter "FullyQualifiedName~Installs_prepackaged_palschema_archive_as_one_bundle"`

Expected: FAIL because the importer currently mishandles the `Mods/PalSchema/mods` wrapper.

- [x] **Step 7: Implement prepackaged-tree import and complete bundle lifecycle support**

In `ModService`, detect `Mods/PalSchema/mods` before generic blueprint/raw detection, copy each package directory intact to the active runtime folder, and record all package names in one bundle entry. When Pak/UE4SS import paths extend that entry, preserve its existing identifiers. Update config discovery, local-client sync, and removal to use every identifier returned for the bundle.

- [x] **Step 8: Run focused importer tests**

Run: `dotnet test tests\PalServerLauncher.Tests\PalServerLauncher.Tests.csproj --filter "FullyQualifiedName~FrameworkInstallTests"`

Expected: PASS, including standalone raw, prepackaged bundle, existing blueprint, local, and Nexus cases.

- [x] **Step 9: Update the mod guide and run full verification**

Document standalone raw normalization and intact prepackaged PalSchema trees. Run `dotnet test` and `dotnet build`.

Expected: All tests pass and the build succeeds.
