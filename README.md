# Lightmouse

You shall not lose track of your mouse.

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for FINAL FANTASY XIV that makes the mouse cursor easy to
follow.

- **Cursor colours.** Recolour the game's arrow: fill colour, outline colour and width, size (or the same size as the
  game's arrow), shape (classic, slim, dart) and a soft shadow. It stays a real hardware cursor, so it moves without
  any lag. The other cursors (attack, talk, hand and so on) stay the game's own.
- **Camera dot.** While you hold the left or right button to turn the camera, the game hides the cursor. Lightmouse
  shows a dot where you pressed, with its own size and colours.
- **Animated circle.** A circle around the cursor in one of eight styles: still ring, pulse, spinning dashes, ripple,
  comet, orbiting dots, twin arcs or prism. Radius, thickness, speed (0 keeps it still), colour (or a colour cycle at
  its own speed), outline, a see-through fill and a glow are all adjustable, and eight presets get you started. It is
  drawn into the hardware cursor, so it stays exactly on the pointer however fast the mouse moves; a circle too big for
  a cursor (256 px across) is drawn over the game instead.
- **When the circle shows.** Always, or only in combat, out of combat, in a duty, in PvP or with your weapon drawn (any
  of those ticked); hidden while turning the camera, or only then; and optionally only for a few seconds after the
  mouse moves. Dalamud hides it in cutscenes, in GPose and while the game's UI is hidden.
- **Shake to find it.** Lost the pointer? Shake the mouse quickly back and forth: rays of light arc in from the edges of
  the screen and break into sparks around it (*Teraflare*), a ring shrinks onto it, or the screen dims around it. Clicks
  go through the effect. Moving about in a fight doesn't set it off: a shake is swings back and forth along one line,
  wide enough on average, the swings each way alike, with no click in between. In the *Shake* tab: the effect, how
  many back-and-forths within how long, how wide the swings on average, the cooldown; for Teraflare the number of
  rays, their flight time and the spread of their arrivals; for *Dim the screen* how quickly it closes in, the size of
  the clear circle around the pointer and how dark the rest gets.

Open the settings with `/lightmouse`.

Colours all have transparency. Works with either *Hardware Cursor* setting in the game's System Configuration (OS
Standard or FFXIV Custom); with the software cursor, the cursor colours don't apply and the circle is drawn as an
overlay.

## Installing

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Add this URL, tick *Enabled*, and save:

   ```
   https://raw.githubusercontent.com/EvolvedXIV/releases/main/repo.json
   ```

3. Open `/xlplugins`, search for **Lightmouse** and install it.

## Building

Needs the .NET 10 SDK and a Dalamud installation (`~/.xlcore/dalamud/Hooks/dev` on Linux, or set `DALAMUD_HOME`).

```bash
dotnet build Lightmouse.sln -c Release
```

```bash
dotnet test Lightmouse.Tests -c Release
```

The plugin is `Lightmouse/bin/x64/Release/Lightmouse/latest.zip`. To look at the cursor images without the game:

```bash
LIGHTMOUSE_PREVIEW_DIR=/tmp/lightmouse dotnet test Lightmouse.Tests -c Release --filter CursorPreviews
```

Releases are made with the **Release** workflow (see the comment at the top of `.github/workflows/release.yml`).
Testing builds (`-p:TestingBuild=true`, the workflow's *testing* channel) also have `/lightmouse debug`, a window
showing what the game reports about the mouse and how the circle is drawn; releases leave it out.
