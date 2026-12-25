# Architecture

OnTopReplica 4.0 is a .NET 8 WinForms app split into a UI project and a
testable core:

- `src/OnTopReplica.App` — `MainForm` (clone window, menus, tray, hotkeys,
  click forwarding, drag/resize handling) and dialogs (window picker,
  options, region editor, group switch).
- `src/OnTopReplica.Core` — everything non-UI:
  - `Services/DwmThumbnailManager.cs` — single owner of the DWM thumbnail
    P/Invoke lifecycle (register/update/unregister), plus `Geometry`
    (aspect fitting, snap-to-corner, crops) in physical pixels.
  - `Services/Stores.cs` — JSON settings/scenes store (with corrupt-file
    backup) and a capped file log.
  - `Services/CliOptions.cs`, `HotkeyParser` — command-line and hotkey parsing.
  - `Models/AppSettings.cs` — persisted settings + scene snapshots.
  - `Native/` — `dwmapi`/`user32` P/Invoke (`DwmApi`, `WindowApi`).

## Design decisions (matched to the original app)

- **Never manipulate the source window.** The clone is a plain registered
  DWM thumbnail on a topmost tool-window form, applied with
  `fSourceClientAreaOnly=true` and re-applied only when the source size or
  the clone geometry changes. (`SourceWindowKeeper` exists in Core from
  experiments with minimized/occluded sources, but the app does not use it:
  parking proved intrusive and unreliable across browsers/players.)
- **System-DPI manifest** like the original; all snap/resize math uses
  physical-pixel monitor rectangles (`MonitorInfoEx.RcWork/RcMonitor`) to
  avoid WinForms DPI-scaling surprises at 125%/150%.
- **Settings autosave** on every state change, so clone state survives
  unexpected termination.

## Known limitation

Browsers (Gecko/Chromium occlusion tracking) pause frame production for
fully occluded windows — audio continues but no new frames reach the clone.
For Firefox/LibreWolf, set
`widget.windows.window_occlusion_tracking.enabled=false` in `about:config`
(see README).

## Build & test

```powershell
dotnet test OnTopReplica.Net8.slnx -c Release
dotnet publish src/OnTopReplica.App/OnTopReplica.App.csproj -c Release -r win-x64 -o publish
```
