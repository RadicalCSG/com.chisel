using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// The lines of a decal's bounds: solid outside the geometry, dotted inside it, so where they meet it shows. Each
    /// line is cut where it goes through a surface, whatever the camera sees of it. The cut lines are kept until the
    /// decal or a model changes.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalBoundsLines
    {
        const float kDotSize = 3.0f;
        // a point this near a surface is on it, not inside: how exactly a ray as long as kReach finds a surface
        const float kOnSurface = 2e-3f;
        const float kReach     = 10000.0f;
        // along no grid's axes, so it seldom runs along a surface or through an edge
        static readonly Vector3 kAnyDirection = new Vector3(0.2673f, 0.8018f, 0.5345f).normalized;
        // with more decals selected their lines aren't cut: each line takes a ray or two
        const int kMostDecals  = 32;
        const int kCircleSteps = 48;

        // and of one decal no more lines than this: a trim along many edges has many
        const int kMostLines   = 128;

        // in world space, two points a line
        sealed class Lines
        {
            public Vector3[] uncut, outside, inside;
        }

        static readonly Dictionary<EntityId, Lines> s_Lines = new();
        static readonly List<Vector3> s_Segments = new();
        static readonly List<Vector3> s_Outside  = new();
        static readonly List<Vector3> s_Inside   = new();
        static readonly Vector3[]     s_Corners  = new Vector3[8];
        static readonly List<ChiselIntersection> s_Found = new();

        struct Crossing
        {
            public float along;
            public bool  leaving;
        }
        static readonly List<Crossing> s_Crossings = new();
        static readonly System.Comparison<Crossing> s_ByDistance = (a, b) => a.along.CompareTo(b.along);

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            ChiselModelManager.Instance.PostUpdateModels -= Forget;
            ChiselModelManager.Instance.PostUpdateModels += Forget;
            ChiselNodeHierarchyManager.TransformationChanged -= Forget;
            ChiselNodeHierarchyManager.TransformationChanged += Forget;
            Selection.selectionChanged -= Forget;
            Selection.selectionChanged += Forget;
        }

        static void Forget()
        {
            s_Lines.Clear();
            s_DrawnByGizmo.Clear();
        }

        // the decals whose gizmo drew their lines since their editor last looked
        static readonly HashSet<EntityId> s_DrawnByGizmo = new();

        /// <summary>Draws a box decal's lines as its gizmo, which is drawn for every selected decal</summary>
        internal static void DrawGizmo(ChiselDecalComponent decal, Color color)
        {
            Draw(decal, color);
            s_DrawnByGizmo.Add(decal.GetEntityId());
        }

        /// <summary>Draws a box decal's lines from its editor when its gizmo didn't: Unity leaves it out when gizmos of
        /// decals are turned off, and at times after scripts were loaded</summary>
        internal static void DrawWithoutGizmo(ChiselDecalComponent decal, Color color)
        {
            if (Event.current.type == EventType.Repaint && !s_DrawnByGizmo.Remove(decal.GetEntityId()))
                Draw(decal, color);
        }

        internal static void Draw(ChiselDecalComponent decal, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            GetSegments(decal, s_Segments);
            Draw(decal, s_Segments, color);
        }

        /// <summary>Draws lines of a decal, two points each in world space, cut where they meet the geometry</summary>
        internal static void Draw(ChiselDecalComponent decal, List<Vector3> segments, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var lines = LinesOf(decal, segments);
            using (new Handles.DrawingScope(color, Matrix4x4.identity))
            {
                Handles.DrawLines(lines.outside);
                Handles.DrawDottedLines(lines.inside, kDotSize);
            }
        }

        static bool AreSame(Vector3[] lines, List<Vector3> segments)
        {
            if (lines.Length != segments.Count)
                return false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] != segments[i])
                    return false;
            }
            return true;
        }

        static Lines LinesOf(ChiselDecalComponent decal, List<Vector3> segments)
        {
            if (s_Lines.TryGetValue(decal.GetEntityId(), out var lines) && AreSame(lines.uncut, segments))
                return lines;

            // Casting against a model that still has the meshes it was saved with would build it, which drawing a
            // gizmo may not do
            var cut = Selection.count <= kMostDecals && segments.Count <= kMostLines * 2 && !CompactHierarchyManager.HasSkippedTreeUpdates;
            s_Outside.Clear();
            s_Inside.Clear();
            for (int i = 0; i < segments.Count; i += 2)
            {
                if (cut)
                    Cut(segments[i], segments[i + 1], s_Outside, s_Inside);
                else
                    Add(s_Outside, segments[i], segments[i + 1]);
            }
            lines = new Lines { uncut = segments.ToArray(), outside = s_Outside.ToArray(), inside = s_Inside.ToArray() };
            s_Lines[decal.GetEntityId()] = lines;
            return lines;
        }

        static void Add(List<Vector3> segments, Vector3 from, Vector3 to)
        {
            segments.Add(from);
            segments.Add(to);
        }

        /// <summary>The lines of a box decal, uncut, in world space: its volume, which way its image goes and which way is
        /// up in it; for an omni decal the box its size is dragged by, and how far it reaches</summary>
        internal static void GetSegments(ChiselDecalComponent decal, List<Vector3> segments)
        {
            segments.Clear();
            var settings = decal.Settings;
            var center   = (Vector3)settings.center;
            var size     = (Vector3)math.abs((float3)settings.size);
            var toWorld  = decal.transform.localToWorldMatrix;
            if (settings.projection == ChiselDecalProjection.Omni)
            {
                AddBox(segments, center, size);
                if (settings.reach == ChiselDecalReach.Cube)
                    AddBox(segments, center, Vector3.one * size.z);
                else
                {
                    AddCircle(segments, center, Vector3.right, Vector3.up, size.z * 0.5f);
                    AddCircle(segments, center, Vector3.up, Vector3.forward, size.z * 0.5f);
                    AddCircle(segments, center, Vector3.forward, Vector3.right, size.z * 0.5f);
                }
            } else
            {
                toWorld *= (Matrix4x4)ChiselDecalSettings.SkewMatrix(settings.skew);
                decal.GetCorners(s_Corners);
                AddCorners(segments);
                Add(segments, center, center + new Vector3(0, 0, size.z * 0.5f));
                Add(segments, center, center + new Vector3(0, size.y * 0.25f, 0));
            }
            for (int i = 0; i < segments.Count; i++)
                segments[i] = toWorld.MultiplyPoint3x4(segments[i]);
        }

        static void AddBox(List<Vector3> segments, Vector3 center, Vector3 size)
        {
            for (int i = 0; i < 8; i++)
            {
                var corner = i & 3;
                var sides  = new Vector3(corner == 1 || corner == 2 ? 1 : -1, corner >= 2 ? 1 : -1, i < 4 ? -1 : 1);
                s_Corners[i] = center + Vector3.Scale(size * 0.5f, sides);
            }
            AddCorners(segments);
        }

        static void AddCorners(List<Vector3> segments)
        {
            for (int i = 0; i < 4; i++)
            {
                var next = (i + 1) % 4;
                Add(segments, s_Corners[i],     s_Corners[next]);
                Add(segments, s_Corners[4 + i], s_Corners[4 + next]);
                Add(segments, s_Corners[i],     s_Corners[4 + i]);
            }
        }

        static void AddCircle(List<Vector3> segments, Vector3 center, Vector3 x, Vector3 y, float radius)
        {
            var from = center + x * radius;
            for (int i = 1; i <= kCircleSteps; i++)
            {
                var angle = i * 2 * Mathf.PI / kCircleSteps;
                var to    = center + (x * Mathf.Cos(angle) + y * Mathf.Sin(angle)) * radius;
                Add(segments, from, to);
                from = to;
            }
        }

        /// <summary>Cuts a line (in world space) where it goes through the surfaces of the models, and adds its parts, two
        /// points each, to those outside and those inside the geometry. A line along a surface is outside.</summary>
        internal static void Cut(Vector3 from, Vector3 to, List<Vector3> outside, List<Vector3> inside)
        {
            var line   = to - from;
            var length = line.magnitude;
            if (length < 1e-6f)
                return;
            FindCrossings(from, line / length, length);
            var isInside = s_Crossings.Count > 0 ? s_Crossings[0].leaving : IsInside((from + to) * 0.5f);
            var at       = from;
            var along    = 0.0f;
            foreach (var crossing in s_Crossings)
            {
                // surfaces crossed at an edge they share are crossed at one place
                if (crossing.along > along)
                {
                    var next = from + line * (crossing.along / length);
                    Add(isInside ? inside : outside, at, next);
                    at    = next;
                    along = crossing.along;
                }
                isInside = !crossing.leaving;
            }
            if (along < length)
                Add(isInside ? inside : outside, at, to);
        }

        /// <summary>Whether a point (in world space) is inside the geometry: what a ray from it meets first is the back of
        /// a surface. A point on a surface isn't.</summary>
        internal static bool IsInside(Vector3 point)
        {
            FindCrossings(point, kAnyDirection, kReach);
            var isInside = s_Crossings.Count > 0 && s_Crossings[0].along > kOnSurface && s_Crossings[0].leaving;
            s_Crossings.Clear();
            return isInside;
        }

        // Where a line goes through surfaces, nearest first: those that are rendered or collided with
        static void FindCrossings(Vector3 from, Vector3 direction, float length)
        {
            s_Crossings.Clear();
            s_Found.Clear();
            if (!ChiselSceneQuery.FindFirstWorldIntersection(s_Found, from, from + direction * length, visibleLayerFlags: SurfaceDestinationFlags.None,
                                                             ignoreBackfaced: false, ignoreDiscarded: true))
                return;
            foreach (var found in s_Found)
            {
                s_Crossings.Add(new Crossing
                {
                    along   = Mathf.Clamp(Vector3.Dot(found.worldPlaneIntersection - from, direction), 0, length),
                    leaving = Vector3.Dot(found.worldPlane.normal, direction) > 0
                });
            }
            s_Found.Clear();
            s_Crossings.Sort(s_ByDistance);
        }
    }
}
