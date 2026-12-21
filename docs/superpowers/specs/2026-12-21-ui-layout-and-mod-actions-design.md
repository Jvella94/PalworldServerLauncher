# UI Layout and Mod Actions Design

## Intent

Reduce vertical scrolling in Settings and make frequent server and mod actions easier to find, while retaining the existing WPF look and behavior.

## Goals and non-goals

- Arrange Settings cards in two columns when space permits, stacking them on narrow windows; let the Misc card use the full row and organize its controls to use the available width.
- Add direct Overview actions for Check Updates and File Integrity, removing the More Actions button while preserving their existing handlers and enablement.
- Group library-wide Mods actions with the Installed Mod Library, clarify the remote-update action label, and add icons to each mod row's Source and Update buttons. Use a distinct Source icon when a remote source is missing or invalid.
- Do not change server-update, file-validation, or mod-update behavior; do not add new mod-management capabilities.

## Approaches

- **Selected — responsive reflow and contextual grouping:** use existing page regions and actions, reflow Settings by available width, surface the two Overview actions, and place Mods library actions with the library. This best addresses both vertical space and discoverability without changing workflows.
- **Alternative — minimal compacting:** preserve existing page structure and only tighten Settings spacing and adjust button labels/icons. This is lower-risk visually but leaves the Settings cards narrow and the Mods actions less connected to their library.

## Constraints and implementation calls

Use the existing WPF controls, theme styles, update handler, validation command, and remote-source parser. Keep labels and accessible tooltips, with source icon state based on whether `RemoteModSource.TryParse` succeeds. Adapt the Settings layout to the available content width rather than a fixed window size.

## Left to the builder

Choose consistent existing MDL2 glyphs, responsive breakpoints, and card row groupings; update directly related localized strings and focused tests if behavior warrants them.
