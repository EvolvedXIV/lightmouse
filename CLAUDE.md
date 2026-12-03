# Lightmouse

A Dalamud plugin for FINAL FANTASY XIV. Build and test commands are in `README.md`.

For Dalamud API knowledge, toolchain setup, gotchas and the release process, use the `dalamud-plugin` skill in
[EvolvedXIV/dalamud_reference](https://github.com/EvolvedXIV/dalamud_reference): attach that repository to the
session (it loads the skill automatically), or clone it and read `.claude/skills/dalamud-plugin/SKILL.md`.
Record what you learn here in that skill, not in this repository.

`scripts/make_repo_json.py` and `.github/workflows/` have template copies in that skill (`templates/`, with the
name replaced by `MyPlugin`). Keep both in step when changing either.

Releases update this plugin's entry in `repo.json` in [EvolvedXIV/releases](https://github.com/EvolvedXIV/releases).
The Release workflow does that with the `RELEASES_TOKEN` secret; without it, run the workflow with *Update repo.json*
off and update `repo.json` through a PR on that repository (see the skill's `reference/release.md`).

How it works:

- **Cursor** (`Cursor/`): `CursorRaster` (tested) draws the arrow from `ArrowShapes` into a BGRA image (signed
  distance, straight alpha); `HardwareCursor` turns it into a Windows cursor (`CreateIconIndirect`); `CursorSwapper`
  puts that handle into the game's own cursor list (`FFXIVClientStructs...Input.Cursor.CursorHandles`) in the arrow's
  slot, and puts the game's handle back when turned off or unloaded. Framework thread only (`SetCursor` is per
  thread). Not with the game's software cursor (`Cursor.UseSoftwareCursor`).
- **Mouse state** (`Input/`): `GameReader` reads `UIInputData`, `Cursor`, `AtkStage.AtkCursor` and the conditions
  each framework update into a `GameSnapshot`; `RotationTracker` (tested) says the camera is turning when a button is
  held and the chosen rotation signal is on (default: the game hid its cursor), anchored where the button went down.
- **Overlay** (`Rendering/`): `CircleGeometry` (tested) gives each style's arcs and dots at a time; `OverlayRenderer`
  strokes them (glow, outline, colour) with ImGui; `Overlay` draws circle and dot on the foreground draw list,
  rereading the cursor position (`GetCursorPos`) right before drawing. `VisibilityRules` (in
  `Configuration/Settings.cs`, tested): situations combine with OR, the camera and movement filters with AND.
- `/lightmouse debug` (`Windows/DebugWindow.cs`) shows everything the game reports about the mouse, the cursor slots,
  and lets the arrow slot and the rotation signal be overridden; "Copy to clipboard" for bug reports.

Saved settings store enums by number: new `CircleStyle`, `ArrowShape` etc. values go at the end.
