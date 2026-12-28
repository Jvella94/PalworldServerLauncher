# Installing and managing mods

The launcher can manage Steam Workshop mods, loose Unreal Engine `.pak` mods, UE4SS script mods, and
PalSchema content. All examples below use the default server location:

```text
PalworldServerLauncher\PalServer\
```

Older installations may use:

```text
PalworldServerLauncher\PalworldDedicatedServer\
```

The launcher uses whichever server folder actually exists. Stop the server before changing framework or pak
files when the mod author does not explicitly support hot changes.

Open **Mods** from the main window to use the mod tools described below.

The **Mods** page contains the full mod editor:

- **Mod sources** - Steam Workshop account and add controls, Nexus/ZIP installs, and frameworks
- **Mod actions** - profile, directory refresh, update checks, and local-client sync controls; Workshop update and rollback are in the Steam Workshop tab
- **Installed Mod Library** - tracked mods, enable states, load order, and local-client sync

Changes remain in the editor when switching pages. Use **Save** to apply them or **Cancel** to discard
unsaved settings; installing or removing files takes effect immediately.

Use **Refresh directories** to discover mods added directly to the server's Workshop, loose Paks,
UE4SS Mods, or PalSchema Content folders without restarting the launcher. The refresh adds new entries only;
existing tracked rows and unsaved edits are preserved.
UE4SS framework folders are excluded from discovery and tracked mod entries because they are shipped as framework
infrastructure rather than user-installed script mods. These include `shared`, `ActorDumperMod`,
`CheatManagerEnablerMod`, `ConsoleCommandsMod`, `ConsoleEnablerMod`, `SplitScreenMod`, `LineTraceMod`,
`BPML_GenericFunctions`, `BPModLoaderMod`, `jsbLuaProfilerMod`, and `Keybinds`.

The Installed Mod Library includes name/source search, source and enable-state filters, bulk enable/disable
controls, individual local-client sync settings, and an unsaved-change summary. Mod removals use the mod's actual
source layout: Workshop/Nexus/ZIP folders, loose Pak-family files, or a PalSchema content package.

On Save and before server start, the launcher reconciles selections across all components of a tracked mod.
Managed loose Pak originals are kept outside the server Paks directory; only server-enabled, non-client-only
files are deployed there. UE4SS and PalSchema folders are kept outside the frameworks' active mod directories
when disabled. If files cannot be reconciled or bundle metadata is missing, the server start is cancelled and
the error is logged rather than starting with the wrong mods.

The Overview shows configured enabled and tracked mod counts, not whether the game loaded each mod. In the
library, **Logs** searches retained launcher session logs and available UE4SS logs for the mod's name, package, folder, or Workshop ID
and shows up to the latest 500 matching lines. Errors that do not identify the mod can be missed; consult the
full logs when investigating. The displayed installed date updates after a successful mod replacement.

Both the mod and framework log viewers let you filter by source file and recognized severity, search text,
select and copy output, and refresh from disk. Severity highlighting recognizes common level markers; lines
without one appear under **Other**, so check those too. Refresh is manual and the mod viewer's 500-line limit
still applies before filtering. Read errors are shown alongside any available output.

## Steam Workshop mods

1. Select **Steam Workshop** under **Mod sources** and start Steam sign-in if you have not already signed in.
2. Enter a Workshop ID or URL in **Add by ID**.
3. Save the mod entry and enable it in the mod list.
4. Use **Save** before starting or restarting the server.

Workshop mods are stored under:

```text
<server root>\Mods\Workshop\<workshop id>\
```

The launcher tracks enabled mods in:

```text
<server root>\Mods\PalModSettings.ini
```

This file is maintained by the launcher. Do not edit it while the server is running.

The Mods panel also provides update checks, bulk updates, rollback snapshots, load-order controls,
dependency warnings, and profile export/import. Mods without server support are not added to the active
Workshop list. The launcher no longer forces server support: previously forced Workshop mods have their
original metadata restored from the SteamCMD cache on the next sync. If the original is unavailable, the
mod remains inactive until it can be restored.

The Mods panel checks tracked Steam Workshop, Nexus, and GitHub release sources and lists mods it cannot
check by name. Direct download URLs can be updated manually, but cannot be checked for a new version.
The first Nexus check retrieves each mod's files; subsequent checks use Nexus's recent-update feed to skip
unchanged mods. A full file check is repeated after 28 days, or when the feed is unavailable.
UE4SS and PalSchema also show whether
their framework files are detected and provide a dedicated **Check for updates** button.

## Editing mod config files

The **Installed Mod Library** shows a **Config** button for tracked mods with recognized config files.
The launcher detects common Palworld mod formats including:

- Lua: `config.lua`, `settings.lua`, `options.lua`, and related Lua config names
- TOML, INI, CFG, and CONF
- JSON and JSONC
- YAML/YML
- XML and Java `.properties`
- text files with `key=value` settings

Select a detected file in the editor, make changes, and use **Save**. Saving preserves the file's encoding
and keeps comments and unrelated text intact; it also creates a timestamped `.bak` copy beside the config.
Use **Open folder** to inspect or edit a file outside the built-in editor.

The Config button is intentionally disabled for loose `.pak` sets and mods for which the launcher cannot
identify a config file. Binary and executable mod files are never rewritten by this feature.

## Nexus Mods

The Nexus Mods fields accept either a numeric mod ID or a full Nexus mod-page URL, for example:

```text
3786
https://www.nexusmods.com/palworld/mods/3786
```

URLs may include Nexus query parameters or end with a trailing slash. Use **Nexus API key** to view or edit
your key, then save the Mods page to keep it. **Validate API Key** checks the current key with Nexus.
Configure a key before installing Nexus mods or downloading frameworks. Nexus downloads retain their Nexus source and
mod ID regardless of whether they contain loose Paks, UE4SS scripts, or PalSchema content.

Choose one or more active Nexus files in the selection window. Each file is tracked separately; already
installed files are excluded. Files that would overlap an existing mod are rejected; use the existing mod's
Update button instead. Cancelling leaves installed mods unchanged. If installation fails after some files
have been installed, the launcher identifies those files. Nexus may require a qualifying account for direct
API downloads; download errors are shown in the launcher.

## Linking an existing mod to a remote source

1. In **Installed Mod Library**, choose **Source** on the mod's row.
2. Enter a Palworld Nexus mod-page URL, Steam Workshop item URL, GitHub repository/releases URL, or direct
   HTTPS URL to a ZIP or `.pak`/`.utoc`/`.ucas` file. Leave the field blank to use the original source, if any.
   ZIP downloads can use extensionless URLs; individual Pak-family downloads need their file extension in the URL.
3. Save the Mods page. Use **Check updates** to check versioned sources, or the row's **Update** button
   to download and install an update. For GitHub, the latest non-prerelease release and its supported assets
   are used. If one GitHub repository publishes several mods, set **Release tag prefix** (for example`r
   `BetterCapture-`) so only that mod's releases are checked (pasting a `/releases/tag/<ModName>-v1.0` link fills it in for you), and optionally an **Asset name filter** with`r
   `*`/`?` wildcards separated by `;` (for example `BetterCapture*.zip`). Direct URLs are manually re-downloaded and cannot report whether a new version exists.
4. Choose the file when multiple Nexus release variants or GitHub assets are available. Restart the server
   after a successful update.

The launcher verifies the update against the existing mod before replacing files and preserves recognized
config files. It refuses bundled, ambiguous, or mismatched installations rather than changing unrelated mods.
PalSchema updates that change existing configuration files are also rejected; merge those files manually.
Workshop links need a saved Steam account; changing the remote source of a Workshop-installed mod disables
automatic Workshop downloads for its original item until that source is restored.

Source URLs are stored in launcher settings and included in exported mod profiles. Do not put credentials,
API keys, or secret tokens in them.
The source editor shows the automatically derived Nexus or Workshop URL when available. Loose files discovered
without a recorded Nexus mod ID need a URL entered manually.

## Local archive mods

Use **Install archive** in the **Other Mod Sources > Nexus / Archives** tab to select a local ZIP, RAR, or 7z mod
archive. Nexus downloads and remote mod updates also support ZIP, RAR, and 7z. Imports support:

- server mods containing `Info.json`, which are copied into `Mods\Workshop`
- loose `.pak`, `.utoc`, or `.ucas` sets, which are staged in `<server root>\managed-loose-paks` and deployed
  to `Pal\Content\Paks\~mods` when enabled for the server
- bundled UE4SS/Pak packages, which copy `.pak` files into `Pal\Content\Paks\~mods` and copy
  `Pal/Binaries/Win64/ue4ss/Mods/<mod>` scripts into the active server UE4SS Mods folder
- standalone UE4SS script packages containing `enabled.txt` and `Scripts`, which are copied into the active
  UE4SS Mods folder
- native UE4SS client mods laid out under `Pal/Binaries/Win64/ue4ss/Mods/<mod>` with `enabled.txt` and
  `dlls/main.dll`, which are tracked as **Client only** and synchronized to the configured local Palworld client;
  these DLL mods are not installed into server-active UE4SS folders. Remove an existing tracked native UE4SS
  mod before importing it again
- PalSchema content packages containing `.json` or `.jsonc` files below a `blueprints` directory, which are
  identified automatically and copied into the active UE4SS PalSchema `mods` folder
- standalone PalSchema JSON/JSONC files below `raw`, which are normalized to the runtime `blueprints` folder
- complete PalSchema packages already laid out under `Mods/PalSchema/mods/<package>`, which are copied intact,
  including `raw` content and translations; archives with multiple package folders are managed as one bundled mod

Encrypted or multi-part 7z archives and password-protected or multi-part RAR archives are not supported. Bundled
mods still require manual updates.

For example, `BaseCampItemStacker/blueprints/BaseCampItemStacker.jsonc` is detected as the PalSchema package
`BaseCampItemStacker`. A standalone `SoloArenaRewardModifier/raw/solo_arena_reward_modifier.jsonc` is installed as
`SoloArenaRewardModifier/blueprints/solo_arena_reward_modifier.jsonc`. A full
`Mods/PalSchema/mods/<package>` tree keeps its original package layout. Locally installed regular mods are marked
with source `ZIP`, `RAR`, or `7Z`; PalSchema packages are marked with source `PalSchema`. Their UTC install time is
stored in the mod profile and displayed in the Mods list.

## Loose `.pak`, `.utoc`, and `.ucas` mods

Loose pak-family mods do not need a Workshop folder or `Info.json`. Place the mod files in:

```text
<launcher server root>\managed-loose-paks\
```

A mod may contain one or more of these file types:

- `.pak`
- `.utoc`
- `.ucas`

Keep all files that share a base name together. For example, enable a set such as:

```text
ExampleMod.pak
ExampleMod.utoc
ExampleMod.ucas
```

Use **Open loose Paks folder** in **Frameworks** to reach this location. Use **Refresh directories** to add
untracked Pak groups to the Installed Mod Library. Newly discovered staged Paks start disabled for the server.
On **Save**, tracked legacy loose files in the server's `~mods` folder, including older `.disabled` files,
are moved to staging and active server copies are deployed to `~mods`. Imported loose Paks are staged directly.
Disabling a tracked mod removes its
unchanged launcher-owned server copies, not the staged originals. Conflicting or changed server files are
preserved and reported; server startup is blocked until the conflict is resolved. Hover over the group
name to see the latest local modification time among its files; this is not necessarily the mod's release date.
To clear a broken entry whose files are already missing, delete it from the library and select **Save**.

### How the managed loose Pak store works

- **Staged originals.** `<server root>\managed-loose-paks\` holds the launcher's source copy of every tracked
  loose Pak file. These files are never deleted when a mod is disabled.
- **Deployment manifest.** `<server root>\.palworld-server-paks.json` records each file the launcher has copied
  into `~mods` and its SHA-256 hash. Only files listed there are treated as launcher-owned.
- **Reconciliation.** On **Save** and before server start, enabled sets are copied to `~mods` and disabled sets
  have their unchanged launcher-owned copies removed. Changes are recorded in the manifest before files are
  touched, so an interrupted deployment is detected on the next run and flagged for review.
- **Safety checks.** If a deployed file was edited, its staged original is missing, or an untracked file in
  `~mods` conflicts with a staged copy, the launcher preserves the server file, reports the problem, and blocks
  server start until it is resolved.
- **Local client sync.** Client copies are taken from the staged originals, so client-only Paks never need to be
  deployed to the server.

When a loose `.pak` mod prevents the server from finishing launch, use the included diagnostic script:

```powershell
pwsh -File scripts/find-broken-pak.ps1
```

By default, the script uses the repository's Debug build:

```text
src\PalServerLauncher\bin\Debug\net10.0-windows\win-x64\PalworldServerLauncher\
```

`-ServerRoot` can be a launcher data folder or a direct server install folder. The script automatically
checks `PalServer`, the legacy `PalworldDedicatedServer` folder, and the `PalworldServerLauncher`
subfolder layout.

The diagnostic requires REST API to be enabled and an admin password to be configured in
`Pal\Saved\Config\WindowsServer\PalWorldSettings.ini`. It considers launch successful when
`GET /v1/api/metrics` responds with valid Basic-authenticated metrics, matching the launcher health
monitor. `-RestApiPort`, `-AdminPassword`, and `-RestHost` can override the detected values.

Each run writes both a timestamped log and `last-run.log` under
`.pak-diagnostic-logs` next to the server root:

```text
<server root>\.pak-diagnostic-logs\find-broken-pak-<timestamp>.log
<server root>\.pak-diagnostic-logs\last-run.log
```

The logs record candidate groups, every test result, files moved and restored, and the confirmed culprit.

If the server executable is installed somewhere else or the automatic lookup cannot find it, pass its full
path explicitly:

```powershell
pwsh -File scripts/find-broken-pak.ps1 `
  -ServerRoot "C:\Servers\PalworldServerLauncher" `
  -ServerExecutable "D:\Palworld\PalServer\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe"
```

The script first moves every loose pak-family group outside the Paks tree and verifies that the server starts
with no loose pak mods loaded. It then adds each group back one at a time. Groups that load successfully stay
in `~mods`; the first group that causes the REST launch check to fail is moved into a timestamped
`<server root>\.pak-diagnostic-...\confirmed\` folder outside the Paks tree. It never deletes pak files.

Always use the file layout required by the mod author. Palworld mod archives commonly differ in whether they
are mounted through `~mods`, a framework, or another loader.

## UE4SS

UE4SS has two supported placements. Use one of them, not both.

In the Mods page, use:

- **Subscribe on Steam** to search the Palworld Steam Workshop for UE4SS.
- **Download and install** to use Nexus mod `2237` (`4.0.0` in the latest supplied package).
- **Download from Nexus** to open Nexus mod [2237](https://www.nexusmods.com/palworld/mods/2237).
- **Install ZIP** to install a downloaded UE4SS archive locally.
- **Open UE4SS Mods Folder** to manage or verify the active script-mod folder.

Nexus-installed UE4SS uses the same server directory as a manually installed copy. Its source is shown as Nexus,
but the same Workshop compatibility and duplicate-install warnings still apply.

### Workshop UE4SS

Install UE4SS as a Steam Workshop mod from the Mods panel, enable it, save, and restart the server. The
launcher deploys UE4SS and its native mods under:

```text
<server root>\Mods\NativeMods\UE4SS\
<server root>\Mods\NativeMods\UE4SS\Mods\
```

Put UE4SS Lua/script mods in the `Mods` folder above. The **Open UE4SS Mods Folder** button opens the active
deployed folder when a Workshop UE4SS install is present.

### Hand-installed UE4SS

If you install UE4SS yourself, extract it into:

```text
<server root>\Pal\Binaries\Win64\
```

The hand-installed script-mod folder is:

```text
<server root>\Pal\Binaries\Win64\ue4ss\Mods\
```

UE4SS normally loads through:

```text
<server root>\Pal\Binaries\Win64\dwmapi.dll
```

Do not keep a hand-installed copy and a Workshop UE4SS copy active at the same time. The launcher detects this
conflict and warns before save/start. To temporarily disable a hand install without deleting it, rename
`dwmapi.dll` to `dwmapi.dll.bak`.

Workshop-native mods are deployed to `Mods\NativeMods\UE4SS\Mods`, not to the hand-installed
`Pal\Binaries\Win64\ue4ss\Mods` folder. They will not reach a hand-installed UE4SS. Use the matching UE4SS
installation for the mods you enable.

## PalSchema

PalSchema is a separate framework whose DLL and JSON content are managed in the **PalSchema** section of the
Mods page.

Use **Subscribe on Steam** to search the Palworld Steam Workshop. The **Download from Nexus** button opens
Nexus mod [2361](https://www.nexusmods.com/palworld/mods/2361). The launcher uses locked Nexus mod ID `2361`
(`0.6.72` in the latest supplied package) for **Download and install**.

PalSchema content packages are installed below the active UE4SS installation's `PalSchema\mods` folder.
The launcher prefers an existing Workshop PalSchema installation, then an existing hand-installed one; if
neither exists, it follows the detected UE4SS layout. Installing content does not install PalSchema itself.
Local client sync copies packages to the client's `ue4ss\Mods\PalSchema\mods` folder.

Packages previously stored under `Mods\PalSchema\Content` remain visible and manageable, but are not moved
automatically. Reinstall an affected package to place it in the runtime folder; its old files are retained.

### Install from Nexus Mods

1. Configure a Nexus Mods API key in the Mods page.
2. Click **Download and install**. The Nexus mod ID is fixed in launcher configuration.

The launcher downloads the primary file and extracts supported PalSchema DLL and JSON files.

You can also click **Install ZIP** and select a downloaded framework archive. The ZIP should contain
`PalSchema*.dll` files and, where applicable, JSON content.

Server PalSchema locations:

```text
<server root>\Mods\PalSchema\
<server root>\Mods\PalSchema\Content\
<server root>\Pal\Binaries\Win64\PalSchema*.dll
<server root>\Mods\NativeMods\UE4SS\Mods\PalSchema\mods\<PackageName>\
<server root>\Pal\Binaries\Win64\ue4ss\Mods\PalSchema\mods\<PackageName>\
```

For a locally synced Palworld client, the corresponding layout is:

```text
<Palworld root>\Pal\Binaries\Win64\ue4ss\Mods\PalSchema\
<Palworld root>\Pal\Binaries\Win64\ue4ss\Mods\PalSchema\mods\<PackageName>\
```

Use **Import JSON content** to copy a single `.json` file into the legacy `Mods\PalSchema\Content` folder.
**Open PalSchema folder** opens that legacy folder in Explorer. Restart the server after installing or changing
the framework unless the mod author says it can be reloaded live.

## Verify UE4SS and PalSchema

Installing framework files does not by itself prove that UE4SS or PalSchema loaded. Use both file checks and
a fresh server startup.

### Check the installed files

For a Workshop UE4SS installation, verify that the server deployed:

```text
<server root>\Mods\NativeMods\UE4SS\
<server root>\Mods\NativeMods\UE4SS\Mods\
```

For a hand-installed UE4SS, verify both:

```text
<server root>\Pal\Binaries\Win64\dwmapi.dll
<server root>\Pal\Binaries\Win64\ue4ss\
```

For the dedicated-server PalSchema framework, verify at least one:

```text
<server root>\Pal\Binaries\Win64\PalSchema*.dll
<server root>\Mods\PalSchema\
```

Open **Mods** and use **Open UE4SS Mods Folder**. It opens the active UE4SS folder or reports that UE4SS is
not installed. The launcher also warns if both a Workshop and hand-installed UE4SS are active, because loading
two copies can crash the server.

### Verify a successful runtime startup

1. Stop the server completely.
2. Save or apply any framework/mod changes.
3. Start the server with the normal **Start** button.
4. Keep an eye on the main launcher log window and check for framework startup messages or errors.
5. Use one known PalSchema or UE4SS mod as a test and confirm that its in-game behavior or console log appears.

The launcher log is not a complete framework health report; UE4SS and PalSchema verify themselves internally
and individual frameworks may print different messages. The strongest checks are:

- UE4SS: the server starts normally and an enabled UE4SS Lua/script mod loads or produces its startup log.
- PalSchema: the server starts normally and a PalSchema JSON content mod produces its expected content.

If the server crashes or restarts repeatedly, remove recently added framework/content files and test UE4SS and
PalSchema separately. Check for duplicate UE4SS installations first.

## Local client synchronization

Server and local-client mods are not the same install. The launcher can copy enabled pak-family mods to a
Palworld installation on the same computer.

In **Custom mods directory**, leave the field blank for the normal server `Mods\Workshop` source, or enter an
optional custom source folder. This controls where the launcher discovers tracked server mods; it does not
replace the server install location.

In **Local client mods directory**, enter either:

- a Palworld installation folder, such as `C:\SteamLibrary\steamapps\common\Palworld`, or
- the direct `~mods` folder:

```text
C:\SteamLibrary\steamapps\common\Palworld\Pal\Content\Paks\~mods\
```

Each tracked mod has a **Client** checkbox. Enable it for a server-enabled mod that should also be copied
locally, then click **Sync local client**. Mark a mod **Client only** to keep it out of dedicated-server
activation and sync it to the local client even when the **Client** checkbox is clear or server mods are off.
Client-only loose Paks are copied from staging with normal active filenames, independently of server enablement.
Client-only Workshop mods are downloaded when Workshop launch sync is enabled. Local-client synchronization
must still be enabled in the mod settings.

The launcher also recognizes UE4SS and PalSchema files and routes them to the corresponding client folders.
Native UE4SS client mods imported from an archive are marked **Client only** automatically. They are excluded
from dedicated-server activation and use the local-client sync setting and configured client folder like other
client-only mods. Clearing **Client only** for these DLL mods shows a warning and leaves them client-only. Synced
files are temporary: when the server stops, unchanged files created by the launcher are removed.
Existing client files are never overwritten, and changed files are kept. A resizable message groups
conflicts, modified files, and files or folders added under `~mods` or a synced mod folder by reason. It also
shows details when a synchronization or cleanup operation fails. If the launcher was closed when the server stopped,
cleanup runs when it next starts and finds no running server. The launcher remembers synced client locations
even if the configured location changes.

`.log` files are not copied, removed, or included in cleanup notices. `config.lua` files are omitted from
conflict and cleanup notices; existing or changed copies are still preserved, and unchanged launcher-created
copies are still removed during cleanup.

The manifest in `~mods` tracks ownership. If it is missing, damaged, or from an older launcher version that
did not record enough information, files are left untouched and the launcher reports the problem. Review the
old files and manifest manually before syncing again.

## Mod profiles and load order

Use **Export profile** to save the tracked mod list, enable states, load order, dependencies, and source
metadata. Use **Import profile** to restore a saved profile.

When a mod format supports load-order editing, use the up/down controls in the Mods list. Framework mods and
dependency-sensitive mods should be placed according to the framework or mod author's instructions.

## Troubleshooting

### The mod does not load

- Confirm the server was restarted after enabling or installing it.
- Check that the correct mod format and destination were used.
- Confirm the mod supports dedicated servers or use **Force** only with an appropriate warning understood.
- Verify dependencies and load order.
- Use **Check updates** and **Update all** for tracked Workshop mods.

### Both UE4SS and PalSchema were installed, but neither loads

- Confirm the server has been restarted.
- Do not mix a Workshop UE4SS with a hand-installed UE4SS.
- Check the UE4SS or PalSchema folder used by the mod and framework.
- Open **Framework logs** on the Mods page to view the full UE4SS log, including PalSchema messages recorded there.
- Use a mod row's **Logs** action to find matching entries in launcher and framework logs.

### Paks are not detected

- Confirm the files are in `<server root>\managed-loose-paks` (or in `~mods` for legacy files that have not
  yet been migrated by **Save**).
- Keep `.pak`, `.utoc`, and `.ucas` files with the same base name.
- Use **Refresh directories** after moving or renaming files.
- Enable or disable tracked Pak sets through the launcher rather than changing deployed files individually.
