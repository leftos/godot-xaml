using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;

namespace GodotXaml.AddonChecks;

public partial class Checks
{
    // The preview's own 3D world, its embedded windows, and the editor's default sun and sky.
    private const string PreviewWorldNamespace = "xmlns:x=\"https://github.com/leftos/godot-xaml/format/1\"";

    private const string PhysicalLightUnitsSetting = "rendering/lights_and_shadows/use_physical_light_units";

    private const float PreviewWorldTolerance = 0.0001f;

    private const string PreviewWorldControlRoot = $"<Control {PreviewWorldNamespace} Name=\"Root\" />";

    private const string PreviewWorldNode3D = $"<Node3D {PreviewWorldNamespace} Name=\"Root\" />";

    private const string PreviewWorldControlWithLabel = $"<Control {PreviewWorldNamespace} Name=\"Root\">\n  <Label Name=\"Label\" />\n</Control>\n";

    private const string PreviewWorldControlWithEnvironment =
        $"<Control {PreviewWorldNamespace} Name=\"Root\">\n  <WorldEnvironment Name=\"Environment\" />\n</Control>\n";

    private const string PreviewWorldNode3DWithMesh =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n  <MeshInstance3D Name=\"Mesh\" />\n</Node3D>\n";

    private const string PreviewWorldNode3DWithMeshAndOmni =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n  <MeshInstance3D Name=\"Mesh\" />\n  <OmniLight3D Name=\"Light\" />\n</Node3D>\n";

    private const string PreviewWorldNode3DWithHiddenLight =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n"
        + "  <Node3D Name=\"Pivot\">\n"
        + "    <DirectionalLight3D Name=\"Light\" Visible=\"false\" />\n"
        + "  </Node3D>\n"
        + "</Node3D>\n";

    private const string PreviewWorldDirectionalLightRoot = $"<DirectionalLight3D {PreviewWorldNamespace} Name=\"Root\" />";

    private const string PreviewWorldNode3DWithEnvironment =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n  <WorldEnvironment Name=\"Environment\" />\n</Node3D>\n";

    private const string PreviewWorldNode3DWithBoth =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n"
        + "  <DirectionalLight3D Name=\"Light\" />\n"
        + "  <WorldEnvironment Name=\"Environment\" />\n"
        + "</Node3D>\n";

    private const string PreviewWorldNestedViewport =
        $"<Control {PreviewWorldNamespace} Name=\"Root\">\n"
        + "  <SubViewportContainer Name=\"Container\">\n"
        + "    <SubViewport Name=\"Viewport\">\n"
        + "      <Node3D Name=\"Scene\" />\n"
        + "    </SubViewport>\n"
        + "  </SubViewportContainer>\n"
        + "</Control>\n";

    // C252's scripted row: adds a DirectionalLight3D to the root in _ready, before the preview adds its defaults.
    private const string PreviewWorldSunScript = "extends Node3D\n\n\nfunc _ready() -> void:\n\tadd_child(DirectionalLight3D.new())\n";

    // C263's scenes: a Window root drawn at (40, 30) with a Button at (10, 5), and a Control root at (0, 0) with the same
    // Button at (10, 5).
    private const string PreviewWindowRectsScene =
        $"<Window {PreviewWorldNamespace} Name=\"Root\" Position=\"40, 30\" Size=\"100, 60\">\n"
        + "  <Button Name=\"Ok\" Position=\"10, 5\" />\n"
        + "</Window>\n";

    private const string PreviewControlRectsScene =
        $"<Control {PreviewWorldNamespace} Name=\"Root\" Position=\"0, 0\">\n  <Button Name=\"Ok\" Position=\"10, 5\" />\n</Control>\n";

    // C265's first document: a Control with a Timer that inherits its process mode and one that processes always.
    private const string PreviewWorldTimers =
        $"<Control {PreviewWorldNamespace} Name=\"Root\">\n"
        + "  <Timer Name=\"Plain\" />\n"
        + "  <Timer Name=\"Always\" ProcessMode=\"Always\" />\n"
        + "</Control>\n";

    // C265's second document: an XRCamera3D holding a Timer, whose own process mode outranks a disabled viewport's.
    private const string PreviewWorldXrCamera =
        $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n"
        + "  <XRCamera3D Name=\"Camera\">\n"
        + "    <Timer Name=\"Under\" />\n"
        + "  </XRCamera3D>\n"
        + "</Node3D>\n";

    // C266's document: a Skeleton2D with two chained bones and a LookAt modification turning the first bone towards a
    // Node2D target placed below its rest direction; the modification runs in physics-process mode when physics is true,
    // the stack has the strength given, and a hidden skeleton is invisible in the tree.
    private static string PreviewWorldSkeleton(bool physics, float strength, bool visible)
    {
        string hidden = visible ? "" : " Visible=\"False\"";
        string mode = physics ? " ExecutionMode=\"PhysicsProcess\"" : "";
        string stackStrength = $" Strength=\"{strength.ToString(CultureInfo.InvariantCulture)}\"";
        return $"<Skeleton2D {PreviewWorldNamespace} Name=\"Root\"{hidden}>\n"
            + "  <Skeleton2D.modification_stack>\n"
            + $"    <SkeletonModificationStack2D ModificationCount=\"1\" Enabled=\"True\"{stackStrength}>\n"
            + "      <SkeletonModificationStack2D.Modifications.0>\n"
            + $"        <SkeletonModification2DLookAt BoneIndex=\"0\" TargetNodePath=\"Target\"{mode} />\n"
            + "      </SkeletonModificationStack2D.Modifications.0>\n"
            + "    </SkeletonModificationStack2D>\n"
            + "  </Skeleton2D.modification_stack>\n"
            + "  <Bone2D Name=\"Bone\" Rest=\"Transform2D(1, 0, 0, 1, 0, 0)\">\n"
            + "    <Bone2D Name=\"Tip\" Rest=\"Transform2D(1, 0, 0, 1, 0, 0)\" />\n"
            + "  </Bone2D>\n"
            + "  <Node2D Name=\"Target\" Position=\"0, 100\" />\n"
            + "</Skeleton2D>\n";
    }

    // C251: a preview renders in a 3D world of its own, so a 3D scene neither shows in the editor's 3D view nor borrows its
    // world, and draws any window inside its picture.
    private async Task<string> APreviewRendersInAWorldOfItsOwn() =>
        Failures(
            await PreviewWorldFailure("a Node3D scene", PreviewWorldNode3D, PreviewWorldOwnWorldFailure, scripts: false),
            await PreviewWorldFailure("a Control scene", PreviewWorldControlRoot, PreviewWorldOwnWorldFailure, scripts: false)
        );

    // What C251 asks of one preview viewport: it has a world of its own, apart from the checks node's viewport's, and
    // embeds sub-windows.
    private string PreviewWorldOwnWorldFailure(SubViewport viewport)
    {
        ulong hostWorld = GetViewport().FindWorld3D()?.GetInstanceId() ?? 0;
        return Failures(
            viewport.OwnWorld3D ? "" : "OwnWorld3D is false",
            viewport.GuiEmbedSubwindows ? "" : "GuiEmbedSubwindows is false",
            viewport.FindWorld3D()?.GetInstanceId() != hostWorld ? "" : "FindWorld3D is the checks viewport's world"
        );
    }

    // C252: the editor's 3D view adds a sun when the edited scene has no DirectionalLight3D and a sky when it has no
    // WorldEnvironment, and nothing for a scene with no Node3D; a preview adds the same beside its root, and the document's
    // own subtree keeps only the lights and environments its text wrote.
    private async Task<string> A3DPreviewGetsTheMissingSunAndSky()
    {
        var rows = new (string Name, string Text, int Suns, int Skies, int WrittenSuns, int WrittenSkies)[]
        {
            ("a Control root with a Label", PreviewWorldControlWithLabel, 0, 0, 0, 0),
            ("a Control root with a WorldEnvironment and no Node3D", PreviewWorldControlWithEnvironment, 0, 0, 0, 1),
            ("a Node3D root alone", PreviewWorldNode3D, 1, 1, 0, 0),
            ("a Node3D root with MeshInstance3D and OmniLight3D", PreviewWorldNode3DWithMeshAndOmni, 1, 1, 0, 0),
            ("a Node3D root with a hidden DirectionalLight3D grandchild", PreviewWorldNode3DWithHiddenLight, 0, 1, 1, 0),
            ("a DirectionalLight3D root", PreviewWorldDirectionalLightRoot, 0, 1, 1, 0),
            ("a Node3D root with a WorldEnvironment", PreviewWorldNode3DWithEnvironment, 1, 0, 0, 1),
            ("a Node3D root with both", PreviewWorldNode3DWithBoth, 0, 0, 1, 1),
            ("a Control root with a Node3D in a nested SubViewport", PreviewWorldNestedViewport, 1, 1, 0, 0),
        };
        var failures = new List<string>();
        foreach ((string name, string text, int suns, int skies, int writtenSuns, int writtenSkies) in rows)
        {
            failures.Add(
                await PreviewWorldFailure(
                    name,
                    text,
                    viewport => PreviewWorldCountsFailure(viewport, suns, skies, writtenSuns, writtenSkies),
                    scripts: false
                )
            );
        }

        failures.Add(await PreviewWorldScriptRowFailure());
        return Failures([.. failures]);
    }

    // What C252 asks of one preview viewport: the direct children beside its first (the root) hold the expected added suns
    // and skies, and the root's own subtree holds the lights and environments the text wrote.
    private static string PreviewWorldCountsFailure(SubViewport viewport, int sunsAdded, int skiesAdded, int sunsWritten, int skiesWritten)
    {
        IEnumerable<Node> added = viewport.GetChildren().Skip(1);
        int addedSuns = added.OfType<DirectionalLight3D>().Count();
        int addedSkies = added.OfType<WorldEnvironment>().Count();
        (int writtenSuns, int writtenSkies) = PreviewWorldWritten(viewport.GetChild(0));
        return Failures(
            addedSuns == sunsAdded ? "" : $"added {addedSuns} suns, not {sunsAdded}",
            addedSkies == skiesAdded ? "" : $"added {addedSkies} skies, not {skiesAdded}",
            writtenSuns == sunsWritten ? "" : $"the root holds {writtenSuns} DirectionalLight3D nodes, not {sunsWritten}",
            writtenSkies == skiesWritten ? "" : $"the root holds {writtenSkies} WorldEnvironment nodes, not {skiesWritten}"
        );
    }

    // The DirectionalLight3D and WorldEnvironment nodes in the node's subtree, the node included, internal children too.
    private static (int Suns, int Skies) PreviewWorldWritten(Node node)
    {
        int suns = node is DirectionalLight3D ? 1 : 0;
        int skies = node is WorldEnvironment ? 1 : 0;
        foreach (Node child in node.GetChildren(includeInternal: true))
        {
            (int childSuns, int childSkies) = PreviewWorldWritten(child);
            suns += childSuns;
            skies += childSkies;
        }

        return (suns, skies);
    }

    // C253: the added sun and sky hold the values Node3DEditor starts with, never a user's changed ones, under the
    // forward_plus renderer the checks run with, where the editor's defaults turn glow on.
    private async Task<string> AnAddedSunAndSkyHoldTheEditorsDefaults()
    {
        string method = RenderingServer.GetCurrentRenderingMethod();
        return Failures(
            method == "forward_plus" ? "" : $"RenderingServer.GetCurrentRenderingMethod() is {method}, not forward_plus",
            await PreviewWorldFailure("a Node3D with a MeshInstance3D", PreviewWorldNode3DWithMesh, PreviewWorldDefaultsFailure, scripts: false)
        );
    }

    // What C253 asks of one preview viewport: its added sun and sky hold every value the editor sets by default.
    private static string PreviewWorldDefaultsFailure(SubViewport viewport)
    {
        IEnumerable<Node> added = viewport.GetChildren().Skip(1);
        DirectionalLight3D? sun = added.OfType<DirectionalLight3D>().FirstOrDefault();
        WorldEnvironment? sky = added.OfType<WorldEnvironment>().FirstOrDefault();
        return Failures(
            sun is null ? "no sun was added" : Failures([.. PreviewWorldSunFailures(sun)]),
            sky is null ? "no sky was added" : Failures([.. PreviewWorldSkyFailures(sky)])
        );
    }

    // The added sun's values, from Node3DEditor's constructor, _load_default_preview_settings and _preview_settings_changed.
    private static IEnumerable<string> PreviewWorldSunFailures(DirectionalLight3D sun)
    {
        yield return sun.ShadowEnabled ? "" : "the sun's shadows are off";
        yield return sun.DirectionalShadowMode == DirectionalLight3D.ShadowMode.Parallel4Splits
            ? ""
            : $"the sun's shadow mode is {sun.DirectionalShadowMode}";
        yield return PreviewWorldFloatFailure("the sun's shadow distance", sun.DirectionalShadowMaxDistance, 100f);
        yield return PreviewWorldColorFailure("the sun's colour", sun.LightColor, new Color(1f, 1f, 1f));
        yield return PreviewWorldFloatFailure("the sun's energy", sun.LightEnergy, 1f);
        yield return PreviewWorldVectorFailure("the sun's rotation", sun.Rotation, new Vector3(Mathf.DegToRad(-60f), Mathf.DegToRad(150f), 0f));
    }

    // The added sky's environment and sky material, from Node3DEditor's constructor and _load_default_preview_settings.
    private static IEnumerable<string> PreviewWorldSkyFailures(WorldEnvironment sky)
    {
        if (sky.Environment is not { } environment)
        {
            yield return "the sky has no Environment";
            yield break;
        }

        foreach (string failure in PreviewWorldEnvironmentFailures(environment))
        {
            yield return failure;
        }

        foreach (string failure in PreviewWorldCameraAttributesFailures(sky))
        {
            yield return failure;
        }

        if (environment.Sky?.SkyMaterial is not ProceduralSkyMaterial material)
        {
            yield return "the sky has no ProceduralSkyMaterial";
            yield break;
        }

        foreach (string failure in PreviewWorldMaterialFailures(material))
        {
            yield return failure;
        }
    }

    // The environment's background, tonemap and effect switches.
    private static IEnumerable<string> PreviewWorldEnvironmentFailures(Godot.Environment environment)
    {
        yield return environment.BackgroundMode == Godot.Environment.BGMode.Sky ? "" : $"the sky's background mode is {environment.BackgroundMode}";
        yield return environment.TonemapMode == Godot.Environment.ToneMapper.Linear ? "" : $"the sky's tonemap mode is {environment.TonemapMode}";
        yield return environment.SsaoEnabled ? "the sky has ambient occlusion on" : "";
        yield return environment.SdfgiEnabled ? "the sky has SDFGI on" : "";
        yield return environment.GlowEnabled ? "" : "the sky's glow is off under forward_plus";
    }

    // The world environment's camera attributes: a CameraAttributesPractical only with physical light units.
    private static IEnumerable<string> PreviewWorldCameraAttributesFailures(WorldEnvironment sky)
    {
        using Variant setting = ProjectSettings.GetSetting(PhysicalLightUnitsSetting, false);
        bool physical = setting.AsBool();
        bool practical = sky.CameraAttributes is CameraAttributesPractical;
        yield return practical == physical
            ? ""
            : $"the sky's CameraAttributesPractical is {practical} with physical light units {(physical ? "on" : "off")}";
    }

    // The procedural sky material's colours and energy; the horizon is the literal Node3DEditor computes.
    private static IEnumerable<string> PreviewWorldMaterialFailures(ProceduralSkyMaterial material)
    {
        yield return PreviewWorldFloatFailure("the sky's energy", material.EnergyMultiplier, 1f);
        yield return PreviewWorldColorFailure("the sky's top colour", material.SkyTopColor, new Color(0.385f, 0.454f, 0.55f));
        yield return PreviewWorldColorFailure("the sky's ground bottom colour", material.GroundBottomColor, new Color(0.2f, 0.169f, 0.133f));
        var horizon = new Color(0.66224f, 0.67174f, 0.68674f);
        yield return PreviewWorldColorFailure("the sky's horizon colour", material.SkyHorizonColor, horizon);
        yield return PreviewWorldColorFailure("the sky's ground horizon colour", material.GroundHorizonColor, horizon);
    }

    // C251 to C253 and C265: renders one text at 64x64 through a preview server of its own, asks inspect of each
    // SubViewport under the checks node while the render runs, and reports each distinct non-empty answer prefixed with
    // the name, or that no SubViewport was seen.
    private async Task<string> PreviewWorldFailure(string name, string text, Func<SubViewport, string> inspect, bool scripts)
    {
        string project = Globalized("res://");
        string json = scripts ? PreviewWorldScriptedRenderJson(1, text) : PreviewRenderJson(1, PreviewPath, text, 64, 64);
        return await WithPreviewServer(
            async (server, driver) =>
            {
                driver.Inspect = inspect;
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                await client.SendAsync(json).ConfigureAwait(false);
                Dictionary<string, JsonElement> replies = await client.ReceiveThroughAsync([1]).ConfigureAwait(false);
                return PreviewLoadedFailure(replies, 1, name);
            },
            driver =>
            {
                if (driver.Inspected.Count == 0)
                {
                    return $"{name}: no SubViewport was seen";
                }

                IEnumerable<string> answers = driver.Inspected.Distinct().Where(answer => answer.Length > 0);
                return string.Join("; ", answers.Select(answer => $"{name}: {answer}"));
            }
        );
    }

    // C252's scripted row: scripts are allowed and requested, and the root's _ready adds a DirectionalLight3D, so the sun
    // is the script's and only the sky is added.
    private async Task<string> PreviewWorldScriptRowFailure()
    {
        string scriptPath = OutFolder + "preview_world_sun.gd";
        string file = ProjectSettings.GlobalizePath(scriptPath);
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(OutFolder));
        File.WriteAllText(file, PreviewWorldSunScript);
        try
        {
            using var previous = new PreviewSettingScope();
            ProjectSettings.SetSetting(PreviewScriptsSetting, true);
            string text = $"<Node3D {PreviewWorldNamespace} Name=\"Root\" Script=\"{scriptPath}\" />";
            return await PreviewWorldFailure(
                "a Node3D root whose _ready adds a DirectionalLight3D",
                text,
                viewport => PreviewWorldCountsFailure(viewport, 0, 1, 1, 0),
                scripts: true
            );
        }
        finally
        {
            File.Delete(file);
        }
    }

    // C265: with scripts off no node of a previewed document processes, and with scripts allowed every node keeps
    // processing.
    private async Task<string> APreviewWithScriptsOffPausesEveryNode() =>
        Failures(
            await PreviewWorldCanProcessRowFailure("scripts not requested", scripts: false, allowed: false, canProcess: false),
            await PreviewWorldCanProcessRowFailure("scripts requested, setting off", scripts: true, allowed: false, canProcess: false),
            await PreviewWorldCanProcessRowFailure("scripts requested and allowed", scripts: true, allowed: true, canProcess: true)
        );

    // One row of C265: renders the timers document with scripts requested or not, with the setting allowed or left alone,
    // and asks Root, Plain and Always whether each can process; a scripts-off row also renders the XRCamera3D document
    // and asks Camera and Under. A row that judged no viewport whose root is in the tree fails.
    private async Task<string> PreviewWorldCanProcessRowFailure(string name, bool scripts, bool allowed, bool canProcess)
    {
        using PreviewSettingScope? previous = allowed ? new PreviewSettingScope() : null;
        if (allowed)
        {
            ProjectSettings.SetSetting(PreviewScriptsSetting, true);
        }

        string failure = await PreviewWorldCanProcessDocumentFailure(
            name,
            PreviewWorldTimers,
            (viewport, onJudged) => PreviewWorldCanProcessFailure(viewport, canProcess, onJudged),
            scripts
        );
        return scripts && allowed
            ? failure
            : Failures(
                failure,
                await PreviewWorldCanProcessDocumentFailure(
                    $"{name}, an XRCamera3D holding a Timer",
                    PreviewWorldXrCamera,
                    (viewport, onJudged) => PreviewWorldXrCanProcessFailure(viewport, canProcess, onJudged),
                    scripts
                )
            );
    }

    // Renders one document of C265 and fails when no viewport whose root is in the tree was judged.
    private async Task<string> PreviewWorldCanProcessDocumentFailure(
        string name,
        string text,
        Func<SubViewport, Action, string> inspect,
        bool scripts
    )
    {
        bool judged = false;
        string failure = await PreviewWorldFailure(name, text, viewport => inspect(viewport, () => judged = true), scripts);
        return judged ? failure : Failures(failure, $"{name}: no viewport whose root was inside the tree was judged");
    }

    // What C265 asks of one preview viewport whose root is in the tree: Root, Plain and Always each answer CanProcess as
    // expected. Before the root is in the tree the viewport is skipped, and onJudged records that one was judged.
    private static string PreviewWorldCanProcessFailure(SubViewport viewport, bool canProcess, Action onJudged)
    {
        if (PreviewWorldInTreeRoot(viewport) is not { } root)
        {
            return "";
        }

        onJudged();
        return Failures(
            PreviewWorldNodeCanProcessFailure("Root", root, canProcess),
            PreviewWorldNodeCanProcessFailure("Plain", root.GetNodeOrNull("Plain"), canProcess),
            PreviewWorldNodeCanProcessFailure("Always", root.GetNodeOrNull("Always"), canProcess)
        );
    }

    // What C265 asks of its XRCamera3D document's preview viewport whose root is in the tree: Camera and Under, the
    // camera's child, each answer CanProcess as expected.
    private static string PreviewWorldXrCanProcessFailure(SubViewport viewport, bool canProcess, Action onJudged)
    {
        if (PreviewWorldInTreeRoot(viewport) is not { } root)
        {
            return "";
        }

        onJudged();
        return Failures(
            PreviewWorldNodeCanProcessFailure("Camera", root.GetNodeOrNull("Camera"), canProcess),
            PreviewWorldNodeCanProcessFailure("Under", root.GetNodeOrNull("Camera/Under"), canProcess)
        );
    }

    // The preview viewport's root when it is inside the tree, else null.
    private static Node? PreviewWorldInTreeRoot(SubViewport viewport) =>
        viewport.GetChildCount() > 0 && viewport.GetChild(0) is { } root && root.IsInsideTree() ? root : null;

    // A named node of C265's documents answers CanProcess as expected; a missing node fails too.
    private static string PreviewWorldNodeCanProcessFailure(string name, Node? node, bool canProcess) =>
        node is null ? $"{name} is missing"
        : node.CanProcess() == canProcess ? ""
        : canProcess ? $"{name} cannot process"
        : $"{name} can process";

    // C266: a scripts-off preview runs every Skeleton2D's modification stack itself, physics-process then process, so a
    // LookAt turns the bone even though the disabled viewport stops the skeleton's own processing, a hidden skeleton poses
    // too, and the process pass blends a physics-process modification by the stack's strength.
    private async Task<string> AScriptsOffPreviewPosesASkeleton() =>
        Failures(
            await PreviewWorldSkeletonRowFailure(
                "a Skeleton2D with a LookAt modification",
                PreviewWorldSkeleton(physics: false, strength: 1f, visible: true),
                expectPosed: true
            ),
            await PreviewWorldSkeletonRowFailure(
                "a physics-process LookAt with strength 0",
                PreviewWorldSkeleton(physics: true, strength: 0f, visible: true),
                expectPosed: false
            ),
            await PreviewWorldSkeletonRowFailure(
                "a hidden Skeleton2D with a LookAt modification",
                PreviewWorldSkeleton(physics: false, strength: 1f, visible: false),
                expectPosed: true
            )
        );

    // One row of C266: renders a skeleton document and judges the first bone's last rotation seen against its saved one;
    // with expectPosed false it must still equal the saved value after the draw was asked.
    private async Task<string> PreviewWorldSkeletonRowFailure(string name, string text, bool expectPosed)
    {
        float? saved = null;
        float? last = null;
        string failure = await PreviewWorldFailure(
            name,
            text,
            viewport =>
            {
                if (PreviewWorldInTreeRoot(viewport) is not { } root || root.GetNodeOrNull("Bone") is not Bone2D bone)
                {
                    return "";
                }

                saved ??= bone.Rotation;
                last = bone.Rotation;
                return "";
            },
            scripts: false
        );
        if (saved is not { } rest || last is not { } ended)
        {
            return Failures(failure, $"{name}: the first bone was never seen");
        }

        bool posed = !Mathf.IsEqualApprox(ended, rest);
        string expected = expectPosed ? "not posed" : $"not its saved value {rest}";
        return posed == expectPosed ? failure : Failures(failure, $"{name}: the first bone's rotation is {ended}, {expected}");
    }

    private static string PreviewWorldScriptedRenderJson(int id, string text) =>
        $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"render\",\"params\":{{\"document\":{PreviewJson(PreviewPath)},"
        + $"\"text\":{PreviewJson(text)},\"width\":64,\"height\":64,\"scripts\":true}}}}";

    // C263: a Window root is drawn inside the preview's picture at its Position, so its Controls' rectangles move by that
    // Position; a Control root at (0, 0) leaves its Controls where they are.
    private async Task<string> PreviewRectsOfAWindowRootLieWhereItIsDrawn() =>
        Failures(
            await PreviewRectsPositionFailure("a Window root", PreviewWindowRectsScene, new Vector2(50f, 35f)),
            await PreviewRectsPositionFailure("a Control root", PreviewControlRectsScene, new Vector2(10f, 5f))
        );

    // Instantiates the text in a 640x480 SubViewport that embeds sub-windows, as a preview does, waits two frames for
    // layout, and checks that its Button lies at the expected position.
    private async Task<string> PreviewRectsPositionFailure(string name, string text, Vector2 expected)
    {
        PreviewScene preview = XscnPreviewScene.Instantiate(text, PreviewPath, scriptsRequested: false);
        if (preview.Root is null || preview.Document is null)
        {
            preview.Root?.Free();
            return $"{name} has no root or no document: [{PreviewProblems(preview)}]";
        }

        var viewport = new SubViewport { Size = new Vector2I(640, 480), GuiEmbedSubwindows = true };
        viewport.AddChild(preview.Root);
        try
        {
            AddChild(viewport);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ImmutableArray<PreviewRect> rects = XscnPreviewRects.Collect(preview.Root, preview.Document);
            PreviewRect? button = rects.FirstOrDefault(rect => rect.Path == "Ok");
            return button is null ? $"{name} has no Ok entry among [{string.Join(", ", rects.Select(rect => rect.Path))}]"
                : button.Rect.Position.IsEqualApprox(expected) ? ""
                : $"{name}'s Ok is at {button.Rect.Position}, not {expected}";
        }
        finally
        {
            viewport.Free();
        }
    }

    private static string PreviewWorldFloatFailure(string what, float actual, float expected) =>
        MathF.Abs(actual - expected) <= PreviewWorldTolerance ? "" : $"{what} is {actual}, not {expected}";

    private static string PreviewWorldColorFailure(string what, Color actual, Color expected) =>
        Failures(
            PreviewWorldFloatFailure($"{what} red", actual.R, expected.R),
            PreviewWorldFloatFailure($"{what} green", actual.G, expected.G),
            PreviewWorldFloatFailure($"{what} blue", actual.B, expected.B)
        );

    private static string PreviewWorldVectorFailure(string what, Vector3 actual, Vector3 expected) =>
        Failures(
            PreviewWorldFloatFailure($"{what} x", actual.X, expected.X),
            PreviewWorldFloatFailure($"{what} y", actual.Y, expected.Y),
            PreviewWorldFloatFailure($"{what} z", actual.Z, expected.Z)
        );
}
