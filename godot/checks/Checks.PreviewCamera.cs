using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using GodotXaml.Addon;

namespace GodotXaml.AddonChecks;

public partial class Checks
{
    // The camera a preview adds to a 3D scene that has none.
    private const float PreviewCameraFov = 50f;

    // sin(22.5) * cos(22.5), sin(22.5) and cos(22.5) squared: 22.5 degrees up, and as much from +Z towards +X.
    private static readonly Vector3 PreviewCameraToward = new(0.353553f, 0.382683f, 0.853553f);

    // How far from the picture's middle, as a share of the way to an edge, a corner reaches that lies within 15 percent of the
    // picture's width or height from an edge.
    private const float PreviewCameraFilled = 0.7f;

    private const string PreviewCameraScenePath = OutFolder + "preview_camera.tscn";

    private static readonly Vector2I[] PreviewCameraSizes = [new(1280, 720), new(600, 600), new(400, 800)];

    // What the preview's viewport held on the last frame it was seen: its current camera, if any, and the nodes beside the root.
    private sealed record PreviewCameraSeen(PreviewCameraValues? Camera, int CamerasBeside, int Suns, int Skies);

    private sealed record PreviewCameraValues(PreviewCameraFraming Framing, float Fov, bool Beside);

    private sealed record PreviewCameraRender(PreviewCameraSeen? Seen, JsonElement? Result);

    // C358: the fitted view shows every corner of the boxes, fills the picture and looks from the settled angle, whatever the
    // picture's shape.
    private static string ThePreviewCameraFitsTheBoxes()
    {
        var rows = new (string Name, Aabb Box)[]
        {
            ("a unit cube", PreviewCameraBox(new Vector3(3f, 2f, 1f), Vector3.One)),
            ("a wide flat box", PreviewCameraBox(Vector3.Zero, new Vector3(20f, 0.2f, 20f))),
            ("a plane with no height", PreviewCameraBox(Vector3.Zero, new Vector3(20f, 0f, 20f))),
        };
        var failures = new List<string>();
        foreach ((string name, Aabb box) in rows)
        {
            failures.AddRange(PreviewCameraSizes.Select(size => PreviewCameraFitFailure($"{name} at {size}", [box], size, 0, box)));
        }

        return Failures([.. failures]);
    }

    // C359: a point-like box is framed as a box of 0.1 m, so the camera keeps a distance from it.
    private static string ThePreviewCameraGrowsAPointLikeBox()
    {
        var center = new Vector3(3f, 2f, 1f);
        Aabb point = PreviewCameraBox(center, Vector3.One * 0.001f);
        Aabb grown = PreviewCameraBox(center, Vector3.One * 0.1f);
        return Failures([.. PreviewCameraSizes.Select(size => PreviewCameraFitFailure($"a point-like box at {size}", [point], size, 0, grown))]);
    }

    // C360: the view fits the main group: one object far from twenty is left out, and of two objects neither is.
    private static string ThePreviewCameraFitsTheMainGroup()
    {
        Aabb[] group = [.. Enumerable.Range(0, 20).Select(index => PreviewCameraBox(new Vector3(index % 5 * 2f, 0f, index / 5 * 2f), Vector3.One))];
        Aabb distant = PreviewCameraBox(new Vector3(1000f, 0f, 0f), Vector3.One);
        Aabb[] pair = [PreviewCameraBox(Vector3.Zero, Vector3.One), PreviewCameraBox(new Vector3(100f, 0f, 0f), Vector3.One)];
        Vector2I size = PreviewCameraSizes[0];
        return Failures(
            PreviewCameraFitFailure("twenty boxes and one at 1,000 m", [.. group, distant], size, 1, PreviewCameraMerged(group)),
            PreviewCameraFitFailure("two boxes 100 m apart", pair, size, 0, PreviewCameraMerged(pair)),
            XscnPreviewCamera.Frame([], size.X, size.Y) is null ? "" : "no box at all gets a view"
        );
    }

    // C361: a 3D scene with no camera is seen through one the preview adds beside its root, with the sun and sky as before;
    // the reply names no such node among its rectangles, and says nothing of objects left out when there are none.
    private async Task<string> APreviewAddsACameraToASceneWithNone()
    {
        string text = PreviewCameraScene(PreviewCameraCube("A", 0f) + "  <Button Name=\"Ok\" />\n");
        (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(text);
        if (failure.Length > 0)
        {
            return failure;
        }

        PreviewCameraRender render = renders[0];
        string[] paths = [.. render.Result!.Value.GetProperty("rects").EnumerateArray().Select(rect => rect.GetProperty("path").GetString() ?? "")];
        return Failures(
            PreviewCameraAddedFailure("a cube and a Button", render, 0),
            render.Seen is { Suns: 1, Skies: 1 } ? "" : $"the preview added {render.Seen?.Suns} suns and {render.Seen?.Skies} skies, not one of each",
            paths is ["Ok"] ? "" : $"the rects name [{string.Join(", ", paths)}], not [Ok]"
        );
    }

    // C362: the reply says how many objects lie outside the group the added camera fits.
    private async Task<string> APreviewSaysHowManyObjectsItsCameraLeavesOut()
    {
        (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(PreviewCameraScene(PreviewCameraFarObjects));
        return failure.Length > 0 ? failure : PreviewCameraAddedFailure("three cubes and one at 1,000 m", renders[0], 1);
    }

    // C363: a scene with a camera of its own, current or not, its own or an instance's, keeps its view.
    private async Task<string> APreviewKeepsTheCameraOfAScene()
    {
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(OutFolder));
        string file = ProjectSettings.GlobalizePath(PreviewCameraScenePath);
        File.WriteAllText(file, "[gd_scene format=3]\n\n[node name=\"Camera\" type=\"Camera3D\"]\n");
        try
        {
            var rows = new (string Name, string Camera)[]
            {
                ("a current camera", "  <Camera3D Name=\"Camera\" Current=\"True\" />\n"),
                ("a camera that is not current", "  <Camera3D Name=\"Camera\" />\n"),
                ("an instanced camera", $"  <x:Instance Scene=\"{PreviewCameraScenePath}\" Name=\"Camera\" />\n"),
            };
            var failures = new List<string>();
            foreach ((string name, string camera) in rows)
            {
                (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(PreviewCameraScene(PreviewCameraFarObjects + camera));
                failures.Add(failure.Length > 0 ? $"{name}: {failure}" : PreviewCameraNotAddedFailure(name, renders[0], ownCamera: true));
            }

            return Failures([.. failures]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // C364: a 2D scene and a 3D scene with no geometry get no camera, so their picture keeps its background.
    private async Task<string> APreviewWithNo3DGeometryGetsNoCamera()
    {
        var rows = new (string Name, string Text)[]
        {
            ("a Control scene", PreviewWorldControlWithLabel),
            ("a Node3D alone", PreviewWorldNode3D),
            ("a Node3D with a light and a mesh node that has no mesh", PreviewWorldNode3DWithMeshAndOmni),
        };
        var failures = new List<string>();
        foreach ((string name, string text) in rows)
        {
            (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(text);
            failures.Add(failure.Length > 0 ? $"{name}: {failure}" : PreviewCameraNotAddedFailure(name, renders[0], ownCamera: false));
        }

        return Failures([.. failures]);
    }

    // C365: each render of a connection is framed for the scene it draws, not for an earlier one.
    private async Task<string> ASecondPreviewIsFramedAnew()
    {
        (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(
            PreviewCameraScene(PreviewCameraCube("A", 0f)),
            PreviewCameraScene(PreviewCameraCube("A", 50f))
        );
        if (failure.Length > 0)
        {
            return failure;
        }

        string added = Failures(
            PreviewCameraAddedFailure("the first render", renders[0], 0),
            PreviewCameraAddedFailure("the second render", renders[1], 0)
        );
        return added.Length > 0
            ? added
            : PreviewWorldVectorFailure(
                "the way the camera moved",
                renders[1].Seen!.Camera!.Framing.Transform.Origin - renders[0].Seen!.Camera!.Framing.Transform.Origin,
                new Vector3(50f, 0f, 0f)
            );
    }

    // C367: a ground that reaches under the main group belongs to it however far its middle lies, and a small object far
    // away is still left out.
    private static string ThePreviewCameraKeepsTheGround()
    {
        Aabb[] props =
        [
            PreviewCameraBox(new Vector3(80f, 0.5f, 80f), Vector3.One),
            PreviewCameraBox(new Vector3(82f, 0.5f, 80f), Vector3.One),
            PreviewCameraBox(new Vector3(80f, 0.5f, 82f), Vector3.One),
        ];
        Aabb ground = PreviewCameraBox(Vector3.Zero, new Vector3(200f, 0f, 200f));
        Aabb distant = PreviewCameraBox(new Vector3(1000f, 0f, 0f), Vector3.One);
        Aabb shown = PreviewCameraMerged([.. props, ground]);
        Vector2I size = PreviewCameraSizes[0];
        return Failures(
            PreviewCameraFitFailure("three props on a 200 m ground", [.. props, ground], size, 0, shown),
            PreviewCameraFitFailure("the same with a small object at 1,000 m", [.. props, ground, distant], size, 1, shown)
        );
    }

    // C368: a scene of particles alone is seen through a camera that shows the box the particles are drawn in.
    private async Task<string> APreviewShowsAParticlesOnlyScene()
    {
        var set = new Aabb(new Vector3(19f, 0f, -1f), new Vector3(2f, 3f, 2f));
        const string box = " VisibilityAabb=\"AABB(-1, 0, -1, 2, 3, 2)\"";
        var rows = new (string Name, string Class, string Box, Aabb Shown)[]
        {
            ("GPU particles", "GpuParticles3D", box, set),
            ("CPU particles", "CpuParticles3D", box, set),
            ("CPU particles whose visibility box is not set", "CpuParticles3D", "", PreviewCameraBox(new Vector3(20f, 0f, 0f), Vector3.One * 8f)),
        };
        var failures = new List<string>();
        foreach ((string name, string particles, string visibility, Aabb shown) in rows)
        {
            string attributes = $"Transform=\"Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 20, 0, 0)\"{visibility}";
            failures.Add(await PreviewCameraSceneFailure(name, PreviewCameraScene(PreviewCameraParticles(particles, attributes)), shown));
        }

        return Failures([.. failures]);
    }

    // Particles of the class that draw a small quad each.
    private static string PreviewCameraParticles(string particles, string attributes)
    {
        string mesh = particles == "GpuParticles3D" ? "DrawPass1" : "Mesh";
        return $"  <{particles} Name=\"P\" {attributes}>\n"
            + $"    <{particles}.{mesh}><QuadMesh Size=\"0.1, 0.1\" /></{particles}.{mesh}>\n"
            + $"  </{particles}>\n";
    }

    // C371: particles beside other geometry have no part in the framing.
    private async Task<string> APreviewFramesATorchByItsMesh()
    {
        string particles = PreviewCameraParticles("GpuParticles3D", "VisibilityAabb=\"AABB(-4, -4, -4, 8, 8, 8)\"");
        string text = PreviewCameraScene(PreviewCameraCube("Torch", 0f) + particles);
        return await PreviewCameraSceneFailure("a 1 m torch with 8 m particles", text, PreviewCameraBox(Vector3.Zero, Vector3.One));
    }

    // C372: particles that draw nothing get no camera, as a scene with no geometry.
    private async Task<string> APreviewOfParticlesThatDrawNothingGetsNoCamera()
    {
        const string box = "VisibilityAabb=\"AABB(-1, 0, -1, 2, 3, 2)\"";
        var rows = new (string Name, string Particles)[]
        {
            ("GPU particles that do not emit", PreviewCameraParticles("GpuParticles3D", $"Emitting=\"False\" {box}")),
            ("CPU particles that do not emit", PreviewCameraParticles("CpuParticles3D", $"Emitting=\"False\" {box}")),
            ("GPU particles with no mesh", $"  <GpuParticles3D Name=\"P\" {box} />\n"),
            ("CPU particles with no mesh", $"  <CpuParticles3D Name=\"P\" {box} />\n"),
        };
        var failures = new List<string>();
        foreach ((string name, string particles) in rows)
        {
            (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(PreviewCameraScene(particles));
            failures.Add(failure.Length > 0 ? $"{name}: {failure}" : PreviewCameraNotAddedFailure(name, renders[0], ownCamera: false));
        }

        return Failures([.. failures]);
    }

    // C374: CPU particles with no visibility box are framed by where they start and how far they fly.
    private async Task<string> APreviewFramesWideRainByItsEmissionShape()
    {
        const string rain =
            "EmissionShape=\"Box\" EmissionBoxExtents=\"20, 0.5, 20\" InitialVelocityMin=\"5\" InitialVelocityMax=\"5\" Lifetime=\"2\"";
        string text = PreviewCameraScene(PreviewCameraParticles("CpuParticles3D", rain));
        return await PreviewCameraSceneFailure("rain 40 m wide", text, PreviewCameraBox(Vector3.Zero, new Vector3(60f, 21f, 60f)));
    }

    // C376: damping stops CPU particles before their lifetime ends, so they are framed by how far they fly until then.
    private async Task<string> APreviewFramesADampedExplosionByItsReach()
    {
        const string explosion = "InitialVelocityMin=\"30\" InitialVelocityMax=\"30\" DampingMin=\"60\" DampingMax=\"60\" Lifetime=\"3\"";
        string text = PreviewCameraScene(PreviewCameraParticles("CpuParticles3D", explosion));
        return await PreviewCameraSceneFailure("a damped explosion", text, PreviewCameraBox(Vector3.Zero, Vector3.One * 15f));
    }

    // C375: a terrain or a sky dome around the props, or far below them, is drawn and not fitted to, and is not left out; a tall
    // building beside a prop is fitted to.
    private static string ThePreviewCameraFitsWhatStandsBeforeABackdrop()
    {
        Aabb[] props = [PreviewCameraBox(new Vector3(-1f, 2f, 0f), Vector3.One * 4f), PreviewCameraBox(new Vector3(1f, 2f, 1f), Vector3.One * 4f)];
        Aabb terrain = PreviewCameraBox(Vector3.Zero, new Vector3(4000f, 100f, 4000f));
        Aabb dome = PreviewCameraBox(Vector3.Zero, Vector3.One * 4000f);
        Aabb prop = PreviewCameraBox(Vector3.Zero, Vector3.One);
        Aabb[] hovering =
        [
            PreviewCameraBox(new Vector3(0f, 100f, 0f), Vector3.One),
            PreviewCameraBox(new Vector3(1f, 100f, 0f), Vector3.One),
            PreviewCameraBox(new Vector3(0f, 100f, 1f), Vector3.One),
        ];
        Aabb ground = PreviewCameraBox(Vector3.Zero, new Vector3(4000f, 0f, 4000f));
        Aabb distant = PreviewCameraBox(new Vector3(1000f, 100f, 0f), Vector3.One);
        Aabb building = PreviewCameraBox(new Vector3(18.5f, 300f, 0f), new Vector3(20f, 600f, 20f));
        Vector2I size = PreviewCameraSizes[0];
        Aabb shown = PreviewCameraMerged(props);
        return Failures(
            PreviewCameraFitFailure("props on a terrain", [.. props, terrain], size, 0, shown),
            PreviewCameraReachFailure("props on a terrain", [.. props, terrain], size, terrain),
            PreviewCameraFitFailure("props on a terrain in a sky dome", [.. props, terrain, dome], size, 0, shown),
            PreviewCameraReachFailure("props on a terrain in a sky dome, the terrain", [.. props, terrain, dome], size, terrain),
            PreviewCameraReachFailure("props on a terrain in a sky dome, the dome", [.. props, terrain, dome], size, dome),
            PreviewCameraFitFailure("a prop beside a 600 m building", [prop, building], size, 0, PreviewCameraMerged([prop, building])),
            PreviewCameraFitFailure("props 100 m above a terrain", [.. hovering, ground], size, 0, PreviewCameraMerged(hovering)),
            PreviewCameraReachFailure("props 100 m above a terrain", [.. hovering, ground], size, ground),
            PreviewCameraFitFailure("the same with a small object at 1,000 m", [.. hovering, ground, distant], size, 1, PreviewCameraMerged(hovering))
        );
    }

    // The far plane lies beyond every corner of the box.
    private static string PreviewCameraReachFailure(string name, Aabb[] boxes, Vector2I size, Aabb drawn)
    {
        if (XscnPreviewCamera.Frame(boxes, size.X, size.Y) is not { } framing)
        {
            return $"{name}: no view";
        }

        Transform3D inverse = framing.Transform.AffineInverse();
        float depth = Enumerable.Range(0, 8).Max(index => -(inverse * drawn.GetEndpoint(index)).Z);
        return framing.Far >= depth ? "" : $"{name}: the far plane at {framing.Far} cuts off a corner at {depth}";
    }

    // C369: a CSG tree is framed by its combined result; an operand is not drawn by itself.
    private async Task<string> APreviewFramesACsgTreeByItsRoot()
    {
        string text = PreviewCameraScene(
            "  <CsgBox3D Name=\"Root1m\" Size=\"1, 1, 1\">\n"
                + "    <CsgBox3D Name=\"Cut\" Operation=\"Subtraction\" Size=\"50, 50, 50\" "
                + "Transform=\"Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 25.6, 0, 0)\" />\n"
                + "  </CsgBox3D>\n"
        );
        return await PreviewCameraSceneFailure("a 1 m CSG box beside a 50 m subtraction", text, PreviewCameraBox(Vector3.Zero, Vector3.One));
    }

    // C370: a skinned mesh is framed where its skin and bones draw it, in the mesh's own place; one without weights by its box.
    private async Task<string> APreviewFramesASkinnedMeshByItsBones()
    {
        var up = new Vector3(0f, 3f, 0f);
        var aside = new Vector3(5f, 0f, 0f);
        using ArrayMesh one = PreviewCameraBoxMesh(1f, 1f);
        using ArrayMesh ten = PreviewCameraBoxMesh(10f, 1f);
        using ArrayMesh hundred = PreviewCameraBoxMesh(100f, 1f);
        using ArrayMesh plain = PreviewCameraBoxMesh(10f, null);
        Aabb set = PreviewCameraBox(aside, Vector3.One * 2f);
        using ArrayMesh custom = PreviewCameraBoxMesh(10f, 1f);
        custom.CustomAabb = set;
        using ArrayMesh pair = PreviewCameraBoxMesh(1f, 1f);
        PreviewCameraAddSurface(pair, 1f, aside, 0f);
        using Skin skin = PreviewCameraSkin();

        Skeleton3D small = PreviewCameraSkeleton(Vector3.Zero, hundred, skin);
        small.SetBonePoseScale(0, Vector3.One * 0.01f);
        Skeleton3D offset = PreviewCameraSkeleton(Vector3.Zero, one, skin);
        offset.GetChild<MeshInstance3D>(0).Position = aside;
        Skeleton3D control = PreviewCameraSkeleton(Vector3.Zero, one, skin);
        control.AddBone("Control");
        control.SetBonePosePosition(1, new Vector3(500f, 0f, 0f));
        Skeleton3D unset = PreviewCameraSkeleton(up, one, null);
        unset.SetBonePosePosition(0, up + aside);
        return Failures(
            await PreviewCameraTreeFailure("a 100 m mesh its bone scales by 0.01", small, PreviewCameraBox(Vector3.Zero, Vector3.One)),
            await PreviewCameraTreeFailure("a mesh 5 m beside its skeleton", offset, PreviewCameraBox(aside, Vector3.One)),
            await PreviewCameraTreeFailure(
                "a 10 m mesh on one bone",
                PreviewCameraSkeleton(Vector3.Zero, ten, skin),
                PreviewCameraBox(Vector3.Zero, Vector3.One * 10f)
            ),
            await PreviewCameraTreeFailure("a far bone the skin does not bind", control, PreviewCameraBox(Vector3.Zero, Vector3.One)),
            await PreviewCameraTreeFailure("a weighted mesh with no skin set", unset, PreviewCameraBox(aside, Vector3.One)),
            await PreviewCameraTreeFailure(
                "a mesh without weights under a skeleton",
                PreviewCameraSkeleton(Vector3.Zero, plain, skin),
                PreviewCameraBox(Vector3.Zero, Vector3.One * 10f)
            ),
            await PreviewCameraTreeFailure("a skinned mesh with its own custom box", PreviewCameraSkeleton(Vector3.Zero, custom, skin), set),
            await PreviewCameraTreeFailure(
                "a body on a bone and a surface 5 m beside it with weights of zero",
                PreviewCameraSkeleton(Vector3.Zero, pair, skin),
                PreviewCameraBox(Vector3.Zero, Vector3.One).Merge(PreviewCameraBox(aside, Vector3.One))
            )
        );
    }

    // C373: a skinned mesh node with no mesh draws nothing, so its skeleton has no part in the framing.
    private async Task<string> APreviewLeavesOutASkinnedNodeWithNoMesh()
    {
        using var mesh = new BoxMesh { Size = Vector3.One };
        using Skin skin = PreviewCameraSkin();
        var root = new Node3D();
        root.AddChild(new MeshInstance3D { Mesh = mesh });
        // One on each side, so a framing that counts them shows the pickup small.
        foreach (float x in (float[])[-8f, 8f])
        {
            Skeleton3D slot = PreviewCameraSkeleton(Vector3.Zero, null, skin);
            slot.Position = new Vector3(x, 0f, 0f);
            root.AddChild(slot);
        }

        return await PreviewCameraTreeFailure("a pickup between empty outfit slots", root, PreviewCameraBox(Vector3.Zero, Vector3.One));
    }

    // A skeleton of one bone at the given rest, holding a node that draws the mesh with the skin.
    private static Skeleton3D PreviewCameraSkeleton(Vector3 rest, Mesh? mesh, Skin? skin)
    {
        var skeleton = new Skeleton3D();
        skeleton.AddBone("Hip");
        skeleton.SetBoneRest(0, new Transform3D(Basis.Identity, rest));
        skeleton.ResetBonePoses();
        skeleton.AddChild(
            new MeshInstance3D
            {
                Mesh = mesh,
                Skin = skin,
                Skeleton = "..",
            }
        );
        return skeleton;
    }

    // One bind, by the name of the skeletons' bone.
    private static Skin PreviewCameraSkin()
    {
        var skin = new Skin();
        skin.AddNamedBind("Hip", Transform3D.Identity);
        return skin;
    }

    // A cube around the origin, its vertices following bind 0 with the weight, or with no weights at all.
    private static ArrayMesh PreviewCameraBoxMesh(float size, float? weight)
    {
        var mesh = new ArrayMesh();
        PreviewCameraAddSurface(mesh, size, Vector3.Zero, weight);
        return mesh;
    }

    private static void PreviewCameraAddSurface(ArrayMesh mesh, float size, Vector3 center, float? weight)
    {
        using var box = new BoxMesh { Size = Vector3.One * size };
        using Godot.Collections.Array arrays = box.GetMeshArrays();
        using Variant vertices = arrays[(int)Mesh.ArrayType.Vertex];
        Vector3[] places = [.. vertices.AsVector3Array().Select(place => place + center)];
        using Variant moved = places;
        arrays[(int)Mesh.ArrayType.Vertex] = moved;
        if (weight is { } share)
        {
            int count = places.Length * 4;
            using Variant bones = new int[count];
            using Variant weights = Enumerable.Range(0, count).Select(index => index % 4 == 0 ? share : 0f).ToArray();
            arrays[(int)Mesh.ArrayType.Bones] = bones;
            arrays[(int)Mesh.ArrayType.Weights] = weights;
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    }

    // Adds the preview's camera to a viewport that holds the tree, which it frees, and asks that the camera shows the box and
    // leaves nothing out.
    private async Task<string> PreviewCameraTreeFailure(string name, Node3D root, Aabb shown)
    {
        var size = new Vector2I(64, 64);
        var viewport = new SubViewport { Size = size, OwnWorld3D = true };
        try
        {
            viewport.AddChild(root);
            AddChild(viewport);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            int leftOut = XscnPreviewWorld.AddCamera(viewport, root);
            if (viewport.GetCamera3D() is not { } camera)
            {
                return $"{name}: no camera was added";
            }

            var framing = new PreviewCameraFraming(camera.GlobalTransform, camera.Near, camera.Far, leftOut);
            return Failures(
                PreviewCameraShownFailure(name, framing, size, shown),
                leftOut == 0 ? "" : $"{name}: {leftOut} objects were left out, not 0"
            );
        }
        finally
        {
            viewport.Free();
        }
    }

    // Renders the scene and asks for the preview's own camera, which shows the box and leaves nothing out.
    private async Task<string> PreviewCameraSceneFailure(string name, string text, Aabb shown)
    {
        (string failure, PreviewCameraRender[] renders) = await PreviewCameraRenders(text);
        if (failure.Length > 0)
        {
            return $"{name}: {failure}";
        }

        string added = PreviewCameraAddedFailure(name, renders[0], 0);
        return added.Length > 0 ? added : PreviewCameraShownFailure(name, renders[0].Seen!.Camera!.Framing, new Vector2I(64, 64), shown);
    }

    private static Aabb PreviewCameraBox(Vector3 center, Vector3 size) => new(center - size / 2f, size);

    private static Aabb PreviewCameraMerged(Aabb[] boxes) => boxes.Aggregate((left, right) => left.Merge(right));

    // Frames the boxes, and asks that the view shows the given one, looks from the settled angle and leaves out as many.
    private static string PreviewCameraFitFailure(string name, Aabb[] boxes, Vector2I size, int leftOut, Aabb shown)
    {
        if (XscnPreviewCamera.Frame(boxes, size.X, size.Y) is not { } framing)
        {
            return $"{name}: no view";
        }

        return Failures(
            PreviewCameraShownFailure(name, framing, size, shown),
            framing.LeftOut == leftOut ? "" : $"{name}: {framing.LeftOut} boxes were left out, not {leftOut}",
            PreviewWorldVectorFailure($"{name}: the way to the camera", framing.Transform.Basis.Z, PreviewCameraToward)
        );
    }

    // Projects the corners of the box that must be shown with the camera's own numbers: all are inside the picture, which
    // the box fills.
    private static string PreviewCameraShownFailure(string name, PreviewCameraFraming framing, Vector2I size, Aabb shown)
    {
        float tan = MathF.Tan(Mathf.DegToRad(PreviewCameraFov) / 2f);
        Transform3D inverse = framing.Transform.AffineInverse();
        Vector3[] corners = [.. Enumerable.Range(0, 8).Select(index => inverse * shown.GetEndpoint(index))];
        // Each corner's place in the picture: 0 in the middle and 1 at an edge, on the axis where it lies farther out.
        float[] places =
        [
            .. corners.Select(corner => MathF.Max(MathF.Abs(corner.X) / (tan * size.X / size.Y), MathF.Abs(corner.Y) / tan) / -corner.Z),
        ];
        bool inside = corners.All(corner => -corner.Z > framing.Near && -corner.Z < framing.Far) && places.All(place => place is >= 0f and <= 1f);
        return Failures(
            inside ? "" : $"{name}: a corner is outside the view: corners [{string.Join(", ", corners)}], near {framing.Near}, far {framing.Far}",
            places.Max() >= PreviewCameraFilled ? "" : $"{name}: the outermost corner reaches only {places.Max()} of the way to an edge"
        );
    }

    private static string PreviewCameraScene(string content) => $"<Node3D {PreviewWorldNamespace} Name=\"Root\">\n{content}</Node3D>\n";

    private static string PreviewCameraCube(string name, float x) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"  <MeshInstance3D Name=\"{name}\" Transform=\"Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, {x}, 0, 0)\">\n"
        )
        + "    <MeshInstance3D.Mesh><BoxMesh Size=\"1, 1, 1\" /></MeshInstance3D.Mesh>\n"
        + "  </MeshInstance3D>\n";

    private static string PreviewCameraFarObjects =>
        PreviewCameraCube("A", 0f) + PreviewCameraCube("B", 1f) + PreviewCameraCube("C", 2f) + PreviewCameraCube("Far", 1000f);

    private static PreviewCameraSeen PreviewCameraSeenIn(SubViewport viewport)
    {
        Node[] beside = [.. viewport.GetChildren().Skip(1)];
        PreviewCameraValues? values = viewport.GetCamera3D() is { } camera
            ? new PreviewCameraValues(
                new PreviewCameraFraming(camera.GlobalTransform, camera.Near, camera.Far, 0),
                camera.Fov,
                camera.GetParent() == viewport
            )
            : null;
        return new PreviewCameraSeen(
            values,
            beside.OfType<Camera3D>().Count(),
            beside.OfType<DirectionalLight3D>().Count(),
            beside.OfType<WorldEnvironment>().Count()
        );
    }

    // Renders the texts one after another over one connection, each once the one before it was answered, and pairs each
    // result with what its viewport last held; the failure is empty when every render loaded.
    private async Task<(string Failure, PreviewCameraRender[] Renders)> PreviewCameraRenders(params string[] texts)
    {
        string project = Globalized("res://");
        List<ulong> order = [];
        Dictionary<ulong, PreviewCameraSeen> seen = [];
        Dictionary<string, JsonElement> replies = [];
        string failure = await WithPreviewServer(
            async (server, driver) =>
            {
                driver.Inspect = viewport =>
                {
                    ulong id = viewport.GetInstanceId();
                    if (!seen.ContainsKey(id))
                    {
                        order.Add(id);
                    }

                    seen[id] = PreviewCameraSeenIn(viewport);
                    return "";
                };
                using PreviewClient client = await OpenPreviewClientAsync(server, project).ConfigureAwait(false);
                for (int index = 0; index < texts.Length; index++)
                {
                    await client.SendAsync(PreviewRenderJson(index + 1, PreviewPath, texts[index], 64, 64)).ConfigureAwait(false);
                    await client.ReceiveThroughAsync([index + 1], replies).ConfigureAwait(false);
                }

                return Failures([.. texts.Select((_, index) => PreviewLoadedFailure(replies, index + 1, $"render {index + 1}"))]);
            }
        );
        if (failure.Length == 0 && order.Count != texts.Length)
        {
            failure = $"{order.Count} viewports were seen, not {texts.Length}";
        }

        PreviewCameraRender[] renders =
            failure.Length > 0
                ? []
                : [.. order.Select((id, index) => new PreviewCameraRender(seen[id], PreviewReply(replies, index + 1)?.GetProperty("result")))];
        return (failure, renders);
    }

    // The preview's own camera is the current one, at the settled angle and field of view, and the reply says how many objects
    // it left out, with no field for none.
    private static string PreviewCameraAddedFailure(string name, PreviewCameraRender render, int leftOut)
    {
        if (render.Seen?.Camera is not { } camera)
        {
            return $"{name}: the preview's viewport has no camera";
        }

        return Failures(
            camera.Beside ? "" : $"{name}: the camera is not a child of the viewport",
            PreviewWorldFloatFailure($"{name}: the field of view", camera.Fov, PreviewCameraFov),
            PreviewWorldVectorFailure($"{name}: the way to the camera", camera.Framing.Transform.Basis.Z, PreviewCameraToward),
            PreviewCameraOutsideFailure(name, render, leftOut)
        );
    }

    private static string PreviewCameraNotAddedFailure(string name, PreviewCameraRender render, bool ownCamera) =>
        Failures(
            render.Seen is { CamerasBeside: 0 } ? "" : $"{name}: the preview added a camera",
            render.Seen?.Camera is null == !ownCamera ? "" : $"{name}: the viewport has {(ownCamera ? "no" : "a")} current camera",
            PreviewCameraOutsideFailure(name, render, 0)
        );

    private static string PreviewCameraOutsideFailure(string name, PreviewCameraRender render, int leftOut)
    {
        string expected = leftOut == 0 ? "absent" : leftOut.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string actual = render.Result is { } result && result.TryGetProperty("outsideView", out JsonElement count) ? count.GetRawText() : "absent";
        return actual == expected ? "" : $"{name}: outsideView is {actual}, not {expected}";
    }
}
