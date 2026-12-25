# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [4.0.0] - 2026-12-26

.NET 8 rebuild of OnTopReplica, alongside (and superseding) the legacy
.NET Framework 4.7 codebase.

### Added

- Full **scenes** support: save/recall complete setups (source window, clone
  position/size, opacity, click-through, click-forwarding, crop, borderless,
  aspect lock) from the context menu.
- Numeric region editor with saved crop regions, in addition to drag-to-crop.
- Click-through hover dimming (clone dims to 60% under the mouse so it can be found).
- Click forwarding routed to the child window under the point.
- Borderless mode with drag-to-move and corner-drag-to-resize; mouse-wheel resizing.
- Command-line options: clone by window id/title/class, region/padding, size,
  position, opacity, screen position, click-through/forwarding, borderless
  ("chrome off"), fullscreen.
- Tray menu with dynamic window list and scenes menu.
- Centralized diagnostic log (`%LocalAppData%\OnTopReplica\ontopreplica.log`,
  capped/rotated) and crash-safe settings autosave with corrupt-file backup.
- Unit test suite (xUnit) covering geometry, settings stores, hotkey parsing,
  logging, and the source-keepalive state machine.
- GitHub Actions CI: build, test, and publish on push/PR.

### Changed

- Migrated from .NET Framework 4.7 + WindowsFormsAero to .NET 8 with direct
  DWM P/Invoke (`DwmThumbnailManager`); dropped the Aero dependency.
- Thumbnail registration now uses the original app's exact parameters
  (`fSourceClientAreaOnly=true`, visible, opacity 255) and is re-applied only
  on resize/source-size change, not on a polling timer.
- Clone window is a tool window (`SizableToolWindow` / `WS_EX_TOOLWINDOW`,
  no taskbar entry), matching the original — browsers' occlusion trackers
  ignore tool windows as occluders.
- DPI handling: System-DPI manifest (matching the original) with
  physical-pixel monitor geometry for snapping/resizing.
- Settings moved to JSON in `%LocalAppData%\OnTopReplica\settings.json`
  (full-state persistence; survives unexpected termination).

### Removed

- Legacy .NET Framework 4.7 codebase, WindowsFormsAero dependency, and the
  old MSI installer project (replaced by `dotnet publish`).

## [3.5.1]

Last release of the original .NET Framework codebase (upstream
[LorenzCK/OnTopReplica](https://github.com/LorenzCK/OnTopReplica)):
DWM thumbnail cloning, crop regions, group-switch mode, click forwarding,
click-through, position lock, fullscreen modes, hotkeys.
