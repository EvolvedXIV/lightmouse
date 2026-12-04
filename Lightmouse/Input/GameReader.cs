using System.Diagnostics;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lightmouse.Configuration;
using static Lightmouse.Cursor.NativeMethods;
using GameCursor = FFXIVClientStructs.FFXIV.Client.System.Input.Cursor;

namespace Lightmouse.Input;

/// <summary>Everything the overlay needs from the game (and testing builds' debug window), read once per frame.</summary>
public readonly record struct GameSnapshot
{
    public bool Valid { get; init; }

    // Mouse, from the game.
    public MouseButtonFlags ButtonsHeld { get; init; }

    /// <summary>Windows says the left or right button is down.</summary>
    public bool WindowsButtonDown { get; init; }
    public byte DragButtons { get; init; }
    public Vector2 GamePosition { get; init; }
    public bool GameWindowFocused { get; init; }

    // The game's cursor.
    public bool UseSoftwareCursor { get; init; }
    public bool CursorVisible { get; init; }
    public bool MouseNotCaptured { get; init; }
    public bool CursorOutsideViewport { get; init; }
    public uint ActiveCursorType { get; init; }
    public int HardwareCursorSize { get; init; }
    public AtkCursor.CursorType AtkType { get; init; }
    public bool AtkVisible { get; init; }

    // From Windows, in the game window's client area.
    public Vector2 Position { get; init; }

    // Derived.
    public bool ButtonHeld { get; init; }
    public bool RotationSignal { get; init; }
    public bool Rotating { get; init; }
    public Vector2 Anchor { get; init; }
    public GameSituation Situation { get; init; }
}

/// <summary>Reads the game on the framework thread into a <see cref="GameSnapshot"/>.</summary>
internal sealed unsafe class GameReader
{
    private readonly RotationTracker rotation = new();
    private readonly MovementTracker movement = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public GameSnapshot Current { get; private set; }

    public void Update(RotationSignal signal)
    {
        var input = UIInputData.Instance();
        var cursor = GameCursor.Instance();
        var stage = AtkStage.Instance();
        if (input == null || cursor == null || stage == null) {
            Current = default;
            return;
        }

        var held = input->CursorInputs.MouseButtonHeldFlags;
        // The game misses a button's release that happens in another window (alt-tab while turning the camera), and its
        // flags then say held until the next click: the circle stayed where the turn began. Windows knows the buttons.
        var windowsHeld = GetAsyncKeyState(VkLButton) < 0 || GetAsyncKeyState(VkRButton) < 0;
        var buttonHeld = windowsHeld && (held & (MouseButtonFlags.LBUTTON | MouseButtonFlags.RBUTTON)) != 0;
        var atk = stage->AtkCursor;
        var position = ClientCursorPosition() ?? new Vector2(input->CursorInputs.PositionX, input->CursorInputs.PositionY);

        var cursorHidden = !cursor->IsCursorVisible;
        var atkHidden = atk.Type == AtkCursor.CursorType.Hidden || !atk.IsVisible;
        var rotationSignal = signal switch
        {
            RotationSignal.AtkCursorHidden => atkHidden,
            RotationSignal.DragButtons => input->CurrentMouseDragButtons != 0,
            RotationSignal.ButtonHeld => true,
            _ => cursorHidden,
        };

        rotation.Update(buttonHeld, rotationSignal, position);
        var now = clock.Elapsed.TotalSeconds;
        if (rotation.Rotating) {
            // The pointer stays put while the camera turns, but the mouse is moving: so the idle timer starts again
            // when the button is let go.
            movement.Touch(position, now);
        }
        else {
            movement.Update(position, now);
        }

        var condition = Service.Condition;
        var player = Service.ObjectTable.LocalPlayer;
        var situation = new GameSituation(
            InCombat: condition[ConditionFlag.InCombat],
            InDuty: condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95],
            InPvP: Service.ClientState.IsPvP,
            WeaponDrawn: player is not null && (player.StatusFlags & StatusFlags.WeaponOut) != 0,
            Rotating: rotation.Rotating,
            SecondsSinceMoved: movement.SecondsSinceMoved(now));

        Current = new GameSnapshot
        {
            Valid = true,
            ButtonsHeld = held,
            WindowsButtonDown = windowsHeld,
            DragButtons = input->CurrentMouseDragButtons,
            GamePosition = new Vector2(input->CursorInputs.PositionX, input->CursorInputs.PositionY),
            GameWindowFocused = input->CursorInputs.IsGameWindowFocused,
            UseSoftwareCursor = cursor->UseSoftwareCursor,
            CursorVisible = cursor->IsCursorVisible,
            MouseNotCaptured = cursor->MouseNotCpatured,
            CursorOutsideViewport = cursor->IsCursorOutsideViewPort,
            ActiveCursorType = cursor->ActiveCursorType,
            HardwareCursorSize = cursor->HardwareCursorSize,
            AtkType = atk.Type,
            AtkVisible = atk.IsVisible,
            Position = position,
            ButtonHeld = buttonHeld,
            RotationSignal = rotationSignal,
            Rotating = rotation.Rotating,
            Anchor = rotation.Anchor,
            Situation = situation,
        };
    }

    /// <summary>Where the mouse is now, in the game window's client area (pixels), from Windows.</summary>
    public static Vector2? ClientCursorPosition()
    {
        var window = Service.PluginInterface.UiBuilder.WindowHandlePtr;
        if (window == 0 || !GetCursorPos(out var point) || !ScreenToClient(window, ref point)) {
            return null;
        }

        return new Vector2(point.X, point.Y);
    }
}
