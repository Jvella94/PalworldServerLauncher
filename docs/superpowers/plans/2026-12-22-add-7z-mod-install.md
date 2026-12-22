# Add 7z Support to Mod Installation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Install `.7z` mod archives through the local, Nexus, and remote-update flows that already support ZIP/RAR.

**Architecture:** Reuse SharpCompress to read 7z entries into the existing staging directories, validating entry paths and rejecting encrypted archives and links before applying existing mod detection and installation logic. Update local archive selection, source filtering, localized guidance, and the user guide without changing framework archive handling.

**Tech Stack:** C#/.NET 10 WPF, SharpCompress 0.48.1, xUnit, RESX localization.

**Spec:** [2026-12-22-add-7z-mod-install-design.md](../specs/2026-12-22-add-7z-mod-install-design.md)

## Global Constraints

- Do not add another archive dependency or change framework archive installers.
- Do not add password prompts; encrypted archives remain unsupported and must fail explicitly.
- Preserve rejection of unsafe paths and links, and avoid partially installing invalid archives.
- Do not change existing ZIP/RAR or raw Pak-family behavior.

## Review Focus

- A 7z entry with an absolute or parent-traversing path must not write outside staging; test it in `FrameworkInstallTests`.
- An encrypted 7z archive must fail explicitly instead of installing partial output; test it in `FrameworkInstallTests`.
- A corrupt or truncated 7z archive must report invalid archive data; test it in `FrameworkInstallTests`.
- A valid 7z archive must be accepted via local and Nexus paths, including archive-source classification; test each in `FrameworkInstallTests`.
- A valid 7z remote update must preserve the existing update validation and disabled loose-pak naming; test it in `RemoteModUpdateTests`.

---

### Task 1: Extract and install 7z mod archives

**Files:**
- Modify: `src/PalServerLauncher/Core/ModService.cs`
- Test: `tests/PalServerLauncher.Tests/FrameworkInstallTests.cs`
- Test: `tests/PalServerLauncher.Tests/RemoteModUpdateTests.cs`
- Add: `tests/PalServerLauncher.Tests/TestData/Example7z.7z`
- Add: `tests/PalServerLauncher.Tests/TestData/Traversal7z.7z`
- Add: `tests/PalServerLauncher.Tests/TestData/Encrypted7z.7z`

**Interfaces:**
- Consumes: `ModService.InstallLocalModZip(string)`, `ModService.InstallNexusArchive(byte[], string, long)`, and `ModService.UpdateExistingModArchive(ModEntry, byte[], string)`.
- Produces: 7z extraction into the existing staging folders with the existing install result and error behavior. Local 7z installs use source `"7Z"`; Nexus installs retain source `"Nexus"`.

- [x] **Step 1: Add failing local/Nexus extraction tests** in `FrameworkInstallTests.cs`. Use `Example7z.7z` containing `Example.pak` and `Example.utoc`; assert local install returns source `"7Z"` and copies both files to `LoosePaksDir`, and Nexus install with filename `Example.7z` returns source `"Nexus"` and copies both files.
- [x] **Step 2: Run the focused tests to verify they fail.**

Run: `dotnet test --filter "FullyQualifiedName~FrameworkInstallTests"`
Expected: the new tests fail because `.7z` is rejected or not extracted.

- [x] **Step 3: Add failing remote-update and rejection tests.** In `RemoteModUpdateTests.cs`, update a disabled loose pak and its companion from `Example7z.7z`, asserting the disabled files are replaced and the enabled pak path remains absent. In `FrameworkInstallTests.cs`, assert `Traversal7z.7z` is rejected without writing outside staging, `Encrypted7z.7z` raises an `InvalidDataException` whose message identifies encryption without installing files, and truncated archive bytes raise `InvalidDataException`.
- [x] **Step 4: Run the focused tests to verify the new cases fail.**

Run: `dotnet test --filter "FullyQualifiedName~FrameworkInstallTests|FullyQualifiedName~RemoteModUpdateTests"`
Expected: 7z cases fail while existing ZIP/RAR cases continue to pass.

- [x] **Step 5: Implement 7z identification and safe extraction** in `ModService.cs`. Use `SharpCompress.Archives.ArchiveFactory.OpenArchive(Stream, ReaderOptions)` and `IArchiveEntry.OpenEntryStream()`; reject encrypted entries, links, rooted paths, and paths that resolve outside staging. Wrap unsupported/corrupt archive errors as `InvalidDataException`. Route local installs, Nexus archives, and remote updates through the extractor while preserving their existing source labels and installation logic.
- [x] **Step 6: Run the focused tests to verify they pass.**

Run: `dotnet test --filter "FullyQualifiedName~FrameworkInstallTests|FullyQualifiedName~RemoteModUpdateTests"`
Expected: all selected tests pass, including existing ZIP/RAR cases.

### Task 2: Expose 7z support in the UI and guidance

**Files:**
- Modify: `src/PalServerLauncher/Views/ModsDialog.cs`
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
- Test: `tests/PalServerLauncher.Tests/ModsPageTests.cs`
- Modify: `docs/mods.md`

**Interfaces:**
- Consumes: `ModService` 7z installation support from Task 1.
- Produces: `.7z` visible in the archive file picker and local source filter; help text lists ZIP, RAR, and 7z.

- [x] **Step 1: Add failing UI assertions** in `ModsPageTests.cs` that the local archive filter includes `*.7z`, the source filter includes `"7Z"`, and a successful Nexus `.7z` download installs instead of showing the unsupported-file error. Replace the prior unsupported `.7z` assertion.
- [x] **Step 2: Run the focused UI test to verify it fails.**

Run: `dotnet test --filter "FullyQualifiedName~MainWindowLayoutTests"`
Expected: the new `.7z` picker/source/install assertions fail.

- [x] **Step 3: Update the archive source filter and localization resources.** Add `"7Z"` in `ModsDialog.cs`; update the install tooltip and file filter in all listed RESX files to mention `.7z`.
- [x] **Step 4: Update `docs/mods.md`** to list 7z alongside ZIP/RAR and document that encrypted archives are unsupported.
- [x] **Step 5: Run focused UI and localization tests.**

Run: `dotnet test --filter "FullyQualifiedName~MainWindowLayoutTests|FullyQualifiedName~LocalizationSmokeTests"`
Expected: selected tests pass and all localized resource keys remain consistent.

### Task 3: Verify the complete change

**Files:**
- Verify: all files changed in Tasks 1–2.

- [x] **Step 1: Run the complete test suite.**

Run: `dotnet test`
Expected: all tests pass.

- [x] **Step 2: Build the application.**

Run: `dotnet build`
Expected: build succeeds without errors.

- [x] **Step 3: Launch the WPF application** with `dotnet run --project src\PalServerLauncher` so the user can review the updated Mods page.
