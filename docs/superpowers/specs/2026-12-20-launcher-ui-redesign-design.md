# Launcher UI Redesign

## Intent

Make the launcher easier to scan and use by giving server status and the primary server action clear priority, separating configuration and full logs from the Overview, and improving resizing and feedback. The presentation may change substantially; server capabilities and their safety behavior remain available.

## Goals

- Make Overview a concise dashboard with server state, player count, next scheduled task, the primary server action, and a short recent-activity preview.
- Show each key status once and keep maintenance actions secondary to Start/Stop.
- Give Overview, Server, Logs, Settings, Mods, Discord, Diagnostics, Monitoring, and Setup Health distinct, discoverable navigation grouped under Server, Operations, and Configuration.
- Keep settings and full log browsing on their respective pages.
- Adapt the dashboard and settings groups to available width.
- Make log filtering and paused tail-following state more apparent.
- Localize any new user-visible text using the existing localization resources.

## Non-goals

- Changing server lifecycle, backup, update, diagnostic, or log-retention behavior.
- Removing existing server controls or configuration options.
- Introducing new UI dependencies or replacing the WPF theme.

## Anti-goals

- Keeping the current crowded Overview merely to preserve its arrangement.
- Hiding dangerous actions without a clear, reachable path or weakening their confirmation behavior.
- Adding visual decoration that competes with operational status and actions.

## Constraints

- Windows-only WPF application targeting `net10.0-windows` and `win-x64`.
- Keep UI behavior in `MainWindow`/`Views`, state and command coordination in `MainViewModel`, and user-visible text in `PalServerLauncher.Localization`.
- Maintain key parity across all existing `.resx` satellite resources.
- Preserve existing server operations and safety checks.

## Approaches

1. **Polish the existing combined Overview.** Retains the current information density and requires fewer structural changes, but leaves logs and settings competing with dashboard content.
2. **Separate the operational pages and rebuild Overview around a single status hierarchy.** Changes more of the window layout, but directly addresses duplicated status, crowded content, and navigation discovery. **Chosen:** it satisfies the requested changes while keeping the underlying capabilities.
3. **Replace the shell with a new navigation framework or dashboard library.** Could provide richer adaptive behavior, but adds dependencies and broadens risk without being necessary for this WPF application.

## Design

- Overview shows a compact server summary, one primary Start/Stop action, a clearly secondary set of maintenance actions, and a preview of the five latest log entries. Duplicate status and backup summaries are removed.
- Settings and full logs are shown only on their own pages. Other destinations remain accessible through a grouped sidebar.
- Dashboard cards and settings groups adapt their column count to available width; the window keeps a usable minimum size.
- Force shutdown remains visibly distinct and retains its current confirmation behavior.
- Logs display filter-result feedback and an explicit no-results state. If new lines arrive while the user is reading older entries, the jump-to-latest affordance reports the pending count and clears it on return to the tail.
- New visible labels and currently hard-coded navigation labels use the existing localized resource system.

## Implementation choices left open

Use the existing WPF controls, theme resources, navigation mechanism, and STA test patterns. Choose breakpoints and concise copy based on measured available width and the existing localization conventions; do not change server-domain behavior.
