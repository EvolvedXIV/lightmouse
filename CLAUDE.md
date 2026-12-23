# Lightmouse

A Dalamud plugin for FINAL FANTASY XIV. Build and test commands are in `README.md`.

For Dalamud API knowledge, toolchain setup, gotchas and the release process, use the `dalamud-plugin` skill in
[EvolvedXIV/dalamud_reference](https://github.com/EvolvedXIV/dalamud_reference): attach that repository to the
session (it loads the skill automatically), or clone it and read `.claude/skills/dalamud-plugin/SKILL.md`.
Record what you learn here in that skill, not in this repository, following its "Adding to this skill" rules: facts
about the API in `reference/`, what this plugin built and why in `extras/`, one pull request there per session.

`scripts/make_repo_json.py` and `.github/workflows/` have template copies in that skill (`templates/`, with the
name replaced by `MyPlugin`). Keep both in step when changing either.

Releases update this plugin's entry in `repo.json` in [EvolvedXIV/releases](https://github.com/EvolvedXIV/releases).
The Release workflow does that with the `RELEASES_TOKEN` secret; without it, run the workflow with *Update repo.json*
off and update `repo.json` through a PR on that repository (see the skill's `workflow/release.md`).

How it works:

- **Cursor** (`Cursor/`): `CursorRaster` (tested) draws the arrow from `ArrowShapes` into a BGRA image (signed
  distance, straight alpha); `HardwareCursor` turns it into a Windows cursor (`CreateIconIndirect`). `CursorReplacer`
  hooks the game's `SetCursor` import (Dalamud hooks the same entry; they chain) and passes our handle instead of the
  game's arrow: Windows' `IDC_ARROW` ("Hardware Cursor: OS Standard") or the handle `ArrowLearner` (tested) sees used
  while `AtkCursor.Type` is Arrow. Null (hidden) and other cursors pass through. Not with the game's software cursor.
  Cursor handles are compared by their low 32 bits (`CursorHandle`, tested): Windows keeps USER handles 32-bit and
  hands the same cursor back sign-extended from `GetCursor`/`GetCursorInfo` (0xFFFFFFFFD3220198) but zero-extended from
  `CreateIconIndirect` (0xD3220198). **The doubled circle** (1.0.0.0 to 1.0.1.1, seen in game): the circle showed twice,
  in the cursor plus the overlay trailing it. Compared as they came, Lightmouse didn't know its own cursor frame
  whenever bit 31 of its handle was set, so the overlay drew the circle too. The handles Windows hands out change, so
  it came and went, and looked tied to alt-tab and clicks. 1.0.1.1's per-frame trace showed it; 1.0.1.2 compares the
  low 32 bits (seen in game: no doubled circle, and its trace showed every `DA..0198` handle recognised as ours; the
  overlay drew only for a frame or two while a new cursor's frame was made). 1.0.1.0 and 1.0.1.1 had chased other
  theories (the game keeping one of our cursors, a stuck mouse button, a hidden cursor); that code is gone. Testing
  builds record each frame's cursor calls (`CursorTrace`, compiled out of releases) for the debug window, with a box
  to freeze them.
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
- **Overlay** (`Rendering/`): `CircleGeometry` (tested) gives each style's arcs and dots at a time; `OverlayRenderer`
  strokes them (glow, outline, colour) with ImGui. `Overlay` draws the dot, and the circle when Windows isn't showing a
  cursor frame with it (camera turning, plugin windows, too big), on the foreground draw list. It draws the circle from
  the cursor's kept frames (`CursorReplacer.Sprite`) as textures, so it looks the same and costs one image a frame.
  With colour cycling each frame is two textures, `RecolorableFrame.Layers` (tested: exact): the other colours, then
  white tinted with the moment's colour. It asks the worker for any frame not kept yet (`WantCircleAt`) and draws
  `OverlayRenderer`'s shapes meanwhile, and always for a circle too big for a cursor. `CircleVisibility` (tested)
  fades it by `VisibilityRules` (in `Configuration/Settings.cs`, tested): situations combine with OR, the camera and
  movement filters with AND.
- **Shake to find it** (`Shake/`, from 1.1.0.0; designed in a browser mock-up with the user; seen in game: it played,
  too often in fights, and 1.1.0.1 reworks the trigger; the look not yet reported):
  - `ShakeOverlay` (in `UiBuilder.Draw`, before `Overlay`, so the circle and dot stay on top) feeds `ShakeDetector`
    (tested) the pointer each frame while the game window is in front, the pointer is over it, the camera isn't
    turning and no mouse button is held (a click starts the count again). A swing ends where the pointer has come back
    a quarter of the swing size from its farthest point (wobbles aren't turns). The last `BackAndForths` swings are a
    shake when they turned within `Within` seconds, each went back at least 150 degrees from the one before, the
    swings each way head within 20 degrees and are at least 60% of each other's length (the swing that opens a run
    may be shorter: shakes start mid-way), and they average at least `SwingSize` × the screen's height with none under
    half the average; then `Cooldown`. Pauses don't matter (the user: someone looking for the pointer may stop between
    swings).
  - **Fight false triggers** (1.1.0.0, reported in game): 1.1.0.0 counted a turn of more than 120 degrees after any
    swing of `SwingSize`, so only every other swing was measured. 120 px one way and 3 px back, four times, fired;
    so did quick moves between targets with a small correction at each (tests replay both). A simulation of fight
    movement (flicks between the party list, hotbars and the field, with overshoots, corrections and clicks) went from
    about 100 false triggers an hour to none, and from 500 to 11 with no pause at 30% of the stops; smooth, jittery,
    sloppy and stop-at-each-turn shakes all still fired. A 0.1 s pause rule was tried and dropped: it broke shakes
    with a stop at each turn, and clicks do its job. Not yet seen in game.
  - Effects (`ShakeEffects.cs`, tested), simulation only: `TeraflareEffect` (the user's design, after Bahamut's
    Teraflare in T13), `DimEffect` (a spotlight closing in), `CircleEffect` (a ring shrinking from off the screen).
    The look is fixed at the user's picks in the mock-up: colour 255,221,0, 4 px wide, 6 px glow, 20% dim, 65%
    randomness; sizes are for a 1080-pixel-tall screen and scale with it. The user chose which settings players get
    (the Shake tab): effect, trigger, for Teraflare the rays, flight time and spread of arrivals, and (asked for in
    1.1.0.2) for Dim the closing time, the clear circle's diameter (a percentage of the screen's height, like the swing
    size) and how dark. The Dim defaults keep 1.1.0.0's look: 0.45 s, 1/6 of the height (180 px at 1080), 40%.
  - Rays (`RayPaths`, tested): each is one arc or an S of two, from 24 px off the top, a side or the bottom, never
    straight, never tighter than 0.34 × the height (the user: about a third), at most two turns. When the pointer
    moves, a ray keeps the arc it is on and re-aims its last one at the pointer, as tight as it takes: rays never miss
    (the user's rule; tested with a pointer that jumps or keeps moving). A ray's whole path stays lit (the user: tail
    100%), brightest at its head. After the hit the trail fades where it is: the user did not want its end ever to
    show (the mock-up's trail drained into the impact, so its end ran across the screen). Where a ray hits the
    invisible shield, 46 px from the pointer, a glow and sparks in its colour; the shield itself is never drawn.
  - `ShakePicture` (tested) turns a frame into triangles: strips with a width and colour at every point (ImGui strokes
    a line in one colour), soft glows, the dim's rings. `ShakeRenderer` copies them to the foreground draw list, the
    light with additive blending (`AdditiveBlend`, copied from job-gauge-evolved). To look at frames without the game:
    `LIGHTMOUSE_PREVIEW_DIR=/tmp/x dotnet test Lightmouse.Tests -c Release --filter ShakePreviews`.
- `/lightmouse debug` (`Windows/DebugWindow.cs`), **testing builds only** (`#if TESTING`; the user wanted releases
  end-user focused, from 1.0.0.0): everything the game reports about the mouse, the handles the game passed to
  `SetCursor` (with "Use as arrow" to pick one for the session), the cursor slots, where the circle is drawn and why,
  the shake detector's count and the effect playing, and overrides for the session (rotation signal, overlay only;
  nothing saved). "Copy to clipboard" for bug reports, with the last 90 frames' cursor calls (`CursorTrace`, calls
  compiled out of releases; "Freeze" keeps them to read). In releases `/lightmouse` with any argument opens the
  settings.

Saved settings store enums by number: new `CircleStyle`, `ArrowShape`, `ShakeEffectType` etc. values go at the end.
