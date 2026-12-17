using System;
using System.Linq;
using UnityEngine;

namespace Chisel.Core
{

    [Serializable]
    public enum ControlPointConstraint
    {
        Straight,   // Tangents are ignored (straight lines)
        Broken,     // Both tangents can go in different directions and there will be a break in the curvature
        Mirrored,   // Both tangents are aligned and mirror each other
        Rounded     // No tangents: the corner is cut by an arc of a circle of the point's radius, which meets both sides along them
    }
    
    [Serializable]
    public struct CurveControlPoint2D
    {
        public CurveControlPoint2D(Vector2 position) { this.position = position; this.tangent1 = Vector2.zero; this.tangent2 = Vector2.zero; constraint1 = ControlPointConstraint.Straight; constraint2 = ControlPointConstraint.Straight; smoothSide = false; radius = 0; radiusHandle = 0; }
        public CurveControlPoint2D(float x, float y) { this.position = new Vector2(x,y); this.tangent1 = Vector2.zero; this.tangent2 = Vector2.zero; constraint1 = ControlPointConstraint.Straight; constraint2 = ControlPointConstraint.Straight; smoothSide = false; radius = 0; radiusHandle = 0; }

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

        // The points with a new one at position, on the side from point side to the next, which it splits (the last
        // side's goes first): both halves are smooth when the side was
        public static CurveControlPoint2D[] InsertedOnSide(CurveControlPoint2D[] points, int side, Vector2 position)
        {
            var inserted = new CurveControlPoint2D[points.Length + 1];
            var at = (side + 1) % points.Length;
            Array.Copy(points, 0, inserted, 0, at);
            inserted[at] = new CurveControlPoint2D(position) { smoothSide = points[side].smoothSide };
            Array.Copy(points, at, inserted, at + 1, points.Length - at);
            return inserted;
        }

        // For each side of after, the side of points it is part of, when after is points with one point put on a side
        // (InsertedOnSide): the two sides next to the new point both have the side it split. Null when after isn't that.
        public static int[] SidesAfterInserting(CurveControlPoint2D[] points, CurveControlPoint2D[] after)
        {
            if (points == null || after == null || points.Length < 2 || after.Length != points.Length + 1)
                return null;
            var count = points.Length;
            var at    = 0;
            while (at < count && Same(points[at], after[at]))
                at++;
            for (int i = at; i < count; i++)
            {
                if (!Same(points[i], after[i + 1]))
                    return null;
            }
            var sides = new int[count + 1];
            for (int s = 0; s <= count; s++)
                sides[s] = s < at ? s : s - 1;
            var split = (at + count - 1) % count;
            sides[at] = split;
            sides[(at + count) % (count + 1)] = split;
            return sides;
        }

        static bool Same(in CurveControlPoint2D a, in CurveControlPoint2D b)
        {
            return a.position.Equals(b.position) && a.tangent1.Equals(b.tangent1) && a.tangent2.Equals(b.tangent2) &&
                   a.constraint1 == b.constraint1 && a.constraint2 == b.constraint2 && a.smoothSide == b.smoothSide && a.radius.Equals(b.radius);
        }
    }


    [Serializable]
    public class Curve2D
    {
        public Curve2D() { }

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
        public Curve2D(bool closed, params CurveControlPoint2D[] controlPoints) { this.closed = closed; this.controlPoints = controlPoints.ToArray(); }
        public Curve2D(params CurveControlPoint2D[] controlPoints) { this.closed = true; this.controlPoints = controlPoints.ToArray(); }
        public Curve2D(Curve2D other) { this.closed = other.closed; this.controlPoints = other.controlPoints.ToArray(); }

        public bool						closed			= false;
        public CurveControlPoint2D[]	controlPoints	= new CurveControlPoint2D[0];

        // What it is, for the input hash of what is made of it
        public void AppendTo(ref Hash128 hash)
        {
            var isClosed = closed ? 1 : 0;
            var count    = controlPoints?.Length ?? 0;
            hash.Append(ref isClosed);
            hash.Append(ref count);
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
