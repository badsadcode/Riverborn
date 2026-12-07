using System.Collections.Generic;
using System.Linq;

namespace Riverborn.Core;

/// <summary>
/// What each graphics preset switches on. Pure data (no Godot types), so the headless tests can check it.
/// High is "all bells and whistles"; Low must stay smooth on an office PC (and, one day, a phone).
/// </summary>
public sealed record Quality(
    string Name,
    bool Sdfgi,          // global illumination: light bouncing off banks and canopy
    bool Ssil,           // screen-space indirect light (small-scale bounce)
    bool Ssao,           // ambient occlusion
    bool Ssr,            // screen-space reflections (the water will want these)
    bool VolumetricFog,  // mist, sunbeams through the canopy
    bool Glow,
    bool Taa,            // temporal anti-aliasing (else FXAA)
    int ShadowAtlas)     // directional shadow map size
{
    public static readonly Quality Low = new("Low", false, false, false, false, false, true, false, 2048);
    public static readonly Quality High = new("High", true, true, true, true, true, true, true, 8192);

    public static Quality FromArgs(IEnumerable<string> args) => args.Contains("--low") ? Low : High;
}
