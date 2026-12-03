using System;
using Dalamud.Configuration;

namespace Lightmouse.Configuration;

[Serializable]
public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public CursorSettings Cursor = new();
    public DotSettings Dot = new();
    public CircleSettings Circle = new();
    public DebugSettings Debug = new();

    public void Sanitize()
    {
        Cursor ??= new CursorSettings();
        Dot ??= new DotSettings();
        Circle ??= new CircleSettings();
        Debug ??= new DebugSettings();
        Cursor.Sanitize();
        Dot.Sanitize();
        Circle.Sanitize();
        Debug.Sanitize();
    }

    public static PluginConfiguration Load()
    {
        PluginConfiguration? config = null;
        try {
            config = Service.PluginInterface.GetPluginConfig() as PluginConfiguration;
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not read the configuration, starting from defaults");
        }

        config ??= new PluginConfiguration();
        config.Sanitize();
        return config;
    }

    public void Save() => Service.PluginInterface.SavePluginConfig(this);
}
