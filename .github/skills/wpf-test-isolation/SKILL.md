---
name: wpf-test-isolation
description: "Use when WPF or xUnit tests show, flash, activate, or steal focus with windows or dialogs, or when a test needs a loaded visual tree without disrupting the user's desktop."
license: GPL-3.0-or-later
---

# WPF Test Window Isolation

Keep test windows from rendering or activating the user's desktop while preserving the WPF lifecycle that a test actually needs. Visibility, activation, and modality are separate behaviors; verify each one the user cares about.

## Start With This Repository's Test Patterns

Before adding a new fixture, inspect:

- `tests/PalServerLauncher.Tests/MainWindowLayoutTests.cs` for `SuppressWindowVisibility`, STA setup, and explicit application shutdown.
- `tests/PalServerLauncher.Tests/ModsPageTests.cs` for owner windows and dialogs that need to load.

The existing visibility helper applies an opacity-zero style to concrete `Window` subclasses and the base `Window` type. Apply test-only styles before constructing the windows that use them.

## Workflow

1. **Decide what the test needs.** If it only checks bindings, layout, or the visual tree, construct and measure/arrange the controls without showing a top-level window when that exercises the same behavior. Use `Show` only when loaded/visible lifecycle events are part of the test.
2. **Suppress rendering before showing.** For tests that need a shown window, apply test-only `Opacity=0` styles to every relevant window type before constructing them. Styling only the main window can leave dialogs visible.
3. **Suppress activation separately.** For modeless windows shown with `Show`, set `ShowActivated=false` before the first show when the test must not activate the window. It prevents first-show activation, but does not hide the window; keep the opacity style too. See [Microsoft's `Window.ShowActivated` documentation](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.showactivated?view=windowsdesktop-10.0).
4. **Treat modal dialogs differently.** `ShowActivated=false` does not remove the modality of `ShowDialog`; a modal window can still block interaction with other applications. Prefer testing dialog decisions through an existing seam or non-modal setup when modality is not under test. Use a separate interactive desktop only when a genuine modal integration test requires it and the test host supports that setup.
5. **Keep WPF lifecycle bounded.** Run UI work on an STA thread. Use explicit application shutdown for test-owned `Application` instances, bound dispatcher waits, and close every created window in `finally`.
6. **Verify the user's actual complaint.** An assertion that `Opacity` is zero proves the property value, not that the test leaves the foreground window or desktop untouched. Run the focused test and verify both visibility and focus behavior before claiming the issue is fixed.

Example test-only style setup for the existing window types:

```csharp
foreach (var windowType in typeof(MainWindow).Assembly.GetTypes()
             .Where(type => type.IsSubclassOf(typeof(Window)) && !type.IsAbstract)
             .Append(typeof(Window)))
{
    var basedOn = app.TryFindResource(windowType) as Style;
    var style = new Style(windowType, basedOn);
    style.Setters.Add(new Setter(Window.OpacityProperty, 0d));
    style.Setters.Add(new Setter(Window.ShowActivatedProperty, false));
    app.Resources[windowType] = style;
}
```

## Common Mistakes

| Mistake | Why it fails | Better check |
| --- | --- | --- |
| Treating `Opacity=0` as proof that no window activates | It suppresses rendering, not activation | Set `ShowActivated` before modeless `Show` and verify the foreground window |
| Applying the style after the window is shown | The window may already have appeared or activated | Install test-only styles before constructing and showing windows |
| Assuming `ShowActivated=false` makes `ShowDialog` harmless | A modal dialog still blocks interaction with other applications | Avoid modal UI in ordinary tests; isolate only a necessary modal integration test |
| Moving every test to a separate desktop immediately | This adds host and CI requirements before identifying the actual failure | First test in-process rendering and activation suppression |
| Leaving test windows open | Later tests can inherit UI state or keep the process alive | Close windows in `finally` and use bounded dispatcher frames |

## Verify

Use the narrowest relevant xUnit filter, for example:

```powershell
dotnet test --filter "FullyQualifiedName~MainWindowLayoutTests"
```

For a focus complaint, also run one representative test in the affected desktop session and verify that the original foreground application remains usable. A passing opacity assertion alone is insufficient.
