# Nexus update-feed design

## Intent

Make repeated Nexus remote-update checks faster by using Nexus's recently-updated-mods feed to avoid fetching
the full files list for every tracked Nexus mod.

## Goals and non-goals

- Preserve the current update-detection behavior, including finding releases older than the feed's rolling window.
- On checks after the initial scan, fetch per-mod files only when the feed indicates a possible file update or a
  mod's cached check is older than the feed window.
- Keep Steam, GitHub, and direct-source behavior unchanged.
- Do not add parallel requests, downloads, or UI progress redesign in this change.

## Approaches

- **Feed with per-mod checkpoints (selected):** Do a full per-mod scan when a Nexus entry has no checkpoint;
  afterward fetch the shared recent-updates feed and request files only for possible changes or stale entries.
  This minimizes repeated API calls while retaining a full-scan safety path.
- **Bounded parallel per-mod checks:** Simpler and avoids persisted state, but still sends one files request per
  Nexus mod on every check. This does not use the requested feed optimization.

## Design

Add persisted Nexus update-check state to each `ModEntry`, including the last successful full file check time
and the installed file identity. The Nexus client will call `/v1/games/palworld/mods/updated.json?period=1m` and parse each mod ID and its
`latest_file_update` timestamp. For each tracked Nexus mod, perform a full files lookup if it has no prior check,
its prior check is at least 28 days old, its installed file has changed, or the feed reports a file update newer than the
checkpoint. Otherwise, treat the recent feed as confirmation that no newer file update occurred. Continue using
the existing file selection/comparison logic for authoritative update results.

If the shared feed request fails, fall back to the existing per-mod file checks and show the usual per-mod
availability/error results. Persist checkpoints only after a successful per-mod files response confirms the installed
file is up to date; retain the earlier timestamp on a feed-based skip and invalidate it when an update is available.
This keeps updates visible across repeated checks and ensures periodic full refresh. Keep update-check state in the existing launcher config serialization. Add tests for endpoint
parsing, feed-based skipping, changed/stale/uncached entries, and feed-failure fallback. Update the Mods guide
to explain the first full scan and faster subsequent checks.
