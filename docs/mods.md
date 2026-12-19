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

## Steam Workshop mods

1. Start Steam sign-in from the Mods window if you have not already signed in.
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
dependency warnings, profile export/import, and **Force** for mods whose author did not mark them server
compatible. Force should be used only when the mod is known to be safe for a dedicated server.

## Nexus Mods

The Nexus Mods fields accept either a numeric mod ID or a full Nexus mod-page URL, for example:

```text
3786
https://www.nexusmods.com/palworld/mods/3786
```

URLs may include Nexus query parameters or end with a trailing slash. Configure a Nexus API key before
installing Nexus mods or downloading the PalSchema framework.

## Local ZIP mods

Use **Install ZIP** in the mod profile buttons to select a local mod archive. ZIP imports support:

- server mods containing `Info.json`, which are copied into `Mods\Workshop`
- loose `.pak`, `.utoc`, or `.ucas` sets, which are copied into `Pal\Content\Paks\~mods`

ZIP-installed mods are marked with source `ZIP` and their UTC install time is stored in the mod profile and
displayed in the Mods list. Unknown installation times remain visible for mods discovered or imported before
this metric existed.

## Loose `.pak`, `.utoc`, and `.ucas` mods

Loose pak-family mods do not need a Workshop folder or `Info.json`. Place the mod files in:

```text
<server root>\Pal\Content\Paks\~mods\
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

Use **Open loose Paks folder** in the Mods window to reach this location. The launcher groups pak-family files
by base name and lets you enable or disable each mod. Disabled files are renamed with `.disabled` so the engine
does not load them; no files are deleted.

Always use the file layout required by the mod author. Palworld mod archives commonly differ in whether they
are mounted through `~mods`, a framework, or another loader.

## UE4SS

UE4SS has two supported placements. Use one of them, not both.

In the Mods window, use:

- **Subscribe on Steam** to search the Palworld Steam Workshop for UE4SS.
- **Download and install** to use Nexus mod `2237` (`4.0.0` in the latest supplied package).
- **Download from Nexus** to open Nexus mod [2237](https://www.nexusmods.com/palworld/mods/2237).
- **Install ZIP** to install a downloaded UE4SS archive locally.
- **Open UE4SS Mods Folder** to manage or verify the active script-mod folder.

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
Mods window.

Use **Subscribe on Steam** to search the Palworld Steam Workshop. The **Download from Nexus** button opens
Nexus mod [2361](https://www.nexusmods.com/palworld/mods/2361). The launcher uses locked Nexus mod ID `2361`
(`0.6.72` in the latest supplied package) for **Download and install**.

There are two different layout conventions to distinguish:

- **Dedicated server:** the launcher currently installs framework DLLs under `Pal\Binaries\Win64` and JSON
  content under `Mods\PalSchema\Content`.
- **Local client sync:** the launcher copies the framework under
  `Pal\Binaries\Win64\ue4ss\Mods\PalSchema`, where UE4SS expects C++/DLL mods, and keeps JSON content under
  that folder's `Content` directory.

This means a server PalSchema framework is not the same on-disk layout as a local UE4SS PalSchema mod.

### Install from Nexus Mods

1. Configure a Nexus Mods API key in the Mods window.
2. Click **Download and install**. The Nexus mod ID is fixed in launcher configuration.

The launcher downloads the primary file and extracts supported PalSchema DLL and JSON files.

You can also click **Install ZIP** and select a downloaded framework archive. The ZIP should contain
`PalSchema*.dll` files and, where applicable, JSON content.

Server PalSchema locations:

```text
<server root>\Mods\PalSchema\
<server root>\Mods\PalSchema\Content\
<server root>\Pal\Binaries\Win64\PalSchema*.dll
```

For a locally synced Palworld client, the corresponding layout is:

```text
<Palworld root>\Pal\Binaries\Win64\ue4ss\Mods\PalSchema\
<Palworld root>\Pal\Binaries\Win64\ue4ss\Mods\PalSchema\Content\
```

Use **Import JSON content** to copy a single `.json` file into the PalSchema content folder. Use
**Open PalSchema folder** to open that folder in Explorer. Restart the server after installing or changing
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

Each tracked mod has a **Client** checkbox. Enable it for mods that should be copied locally, then click
**Sync local client**.

The launcher also recognizes UE4SS and PalSchema framework files in tracked mod sources and routes them to
the corresponding local client folders. It writes a manifest in the local `~mods` folder so stale launcher
copies are removed after a mod is disabled or removed. Unrelated local mod files are left alone.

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
- Read the framework/mod log output in the main launcher window.

### Paks are not detected

- Confirm the files are in `Pal\Content\Paks\~mods`.
- Keep `.pak`, `.utoc`, and `.ucas` files with the same base name.
- Use **Rescan** in the loose Paks section after moving or renaming files.
- Remove `.disabled` from a file set through the launcher rather than renaming individual files.
