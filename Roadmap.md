# Feature Roadmap and Competitor Comparison

This document compares **Palworld Server Launcher** with:

- [PalSupervisor](https://github.com/PalSupervisor/PalSupervisor)
- [Palworld Server Manager](https://github.com/PrakashMandal-IV/palworld-server-manager)

Feature status is based on the repositories and documentation available at the time of writing. "Missing" means not evident in the launcher implementation or documentation, not necessarily impossible through another integration or direct file editing.

## Already implemented

These core capabilities are present in Palworld Server Launcher:

- Install and update the Palworld dedicated server
- Import an existing server
- Start, stop, restart, save, and announce
- Graceful shutdown and crash recovery
- Scheduled restarts with in-game countdowns
- Scheduled, startup, shutdown, and manual backups
- Configurable backup folder and automatic retention
- Live FPS, player, uptime, memory, and version monitoring
- Player joins, leaves, chat, and server log output
- Searchable `PalWorldSettings.ini` editor
- Difficulty presets
- Launch arguments editor
- CPU priority and affinity settings
- Process priority and affinity reapplication
- Steam Workshop mod installation
- Enable/disable and force-deploy server mods
- Loose `.pak` mod support
- UE4SS detection and custom UE4SS folder handling
- RCON console
- REST API player, save, kick, ban, and unban operations
- Discord webhook notifications
- Discord slash-command control bot
- Player/command moderation controls
- Port accessibility checks
- Windows start-at-login support
- Background server operation
- Automatic relaunch and recovery after launcher restart
- Ten application languages
- Command-line server control

## High-priority gaps

### Backup restore

- ~~Browse existing backup snapshots~~ — added a backup restore browser
- ~~Restore a snapshot through the UI~~ — restore replaces SaveGames and the two restore-critical config files
- ~~Preview the world/config contents included in a snapshot~~ — preview shows save entry count and config-file presence
- Confirm or repair the `WorldOption.sav` and world-selection state after restore
- ~~Clearly distinguish restore on stopped versus running servers~~ — restore is disabled while running

### Live player and map operations

- Live player positions on a map
- Guild/base positions and map layers
- Teleport player to location
- Summon or teleport a player
- Teleport the operator to a player
- Per-user map display preferences

### Live chat

- Dedicated live-chat view
- Chat history and filtering
- Send/reply from the launcher or Discord
- Discord-to-game and game-to-Discord chat relays

### Player management

- Historical player roster
- Deep player inspection
- Inventory and carried-item browser
- Owned Pals with stats, passives, level, IVs, and location
- Give items and Pals
- Delete or reset specific items/Pals
- Reset inventory, Pals, stats, or tech points
- Rename players
- Starter-kit management
- Global item search across players and guild storage
- Activity log per player

### Guild and base management

- Guild roster and overview
- Base module breakdown
- Live work-task summary
- Raid status and cooldown
- Base Pals and vitals
- Base chest/browser support
- Promote members, rename guilds, and destroy bases

## Automation and moderation gaps

### Anti-cheat

- On-demand and scheduled scans
- Configurable level-gap thresholds
- Detection history and resolved/ignored state
- Wipe Pals or delete illegal items/Pals
- Per-detection moderation history
- Kick, ban, reset, or whitelist detected accounts

### Event scripting

- One-time, scheduled, and recurring events
- Action templates
- Apply/revert config presets
- Enable/disable mods
- Restart, save, or stop actions
- Give items, kits, stats, or Pals
- Spawn or raid Pals
- Random or rotating recipients
- Countdown warnings and end-of-event cleanup
- Reusable event templates

### Whitelist

- Add/remove Steam or platform IDs
- Whitelist enable/disable
- UI showing whitelist state and validation

### Repeating announcements

- Recurring in-game messages on a configurable interval
- Skip while nobody is online
- Skip or pause during restart countdowns
- Separate recurring-message templates and Discord links

## Mod-management gaps

The launcher already supports Steam Workshop mods, loose Paks, UE4SS, deployment, metadata, and force-server compatibility.

### Missing or incomplete

- ~~Nexus Mods one-click primary-file installation~~ — added Nexus API mod/file lookup and primary-file archive installation
- ~~PalSchema framework installation~~ — added Nexus primary-file and local-ZIP framework installation
- ~~Import/export PalSchema JSON content mods~~ — JSON content import and PalSchema folder management are implemented
- ~~Mod dependency validation~~ — added missing-dependency and dependency-cycle validation
- ~~Mod dependency validation~~ — implemented with `Info.json` dependency metadata and startup/profile warnings
- ~~Mod update checks independent of server update checks~~ — added a Workshop update check to the Mods panel
- ~~Mod load-order editing for forms that support it~~ — added up/down load-order controls
- ~~Mod profile export/import~~ — added JSON mod-profile export/import
- ~~Custom mods directory overrides~~ — optional custom source Mods directory is persisted and used by the Mods panel
- ~~Local client mod synchronization~~ — enabled Pak-family files can be copied to a configured Palworld local-client folder or direct `~mods` folder
- ~~Per-mod local client synchronization~~ — each tracked mod has a Client checkbox controlling whether it is copied locally
- ~~UE4SS and PalSchema local-client routing~~ — local sync recognizes UE4SS binaries/scripts and PalSchema DLL/JSON artifacts
- ~~Optional Workshop sync on launch~~ — server starts can use cached Workshop mod files without SteamCMD or a Steam account
- ~~Bulk update and rollback workflows~~ — bulk Workshop update plus pre-update rollback snapshots and latest-snapshot restore are implemented
- ~~Safer mod deletion with recycle/trash behavior~~ — mod folders are moved to the Windows Recycle Bin when available

## Server and deployment gaps

### Multi-world management

- Polished registry of all worlds
- Per-world ports, icons, banners, and accent colors
- Automatic port assignment and collision avoidance
- World profile export/import
- Multiple-world overview and batch operations
- Portable/world-carrying data mode

### Provisioning

- Create a new server through an integrated setup wizard
- SteamCMD provisioning for additional servers
- Auto-detect server executable, save folder, ports, and passwords
- Linux dedicated-server provisioning
- Linux/AppImage application support
- Run Windows-target servers on Linux through Wine
- Per-world Wine binary, prefix, and launch flags

### Remote and web operation

- Browser dashboard
- Multi-user accounts
- Role hierarchy and fine-grained permissions
- Authentication and forced password changes
- Mobile-responsive layout
- Remote action confirmations and audit history

## Discord and integration gaps

The launcher already supports webhook events and a configurable control bot.

### Missing or incomplete

- Per-world Discord notification channels
- Route each event to a selected channel
- Discord role-to-action permission mapping
- Discord bot activity/status configuration
- Live game chat relay with Discord channels
- Additional PSM-style commands such as player location/map output
- Bot setup wizard and connection diagnostics
- Configurable allowed guild/channel/user controls

## Configuration and localization gaps

### Configuration

- ~~Config preset/profile library~~ - added JSON presets under the launcher data folder and load/save controls
- ~~Preset import/export~~ - presets use JSON files with import/export controls
- ~~Full configuration archive import/export~~ - added launcher.json and WindowsServer configuration ZIP export/import
- ~~Config backup restore~~ - added timestamped config backups and restore controls
- ~~Side-by-side config comparison~~ - added unsaved before/after key comparison
- Configurable YAML editor — not applicable to the current dedicated-server/PalWorldSettings configuration pipeline
- Clear connection-test workflow for REST, RCON, and save/PST integrations

### Localization

- Community translation-pack discovery and installation
- One-click GitHub translation updates
- Live in-app language switching for every UI surface

## User-experience gaps

Compared with the two competing applications:

- Live map and base/player visualization
- Polished setup wizard
- More granular server statistics and historical charts
- Configurable theme and layout system
- Mobile or browser-oriented UI
- Profile icons and banners
- Export/import of full world state
- Recycle/trash rather than permanent delete
- In-app license/version panel, if a similar distribution model is desired

## Suggested implementation phases

### Phase 1: Reliable administration

1. Backup browser and restore
2. Config backup/restore and profile export
3. Whitelist management
4. Repeating announcements
5. Richer player lookup and moderation
6. Discord channel routing

### Phase 2: Visibility and player operations

1. Live chat history and send view
2. Live player map
3. Teleport/summon tools
4. Player inventory, Pals, and reset operations
5. Guild/base overview

### Phase 3: Automation

1. Anti-cheat scheduling and history
2. Event scripting engine
3. Scheduled config presets
4. Recurring kits/items/Pals actions
5. Mod profile and load-order support

### Phase 4: Ecosystem and deployment

1. Nexus Mods integration
2. PalSchema framework/content support
3. Multi-world profile dashboard
4. Linux support and Wine hosting
5. Optional browser-based remote UI
