# Linkroute for Windows

A Windows tray app that decides which browser — and which browser profile — opens the links you click, without touching the default-browser setting every time. Sister project of [Linkroute for macOS](https://github.com/WebbontheWeb/linkroute).

> **Status: scaffold.** Everything builds and the core logic is unit tested, but the app hasn't been run on Windows yet. See [Verify on Windows](#verify-on-windows).

## How it works

Linkroute registers itself as a browser and you make it the default **once**. From then on every link you click in another app (Teams, Outlook, Slack, …) comes to Linkroute, which immediately hands it to the right browser:

1. **Domain rules** win first. `acme.com → Edge / Work` sends every acme.com link (and its subdomains) to that profile, whatever mode you're in.
2. Otherwise, the **mode** chosen from the tray icon:
   - **Follow Last-Used Browser** (default): the link goes to whichever browser you last had in front. Chromium browsers (Chrome, Edge, Vivaldi, Brave) then open it in the profile whose window you used last.
   - **Pinned**: pick a browser, or a specific profile, from the menu; links go there until you change it.
3. **Hold Shift while clicking a link** to get a picker at the mouse pointer (keys 1–9 select). Its "Always Open *domain* In" submenu creates a rule on the spot. (Shift, not Alt as on macOS: releasing Alt focuses the menu bar in many Windows apps, and Ctrl-click is how Office follows links.)

The tray icon shows the state: the Linkroute icon while following, or the pinned browser's icon (profile in the tooltip). Windows 11 hides new tray icons in the **^** overflow, so drag it onto the taskbar to see it at a glance.

## Browser support

| Browser | Browser-level | Specific profile |
| --- | --- | --- |
| Chrome, Edge, Vivaldi, Brave, Chromium | ✓ | ✓ (`--profile-directory`) |
| Firefox | ✓ | ✓ (`-P`, less tested) |
| Opera, Arc, others | ✓ | — |

Browsers come from Windows' own list (`SOFTWARE\Clients\StartMenuInternet`, per-user and per-machine) — the same list Settings → Default apps shows.

### Known limitation: links Windows sends straight to Edge

Outside the EEA, some links ignore the default browser and open Edge via the `microsoft-edge:` protocol: Start menu and search results, Widgets, and some Outlook/Teams settings. Linkroute doesn't intercept those.

## Build & install

Requires Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```

This publishes to `%LOCALAPPDATA%\Programs\Linkroute`, writes the per-user registry entries (no admin needed), and starts the tray app. Then open the tray menu → **Make Linkroute the Default Browser…**, which opens Settings on Linkroute's page — set it for HTTP, HTTPS, and optionally .htm/.html. Windows doesn't let apps set this themselves. Optionally enable **Open at Login** from the same menu.

The app *builds* on macOS/Linux too (`dotnet build`, thanks to `EnableWindowsTargeting`), and `dotnet test` runs the core tests anywhere. On Windows it also runs `tests/Linkroute.Tests`, which opens the real tray menu and rules window. CI does both.

To see decisions without opening anything, quit Linkroute from the tray menu, set `"dryRun": true` in `%APPDATA%\Linkroute\settings.json`, start Linkroute again, and use **Open Log** from the menu.

To stop using it, choose a different default browser in Settings → Apps → Default apps, then run `scripts\uninstall.ps1`.

## Security notes

- Linkroute registers `"Linkroute.exe" --open %1`, and everything after `--open` is read verbatim as **one** link (like Chrome's `--single-argument`), so a crafted URL can't inject switches.
- Only `http`/`https` links and existing local files (via the .html association) are accepted. `javascript:`, `file:` links, and anything starting with `-` are refused.
- Links passed to browsers never contain spaces, quotes or a leading `-`, so each one is always exactly one argument. A link that's safe as written is passed on unchanged after the host; anything else is percent-encoded.
- The pipe between Linkroute processes is restricted to the current user (`PipeOptions.CurrentUserOnly`), which also keeps elevated and ordinary processes apart. A link clicked in an app running as administrator therefore can't reach the tray app; that Linkroute process opens it directly instead, by the same rules. As with any default browser, a browser started that way starts as administrator unless it drops those rights itself or is already running.
- Link hosts are only logged in dry-run mode.
- The exe is unsigned, so SmartScreen will warn if you share it. Sign it (e.g. Azure Trusted Signing) before distributing.

## Layout

- `src/Linkroute.Core` — pure, cross-platform logic: rule matching (same syntax as the macOS app), Chromium `Local State` / Firefox `profiles.ini` parsing, command-line parsing and link validation, Chromium data-folder discovery, settings (`Settings.cs`), and choosing the destination (`Router.cs`). Unit tested in `tests/`.
- `src/Linkroute` — the WinForms app:
  - `Program.cs` — entry point; reads the Shift key, then either becomes the tray app or forwards the link to it.
  - `SingleInstance.cs` — per-user mutex + named pipe. Windows starts a new process per click; only the first stays.
  - `Registration.cs` — HKCU registry entries for Default apps, `ms-settings:` deep link, Open at Login.
  - `BrowserCatalog.cs` — browsers from the registry, their profiles and icons, which are running.
  - `ForegroundTracker.cs` — `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` for follow mode.
  - `LinkHandler.cs` — validates incoming links and opens them where the router says.
  - `DirectOpen.cs` — opens a link without the tray app when it can't be reached (e.g. clicked in an elevated app).
  - `Launcher.cs`, `TrayController.cs`, `LinkPicker.cs`, `RulesForm.cs` — as on macOS.
- `scripts/` — install / uninstall.

## Verify on Windows

Things that can only be checked on a real machine (a Parallels VM is fine):

- [ ] Linkroute appears in Settings → Default apps and can be chosen for HTTP/HTTPS.
- [ ] A link clicked in another app opens with no visible delay (watch the per-click process start; if slow, see Ideas).
- [ ] The browser window comes to the **front**. Foreground rights are passed from the click → forwarding process → tray app → browser via `AllowSetForegroundWindow`; this chain is the most likely thing to need fixing.
- [ ] Shift-click shows the picker at the pointer with keyboard focus (1–9, arrows, Esc).
- [ ] Follow mode tracks browser switches; profile targeting works for Chrome/Edge/Firefox.
- [ ] A link clicked in an app running as administrator opens, with and without Shift.
- [ ] The tray menu opens above the taskbar, at the pointer, on the first click.
- [ ] Tray icon is crisp at 125%/150% scaling.

## Ideas not built yet

- **Exact profile in follow mode**: Chrome and Edge appear to give each profile's windows their own AppUserModelID; reading it from the foreground window could follow the profile, not just the browser (see the TODO in `ForegroundTracker.cs`).
- **Native AOT forwarder**: a tiny separate exe as the registered handler, if per-click .NET startup is noticeable.
- **`microsoft-edge:` interception**, for links Windows forces into Edge.
- **Source-app rules**, **global hotkey**, **recent links** — as in the macOS app's list.
- An installer (MSIX or winget) and code signing.

## License

MIT — see [LICENSE](LICENSE).
