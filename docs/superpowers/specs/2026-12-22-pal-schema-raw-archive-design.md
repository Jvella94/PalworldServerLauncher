# PalSchema Archive Layout Support

## Intent

Install both standalone raw JSON/JSONC archives and complete PalSchema runtime-package archives as usable tracked mods. The supplied `SoloArenaRewardModifier` and `Better Lucky Pals` archives are the motivating examples.

## Goals and constraints

- For a standalone package with JSON/JSONC beneath `raw` and no `blueprints` content, preserve the package name and paths below `raw`, mapping `raw` to the runtime-required `blueprints` directory.
- For an archive containing `Mods/PalSchema/mods/<package>`, copy each package directory intact into the active PalSchema runtime mods folder, including `raw` and translation files.
- When one archive contains multiple package directories, track them as one bundled entry, and make config discovery, local-client sync, and removal cover every component.
- Keep current `blueprints` package behavior and unrelated archive-format behavior unchanged.
- Do not accept arbitrary JSON/JSONC elsewhere in an archive as a PalSchema mod.

## Approaches

- Special-case each supplied archive: narrow and brittle.
- Accept JSON/JSONC beneath any directory: risks false positives and mishandles complete PalSchema runtime trees.
- Recognize the two explicit layouts: normalize standalone `raw` packages to `blueprints`, and preserve complete `Mods/PalSchema/mods` packages intact; track multi-package archives as a bundle. Selected because it supports both supplied layouts without broadening detection to arbitrary JSON.

## Implementation outline

Extend the shared PalSchema archive path to prefer complete runtime package trees and copy all package folders intact. Return one entry for the imported archive, recording all package identifiers when it contains multiple folders. Update bundle-aware config discovery, local-client sync, and removal to process all identifiers. For standalone raw archives, retain the approved fallback that normalizes JSON/JSONC beneath `raw` into `blueprints`. Add focused tests and document both layouts.
