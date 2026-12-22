# Add 7z Support to Mod Installation

## Intent and goals

Allow users to install `.7z` mod archives anywhere the launcher currently accepts ZIP/RAR mod archives: local archive installation, Nexus downloads, and linked remote updates. Reuse the existing SharpCompress dependency and keep current archive validation, staging, installation layouts, and error reporting.

Expose `.7z` in the local archive picker and user-facing guidance. Record local 7z installs with a `7Z` source label; Nexus installs retain their Nexus source.

## Non-goals and constraints

- Do not add another archive dependency or change framework archive installers.
- Do not add password prompts; encrypted archives remain unsupported and must fail explicitly.
- Preserve rejection of unsafe paths and links, and avoid partially installing invalid archives.
- Do not change existing ZIP/RAR or raw Pak-family behavior.

## Approaches

- **Extend all existing ZIP/RAR mod paths with SharpCompress (selected):** consistent behavior for local, Nexus, and remote updates without another dependency.
- **Add only local picker support:** smaller change, but leaves Nexus downloads and remote updates unable to process the same archive format.
- **Add another archive library:** duplicates SharpCompress already used for RAR handling.

## Implementation calls

Use SharpCompress to detect and extract 7z entries into the existing staging directories, validating paths and rejecting unsupported encrypted/link entries before installation. Add focused tests for successful local, Nexus, and remote-update extraction and invalid archive/path behavior. Update the English and translated archive picker text and the local archive guide.
