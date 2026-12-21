# Application Refresh Design

## Intent
Improve diagnostic logging, Nexus mod maintenance, settings presentation, monitoring readability, and loose `.pak` support while retaining the existing WPF/.NET 10 application framework.

## Goals
- Navigation changes emit trace-level diagnostics instead of normal user-action audit entries.
- The Mods update check includes tracked Nexus mods when a Nexus API key is configured.
- Compact mode is removed from settings/configuration; settings retain a normal scrollable panel layout.
- Monitoring graphs show meaningful numeric axis labels and grid lines.
- Loose `.pak/.utoc/.ucas` and Nexus pak archives do not require `info.json`.

## Non-Goals
- No UI framework migration.
- No change to Steam update behavior or framework update behavior.
- No automatic Nexus download or install from update checks.

## Approaches
1. Extend existing WPF patterns in place (selected): reuse `Logger`, `ModsDialog`, `MainViewModel`, `MainWindow.xaml`, and `LoosePakMods`.
2. Introduce separate services/frameworks: rejected as unnecessary and broader than the request.

## Decisions Left to the Builder
- Trace entries are verbose diagnostics and do not appear unless verbose/debug logging is enabled.
- Monitoring axes use fixed percentage/MB ranges; FPS uses 0-100 and CPU uses 0-100, while memory uses a derived MiB range with 25% grid steps.
- Nexus update checks compare the selected install file ID and report unknown/missing metadata as unavailable rather than guessing.
