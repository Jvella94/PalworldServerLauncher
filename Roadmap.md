# Feature Roadmap and Competitor References

This page records possible future directions, not a feature commitment or a complete feature matrix. For current
launcher behavior, start with the [README](README.md), the detailed [mod guide](docs/mods.md), and the
[codebase map](docs/codebase-map.md).

The earlier feature-by-feature competitor comparison is not maintained as a current parity report. These
projects remain useful references, but check their latest documentation before drawing comparisons:

- [PalSupervisor](https://github.com/PalSupervisor/PalSupervisor)
- [Palworld Server Manager](https://github.com/PrakashMandal-IV/palworld-server-manager)

## Current Capability Areas

- Local server installation/import, updates, process lifecycle, crash recovery, and command-line control.
- Scheduled restarts and announcements, health monitoring, backups/restore, and configuration profiles.
- Game settings and launch-argument editing, logs, RCON, REST-backed player/server operations, and port checks.
- Workshop, Nexus, GitHub-release, ZIP, loose-Pak, UE4SS, and PalSchema mod workflows, including profiles and
  local-client sync; see the [mod guide](docs/mods.md) for the supported layouts and limits.
- Discord notifications and a permission-restricted slash-command bot; see the
  [Discord setup guide](docs/discord-bot-setup.md).

## Candidate Future Work

These are areas not represented as complete workflows in the current launcher. Validate demand and game/API
support before promoting an item to planned work.

### World and player tools

- Live map with player, guild, or base locations and configurable map layers.
- Deeper player inspection and management, such as inventory/Pals views and related actions.
- Guild/base overview and management.
- Whitelist administration and validation.

### Automation and integrations

- Event scripting that combines schedules, announcements, config changes, mod toggles, and server actions.
- Anti-cheat scan history and moderation workflows.
- Discord routing by event/channel, finer user-to-action permissions, and game-chat relay.

### Deployment and access

- Multiple managed worlds/instances, with per-instance profiles and batch operations in one launcher.
- Guided provisioning for additional server instances.
- Linux-native hosting and a browser-based remote administration interface.

## Prioritization Notes

- Keep current user-facing behavior documented in the README and task-specific guides rather than duplicating it
  here.
- Before implementing a candidate, check the relevant game API and current code; a missing item here is not proof
  that the game supports it.
- Treat competitor links as research starting points, not as verified statements about feature parity.
