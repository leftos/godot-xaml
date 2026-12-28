using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotXaml.Addon;

/// <summary>
/// The box each object of a preview counts by when the preview's own camera is fitted: where the object is drawn, in global
/// space. Main thread only: it calls Godot.
/// </summary>
internal static class XscnPreviewBoxes
{
    // GPUParticles3D::GPUParticles3D sets this visibility box.
    private static readonly Aabb DefaultParticleBox = new(new Vector3(-4f, -4f, -4f), new Vector3(8f, 8f, 8f));

    // RenderingServer::_surface_set_data marks a bone that no vertex follows with this size.
    private static readonly Vector3 UnusedBoneSize = new(-1f, -1f, -1f);

    /// <summary>
    /// The boxes of the visible objects that the viewport of <paramref name="root"/> draws in 3D. Particles spread wide and
    /// thin around what they decorate, so theirs are given only when there is nothing else.
    /// </summary>
    /// <param name="root">The preview's root, inside the tree.</param>
    /// <returns>The global boxes, each one that <see cref="XscnPreviewCamera.Counts"/>.</returns>
    internal static List<Aabb> Of(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var walk = new Walk();
        walk.Collect(root);
        return walk.Solid.Count > 0 ? walk.Solid : walk.Particles;
    }

    private static Aabb? BoxOf(GpuParticles3D particles)
    {
        bool draws = particles.Emitting && Enumerable.Range(0, particles.DrawPasses).Any(pass => particles.GetDrawPassMesh(pass) is not null);
        return draws ? particles.GlobalTransform * particles.VisibilityAabb : null;
    }

    private static Aabb? BoxOf(CpuParticles3D particles)
    {
        if (!particles.Emitting || particles.Mesh is null)
        {
            return null;
        }

        Aabb box = particles.VisibilityAabb;
        return particles.GlobalTransform * (box.Size == Vector3.Zero ? ReachOf(particles) : box);
    }

    // A CPUParticles3D whose visibility box is not set has an empty one. Where its particles start, grown by how far the
    // fastest flies, stands in for it, and is never less than the default of a GPUParticles3D. Gravity is left out: over a
    // long lifetime it alone would reach far below what the scene shows.
    private static Aabb ReachOf(CpuParticles3D particles) => EmissionBoxOf(particles).Grow(FlightOf(particles)).Merge(DefaultParticleBox);

    // CPUParticles3D::_particles_process takes the damping from the speed each second, so a particle stops after its speed
    // squared over twice the damping when it lives that long. A curve can take the damping down to nothing.
    private static float FlightOf(CpuParticles3D particles)
    {
        float speed = particles.InitialVelocityMax;
        float flight = speed * (float)particles.Lifetime;
        return particles.DampingMin > 0f && particles.DampingCurve is null ? Mathf.Min(flight, speed * speed / (2f * particles.DampingMin)) : flight;
    }

    // The shapes CPUParticles3D::_particles_process starts particles in, in the node's own space.
    private static Aabb EmissionBoxOf(CpuParticles3D particles) =>
        particles.EmissionShape switch
        {
            CpuParticles3D.EmissionShapeEnum.Sphere or CpuParticles3D.EmissionShapeEnum.SphereSurface => Around(
                Vector3.One * particles.EmissionSphereRadius
            ),
            CpuParticles3D.EmissionShapeEnum.Box => Around(particles.EmissionBoxExtents),
            CpuParticles3D.EmissionShapeEnum.Points or CpuParticles3D.EmissionShapeEnum.DirectedPoints => BoxOf(particles.EmissionPoints),
            CpuParticles3D.EmissionShapeEnum.Ring => Around(
                Vector3.One * new Vector2(particles.EmissionRingRadius, particles.EmissionRingHeight / 2f).Length()
            ),
            _ => default,
        };

    private static Aabb Around(Vector3 extents) => new(-extents, extents * 2f);

    private static Aabb BoxOf(Vector3[] points) =>
        points.Length == 0 ? default : points.Aggregate(new Aabb(points[0], Vector3.Zero), (box, point) => box.Expand(point));

    // What each bind of the skin does to the vertices that follow it. Skeleton3D::_notification sends the poses its modifiers
    // changed to the renderer and then restores the others, so what is drawn is read from the renderer. The dummy renderer
    // keeps none, and a skeleton not yet sent has none there: the product Godot would send stands in.
    private static Transform3D[] DrawnPoses(SkinReference reference, Skeleton3D skeleton, Skin skin)
    {
        Rid sent = reference.GetSkeleton();
        bool dummy = RenderingServer.GetCurrentRenderingMethod() == XscnPreviewWorld.DummyRenderer;
        int sentCount = dummy ? 0 : RenderingServer.SkeletonGetBoneCount(sent);
        return
        [
            .. Enumerable
                .Range(0, skin.GetBindCount())
                .Select(bind =>
                    bind < sentCount
                        ? RenderingServer.SkeletonBoneGetTransform(sent, bind)
                        : skeleton.GetBoneGlobalPose(BoneOf(skeleton, skin, bind)) * skin.GetBindPose(bind)
                ),
        ];
    }

    // Skeleton3D::_notification: a bind names its bone, or else gives its index; one that finds no bone follows the first.
    private static int BoneOf(Skeleton3D skeleton, Skin skin, int bind)
    {
        using StringName name = skin.GetBindName(bind);
        if (!name.IsEmpty)
        {
            return Math.Max(0, skeleton.FindBone(name.ToString()));
        }

        int bone = skin.GetBindBone(bind);
        return bone >= 0 && bone < skeleton.GetBoneCount() ? bone : 0;
    }

    // GridMap is no VisualInstance3D, so it has no box of its own: the global boxes of its cells' meshes merged, or null for
    // none. GridMap::get_meshes lists each cell's transform and then its mesh. The mesh's C# wrapper is the one every C#
    // caller shares, so it is left alone; the array and its values are this method's.
    private static Aabb? BoxOf(GridMap gridMap)
    {
        Transform3D global = gridMap.GlobalTransform;
        Aabb? merged = null;
        using Godot.Collections.Array meshes = gridMap.GetMeshes();
        for (int index = 0; index + 1 < meshes.Count; index += 2)
        {
            using Variant cell = meshes[index];
            using Variant mesh = meshes[index + 1];
            Aabb box = global * cell.AsTransform3D() * mesh.As<Mesh>().GetAabb();
            if (XscnPreviewCamera.Counts(box))
            {
                merged = merged?.Merge(box) ?? box;
            }
        }

        return merged;
    }

    // One surface of a mesh: its own box, and by each bind's index the box of the vertices that follow it, none for a surface
    // with no weights.
    private sealed record SurfaceBoxes(Aabb Own, Aabb[] Bones)
    {
        internal bool FollowsBones => Bones.Any(IsUsed);

        internal static bool IsUsed(Aabb bone) => bone.Size != UnusedBoneSize;
    }

    // One walk of a preview's tree. The renderer gives a surface's boxes only together with all of its data, read back from
    // the graphics card, so each mesh is read once however many nodes draw it.
    private sealed class Walk
    {
        private readonly Dictionary<ulong, SurfaceBoxes[]> surfacesByMesh = [];

        internal List<Aabb> Solid { get; } = [];

        internal List<Aabb> Particles { get; } = [];

        // Internal children are included. A Viewport's descendants belong to that viewport (Node::_propagate_enter_tree), so a
        // Window or a nested SubViewport ends the walk.
        internal void Collect(Node node)
        {
            if (node is Viewport)
            {
                return;
            }

            if (node is Node3D spatial)
            {
                AddBox(spatial);
            }

            int count = node.GetChildCount(includeInternal: true);
            for (int index = 0; index < count; index++)
            {
                Collect(node.GetChild(index, includeInternal: true));
            }
        }

        private void AddBox(Node3D node)
        {
            if (node.IsVisibleInTree() && NodeBoxOf(node) is { } box && XscnPreviewCamera.Counts(box))
            {
                (node is GpuParticles3D or CpuParticles3D ? Particles : Solid).Add(box);
            }
        }

        // GPUParticles3D::get_aabb and CPUParticles3D::get_aabb are empty, so particles count by their visibility box. An
        // operand of a CSG tree draws nothing by itself: the box of the tree's root covers the combined result.
        private Aabb? NodeBoxOf(Node3D node) =>
            node switch
            {
                GpuParticles3D particles => BoxOf(particles),
                CpuParticles3D particles => BoxOf(particles),
                CsgShape3D shape when !shape.IsRootShape() => null,
                MeshInstance3D mesh => MeshBoxOf(mesh),
                GeometryInstance3D geometry => geometry.GlobalTransform * geometry.GetAabb(),
                GridMap gridMap => BoxOf(gridMap),
                _ => null,
            };

        // MeshStorage::mesh_get_aabb: a mesh's custom box comes before what its bones draw; ArrayMesh::get_aabb leaves it out.
        // The mesh's C# wrapper is the one every C# caller shares, so it is left alone.
        private Aabb? MeshBoxOf(MeshInstance3D node)
        {
            if (node.Mesh is not { } mesh)
            {
                return null;
            }

            return mesh is ArrayMesh array && array.CustomAabb.Size != Vector3.Zero
                ? node.GlobalTransform * array.CustomAabb
                : SkinnedBoxOf(node, mesh) ?? node.GlobalTransform * node.GetAabb();
        }

        // The bones draw a skinned mesh, at a place and size its own box does not tell. Null when no bone draws any of it.
        // MeshInstance3D::_resolve_skeleton_path: the skin reference holds the skin that is drawn with, made from the bones'
        // rests when none is set. The reference is disposed here, since its last release erases it from the skeleton and must
        // not come from a finalizer's thread; the skin's wrapper may be shared.
        private Aabb? SkinnedBoxOf(MeshInstance3D node, Mesh mesh)
        {
            using SkinReference? reference = node.GetSkinReference();
            using NodePath path = node.Skeleton;
            if (reference?.GetSkin() is not { } skin || node.GetNodeOrNull(path) is not Skeleton3D skeleton || skeleton.GetBoneCount() == 0)
            {
                return null;
            }

            // The poses are applied with the mesh's transform, not the skeleton's.
            Transform3D[] binds = [.. DrawnPoses(reference, skeleton, skin).Select(pose => node.GlobalTransform * pose)];
            ILookup<bool, SurfaceBoxes> surfaces = SurfacesOf(mesh).ToLookup(surface => surface.FollowsBones);
            Aabb[] followed =
            [
                .. surfaces[true]
                    .SelectMany(surface => surface.Bones.Zip(binds))
                    .Where(pair => SurfaceBoxes.IsUsed(pair.First))
                    .Select(pair => pair.Second * pair.First),
            ];
            return followed.Length == 0
                ? null
                : surfaces[false]
                    .Select(surface => node.GlobalTransform * surface.Own)
                    .Concat(followed)
                    .Aggregate((left, right) => left.Merge(right));
        }

        private SurfaceBoxes[] SurfacesOf(Mesh mesh)
        {
            Rid rid = mesh.GetRid();
            if (!surfacesByMesh.TryGetValue(rid.Id, out SurfaceBoxes[]? surfaces))
            {
                surfaces = [.. Enumerable.Range(0, mesh.GetSurfaceCount()).Select(index => ReadSurface(rid, index))];
                surfacesByMesh.Add(rid.Id, surfaces);
            }

            return surfaces;
        }

        // The keys RenderingServer::_mesh_get_surface writes.
        private static SurfaceBoxes ReadSurface(Rid mesh, int index)
        {
            using Godot.Collections.Dictionary surface = RenderingServer.MeshGetSurface(mesh, index);
            using Variant formatKey = "format";
            using Variant ownKey = "aabb";
            using Variant bonesKey = "bone_aabbs";
            using Variant format = surface[formatKey];
            using Variant own = surface[ownKey];
            bool weighted = (format.AsInt64() & (long)RenderingServer.ArrayFormat.FormatBones) != 0 && surface.ContainsKey(bonesKey);
            if (!weighted)
            {
                return new SurfaceBoxes(own.AsAabb(), []);
            }

            using Variant value = surface[bonesKey];
            using Godot.Collections.Array items = value.AsGodotArray();
            var bones = new Aabb[items.Count];
            for (int bone = 0; bone < bones.Length; bone++)
            {
                using Variant item = items[bone];
                bones[bone] = item.AsAabb();
            }

            return new SurfaceBoxes(own.AsAabb(), bones);
        }
    }
}
