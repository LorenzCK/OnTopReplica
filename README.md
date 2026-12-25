# OnTopReplica

**A real-time always-on-top "replica" of a window of your choice, for Windows 10/11.**

This simple utility shows a blank always-on-top window by default. Pick any other
window on the system and an always up-to-date clone of it is shown always-on-top —
using native DWM thumbnails, so it's cheap and pixel-accurate. Very useful for
monitoring background processes, wrangling multi-window games/tools, or watching
videos while working in other apps.

## Features

- Clone any window and keep it *always-on-top* while working with other windows
- Crop a sub-region of the clone (drag on the clone, numeric region editor, saved regions)
- **Scenes** — save and recall complete setups (source window, position/size, opacity, click-through, crop, borderless, aspect lock)
- Auto-resize to fit the source (original/half/double size, fullscreen modes: Standard / Fullscreen / All screens)
- Position lock to any screen corner or center
- Adjustable opacity
- **Click forwarding** — interact with the cloned window (routed to the child window under the point)
- **Click-through** — the replica ignores mouse input, becoming a pure overlay (dims on hover so you can find it)
- **Group switch** mode — automatically clones the least-recently-used window from a group as you switch between them
- Borderless mode with drag-to-move and corner-drag-to-resize
- Configurable global hotkeys (defaults: `Ctrl+Alt+T` show/hide, `Ctrl+Alt+C` clone foreground, `Ctrl+Alt+H` click-through)
- Tray icon with dynamic window list and scene menu; close button hides to tray
- Command-line options for automation (window id/title/class, region, padding, size, position, opacity, click-through/forwarding, fullscreen)

## Requirements

- Windows 10 or 11 (uses native DWM thumbnails)
- .NET 8 runtime — or use a self-contained publish (see below)

## Installation

Download the latest build from the [releases](../../releases) section, or build from source:

```powershell
dotnet test OnTopReplica.Net8.slnx -c Release
dotnet publish src/OnTopReplica.App/OnTopReplica.App.csproj -c Release -r win-x64 -o publish
# self-contained (no .NET runtime needed):
dotnet publish src/OnTopReplica.App/OnTopReplica.App.csproj -c Release -r win-x64 --self-contained true -o publish
```

## Usage

1. Run `OnTopReplica.exe`.
2. Right-click the clone window (or tray icon) → **Select a window…** (or press `Ctrl+Alt+C` with the target window in the foreground).
3. Drag on the clone to crop a region; use the context menu for opacity, position lock, scenes, click-through/forwarding, and fullscreen.
4. Click the LibreWolf/Firefox note below if video freezes when the browser is covered.

Settings and scenes live in `%LocalAppData%\OnTopReplica\settings.json`; diagnostics in `%LocalAppData%\OnTopReplica\ontopreplica.log`.


## Project layout

| Path | Contents |
|---|---|
| `src/OnTopReplica.App` | WinForms UI (clone window, menus, dialogs, tray) |
| `src/OnTopReplica.Core` | Testable core: DWM thumbnail manager, JSON settings/scenes, geometry, hotkey parsing, logging |
| `tests/OnTopReplica.Tests` | xUnit unit tests |
| `Docs/` | Architecture notes |

See [CHANGELOG.md](CHANGELOG.md) for release history.

## What's new in 4.0 vs. the original (3.5.1)

Based on the original README's feature list and roadmap:

| Original 3.5.1 item | 4.0 status |
|---|---|
| Clone any window, always-on-top (DWM thumbnails) | ✅ Same mechanism, reimplemented directly on `dwmapi` (no WindowsFormsAero dependency) |
| Subregion selection, stored for future use, relative coordinates | ✅ Drag-to-crop **plus** numeric region editor and saved regions |
| Roadmap: "Stored scenarios" (clone by title/class + region + options) | ✅ Implemented as **Scenes** (full setup snapshots) |
| Roadmap: "Improve/add High DPI support" | ✅ Physical-pixel monitor geometry for snapping/resizing; System-DPI manifest like the original |
| Auto-resizing (fit original / half / quarter / fullscreen) | ✅ Original size, half, double, and fullscreen (Standard / Fullscreen / All screens) |
| Position lock on any screen corner | ✅ Corners + center, flush to monitor edges |
| Adjustable opacity | ✅ Menu presets, dims on hover in click-through mode |
| Click forwarding | ✅ Routed to the actual child window under the point |
| Click-through overlay | ✅ Same, with hover-dim to locate the clone |
| Group-switch mode | ✅ Same, plus tray/group menus |
| Requirements: Windows Vista+, .NET Framework 4.7, Aero | ⚠️ Changed: Windows 10/11 + .NET 8 runtime (or self-contained publish) |
| Installation via MSI installer | ⚠️ Changed: `dotnet publish` (CI builds a `win-x64` artifact); no MSI yet |
| Roadmap: newest WindowsFormsAero | ✅ Superseded — Aero dependency removed entirely |
| Roadmap: move to Windows Store | ❌ Not pursued |

**Also new in 4.0:** borderless drag-move/corner-resize editing, configurable
global hotkeys, command-line automation (clone by window id/title/class,
region/padding/size/position/opacity), crash-safe autosaved JSON settings
with corrupt-file backup, capped diagnostic logging, unit tests, and
GitHub Actions CI. The legacy `src/OnTopReplica` (.NET Framework) codebase
is kept intact on this branch for reference/upstream sync.

## License

**OnTopReplica** is licensed under the [MS-RL (Microsoft Reciprocal License)](LICENSE).
