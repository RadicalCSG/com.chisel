using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// A trim decal in the scene view: the outline of its image where it lies on the surfaces, folded over its edge, and
    /// thinner, how far it reaches above and below them: one shape round both its halves, dotted inside the geometry. The
    /// lines along the edge are dragged to change its height, both sides alike; with one image (Single) the lines at its
    /// ends are dragged to change its length, the other end staying where it is. Shift held while dragging keeps the
    /// image's proportions.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselTrimHandles
    {
        const string kUndoName    = "Resize Trim Decal";
        const float  kLineWidth   = 2.0f;
        const float  kHotWidth    = 4.0f;
        const float  kEdgeWidth   = 4.0f;
        const float  kMinimumSize = 0.01f;
        // two pieces whose ends are this near each other go on into one another
        const float  kSamePoint   = 1e-3f;
        static readonly int kResizeHash = "ChiselTrimResize".GetHashCode();

        internal enum LineKind
        {
            /// <summary>where the image folds: on the edge itself</summary>
            Fold,
            /// <summary>along the edge, where the image ends on a surface</summary>
            Border,
            /// <summary>across the edge, where the image begins or ends along it</summary>
            End
        }

        /// <summary>A line of the outline, in the model's space</summary>
        internal struct Line
        {
            public LineKind kind;
            public Vector3  from, to;
            // the size a line gives is measured from a point that stays where it is, along a direction: a border's from
            // the edge, into its surface; an end's from the other end, along the edge
            public Vector3  origin, direction;

            public readonly Vector3 Middle => (from + to) * 0.5f;
        }

        static readonly List<ChiselTrimDecals.Half> s_Halves = new();
        static readonly List<Line> s_Lines = new();

        // the line held, as it was when it was taken hold of, and its place among the lines
        static Line s_Dragged;
        static int  s_DraggedIndex = -1;
        // and the trim's size then
        static Vector3 s_StartSize;
        static readonly Vector3[] s_DragPoint = new Vector3[1];

        struct Corners
        {
            public Vector3 nearFrom, nearTo, farFrom, farTo;
            public bool    pointed;
        }

        // A half on its surface: along the edge, and as far from it as it reaches; where its slanted ends meet before
        // that, it ends in a point
        static Corners CornersOf(in ChiselTrimDecals.Half half)
        {
            var settings = half.decal.settings;
            var toModel  = (Matrix4x4)half.decal.decalToTree;
            var length   = settings.size.x;
            var height   = settings.size.y;
            var slant    = settings.endSlant;
            var pointed  = (slant.x - slant.y) * height > length;
            if (pointed)
                height = length / (slant.x - slant.y);
            return new Corners
            {
                nearFrom = toModel.MultiplyPoint3x4(new Vector3(-length * 0.5f, 0, 0)),
                nearTo   = toModel.MultiplyPoint3x4(new Vector3( length * 0.5f, 0, 0)),
                farFrom  = toModel.MultiplyPoint3x4(new Vector3(-length * 0.5f + slant.x * height, height, 0)),
                farTo    = toModel.MultiplyPoint3x4(new Vector3( length * 0.5f + slant.y * height, height, 0)),
                pointed  = pointed
            };
        }

        static bool Same(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < kSamePoint * kSamePoint;

        // Whether an end of a piece's half is where a half of the piece before or after it begins or ends
        static bool GoesOn(List<ChiselTrimDecals.Half> halves, int piece, bool atEnd, in Corners half)
        {
            var count = halves.Count / 2;
            if (count < 2)
                return false;
            var other = (piece + (atEnd ? 1 : count - 1)) % count;
            for (int h = 0; h < 2; h++)
            {
                var next = CornersOf(halves[other * 2 + h]);
                if (atEnd ? Same(half.nearTo, next.nearFrom) && Same(half.farTo, next.farFrom)
                          : Same(half.nearFrom, next.nearTo) && Same(half.farFrom, next.farTo))
                    return true;
            }
            return false;
        }

        /// <summary>The outline of the image a trim's halves make (see <see cref="ChiselTrimDecals.TryDescribe"/>), in the
        /// space of their model: one outline round pieces that go on into each other</summary>
        internal static void GetOutline(List<ChiselTrimDecals.Half> halves, List<Line> lines)
        {
            lines.Clear();
            for (int i = 0; i < halves.Count; i++)
            {
                var corners = CornersOf(halves[i]);
                var toModel = (Matrix4x4)halves[i].decal.decalToTree;
                var along   = (Vector3)toModel.GetColumn(0);
                var across  = (Vector3)toModel.GetColumn(1);
                // both halves of a piece have the same edge
                if ((i & 1) == 0)
                    lines.Add(new Line { kind = LineKind.Fold, from = corners.nearFrom, to = corners.nearTo });
                if (!corners.pointed)
                    lines.Add(new Line { kind = LineKind.Border, from = corners.farFrom, to = corners.farTo, origin = (corners.nearFrom + corners.nearTo) * 0.5f, direction = across });
                if (!GoesOn(halves, i / 2, atEnd: false, corners))
                    lines.Add(new Line { kind = LineKind.End, from = corners.nearFrom, to = corners.farFrom, origin = corners.nearTo, direction = -along });
                if (!GoesOn(halves, i / 2, atEnd: true, corners))
                    lines.Add(new Line { kind = LineKind.End, from = corners.nearTo, to = corners.farTo, origin = corners.nearFrom, direction = along });
            }
        }

        static readonly List<Vector3> s_Section = new();
        static readonly List<Vector3> s_Bounds  = new();

        // two edges turning back on each other more than this meet in a point too far away: their ends are square
        const float kSharpestCorner = 0.2f;

        /// <summary>The bounds a trim's two halves draw in, seen along its edge: one closed shape, its corners from a point
        /// on the edge. Each half goes as far as its height into its surface and reaches as far above as below it; the
        /// bounds above the two surfaces go on until they meet, and so do those below.</summary>
        /// <param name="normalA">out of the first surface</param>
        /// <param name="acrossA">into the first surface, away from the edge</param>
        internal static void GetSection(Vector3 normalA, Vector3 acrossA, Vector3 normalB, Vector3 acrossB, float height, float reach, List<Vector3> corners)
        {
            corners.Clear();
            corners.Add(acrossA * height - normalA * reach);
            corners.Add(acrossA * height + normalA * reach);
            if (AddMeeting(normalA, acrossA, normalB, acrossB, height, reach, corners))
                corners.Add(acrossB * height + normalB * reach);
            corners.Add(acrossB * height - normalB * reach);
            if (!AddMeeting(-normalB, acrossB, -normalA, acrossA, height, reach, corners))
                corners.RemoveAt(0);
            // where bounds already meet at the ends of the halves
            for (int i = corners.Count - 1; i >= 0; i--)
            {
                if (corners.Count > 3 && Same(corners[i], corners[(i + 1) % corners.Count]))
                    corners.RemoveAt(i);
            }
        }

        // Where the bounds on one side of the two surfaces meet, between the last corner (at the end of the one) and the
        // next (at the end of the other); false when it takes the place of both
        static bool AddMeeting(Vector3 normalA, Vector3 acrossA, Vector3 normalB, Vector3 acrossB, float height, float reach, List<Vector3> corners)
        {
            var facing = Vector3.Dot(normalA, normalB);
            // in one plane they are one line
            if (facing > 0.9999f)
                return true;
            var meeting = (normalA + normalB) * (reach / Mathf.Max(1e-3f, 1 + facing));
            var along   = Vector3.Dot(meeting, acrossA);
            if (along < -reach - kSamePoint)
            {
                // round a sharp edge: no further past it than they reach above the surfaces
                corners.Add(normalA * reach - acrossA * reach);
                corners.Add(normalB * reach - acrossB * reach);
            } else
            if (along > height + kSamePoint)
            {
                // in a sharp corner: the ends of the halves meet before these bounds do
                var middle = (acrossA + acrossB).normalized;
                corners.RemoveAt(corners.Count - 1);
                corners.Add(middle * (height / Mathf.Max(1e-3f, Vector3.Dot(middle, acrossA))));
                return false;
            } else
                corners.Add(meeting);
            return true;
        }

        static Vector3 Column(in ChiselTrimDecals.Half half, int index) => ((Matrix4x4)half.decal.decalToTree).GetColumn(index);

        static bool GoesOn(List<ChiselTrimDecals.Half> halves, int piece, bool atEnd)
        {
            return GoesOn(halves, piece, atEnd, CornersOf(halves[piece * 2])) || GoesOn(halves, piece, atEnd, CornersOf(halves[piece * 2 + 1]));
        }

        // whether a piece and the one after it are one straight stretch
        static bool IsStraight(List<ChiselTrimDecals.Half> halves, int piece)
        {
            for (int h = 0; h < 2; h++)
            {
                for (int column = 0; column < 2; column++)
                {
                    if (Vector3.Dot(Column(halves[piece * 2 + h], column), Column(halves[piece * 2 + 2 + h], column)) < 0.9999f)
                        return false;
                }
            }
            return GoesOn(halves, piece, atEnd: true);
        }

        // The plane a stretch ends in: square to it, or halving the corner to the piece it goes on into
        static Vector3 EndNormal(List<ChiselTrimDecals.Half> halves, int piece, bool atEnd, out bool goesOn)
        {
            var direction = Column(halves[piece * 2], 0);
            goesOn = GoesOn(halves, piece, atEnd);
            if (!goesOn)
                return direction;
            var count  = halves.Count / 2;
            var normal = (direction + Column(halves[(piece + (atEnd ? 1 : count - 1)) % count * 2], 0)).normalized;
            if (Vector3.Dot(normal, direction) > kSharpestCorner)
                return normal;
            goesOn = false;
            return direction;
        }

        /// <summary>The bounds a trim's halves draw in, above and below their surfaces, as the lines of one shape (two
        /// points each, in the space of their model): a <see cref="GetSection">section</see> drawn out along each edge,
        /// those of edges that go on into each other meeting at the corner</summary>
        internal static void GetBounds(List<ChiselTrimDecals.Half> halves, List<Vector3> lines)
        {
            lines.Clear();
            var count = halves.Count / 2;
            for (int first = 0, last; first < count; first = last + 1)
            {
                last = first;
                while (last + 1 < count && IsStraight(halves, last))
                    last++;
                var a         = halves[first * 2];
                var b         = halves[first * 2 + 1];
                var size      = (Vector3)a.decal.settings.size;
                var direction = Column(a, 0);
                var from      = CornersOf(a).nearFrom;
                var to        = CornersOf(halves[last * 2]).nearTo;
                GetSection(-Column(a, 2), Column(a, 1), -Column(b, 2), Column(b, 1), size.y, size.z * 0.5f, s_Section);
                var startNormal = EndNormal(halves, first, atEnd: false, out var startGoesOn);
                var endNormal   = EndNormal(halves, last, atEnd: true, out var endGoesOn);

                Vector3 previousStart = default, previousEnd = default;
                for (int i = 0; i <= s_Section.Count; i++)
                {
                    var corner = s_Section[i % s_Section.Count];
                    var start  = from + corner - direction * (Vector3.Dot(corner, startNormal) / Vector3.Dot(direction, startNormal));
                    var end    = to + corner - direction * (Vector3.Dot(corner, endNormal) / Vector3.Dot(direction, endNormal));
                    // past where its ends meet there is nothing
                    if (Vector3.Dot(end - start, direction) < 0)
                        start = end = (start + end) * 0.5f;
                    if (i < s_Section.Count)
                    {
                        lines.Add(start);
                        lines.Add(end);
                    }
                    if (i > 0 && !startGoesOn)
                    {
                        lines.Add(previousStart);
                        lines.Add(start);
                    }
                    if (i > 0 && !endGoesOn)
                    {
                        lines.Add(previousEnd);
                        lines.Add(end);
                    }
                    previousStart = start;
                    previousEnd   = end;
                }
            }
        }

        // in the color of its outline, fainter
        const float kBoundsAlpha = 0.6f;

        static void DrawBounds(ChiselDecalComponent trim, ChiselModelComponent model, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            GetBounds(s_Halves, s_Bounds);
            var toWorld = model.transform.localToWorldMatrix;
            for (int i = 0; i < s_Bounds.Count; i++)
                s_Bounds[i] = toWorld.MultiplyPoint3x4(s_Bounds[i]);
            color.a *= kBoundsAlpha;
            ChiselDecalBoundsLines.Draw(trim, s_Bounds, color);
        }

        internal static bool TryGetOutline(ChiselDecalComponent trim, out ChiselModelComponent model, List<Line> lines)
        {
            lines.Clear();
            if (!ChiselTrimDecals.TryDescribe(trim, 0, 0, SurfaceDestinationFlags.None, out model, s_Halves, out _, out _) || model == null)
                return false;
            GetOutline(s_Halves, lines);
            return true;
        }

        /// <summary>Draws the outline of a trim decal's image; false, and nothing drawn, when it lies on no edge</summary>
        internal static bool DrawOutline(ChiselDecalComponent trim, Color color)
        {
            if (!TryGetOutline(trim, out var model, s_Lines))
                return false;
            DrawBounds(trim, model, color);
            using (new Handles.DrawingScope(color, model.transform.localToWorldMatrix))
                DrawLines(hot: -1);
            return true;
        }

        static void DrawLines(int hot)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0; i < s_Lines.Count; i++)
            {
                if (i != hot)
                    Handles.DrawAAPolyLine(s_Lines[i].kind == LineKind.Fold ? kEdgeWidth : kLineWidth, s_Lines[i].from, s_Lines[i].to);
            }
            // over the others
            if (hot < 0)
                return;
            using (new Handles.DrawingScope(SceneHandles.PreSelectionColor))
                Handles.DrawAAPolyLine(kHotWidth, s_Lines[hot].from, s_Lines[hot].to);
        }

        /// <summary>Whether a line is dragged to size the trim: its ends only with one image, otherwise the image goes as
        /// far as its edge does</summary>
        internal static bool CanDrag(ChiselDecalComponent trim, in Line line)
        {
            return line.kind == LineKind.Border || (line.kind == LineKind.End && trim.TrimFill == ChiselTrimFill.Single);
        }

        // The line that can be dragged nearest to the mouse; -1 when there is none
        static int NearestLine(ChiselDecalComponent trim, out float nearest)
        {
            nearest = float.PositiveInfinity;
            var found = -1;
            for (int i = 0; i < s_Lines.Count; i++)
            {
                if (!CanDrag(trim, s_Lines[i]))
                    continue;
                var distance = HandleUtility.DistanceToLine(s_Lines[i].from, s_Lines[i].to);
                if (distance >= nearest)
                    continue;
                nearest = distance;
                found   = i;
            }
            return found;
        }

        /// <summary>Draws the outline of a selected trim decal, and drags its lines</summary>
        internal static void Handle(ChiselDecalComponent trim)
        {
            var id = GUIUtility.GetControlID(kResizeHash, FocusType.Passive);
            if (!TryGetOutline(trim, out var model, s_Lines))
                return;
            var evt = Event.current;
            using (new Handles.DrawingScope(ChiselColors.DecalHandles.Value, model.transform.localToWorldMatrix))
            {
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        if (GUIUtility.hotControl == id || SceneHandles.InCameraOrbitMode || Tools.current == Tool.View ||
                            !ChiselDecalSlide.ShowsControlPoints(evt))
                            break;
                        if (NearestLine(trim, out var distance) >= 0)
                            HandleUtility.AddControl(id, distance);
                        break;
                    }
                    case EventType.MouseMove:
                        // from one line to another the control stays the same
                        if (HandleUtility.nearestControl == id)
                            HandleUtility.Repaint();
                        break;
                    case EventType.MouseDown:
                    {
                        if (GUIUtility.hotControl != 0 || HandleUtility.nearestControl != id || evt.button != 0)
                            break;
                        s_DraggedIndex = NearestLine(trim, out _);
                        if (s_DraggedIndex >= 0)
                        {
                            s_Dragged   = s_Lines[s_DraggedIndex];
                            s_StartSize = trim.Size;
                        }
                        break;
                    }
                    case EventType.Repaint:
                    {
                        var hot = GUIUtility.hotControl == id ? s_DraggedIndex :
                                  GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id ? NearestLine(trim, out _) : -1;
                        if (hot >= s_Lines.Count)
                            hot = -1;
                        if (hot >= 0)
                            SceneHandles.SetCursor(id, SceneHandleUtility.GetCursorForDirection(s_Lines[hot].Middle, s_Lines[hot].direction));
                        DrawBounds(trim, model, ChiselColors.DecalHandles.Value);
                        DrawLines(hot);
                        break;
                    }
                }

                // the drag itself, snapped as Chisel's handles are: it begins with the mouse down above
                if (s_DraggedIndex < 0 || (GUIUtility.hotControl != id && evt.GetTypeForControl(id) != EventType.MouseDown))
                    return;
                var middle = s_Dragged.Middle;
                var axis   = Grid.ActiveGrid.GetClosestAxis(Handles.matrix.MultiplyVector(s_Dragged.direction));
                s_DragPoint[0] = middle;
                var dragged = SceneHandles.Slider1D.Do(id, axis, s_DragPoint, 1, middle, s_Dragged.direction, s_Dragged.direction, Snapping.MoveSnappingSteps[(int)axis], -1, null,
                                                       s_Dragged.to - s_Dragged.from);
                if (dragged != s_DragPoint)
                    Resize(trim, model, s_Dragged, dragged[0], s_StartSize, evt.shift);
                if (GUIUtility.hotControl != id)
                    s_DraggedIndex = -1;
            }
        }

        /// <summary>Gives a trim decal the size that puts a line of its outline at a point (in the model's space)</summary>
        /// <param name="start">its size when the line was taken hold of</param>
        /// <param name="proportional">whether its length and height keep the proportions they had then; a Stretch trim's
        /// length is its edge's, whatever its height</param>
        internal static void Resize(ChiselDecalComponent trim, ChiselModelComponent model, in Line line, Vector3 point, Vector3 start, bool proportional)
        {
            var size     = start;
            var position = trim.transform.position;
            var distance = Vector3.Dot(point - line.origin, line.direction);
            proportional = proportional && start.x > 0 && start.y > 0 && trim.TrimFill != ChiselTrimFill.Stretch;
            if (line.kind == LineKind.Border)
            {
                size.y = Mathf.Max(kMinimumSize, distance * 2);
                if (proportional)
                {
                    var longest = float.PositiveInfinity;
                    // one image is no longer than its edge
                    if (trim.TrimFill == ChiselTrimFill.Single && ChiselTrimDecals.TryFindEdge(trim, out _, out var from, out var to))
                        longest = Mathf.Max(start.x, Vector3.Distance(from, to));
                    var scale = Mathf.Clamp(size.y / start.y, kMinimumSize / Mathf.Min(start.x, start.y), longest / start.x);
                    size.x = start.x * scale;
                    size.y = start.y * scale;
                }
            } else
            {
                // no further than its edge goes
                if (!ChiselTrimDecals.TryFindEdge(trim, out _, out var edgeFrom, out var edgeTo))
                    return;
                var reach = Mathf.Max(Vector3.Dot((Vector3)edgeFrom - line.origin, line.direction), Vector3.Dot((Vector3)edgeTo - line.origin, line.direction));
                var least = proportional ? kMinimumSize * Mathf.Max(1, start.x / start.y) : kMinimumSize;
                size.x    = Mathf.Clamp(distance, Mathf.Min(least, reach), reach);
                if (proportional)
                    size.y = start.y * (size.x / start.x);
                position  = model.transform.TransformPoint(line.origin + line.direction * (size.x * 0.5f));
            }
            if (size == trim.Size || !ChiselLockGUI.TryRecord(new Object[] { trim, trim.transform }, kUndoName))
                return;
            trim.Size = size;
            trim.transform.position = position;
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(trim);
            ChiselDecalManager.SetDirty(trim);
        }
    }
}
