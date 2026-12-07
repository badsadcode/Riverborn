using Godot;
using Riverborn.Core;

namespace Riverborn.World;

/// <summary>
/// Sky, sun and the Forward+ post stack (GI, fog, reflections, AO, glow, tonemapping), set from a <see cref="Quality"/>.
/// Placeholder look for G0: a hazy equatorial afternoon. The real day cycle comes in G4.
/// </summary>
public partial class EnvironmentRig : Node3D
{
    public DirectionalLight3D Sun { get; private set; } = null!;
    public Godot.Environment Env { get; private set; } = null!;

    public void Build(Quality q)
    {
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.32f, 0.52f, 0.78f),
            SkyHorizonColor = new Color(0.78f, 0.80f, 0.76f),
            GroundBottomColor = new Color(0.20f, 0.22f, 0.16f),
            GroundHorizonColor = new Color(0.62f, 0.64f, 0.56f),
            SunAngleMax = 20f,
        };

        Env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.0f,

            SdfgiEnabled = q.Sdfgi,
            SdfgiUseOcclusion = true,
            SsilEnabled = q.Ssil,
            SsaoEnabled = q.Ssao,
            SsaoIntensity = 1.6f,
            SsrEnabled = q.Ssr,

            GlowEnabled = q.Glow,
            GlowIntensity = 0.6f,
            GlowBloom = 0.05f,

            // Humid air: distance haze always, volumetric mist and sunbeams on High.
            FogEnabled = true,
            FogLightColor = new Color(0.72f, 0.76f, 0.70f),
            FogDensity = 0.0025f,
            FogSkyAffect = 0.3f,
            VolumetricFogEnabled = q.VolumetricFog,
            VolumetricFogDensity = 0.012f,
            VolumetricFogAlbedo = new Color(0.86f, 0.88f, 0.82f),
            VolumetricFogAnisotropy = 0.6f, // light scatters forward: god rays toward the sun

            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.08f,
        };
        AddChild(new WorldEnvironment { Environment = Env });

        Sun = new DirectionalLight3D
        {
            Name = "Sun",
            LightColor = new Color(1.0f, 0.93f, 0.80f),
            LightEnergy = 1.4f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 120f,
            LightVolumetricFogEnergy = 1.5f,
        };
        Sun.RotationDegrees = new Vector3(-38f, -35f, 0f);
        AddChild(Sun);
        RenderingServer.DirectionalShadowAtlasSetSize(q.ShadowAtlas, true);
    }

    /// <summary>Anti-aliasing lives on the viewport, not the environment.</summary>
    public static void ApplyViewport(Viewport vp, Quality q)
    {
        vp.UseTaa = q.Taa;
        vp.ScreenSpaceAA = q.Taa ? Viewport.ScreenSpaceAAEnum.Disabled : Viewport.ScreenSpaceAAEnum.Fxaa;
        vp.Msaa3D = Viewport.Msaa.Disabled;
    }
}
