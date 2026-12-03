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
  distance, straight alpha); `HardwareCursor` turns it into a Windows cursor (`CreateIconIndirect`). `CursorReplacer`
  hooks the game's `SetCursor` import (Dalamud hooks the same entry; they chain) and passes our handle instead of the
  game's arrow: Windows' `IDC_ARROW` ("Hardware Cursor: OS Standard") or the handle `ArrowLearner` (tested) sees used
  while `AtkCursor.Type` is Arrow. Null (hidden) and other cursors pass through. Not with the game's software cursor.
  Never read `Cursor.CursorNames`: in game its entries are not valid pointers, and `CStringPointer.ToString()` threw
  (NullReferenceException) in the framework update, which kept 0.1.0 and 0.1.1 from changing the cursor at all.
  `CursorReplacer.Update` and `Plugin.OnFrameworkUpdate` now run each part in its own try/catch.
- **Circle in the cursor**: an overlay drawn with ImGui trails a fast pointer (seen in game), so by default
  (`CircleSettings.PartOfCursor`) the circle is drawn into the hardware cursor (seen working in game). Every style
  repeats exactly after `CircleGeometry.LoopLength` (tested pixel for pixel; keep it so when changing a style).
  `FrameLoop` (tested) says which frame shows when, about 30 a second. A worker thread in `CursorReplacer` works in two
  steps (`CursorComposer`, `CircleRaster`, tested):
  - `DrawCircle`, the costly part (0.6-3 ms a frame): the circle alone for each frame of one loop, drawn once and kept
    while the look stays the same.
  - `Combine` (about 0.05 ms): pastes whatever cursor the game asked for (or our arrow) on a kept circle. That makes
    each cursor's loop of HCURSORs (up to 8 cursors, 720 frames, 64 MB, least recently shown dropped first) and each
    fade frame (the circle's alpha scaled).

  The framework thread `SetCursor`s the frame for the clock and the detour returns it. Redrawing every frame (0.1.2.0,
  0.1.3.0) cost 2-9% of a core, which the user found too much. The user also asked that switching cursors or fading
  never draw the circle again. Frames are at most 256 px. While the camera turns (cursor hidden) and over plugin
  windows the overlay draws the circle.
- **Mouse state** (`Input/`): `GameReader` reads `UIInputData`, `Cursor`, `AtkStage.AtkCursor` and the conditions
  each framework update into a `GameSnapshot`; `RotationTracker` (tested) says the camera is turning when a button is
  held and the chosen rotation signal is on (default: the game hid its cursor), anchored where the button went down.
- **Overlay** (`Rendering/`): `CircleGeometry` (tested) gives each style's arcs and dots at a time; `OverlayRenderer`
  strokes them (glow, outline, colour) with ImGui; `Overlay` draws the dot, and the circle when Windows isn't showing a
  cursor frame with it, on the foreground draw list. `CircleVisibility` (tested) fades it by `VisibilityRules` (in
  `Configuration/Settings.cs`, tested): situations combine with OR, the camera and movement filters with AND.
- `/lightmouse debug` (`Windows/DebugWindow.cs`) shows everything the game reports about the mouse, the handles the
  game passed to `SetCursor` (with "Use as arrow" to pick one for the session), the cursor slots, and lets the rotation
  signal be overridden; "Copy to clipboard" for bug reports.

Saved settings store enums by number: new `CircleStyle`, `ArrowShape` etc. values go at the end.
