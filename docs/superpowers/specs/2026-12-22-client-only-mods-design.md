# Client-only mods design

## Intent

Let a tracked mod be selected for the local Palworld client without activating it on the dedicated server.

## Design

- Add a persisted per-mod `ClientOnly` flag and a separate **Client only** checkbox. Keep the existing **Client** sync checkbox unchanged.
- Client-only mods are eligible for client synchronization even when the existing **Client** checkbox is clear. They are excluded from server activation, while still being eligible for Workshop download/source staging when launch sync is enabled.
- Apply this rule to manual sync and launch sync. Keep the existing global local-client sync setting as the master switch; when server mods are globally disabled, client-only mods may still sync if local-client sync is enabled.
- Preserve the flag in cloned mods and exported/imported profiles. Missing values in existing settings default to false.
- Update the mod guide and add focused tests for persistence/profile round-trip and server/client selection behavior.

## Approaches

- **Separate `ClientOnly` flag (chosen):** keeps the existing client-sync selection intact and supports mods shared by both installations.
- **Repurpose the existing `Client` checkbox:** simpler UI, but loses the ability to select a mod for both server and client independently.

## Constraints and non-goals

- Preserve current behavior for mods that are not marked client-only.
- Do not redesign mod installation, download settings, or the global local-client sync switch.
- Server activation remains governed by the mod-enabled state, except client-only mods are always excluded.
