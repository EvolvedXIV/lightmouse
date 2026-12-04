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
  The game never gets one of our cursors to keep: the detour returns it its own cursor (SetCursor returns the one it
  replaces), and one of ours handed back (the current frame, our arrow, or the last frame Windows was given, kept even
  once destroyed) means the game's cursor it stood in for. Only one cursor shows at a time, so nothing older is kept.
  **The doubled circle** (1.0.0.0 and 1.0.1.0, seen in game): after turning the camera and leaving the window or
  alt-tabbing, the circle showed twice (in the cursor, plus the overlay trailing it) until a click. 1.0.1.0's debug
  window showed that the game never handed one of our cursors back (so that theory was wrong). It also showed the
  cursor hidden when the overlay drew, every other frame, and the overlay drew the circle in those frames. What hides
  it is unknown (the game or Dalamud). 1.0.1.1 (not yet seen in game): the overlay never draws around a hidden cursor,
  and while the game's cursor is hidden its frame stays ready, so the circle is back in the cursor at once. Testing
  builds record each frame's cursor calls (`CursorTrace`) for the debug window, with a box to freeze them.
  Never read `Cursor.CursorNames`: in game its entries are not valid pointers, and `CStringPointer.ToString()` threw
  (NullReferenceException) in the framework update, which kept 0.1.0 and 0.1.1 from changing the cursor at all.
  `CursorReplacer.Update` and `Plugin.OnFrameworkUpdate` now run each part in its own try/catch.
- **Circle in the cursor**: an overlay drawn with ImGui trails a fast pointer (seen in game), so the circle is drawn
  into the hardware cursor whenever it fits (256 px across; otherwise, or with the debug window's override, the overlay
  draws it). The user asked for no "part of the cursor" setting. Every style repeats exactly after
  `CircleGeometry.LoopLength` (tested; keep it so when changing a style). Colour cycling has its own clock
  (`ColorCycleSpeed`), not tied to `Speed`; speed 0 means still.

  A worker thread in `CursorReplacer` gets the circle from a `CircleSprite` (tested):
  - Each frame of the shapes' loop (30 a second, up to 32 MB per look) is drawn once, exactly, and kept.
    `CircleRaster.Render` draws ordinary styles; `RenderRings` draws ring, pulse and ripple about ten times cheaper.
  - With colour cycling, kept frames are `RecolorableFrame`s: `CircleRaster.Stack` splits each pixel into the main
    colour's weight plus the other colours, which is exact because a hue change moves no alpha. Recolouring is then a
    few operations a pixel, and the outline stays configurable.
  - `CursorComposer.Combine` pastes the game's cursor (or our arrow) on top, with a fade's alpha.

  When the animation repeats within 180 frames (`FrameLoop`), each cursor's loop of HCURSORs is made once and kept (up
  to 8 cursors, 720 frames, 64 MB). Otherwise (a slow speed, colour cycling on a moving circle) and while fading, a
  cursor frame is made from the kept circle as it shows, 30 a second.

  History:
  - Redrawing every frame (0.1.2.0, 0.1.3.0) cost 2-9% of a core.
  - 0.1.4.0's 180-frame cap made 0.1x choppy, and its colour cycling was tied to the shapes' loop.
  - Turning one drawing per frame was measured at 0.4-0.8 ms at the same sharpness (bilinear needs samples finer than
    a pixel to keep edges), hardly cheaper than drawing, so frames are kept instead.

  While the camera turns (cursor hidden) and over plugin windows the overlay draws the circle.
- **Mouse state** (`Input/`): `GameReader` reads `UIInputData`, `Cursor`, `AtkStage.AtkCursor` and the conditions
  each framework update into a `GameSnapshot`; `RotationTracker` (tested) says the camera is turning when a button is
  held and the chosen rotation signal is on (default: the game hid its cursor), anchored where the button went down.
  "Held" needs Windows to agree (`GetAsyncKeyState`, 1.0.1.0, not yet seen in game): in 1.0.0.0, after an alt-tab
  while turning, the circle stayed where the turn began until a click. The game had missed the button's release in the
  other window, so its flags still said held (inferred, not confirmed).
- **Overlay** (`Rendering/`): `CircleGeometry` (tested) gives each style's arcs and dots at a time; `OverlayRenderer`
  strokes them (glow, outline, colour) with ImGui. `Overlay` draws the dot, and the circle when Windows isn't showing a
  cursor frame with it (camera turning, plugin windows, too big), on the foreground draw list; never around a hidden
  cursor. It draws the circle from
  the cursor's kept frames (`CursorReplacer.Sprite`) as textures, so it looks the same and costs one image a frame.
  With colour cycling each frame is two textures, `RecolorableFrame.Layers` (tested: exact): the other colours, then
  white tinted with the moment's colour. It asks the worker for any frame not kept yet (`WantCircleAt`) and draws
  `OverlayRenderer`'s shapes meanwhile, and always for a circle too big for a cursor. `CircleVisibility` (tested)
  fades it by `VisibilityRules` (in `Configuration/Settings.cs`, tested): situations combine with OR, the camera and
  movement filters with AND.
- `/lightmouse debug` (`Windows/DebugWindow.cs`), **testing builds only** (`#if TESTING`; the user wanted releases
  end-user focused, from 1.0.0.0): everything the game reports about the mouse, the handles the game passed to
  `SetCursor` (with "Use as arrow" to pick one for the session), the cursor slots, where the circle is drawn and why,
  and overrides for the session (rotation signal, overlay only; nothing saved). "Copy to clipboard" for bug reports,
  with the last 90 frames' cursor calls (`CursorTrace`, calls compiled out of releases; "Freeze" keeps them to read).
  In releases `/lightmouse` with any argument opens the settings.

Saved settings store enums by number: new `CircleStyle`, `ArrowShape` etc. values go at the end.
