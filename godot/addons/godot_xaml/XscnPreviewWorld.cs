using System;
using Godot;

namespace GodotXaml.Addon;

/// <summary>
/// The editor's default sun and sky for a preview in its own World3D, at the values <c>Node3DEditor</c> starts with
/// (editor/scene/3d/node_3d_editor_plugin.cpp), never the user's changed ones: the preview's world no longer reaches the
/// editor's. A hidden light, a light inside an instance and a light inside a nested SubViewport count, as in the editor,
/// which counts the edited scene's nodes (<c>Node3DEditor::_node_added</c>).
/// Main thread only: it calls Godot.
/// </summary>
internal static class XscnPreviewWorld
{
    // Node3DEditor::Node3DEditor: the preview sun's shadows are on, with four parallel splits;
    // Node3DEditor::_load_default_preview_settings: shadow distance 100, white light and energy 1, and its sun_rotation:
    // altitude -60 degrees, azimuth 150 degrees; Node3DEditor::_preview_settings_changed builds the basis from those angles
    // with Basis::from_euler, in Godot's default YXZ order.
    private const bool SunShadows = true;

    private const DirectionalLight3D.ShadowMode SunShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;

    private const float SunShadowMaxDistance = 100f;

    private const float SunEnergy = 1f;

    private const float SunAltitudeDegrees = -60f;

    private const float SunAzimuthDegrees = 150f;

    private static readonly Color SunColor = new(1f, 1f, 1f);

    private static readonly Vector3 SunRotation = new(Mathf.DegToRad(SunAltitudeDegrees), Mathf.DegToRad(SunAzimuthDegrees), 0f);

    // Node3DEditor::_load_default_preview_settings: environ_sky_color and environ_ground_color, environ_energy as the
    // sky's energy; Node3DEditor::_preview_settings_changed computes the horizon from the two: their midpoint lerped
    // halfway to its tripled luminance.
    private const float SkyEnergy = 1f;

    private static readonly Color SkyTop = new(0.385f, 0.454f, 0.55f);

    private static readonly Color GroundBottom = new(0.2f, 0.169f, 0.133f);

    private static readonly Color SkyHorizon = HorizonOf(SkyTop, GroundBottom);

    // Node3DEditor::_load_default_preview_settings: linear tonemapping, no ambient occlusion and no SDFGI; the glow
    // button is on by default, except under the Compatibility and dummy renderers, where the editor leaves it off;
    // Node3DEditor::Node3DEditor: camera attributes only when the project enables
    // rendering/lights_and_shadows/use_physical_light_units.
    private const string PhysicalLightUnitsSetting = "rendering/lights_and_shadows/use_physical_light_units";

    private const string CompatibilityRenderer = "gl_compatibility";

    private const string DummyRenderer = "dummy";

    /// <summary>
    /// Adds the editor's default sun and sky to <paramref name="viewport"/> for the scene under <paramref name="root"/>: a
    /// <see cref="DirectionalLight3D"/> when the scene has a <see cref="Node3D"/> and none of its own, a
    /// <see cref="WorldEnvironment"/> when it has a <see cref="Node3D"/> and none of its own, and neither for a scene with
    /// no <see cref="Node3D"/>. Each added node is a direct child of the viewport, beside the root. Call it with the
    /// viewport inside the tree, once the root's scripts' <c>_enter_tree</c> and <c>_ready</c> have run, so a light or sky
    /// they add is counted.
    /// </summary>
    /// <param name="viewport">The preview's SubViewport, already inside the tree, after the root's scripts ran.</param>
    /// <param name="root">The preview's root, already a child of the viewport.</param>
    internal static void AddDefaults(SubViewport viewport, Node root)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(root);

        var presence = new Presence();
        Collect(root, presence);
        if (!presence.HasNode3D)
        {
            return;
        }

        if (!presence.HasSun)
        {
            viewport.AddChild(CreateSun());
        }

        if (!presence.HasSky)
        {
            viewport.AddChild(CreateSky());
        }
    }

    /// <summary>
    /// Asks for the simulation of every <see cref="GpuParticles3D"/> in the subtree of <paramref name="node"/>, internal
    /// children and nested viewports included, before the viewport draws.
    /// </summary>
    /// <param name="node">The preview's SubViewport, inside the tree.</param>
    internal static void RequestParticles(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        RequestParticlesIn(node);
    }

    // Godot simulates particles only once asked, before viewports draw (servers/rendering/rendering_server_default.cpp:103).
    // Its first-draw fallback runs only on the frame's first 3D draw, which the editor's 3D view can take
    // (servers/rendering/renderer_rd/forward_clustered/render_forward_clustered.cpp:4480); the preview asks before its own
    // draw, as culling does (servers/rendering/renderer_scene_cull.cpp:3000).
    private static void RequestParticlesIn(Node node)
    {
        if (node is GpuParticles3D particles)
        {
            RenderingServer.ParticlesRequestProcess(particles.GetBase());
        }

        int count = node.GetChildCount(includeInternal: true);
        for (int index = 0; index < count; index++)
        {
            RequestParticlesIn(node.GetChild(index, includeInternal: true));
        }
    }

    private static DirectionalLight3D CreateSun() =>
        new()
        {
            ShadowEnabled = SunShadows,
            DirectionalShadowMode = SunShadowMode,
            DirectionalShadowMaxDistance = SunShadowMaxDistance,
            LightColor = SunColor,
            LightEnergy = SunEnergy,
            Rotation = SunRotation,
        };

    private static WorldEnvironment CreateSky()
    {
        using var material = new ProceduralSkyMaterial
        {
            EnergyMultiplier = SkyEnergy,
            SkyTopColor = SkyTop,
            GroundBottomColor = GroundBottom,
            SkyHorizonColor = SkyHorizon,
            GroundHorizonColor = SkyHorizon,
        };
        using var sky = new Sky { SkyMaterial = material };
        using var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
            SsaoEnabled = false,
            SdfgiEnabled = false,
            GlowEnabled = GlowSupported(),
        };
        var worldEnvironment = new WorldEnvironment { Environment = environment };
        if (PhysicalLightUnits())
        {
            using var cameraAttributes = new CameraAttributesPractical();
            worldEnvironment.CameraAttributes = cameraAttributes;
        }

        return worldEnvironment;
    }

    private static Color HorizonOf(Color top, Color bottom)
    {
        Color mid = top.Lerp(bottom, 0.5f);
        float luminance = mid.Luminance * 3.333f;
        return mid.Lerp(new Color(luminance, luminance, luminance), 0.5f);
    }

    private static bool GlowSupported()
    {
        string method = RenderingServer.GetCurrentRenderingMethod();
        return method != CompatibilityRenderer && method != DummyRenderer;
    }

    private static bool PhysicalLightUnits()
    {
        using Variant setting = ProjectSettings.GetSetting(PhysicalLightUnitsSetting, false);
        return setting.AsBool();
    }

    private static void Collect(Node node, Presence presence)
    {
        presence.HasNode3D |= node is Node3D;
        presence.HasSun |= node is DirectionalLight3D;
        presence.HasSky |= node is WorldEnvironment;
        int count = node.GetChildCount(includeInternal: true);
        for (int index = 0; index < count; index++)
        {
            Collect(node.GetChild(index, includeInternal: true), presence);
        }
    }

    // What the document's tree holds, walked from its root.
    private sealed class Presence
    {
        internal bool HasNode3D { get; set; }

        internal bool HasSun { get; set; }

        internal bool HasSky { get; set; }
    }
}
