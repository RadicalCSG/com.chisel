using System;
using System.Linq;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{

    [Serializable]
    public enum ControlPointConstraint
    {
        Straight,   // Tangents are ignored (straight lines)
        Broken,     // Both tangents can go in different directions and there will be a break in the curvature
        [InspectorName("Smooth")]
        Mirrored,   // Both tangents are aligned and mirror each other
        Rounded     // No tangents: the corner is cut by an arc of a circle of the point's radius, which meets both sides along them
    }
    
    // What an outline of a shape, or a group of them, does with what the outlines and groups before it in its group make,
    // as Chisel's brushes and composites do: a group starts out empty
    [Serializable]
    public enum ShapeOperation
    {
        [EnumToggleIcon("csg_additive",     "Additive: fills what it goes round")]
        Additive,
        [EnumToggleIcon("csg_subtractive",  "Subtractive: cuts what it goes round out of what is before it")]
        Subtractive,
        [EnumToggleIcon("csg_intersecting", "Intersecting: keeps only the part of what is before it that it goes round")]
        Intersecting
    }

    // Across which lines through the shape's origin an outline is mirrored: its mirror images are part of the shape, right
    // after it, doing what it does. With both lines there are three, the third across both
    [Serializable, Flags]
    public enum ShapeSymmetry
    {
        None       = 0,
        Horizontal = 1,     // left and right are alike
        Vertical   = 2      // top and bottom are alike
    }

    public static class ShapeSymmetries
    {
        /// <summary>How many times an outline is there: itself, copy 0, and its mirror images</summary>
        public static int CopyCount(ShapeSymmetry symmetry) => 1 << math.countbits((int)symmetry & 3);

        /// <summary>A place on an outline as one of its copies has it, and the other way round. 0 stays 0, and doesn't become
        /// -0: places are also compared by their bits</summary>
        public static float2 Mirrored(float2 place, ShapeSymmetry symmetry, int copy)
        {
            // with one line its only mirror image is across that, with both the copy's bits say across which
            var across = copy == 0 ? 0 : CopyCount(symmetry) == 2 ? (int)symmetry : copy;
            var flips  = new bool2((across & 1) != 0, (across & 2) != 0);
            var bits   = math.asuint(place);
            return math.asfloat(math.select(bits, bits ^ 0x80000000u, flips & ((bits << 1) != 0u)));
        }
    }

    // An outline of a shape after its first: the points from firstPoint up to the next outline's, or the last point
    [Serializable]
    public struct ShapeOutline
    {
        public int            firstPoint;
        public ShapeOperation operation;
        public ShapeSymmetry  symmetry;
    }

    // Outlines of a shape put together, as a composite puts brushes together, and applied as one. A group has the outlines
    // from firstOutline on, outlineCount of them, and the groups whose parent it is, whose outlines are some of its own.
    // Groups come before the groups in them, and before the groups after them; a group comes before an outline at its
    // firstOutline, also when it has no outlines. A shape's groups are only in a closed shape
    [Serializable]
    public struct ShapeGroup
    {
        public int            id;             // given as a point's is, never the same as another group's or point's
        public int            parent;         // the group it is in, -1 when none
        public int            firstOutline;
        public int            outlineCount;
        public ShapeOperation operation;

        public readonly int EndOutline => firstOutline + outlineCount;

        public readonly bool Contains(int outline) => outline >= firstOutline && outline < EndOutline;
    }

    [Serializable]
    public struct CurveControlPoint2D
    {
        public CurveControlPoint2D(Vector2 position) { this.position = position; this.tangent1 = Vector2.zero; this.tangent2 = Vector2.zero; constraint1 = ControlPointConstraint.Straight; constraint2 = ControlPointConstraint.Straight; smoothSide = false; radius = 0; radiusHandle = 0; id = 0; copyOf = 0; }
        public CurveControlPoint2D(float x, float y) { this.position = new Vector2(x,y); this.tangent1 = Vector2.zero; this.tangent2 = Vector2.zero; constraint1 = ControlPointConstraint.Straight; constraint2 = ControlPointConstraint.Straight; smoothSide = false; radius = 0; radiusHandle = 0; id = 0; copyOf = 0; }

        [PositionValue] public Vector2 position;
        [DistanceValue] public Vector2 tangent1;
        [DistanceValue] public Vector2 tangent2;
        public ControlPointConstraint constraint1;
        public ControlPointConstraint constraint2;
        // the side of a shape from this point to the next shades smooth, as one surface, and with the smooth sides next to it
        public bool smoothSide;
        // a Rounded point's arc: as big as this, smaller where its sides don't have room for it
        [DistanceValue] public float radius;
        // where a Rounded point's radius handle sits along its arc: 0 its middle, -0.5 where it starts, 0.5 where it ends.
        // Only for editing: the shape doesn't depend on it
        [HideInInspector] public float radiusHandle;
        // which point of its shape it is, wherever it is put: the side from it keeps its surface by this (Curve2D.Validate
        // gives a point without one, 0, its own). The shape doesn't depend on it
        [HideInInspector] public int id;
        // the id of the point of its shape it was made as a copy of, 0 for none: the side from it starts out with the
        // surface of the side from that one. The shape doesn't depend on it
        [HideInInspector] public int copyOf;

        public readonly bool IsRounded => constraint1 == ControlPointConstraint.Rounded || constraint2 == ControlPointConstraint.Rounded;

        // whether the curve leaves the point along a tangent on that side
        public static bool HasTangent(ControlPointConstraint constraint) => constraint == ControlPointConstraint.Broken || constraint == ControlPointConstraint.Mirrored;

        
        public Vector2					GetTangentPosition	(int index) { if (index == 0) return position - tangent1; else return position - tangent2; }
        public void						SetTangentPosition	(int index, Vector2 tangentPosition)
        {
            if (constraint1 != ControlPointConstraint.Mirrored)
            {
                if (index == 0)
                    tangent1 = position - tangentPosition;
                else
                    tangent2 = position - tangentPosition;
            } else
            {
                if (index == 0)
                {
                    tangent1 = position - tangentPosition;
                    tangent2 = -tangent1;
                } else
                {
                    tangent2 = position - tangentPosition;
                    tangent1 = -tangent2;
                }
            }
        }

        public Vector2					GetTangent			(int index) { if (index == 0) return tangent1; else return tangent2; }
        public ControlPointConstraint	GetConstraint		(int index) { if (index == 0) return constraint1; else return constraint2; }
        
        public void SetTangent   (int index, Vector2 value)
        {
            if (index == 0)
            {
                tangent1 = value;
                if (constraint1 == ControlPointConstraint.Mirrored)
                    tangent2 = -value;
            } else
            {
                tangent2 = value;
                if (constraint2 == ControlPointConstraint.Mirrored)
                    tangent1 = -value;
            }
        }
        public void	SetConstraint(int index, ControlPointConstraint value) { if (index == 0) constraint1 = value; else constraint2 = value; }

    }


    // Why an outline can't be split between two of its points
    public enum ShapeSplitRefusal
    {
        None,
        OpenShape,          // an open shape is a line, not an area
        SamePoint,
        NextToEachOther,    // the side between them is already there
        OtherOutline,       // the points are of different outlines
        RoundedCorner,      // its arc would be cut off by the new side
        LineLeavesOutline   // the halves wouldn't make the outline it was
    }

    [Serializable]
    public class Curve2D
    {
        public Curve2D() { }
        public Curve2D(bool closed, params CurveControlPoint2D[] controlPoints) { this.closed = closed; this.controlPoints = controlPoints.ToArray(); GiveIDs(); }
        public Curve2D(params CurveControlPoint2D[] controlPoints) : this(true, controlPoints) { }
        public Curve2D(Curve2D other) : this(other, other.controlPoints.ToArray()) { }

        // other's outlines, with points in place of its own: as many, in the same order
        Curve2D(Curve2D other, CurveControlPoint2D[] points)
        {
            this.closed        = other.closed;
            this.controlPoints = points;
            this.moreOutlines  = other.moreOutlines?.ToArray() ?? Array.Empty<ShapeOutline>();
            this.firstSymmetry = other.firstSymmetry;
            this.groups        = other.groups?.ToArray() ?? Array.Empty<ShapeGroup>();
            this.lastPointID   = other.lastPointID;
            GiveIDs();
        }

        // other with these points, outlines and groups in place of its own
        Curve2D(Curve2D other, CurveControlPoint2D[] points, System.Collections.Generic.List<ShapeOutline> outlines, ShapeGroup[] groups) : this(other, points)
        {
            this.firstSymmetry = outlines[0].symmetry;
            this.moreOutlines  = outlines.GetRange(1, outlines.Count - 1).ToArray();
            this.groups        = groups;
            GiveIDs();
        }

        /// <summary>Whether it has curved sides or rounded corners, which are cut into parts</summary>
        public bool HasCurves
        {
            get
            {
                if (controlPoints == null)
                    return false;
                foreach (var point in controlPoints)
                {
                    if (point.constraint1 != ControlPointConstraint.Straight || point.constraint2 != ControlPointConstraint.Straight)
                        return true;
                }
                return false;
            }
        }

        public bool						closed			= false;
        public CurveControlPoint2D[]	controlPoints	= new CurveControlPoint2D[0];
        // The outlines after the first, in the order they are applied. The first one starts at point 0 and is added:
        // there is nothing yet to cut it from. An open shape has one outline
        public ShapeOutline[]			moreOutlines	= Array.Empty<ShapeOutline>();
        // the first outline's, the others have theirs with them. An open shape has no mirror images
        public ShapeSymmetry			firstSymmetry	= ShapeSymmetry.None;
        // the outlines put together, in order (ShapeGroup); an open shape has none
        public ShapeGroup[]				groups			= Array.Empty<ShapeGroup>();

        // the last id a point was given: the id of a point taken out is never given to another
        [SerializeField, HideInInspector] int lastPointID;

        const int kMinOutlinePoints = 3;

        public int OutlineCount => 1 + (moreOutlines?.Length ?? 0);

        public int OutlineStart(int outline) => outline == 0 ? 0 : moreOutlines[outline - 1].firstPoint;

        public int OutlineEnd(int outline) => outline + 1 < OutlineCount ? moreOutlines[outline].firstPoint : controlPoints.Length;

        public ShapeOperation GetOperation(int outline) => outline == 0 ? ShapeOperation.Additive : moreOutlines[outline - 1].operation;

        public ShapeSymmetry GetSymmetry(int outline) => outline == 0 ? firstSymmetry : moreOutlines[outline - 1].symmetry;

        /// <summary>The groups as ShapeGroup describes, without those that aren't</summary>
        public ShapeGroup[] ValidGroups => closed ? ShapeProgram.Valid(groups, OutlineCount) : Array.Empty<ShapeGroup>();

        /// <summary>Adds what the shape fills, by its outlines (ShapeProgram)</summary>
        public void GetProgram(System.Collections.Generic.List<ShapeInstruction> program) => ShapeProgram.Emit(OutlineCount, ValidGroups, GetOperation, program);

        // The groups once some outlines are taken out, and the others are as many fewer from where they were: a group keeps
        // the outlines in it that are kept
        ShapeGroup[] GroupsKeeping(bool[] kept)
        {
            var groups = ValidGroups;
            if (groups.Length == 0)
                return groups;
            var keptBefore = new int[kept.Length + 1];
            for (int o = 0; o < kept.Length; o++)
                keptBefore[o + 1] = keptBefore[o] + (kept[o] ? 1 : 0);
            var after = new ShapeGroup[groups.Length];
            for (int g = 0; g < groups.Length; g++)
            {
                after[g] = groups[g];
                after[g].firstOutline = keptBefore[groups[g].firstOutline];
                after[g].outlineCount = keptBefore[groups[g].EndOutline] - after[g].firstOutline;
            }
            return after;
        }

        // The groups once count outlines are put right after an outline, in the groups it is in
        static ShapeGroup[] GroupsInserting(ShapeGroup[] groups, int after, int count)
        {
            groups = groups.ToArray();
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Contains(after))
                    groups[g].outlineCount += count;
                else if (groups[g].firstOutline > after)
                    groups[g].firstOutline += count;
            }
            return groups;
        }

        static bool SameGroups(ShapeGroup[] a, ShapeGroup[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int g = 0; g < a.Length; g++)
            {
                if (a[g].parent != b[g].parent || a[g].firstOutline != b[g].firstOutline || a[g].outlineCount != b[g].outlineCount || a[g].operation != b[g].operation)
                    return false;
            }
            return true;
        }

        // what an outline does, for one that starts at firstPoint
        ShapeOutline OutlineFrom(int outline, int firstPoint) => new() { firstPoint = firstPoint, operation = GetOperation(outline), symmetry = GetSymmetry(outline) };

        // the outline a point, and the side from it, is of
        public int OutlineOf(int point)
        {
            var outline = OutlineCount - 1;
            while (outline > 0 && moreOutlines[outline - 1].firstPoint > point)
                outline--;
            return outline;
        }

        // the point after, and before, a point round its outline
        public int NextPoint(int point)
        {
            var outline = OutlineOf(point);
            return point + 1 < OutlineEnd(outline) ? point + 1 : OutlineStart(outline);
        }

        public int PreviousPoint(int point)
        {
            var outline = OutlineOf(point);
            return point > OutlineStart(outline) ? point - 1 : OutlineEnd(outline) - 1;
        }

        // The shape changed is a new one, so the undo system keeps the one it was

        /// <summary>The shape with other points, as many, in the same outlines</summary>
        public Curve2D WithPoints(CurveControlPoint2D[] points) => new(this, points);

        /// <summary>The shape moved, turned and sized in its plane by the X and Y of a transformation, with its rounded
        /// corners sized by how much that does its area</summary>
        public Curve2D Transformed(Matrix4x4 transformation)
        {
            var points = (CurveControlPoint2D[])controlPoints.Clone();
            var sized  = Mathf.Sqrt(Mathf.Abs(transformation.m00 * transformation.m11 - transformation.m01 * transformation.m10));
            for (int p = 0; p < points.Length; p++)
            {
                points[p].position = transformation.MultiplyPoint3x4(points[p].position);
                points[p].tangent1 = transformation.MultiplyVector(points[p].tangent1);
                points[p].tangent2 = transformation.MultiplyVector(points[p].tangent2);
                points[p].radius  *= sized;
            }
            return WithPoints(points);
        }

        /// <summary>The shape with a point put at position on the side from point side to the next, which it splits. Both
        /// halves are smooth when the side was</summary>
        public Curve2D WithPointOnSide(int side, Vector2 position, out int added)
        {
            added = NextPoint(side);
            var points = new CurveControlPoint2D[controlPoints.Length + 1];
            Array.Copy(controlPoints, 0, points, 0, added);
            points[added] = new CurveControlPoint2D(position) { smoothSide = controlPoints[side].smoothSide };
            Array.Copy(controlPoints, added, points, added + 1, controlPoints.Length - added);
            var shape = new Curve2D(this, points);
            for (int o = OutlineOf(side); o < shape.moreOutlines.Length; o++)
                shape.moreOutlines[o].firstPoint++;
            return shape;
        }

        /// <summary>The shape with another outline, after the others</summary>
        public Curve2D WithOutline(CurveControlPoint2D[] points, ShapeOperation operation, ShapeSymmetry symmetry = ShapeSymmetry.None)
        {
            var shape = new Curve2D(this, controlPoints.Concat(points).ToArray());
            shape.moreOutlines = shape.moreOutlines.Append(new ShapeOutline { firstPoint = controlPoints.Length, operation = operation, symmetry = symmetry }).ToArray();
            return shape;
        }

        /// <summary>The shape without some of its points, and without the outlines that leaves fewer than three. Null when
        /// it leaves no outline</summary>
        public Curve2D WithoutPoints(System.Collections.Generic.IReadOnlyCollection<int> points)
        {
            var kept         = new System.Collections.Generic.List<CurveControlPoint2D>(controlPoints.Length);
            var outlines     = new System.Collections.Generic.List<ShapeOutline>(OutlineCount);
            var keptOutlines = new bool[OutlineCount];
            for (int o = 0; o < OutlineCount; o++)
            {
                var first = kept.Count;
                for (int p = OutlineStart(o); p < OutlineEnd(o); p++)
                {
                    if (!points.Contains(p))
                        kept.Add(controlPoints[p]);
                }
                keptOutlines[o] = kept.Count - first >= kMinOutlinePoints;
                if (!keptOutlines[o])
                    kept.RemoveRange(first, kept.Count - first);
                else
                    outlines.Add(OutlineFrom(o, first));
            }
            if (outlines.Count == 0)
                return null;
            return new Curve2D(this, kept.ToArray(), outlines, GroupsKeeping(keptOutlines));
        }

        /// <summary>The shape without one of its outlines; null when that is its only one</summary>
        public Curve2D WithoutOutline(int outline)
        {
            return WithoutPoints(Enumerable.Range(OutlineStart(outline), OutlineEnd(outline) - OutlineStart(outline)).ToArray());
        }

        /// <summary>The shape with its outlines in another order: order[i] is the outline that comes i-th. Each keeps its
        /// points and what it does, except the one put first, which is added as the first always is. groups, by where the
        /// outlines are put, are the groups it has then; without them its groups stay where they are. The same shape when
        /// the order and the groups are the ones it has</summary>
        public Curve2D WithOutlinesInOrder(int[] order, ShapeGroup[] groups = null)
        {
            if (order == null)
                throw new ArgumentNullException(nameof(order));
            var count = OutlineCount;
            if (order.Length != count)
                throw new ArgumentException($"{order.Length} outlines in the order, the shape has {count}", nameof(order));
            var seen    = new bool[count];
            var inOrder = true;
            for (int i = 0; i < count; i++)
            {
                var outline = order[i];
                if (outline < 0 || outline >= count || seen[outline])
                    throw new ArgumentException($"outline {outline} isn't one of the shape's {count}, or is in the order twice", nameof(order));
                seen[outline] = true;
                inOrder &= outline == i;
            }
            groups ??= ValidGroups;
            if (ShapeProgram.Valid(groups, count) != groups)
                throw new ArgumentException("the groups aren't as ShapeGroup describes", nameof(groups));
            if (inOrder && SameGroups(groups, ValidGroups))
                return this;

            var points   = new CurveControlPoint2D[controlPoints.Length];
            var outlines = new System.Collections.Generic.List<ShapeOutline>(count);
            for (int i = 0, first = 0; i < count; i++)
            {
                var outline = order[i];
                var start   = OutlineStart(outline);
                var length  = OutlineEnd(outline) - start;
                Array.Copy(controlPoints, start, points, first, length);
                outlines.Add(OutlineFrom(outline, first));
                first += length;
            }
            return new Curve2D(this, points, outlines, groups.ToArray());
        }

        /// <summary>An outline through places, counter-clockwise, without the same place twice: three make a triangle; four a
        /// quad, dented by one inside the triangle of the others toward the side nearest to it; more the outline round
        /// them. Null for fewer than three places, or places that are all in one line</summary>
        public static Vector2[] OutlineThrough(System.Collections.Generic.IReadOnlyList<Vector2> places)
        {
            var unique = new System.Collections.Generic.List<Vector2>(places.Count);
            foreach (var place in places)
            {
                if (!unique.Contains(place))
                    unique.Add(place);
            }
            if (unique.Count < 3)
                return null;
            unique.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));

            // the outline round them, bottom then top, without places in line with the sides
            var hull = new System.Collections.Generic.List<Vector2>(unique.Count + 1);
            for (int pass = 0; pass < 2; pass++)
            {
                var start = hull.Count;
                for (int i = 0; i < unique.Count; i++)
                {
                    var place = unique[pass == 0 ? i : unique.Count - 1 - i];
                    while (hull.Count >= start + 2 && ExactFloat2.Orientation(hull[^2], hull[^1], place) <= 0)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(place);
                }
                // where the one half ends the other starts
                hull.RemoveAt(hull.Count - 1);
            }
            if (hull.Count < 3)
                return null;
            if (unique.Count == 4 && hull.Count == 3)
            {
                var inside = unique.Find(place => !hull.Contains(place));
                var side   = 0;
                var nearest = float.PositiveInfinity;
                for (int s = 0; s < 3; s++)
                {
                    var distance = DistanceToSide(inside, hull[s], hull[(s + 1) % 3]);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        side    = s;
                    }
                }
                // on a side it would be a corner that doesn't turn
                if (ExactFloat2.Orientation(hull[side], hull[(side + 1) % 3], inside) > 0)
                    hull.Insert(side + 1, inside);
            }
            return hull.ToArray();
        }

        static float DistanceToSide(Vector2 place, Vector2 from, Vector2 to)
        {
            var along  = to - from;
            var length = along.sqrMagnitude;
            var t      = length > 0 ? Mathf.Clamp01(Vector2.Dot(place - from, along) / length) : 0;
            return Vector2.Distance(place, from + along * t);
        }

        // as finely as a line across an outline is checked against its curved sides
        const int kSplitSegments = 32;

        /// <summary>Why the outline of two points can't be split between them by a straight side; None when it can</summary>
        public ShapeSplitRefusal SplitRefusal(int a, int b)
        {
            if (!closed)
                return ShapeSplitRefusal.OpenShape;
            if (a < 0 || b < 0 || a >= controlPoints.Length || b >= controlPoints.Length)
                throw new ArgumentOutOfRangeException(a < 0 || a >= controlPoints.Length ? nameof(a) : nameof(b));
            if (a == b)
                return ShapeSplitRefusal.SamePoint;
            var outline = OutlineOf(a);
            if (OutlineOf(b) != outline)
                return ShapeSplitRefusal.OtherOutline;
            if (NextPoint(a) == b || NextPoint(b) == a)
                return ShapeSplitRefusal.NextToEachOther;
            if (controlPoints[a].IsRounded || controlPoints[b].IsRounded)
                return ShapeSplitRefusal.RoundedCorner;
            using var blob = ChiselCurve2DBlob.Convert(this, Allocator.Temp);
            if (!blob.Value.LineRunsInside(outline, controlPoints[a].position, controlPoints[b].position, kSplitSegments))
                return ShapeSplitRefusal.LineLeavesOutline;
            return ShapeSplitRefusal.None;
        }

        /// <summary>The shape with the outline of two of its points split in two by a straight side between them: the half
        /// from a round to b in its place, the half from b round to a right after it, both doing what it did. Their corners
        /// at a and b are straight on the new side and keep their curves on the others. Null when it can't be split, see
        /// SplitRefusal</summary>
        public Curve2D WithOutlineSplit(int a, int b)
        {
            if (SplitRefusal(a, b) != ShapeSplitRefusal.None)
                return null;
            var outline = OutlineOf(a);
            var start   = OutlineStart(outline);
            var end     = OutlineEnd(outline);
            var first   = Half(a, b);
            var second  = Half(b, a);

            var points = new CurveControlPoint2D[controlPoints.Length + 2];
            Array.Copy(controlPoints, 0, points, 0, start);
            Array.Copy(first,  0, points, start, first.Length);
            Array.Copy(second, 0, points, start + first.Length, second.Length);
            Array.Copy(controlPoints, end, points, start + first.Length + second.Length, controlPoints.Length - end);

            var outlines = new System.Collections.Generic.List<ShapeOutline>(OutlineCount + 1);
            for (int o = 0; o < OutlineCount; o++)
            {
                outlines.Add(OutlineFrom(o, OutlineStart(o) + (o > outline ? 2 : 0)));
                if (o == outline)
                    outlines.Add(OutlineFrom(o, start + first.Length));
            }
            return new Curve2D(this, points, outlines, GroupsInserting(ValidGroups, outline, 1));
        }

        // The points round an outline from one to another, and the straight side from the last back to the first: the
        // last leaves along it and the first arrives along it, the side from the last isn't smooth with the next. A
        // curve kept on one side of a point no longer mirrors the other
        CurveControlPoint2D[] Half(int from, int to)
        {
            var half = new System.Collections.Generic.List<CurveControlPoint2D> { controlPoints[from] };
            for (int p = from; p != to; )
            {
                p = NextPoint(p);
                half.Add(controlPoints[p]);
            }
            var points = half.ToArray();
            ref var arrives = ref points[0];
            if (arrives.constraint2 == ControlPointConstraint.Mirrored)
                arrives.constraint2 = ControlPointConstraint.Broken;
            arrives.constraint1 = ControlPointConstraint.Straight;
            arrives.tangent1    = Vector2.zero;
            ref var leaves = ref points[^1];
            if (leaves.constraint1 == ControlPointConstraint.Mirrored)
                leaves.constraint1 = ControlPointConstraint.Broken;
            leaves.constraint2 = ControlPointConstraint.Straight;
            leaves.tangent2    = Vector2.zero;
            leaves.smoothSide  = false;
            return points;
        }

        /// <summary>The shape with an outline after the first additive or subtractive; the first is always additive</summary>
        public Curve2D WithOperation(int outline, ShapeOperation operation)
        {
            if (outline == 0)
                return this;
            var shape = new Curve2D(this);
            shape.moreOutlines[outline - 1].operation = operation;
            return shape;
        }

        /// <summary>The shape with an outline mirrored across other lines</summary>
        public Curve2D WithSymmetry(int outline, ShapeSymmetry symmetry)
        {
            var shape = new Curve2D(this);
            if (outline == 0) shape.firstSymmetry = symmetry;
            else              shape.moreOutlines[outline - 1].symmetry = symmetry;
            return shape;
        }

        /// <summary>A point to add to the shape as a copy of one of its points</summary>
        public static CurveControlPoint2D CopyOf(CurveControlPoint2D point)
        {
            point.copyOf = point.id;
            point.id     = 0;
            return point;
        }

        /// <summary>The shape with the mirror images of some outlines made outlines of their own, right after the one they
        /// are of, which has none any more: it fills the same. Null when none of them has any</summary>
        public Curve2D WithSymmetryApplied(System.Collections.Generic.IReadOnlyCollection<int> applied)
        {
            var points   = new System.Collections.Generic.List<CurveControlPoint2D>(controlPoints.Length * 2);
            var outlines = new System.Collections.Generic.List<ShapeOutline>(OutlineCount * 2);
            var groups   = ValidGroups;
            for (int o = OutlineCount - 1; o >= 0; o--)
            {
                var added = applied.Contains(o) ? ShapeSymmetries.CopyCount(GetSymmetry(o)) - 1 : 0;
                if (added > 0)
                    groups = GroupsInserting(groups, o, added);
            }
            for (int o = 0; o < OutlineCount; o++)
            {
                var symmetry = GetSymmetry(o);
                var applies  = applied.Contains(o);
                for (int copy = 0; copy < (applies ? ShapeSymmetries.CopyCount(symmetry) : 1); copy++)
                {
                    var outline = OutlineFrom(o, points.Count);
                    if (applies)
                        outline.symmetry = ShapeSymmetry.None;
                    outlines.Add(outline);
                    for (int p = OutlineStart(o); p < OutlineEnd(o); p++)
                    {
                        var point = controlPoints[p];
                        point.position = ShapeSymmetries.Mirrored(point.position, symmetry, copy);
                        point.tangent1 = ShapeSymmetries.Mirrored(point.tangent1, symmetry, copy);
                        point.tangent2 = ShapeSymmetries.Mirrored(point.tangent2, symmetry, copy);
                        points.Add(copy > 0 ? CopyOf(point) : point);
                    }
                }
            }
            return outlines.Count == OutlineCount ? null : new Curve2D(this, points.ToArray(), outlines, groups);
        }

        /// <summary>The last outline that goes round a place: what it does there is what the shape has there. -1 when none
        /// does, as where the shape isn't closed</summary>
        public int OutlineAt(Vector2 position) => OutlineAt(position, out _);

        /// <summary>As OutlineAt, and which of the outline's copies goes round the place: 0 itself, else a mirror image</summary>
        public int OutlineAt(Vector2 position, out int copy)
        {
            copy = 0;
            if (!closed || controlPoints.Length < 3)
                return -1;
            using var blob = ChiselCurve2DBlob.Convert(this, Allocator.Temp);
            return blob.Value.OutlineAt(position, kPickSegments, out copy);
        }

        // sides as fine as a place in the shape is pointed at
        const int kPickSegments = 16;

        /// <summary>Whether a place is filled once every outline and group is applied</summary>
        public bool IsFilledAt(Vector2 position)
        {
            if (!closed || controlPoints.Length < 3)
                return false;
            using var blob = ChiselCurve2DBlob.Convert(this, Allocator.Temp);
            return blob.Value.IsFilledAt(position, kPickSegments);
        }

        /// <summary>What an outline drawn with these points starts out doing: one inside the shape cuts a hole in it</summary>
        public ShapeOperation OperationFor(CurveControlPoint2D[] points)
        {
            foreach (var point in points)
            {
                if (!IsFilledAt(point.position))
                    return ShapeOperation.Additive;
            }
            return ShapeOperation.Subtractive;
        }

        /// <summary>The shape with an outline added in the middle of its first one, a third of its size: one that fits a
        /// square from -1 to 1, as ShapeLibrary's do, made that big. A hole where the shape is filled. Null when it has no
        /// points</summary>
        public Curve2D WithOutlineInTheMiddle(CurveControlPoint2D[] outline)
        {
            if (controlPoints.Length == 0 || outline == null || outline.Length < kMinOutlinePoints)
                return null;
            Vector2 min = controlPoints[0].position, max = min;
            for (int p = 1; p < OutlineEnd(0); p++)
            {
                min = Vector2.Min(min, controlPoints[p].position);
                max = Vector2.Max(max, controlPoints[p].position);
            }
            var center = (min + max) * 0.5f;
            var reach  = Mathf.Min(max.x - min.x, max.y - min.y) / 6;
            var points = new CurveControlPoint2D[outline.Length];
            for (int p = 0; p < points.Length; p++)
            {
                points[p] = outline[p];
                points[p].id        = 0;
                points[p].copyOf    = 0;
                points[p].position  = center + outline[p].position * reach;
                points[p].tangent1 *= reach;
                points[p].tangent2 *= reach;
                points[p].radius   *= reach;
            }
            return WithOutline(points, OperationFor(points));
        }

        /// <summary>Adds the points that are on the one after them, with no curve between the two, to points: the side from
        /// such a point has no length, and neither it nor the one after it can be rounded</summary>
        public void GetPointsOnTheNext(System.Collections.Generic.List<int> points)
        {
            static bool IsStraight(ControlPointConstraint constraint, Vector2 tangent) => !CurveControlPoint2D.HasTangent(constraint) || tangent == Vector2.zero;
            for (int p = 0; p < controlPoints.Length; p++)
            {
                var next = NextPoint(p);
                // an open shape's last point has no side to its first
                if (next == p || (!closed && next < p))
                    continue;
                ref readonly var from = ref controlPoints[p];
                ref readonly var to   = ref controlPoints[next];
                if (from.position == to.position && IsStraight(from.constraint2, from.tangent2) && IsStraight(to.constraint1, to.tangent1))
                    points.Add(p);
            }
        }

        // Outlines that don't start at a point past the start of the one before them are dropped: in the inspector points
        // are added and taken out without them
        public void Validate()
        {
            controlPoints ??= Array.Empty<CurveControlPoint2D>();
            moreOutlines  ??= Array.Empty<ShapeOutline>();
            var kept = 0;
            for (int o = 0, start = 0; o < moreOutlines.Length; o++)
            {
                if (!StartsOutline(moreOutlines[o].firstPoint, start))
                    continue;
                start = moreOutlines[o].firstPoint;
                moreOutlines[kept++] = moreOutlines[o];
            }
            if (kept != moreOutlines.Length)
                Array.Resize(ref moreOutlines, kept);
            groups = ShapeProgram.Valid(groups, OutlineCount).ToArray();
            GiveIDs();
        }

        // Gives the points and groups without an id one, and those with the id of one before them: a point added in the
        // inspector is a copy of the last one
        void GiveIDs()
        {
            var given = new System.Collections.Generic.HashSet<int>();
            groups ??= Array.Empty<ShapeGroup>();
            for (int i = 0; i < controlPoints.Length; i++)
                lastPointID = Math.Max(lastPointID, controlPoints[i].id);
            for (int g = 0; g < groups.Length; g++)
                lastPointID = Math.Max(lastPointID, groups[g].id);
            for (int i = 0; i < controlPoints.Length; i++)
            {
                if (controlPoints[i].id <= 0 || !given.Add(controlPoints[i].id))
                    given.Add(controlPoints[i].id = ++lastPointID);
            }
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].id <= 0 || !given.Add(groups[g].id))
                    given.Add(groups[g].id = ++lastPointID);
            }
        }

        // For each side, which of the sides whose points had the ids before it is the same one, or is a copy of: -1 for a
        // new outline's.
        // The side from a point put on a side is a part of that side, which the point before it starts
        internal int[] SidesFrom(int[] idsBefore)
        {
            var sides = new int[controlPoints.Length];
            for (int o = 0; o < OutlineCount; o++)
            {
                int start = OutlineStart(o), count = OutlineEnd(o) - start, known = -1;
                for (int i = 0; i < count; i++)
                {
                    var point = controlPoints[start + i];
                    sides[start + i] = Array.IndexOf(idsBefore, point.id);
                    if (sides[start + i] < 0 && point.copyOf > 0)
                        sides[start + i] = Array.IndexOf(idsBefore, point.copyOf);
                    if (sides[start + i] >= 0)
                        known = i;
                }
                // once round, from a point that was there before
                for (int i = 1; known >= 0 && i < count; i++)
                {
                    var at = start + (known + i) % count;
                    if (sides[at] < 0)
                        sides[at] = sides[start + (known + i - 1) % count];
                }
            }
            return sides;
        }

        // the ids of its points, in order; null when they are ids
        internal int[] IDsUnlessEqualTo(int[] ids)
        {
            if (ids != null && ids.Length == controlPoints.Length)
            {
                var same = true;
                for (int i = 0; i < ids.Length && same; i++)
                    same = ids[i] == controlPoints[i].id;
                if (same)
                    return null;
            }
            return Array.ConvertAll(controlPoints, point => point.id);
        }

        // whether an outline can start at a point, after one that starts at previousStart
        internal bool StartsOutline(int point, int previousStart) => point > previousStart && point < controlPoints.Length;

        // What it is, for the input hash of what is made of it
        public void AppendTo(ref Hash128 hash)
        {
            var isClosed = closed ? 1 : 0;
            var count    = controlPoints?.Length ?? 0;
            hash.Append(ref isClosed);
            hash.Append(ref count);
            for (int o = 0; o < OutlineCount; o++)
            {
                var outline = new Vector3Int(OutlineStart(o), (int)GetOperation(o), (int)GetSymmetry(o));
                hash.Append(ref outline);
            }
            var shapeGroups = ValidGroups;
            var groupCount  = shapeGroups.Length;
            hash.Append(ref groupCount);
            for (int g = 0; g < groupCount; g++)
            {
                var group = new int4(shapeGroups[g].parent, shapeGroups[g].firstOutline, shapeGroups[g].outlineCount, (int)shapeGroups[g].operation);
                hash.Append(ref group);
            }
            for (int i = 0; i < count; i++)
            {
                // field by field: a bool isn't blittable
                var point       = controlPoints[i];
                var constraints = new Vector3Int((int)point.constraint1, (int)point.constraint2, point.smoothSide ? 1 : 0);
                hash.Append(ref point.position);
                hash.Append(ref point.tangent1);
                hash.Append(ref point.tangent2);
                hash.Append(ref constraints);
                hash.Append(ref point.radius);
            }
        }

        public Vector2 Center
        {
            get
            {
                var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                for (int i = 0; i < controlPoints.Length; i++)
                {
                    var position = controlPoints[i].position;
                    min.x = Mathf.Min(min.x, position.x);
                    min.y = Mathf.Min(min.y, position.y);
                    
                    max.x = Mathf.Max(max.x, position.x);
                    max.y = Mathf.Max(max.y, position.y);
                }
                return (max + min) * 0.5f;
            }
            set
            {
                var realCenter = Center;
                if (realCenter == value)
                    return;

                for (int i = 0; i < controlPoints.Length; i++)
                {
                    var position = controlPoints[i].position;
                    position -= realCenter;
                    position += value;
                    controlPoints[i].position = position;
                }
            }
        }
    }

    [Serializable]
    public class Curve2DSelection
    {
        public void Clear()
        {
            selectedPoints = null;
        }
        
        public void SelectAll(int length)
        {
            selectedPoints = new bool[length];
            for (int i = 0; i < length; i++)
                selectedPoints[i] = true;
        }

        public bool[]					selectedPoints;
    }
}
