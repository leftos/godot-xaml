using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotXaml.Addon;

/// <summary>What the preview's own camera is set to, and how many of the boxes it was fitted to fall outside its main group.</summary>
/// <param name="Transform">The camera's global transform.</param>
/// <param name="Near">The near plane's distance.</param>
/// <param name="Far">The far plane's distance.</param>
/// <param name="LeftOut">The number of boxes left out of the main group.</param>
internal readonly record struct PreviewCameraFraming(Transform3D Transform, float Near, float Far, int LeftOut);

/// <summary>
/// The view of the camera a preview adds to a 3D scene that has none: a fixed angle and field of view, from the distance at
/// which the scene's main group of objects fills the picture. It works on boxes alone and touches no node.
/// </summary>
internal static class XscnPreviewCamera
{
    /// <summary>The vertical field of view in degrees, as Camera3D takes it under its keep-height default.</summary>
    internal const float FieldOfView = 50f;

    private const float PitchDegrees = 22.5f;

    private const float YawDegrees = 22.5f;

    // The distance over the smallest one that shows the whole box.
    private const float Margin = 1.1f;

    private const float MinExtent = 0.1f;

    private const float MinNear = 0.01f;

    // A box counts as distant when it lies farther from the median centre than both of these.
    private const float MinReach = 10f;

    private const float ReachPerMedian = 10f;

    // A box is a backdrop, as a terrain or a sky dome is, only when its longest side is over both of these: in metres, and as
    // a multiple of the longest side of what stands before it.
    private const float MinBackdropSize = 500f;

    private const float BackdropRatio = 20f;

    private const int CornerCount = 8;

    /// <summary>Whether a box takes part in the framing: it is finite and has some size.</summary>
    /// <param name="box">A box in global space.</param>
    /// <returns>True when the box counts.</returns>
    internal static bool Counts(Aabb box) => box.IsFinite() && box.Size != Vector3.Zero;

    /// <summary>
    /// Fits the camera to the main group of the boxes: those whose nearest point is no farther from the median of all centres
    /// than ten metres or ten times the centres' median distance, whichever is more. A backdrop, a box far larger than the
    /// main group and around or under it at any distance, is not fitted to, but the far plane lies beyond it.
    /// </summary>
    /// <param name="boxes">The boxes of the scene's objects in global space, each one that <see cref="Counts"/>.</param>
    /// <param name="width">The picture's width in pixels.</param>
    /// <param name="height">The picture's height in pixels.</param>
    /// <returns>The camera's values, or null with no box, or when the scene is too large for finite ones.</returns>
    internal static PreviewCameraFraming? Frame(IReadOnlyList<Aabb> boxes, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        ILookup<bool, Aabb> byGroup = InMainGroup(boxes);
        List<Aabb> group = [.. byGroup[true]];
        List<Aabb> distant = [.. byGroup[false]];
        if (group.Count == 0)
        {
            return null;
        }

        (Aabb fit, List<Aabb> backdrops) = SplitBackdrops(group);
        // A terrain far below the group is as much a backdrop as one it stands on.
        backdrops.AddRange(distant.Where(box => IsBackdrop(box, fit)));
        int leftOut = distant.Count(box => !IsBackdrop(box, fit));
        Vector3 center = fit.GetCenter();
        Vector3 half = fit.Size.Max(MinExtent) / 2f;
        Vector3 toward = TowardCamera();
        var basis = Basis.LookingAt(-toward, Vector3.Up);
        float tanVertical = Mathf.Tan(Mathf.DegToRad(FieldOfView) / 2f);
        float tanHorizontal = tanVertical * width / height;

        // A corner is inside the view from the distance at which its depth reaches what its offset across the view needs.
        float distance = 0f;
        float nearest = float.MinValue;
        float farthest = float.MaxValue;
        for (int index = 0; index < CornerCount; index++)
        {
            Vector3 corner = Corner(half, index);
            float forward = corner.Dot(toward);
            float across = Mathf.Max(Mathf.Abs(corner.Dot(basis.X)) / tanHorizontal, Mathf.Abs(corner.Dot(basis.Y)) / tanVertical);
            distance = Mathf.Max(distance, forward + across);
            nearest = Mathf.Max(nearest, forward);
            farthest = Mathf.Min(farthest, forward);
        }

        distance *= Margin;
        var transform = new Transform3D(basis, center + toward * distance);
        float near = Mathf.Max(MinNear, (distance - nearest) / 2f);
        float far = backdrops.Select(box => DepthOf(box, transform.Origin, toward)).Append(distance - farthest).Max() * 2f;
        return transform.IsFinite() && float.IsFinite(far) ? new PreviewCameraFraming(transform, near, far, leftOut) : null;
    }

    // What the camera is fitted to, and the backdrops, which are not part of it: from the smallest box to the largest, so each
    // is measured against everything smaller than it.
    private static (Aabb Fit, List<Aabb> Backdrops) SplitBackdrops(List<Aabb> group)
    {
        Aabb[] sorted = [.. group.OrderBy(box => box.GetLongestAxisSize())];
        Aabb fit = sorted[0];
        var backdrops = new List<Aabb>();
        foreach (Aabb box in sorted.Skip(1))
        {
            if (IsBackdrop(box, fit))
            {
                backdrops.Add(box);
            }
            else
            {
                fit = fit.Merge(box);
            }
        }

        return (fit, backdrops);
    }

    // The heights are not compared: a terrain lies below what stands on it.
    private static bool IsBackdrop(Aabb box, Aabb fit)
    {
        float longest = box.GetLongestAxisSize();
        Vector3 center = fit.GetCenter();
        return longest > MinBackdropSize
            && longest > BackdropRatio * fit.GetLongestAxisSize()
            && center.X >= box.Position.X
            && center.X <= box.End.X
            && center.Z >= box.Position.Z
            && center.Z <= box.End.Z;
    }

    // How far along the view the box's farthest corner lies from the camera.
    private static float DepthOf(Aabb box, Vector3 camera, Vector3 toward) =>
        Enumerable.Range(0, CornerCount).Max(index => (camera - box.GetEndpoint(index)).Dot(toward));

    // From what the camera looks at towards the camera: above it, and turned from +Z towards +X.
    private static Vector3 TowardCamera()
    {
        float pitch = Mathf.DegToRad(PitchDegrees);
        float yaw = Mathf.DegToRad(YawDegrees);
        return new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
    }

    private static Vector3 Corner(Vector3 half, int index) =>
        new((index & 1) == 0 ? -half.X : half.X, (index & 2) == 0 ? -half.Y : half.Y, (index & 4) == 0 ? -half.Z : half.Z);

    // At least half of the centres lie within the median distance, and no box is farther than its centre, so the group holds a
    // box whenever there is one.
    private static ILookup<bool, Aabb> InMainGroup(IReadOnlyList<Aabb> boxes)
    {
        if (boxes.Count == 0)
        {
            return boxes.ToLookup(_ => true);
        }

        var middle = new Vector3(
            Median(boxes.Select(box => box.GetCenter().X)),
            Median(boxes.Select(box => box.GetCenter().Y)),
            Median(boxes.Select(box => box.GetCenter().Z))
        );
        float reach = Mathf.Max(MinReach, ReachPerMedian * Median(boxes.Select(box => box.GetCenter().DistanceTo(middle))));
        return boxes.ToLookup(box => DistanceTo(box, middle) <= reach);
    }

    // To the nearest point of the box, 0 inside it, so a wide ground under the main group is part of it.
    private static float DistanceTo(Aabb box, Vector3 point) => point.DistanceTo(point.Clamp(box.Position, box.End));

    // The middle value, or the mean of the two middle ones of an even count; there is at least one value.
    private static float Median(IEnumerable<float> values)
    {
        float[] sorted = [.. values.Order()];
        int half = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[half] : (sorted[half - 1] + sorted[half]) / 2f;
    }
}
