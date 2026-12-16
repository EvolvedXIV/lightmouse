using System;
using System.Diagnostics;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lightmouse.Configuration;
using Lightmouse.Cursor;
using Lightmouse.Input;
using Lightmouse.Rendering;
using Lightmouse.Windows;

namespace Lightmouse;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/lightmouse";

#if TESTING
    /// <summary>Whether this is a testing build.</summary>
    internal const bool IsTestingBuild = true;
#else
    internal const bool IsTestingBuild = false;
#endif

    private readonly WindowSystem windowSystem = new("Lightmouse");
    private readonly ConfigWindow configWindow;
#if TESTING
    private readonly DebugWindow debugWindow;
#endif
    private bool loggedReaderError;
    private bool loggedCursorError;

    internal PluginConfiguration Configuration { get; }
    internal GameReader Reader { get; } = new();
    internal CursorReplacer Cursor { get; }
    internal Overlay Overlay { get; }
    internal ShakeOverlay Shake { get; }
    internal CircleVisibility Visibility { get; } = new();

    /// <summary>What tells that the camera is turning; only testing builds' debug window changes it, for the session.</summary>
    internal RotationSignal RotationSignal { get; set; } = RotationSignal.Auto;

    /// <summary>Seconds since the plugin started: the animations' clock, shared so previews move in step.</summary>
    internal Stopwatch Clock { get; } = Stopwatch.StartNew();

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Service>();

        Configuration = PluginConfiguration.Load();
        Cursor = new CursorReplacer(Clock);
        Overlay = new Overlay(this);
        Shake = new ShakeOverlay(this);

        configWindow = new ConfigWindow(this);
        windowSystem.AddWindow(configWindow);
#if TESTING
        debugWindow = new DebugWindow(this);
        windowSystem.AddWindow(debugWindow);
#endif

        Service.Framework.Update += OnFrameworkUpdate;
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.Draw += Shake.Draw; // before the overlay, so the circle and the dot show above it
        pluginInterface.UiBuilder.Draw += Overlay.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        pluginInterface.UiBuilder.OpenMainUi += configWindow.Toggle;

        Service.CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = IsTestingBuild
                ? "Open the Lightmouse settings. \"/lightmouse debug\" shows what the game reports about the mouse (testing builds)."
                : "Open the Lightmouse settings.",
        });
    }

    public void Dispose()
    {
        Service.CommandManager.RemoveHandler(Command);

        Service.PluginInterface.UiBuilder.Draw -= Overlay.Draw;
        Service.PluginInterface.UiBuilder.Draw -= Shake.Draw;
        Service.PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        Service.PluginInterface.UiBuilder.OpenConfigUi -= configWindow.Toggle;
        Service.PluginInterface.UiBuilder.OpenMainUi -= configWindow.Toggle;
        windowSystem.RemoveAllWindows();
        Service.Framework.Update -= OnFrameworkUpdate;

        configWindow.SaveIfNeeded(force: true);
        configWindow.Dispose();
        Overlay.Dispose();
        AdditiveBlend.Dispose();

        // Unhook and give the game its own arrow back, on the game window's thread (SetCursor works per thread).
        try {
            if (Service.Framework.IsInFrameworkUpdateThread) {
                Cursor.Dispose();
            }
            else {
                Service.Framework.RunOnFrameworkThread(Cursor.Dispose).Wait(TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not restore the game's cursor");
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        // Each part on its own, so one failing doesn't stop the others.
        try {
            Reader.Update(RotationSignal);
            Visibility.Update(Configuration.Circle, Reader.Current.Situation, (float)framework.UpdateDelta.TotalSeconds);
        }
        catch (Exception e) {
            if (!loggedReaderError) {
                Service.Log.Error(e, "Lightmouse could not read the game's mouse state");
                loggedReaderError = true;
            }
        }

        try {
            // The cursor is hidden while the camera turns: the overlay draws the circle then.
            var circleInCursor = Reader.Current.Rotating ? 0f : Visibility.Alpha;
            Cursor.Update(Configuration.Cursor, Configuration.Circle, circleInCursor);
        }
        catch (Exception e) {
            if (!loggedCursorError) {
                Service.Log.Error(e, "Lightmouse cursor update failed");
                loggedCursorError = true;
            }
        }
    }

    private void OnCommand(string command, string arguments)
    {
#if TESTING
        if (arguments.Trim().Equals("debug", StringComparison.OrdinalIgnoreCase)) {
            debugWindow.Toggle();
            return;
        }
#endif

        configWindow.Toggle();
    }
}
