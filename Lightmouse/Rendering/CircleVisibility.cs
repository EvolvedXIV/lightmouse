using System;
using Lightmouse.Configuration;

namespace Lightmouse.Rendering;

/// <summary>Whether the circle shows now, with a short fade in and out. BCL only, tested.</summary>
public sealed class CircleVisibility
{
    public const float FadeSeconds = 0.2f;

    /// <summary>Set by the settings window: show the circle whatever its rules say.</summary>
    public bool IgnoreRules { get; set; }

    public bool Wanted { get; private set; }

    /// <summary>0 hidden, 1 fully shown.</summary>
    public float Alpha { get; private set; }

    public void Update(CircleSettings settings, in GameSituation situation, float deltaSeconds)
    {
        Wanted = settings.Enabled && (IgnoreRules || settings.Rules.Allows(situation));
        var step = Math.Max(0f, deltaSeconds) / FadeSeconds;
        Alpha = Math.Clamp(Alpha + (Wanted ? step : -step), 0f, 1f);
    }
}
