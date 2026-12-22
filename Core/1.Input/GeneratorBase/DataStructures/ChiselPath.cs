using System;
using System.Linq;

using UnityEngine;

namespace Chisel.Core
{
    [Serializable]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselPath
    {
        const int kLatestVersion = 2;
        [UnityEngine.SerializeField, UnityEngine.HideInInspector] int version = 0;

        // saved before points had one scale (version 2), their scales are reset once (UpgradeIfNecessary)
        public ChiselPath() { }

        public ChiselPath(ChiselPath other)
        {
            this.segments      = other.segments.ToArray();
            this.version       = other.version;
            this.closed        = other.closed;
            this.curveSegments = other.curveSegments;
            this.smoothCurves  = other.smoothCurves;
            this.stepDegrees   = other.stepDegrees;
            this.beforeStart   = other.beforeStart;
            this.afterEnd      = other.afterEnd;
        }

        // the points as they are
        public ChiselPath(ChiselPathPoint[] points)
        {
            this.segments = points.ToArray();
            this.version  = kLatestVersion;
        }

        public ChiselPathPoint[]  segments;

        // the last point goes on to the first
        public bool closed;

        // An open path's points before its first point and after its last, as offsets from them, that make nothing: the
        // shape's plane at an end is halfway between the way the path comes from the one and goes on to the other. None:
        // straight on
        [Tooltip("Where the path would come from before its first point (from that point): its start faces halfway between that and its first segment; none, across its first segment")]
        [DistanceValue] public Vector3 beforeStart;
        [Tooltip("Where the path would go on to after its last point (from that point): its end faces halfway between its last segment and that; none, across its last segment")]
        [DistanceValue] public Vector3 afterEnd;

        [Tooltip("The steps each curved segment is cut into; with Smooth Curves, and for a straight segment that rolls the shape, the most it is cut into")]
        [Range(1, ChiselPathBlob.kMaxCurveSteps)] public int curveSegments = ChiselPathBlob.kDefaultCurveSteps;
        [Tooltip("Cut each curved segment into as many steps as it turns, one for each Step Degrees, instead of exactly Curve Segments")]
        public bool smoothCurves;
        [Tooltip("How far a step may turn the shape, in degrees, along a smooth curve or a straight segment that rolls it")]
        [Range(ChiselPathBlob.kMinStepDegrees, ChiselPathBlob.kMaxStepDegrees)] public float stepDegrees = ChiselPathBlob.kDefaultStepDegrees;

        /// <summary>How the path is cut into steps</summary>
        public ChiselPathBlob.Stepping Stepping => new(curveSegments, smoothCurves, stepDegrees);

        // What it is, for the input hash of what is made of it
        public void AppendTo(ref Hash128 hash)
        {
            var count = segments?.Length ?? 0;
            hash.Append(ref version);
            hash.Append(ref closed);
            hash.Append(ref beforeStart);
            hash.Append(ref afterEnd);
            hash.Append(ref curveSegments);
            hash.Append(ref smoothCurves);
            hash.Append(ref stepDegrees);
            hash.Append(ref count);
            if (count > 0)
                hash.Append(segments);
        }

        public readonly static ChiselPath Default = new( new[]
        {
            new ChiselPathPoint(Vector3.zero),
            new ChiselPathPoint(ChiselPathPoint.DefaultDirection)
        });


		public void UpgradeIfNecessary()
        {
            if (version == kLatestVersion)
                return;

            version = kLatestVersion;
            if (this.segments == null ||
                this.segments.Length == 0)
                return;

            for (int i = 0; i < this.segments.Length; i++)
                this.segments[i].scale = 1;
        }

        /// <summary>The segments from each point to the next, and from the last to the first when closed (with more than
        /// two points)</summary>
        public int SegmentCount => closed && segments.Length > 2 ? segments.Length : segments.Length - 1;

        /// <summary>Whether a segment comes into the point, and whether one goes on from it</summary>
        public bool HasSegmentIn(int index)  => index > 0 || (closed && segments.Length > 2);
        public bool HasSegmentOut(int index) => index < segments.Length - 1 || (closed && segments.Length > 2);

        // An AutoSmooth point's tangents: along the line from the point before it to the one after it, a sixth of it each
        // way (as a Catmull-Rom curve through the points has them); at an end of an open path, a third of the way to its
        // one neighbour
        const float kAutoSmoothTension = 1f / 6f;

        /// <summary>The tangents the curve goes along at a point: a Linear point has none, an AutoSmooth one's are made
        /// from its neighbours</summary>
        public void GetTangents(int index, out Vector3 tangentIn, out Vector3 tangentOut)
        {
            var point = segments[index];
            switch (point.tangentMode)
            {
                case ChiselPathTangentMode.Linear:
                {
                    tangentIn = tangentOut = Vector3.zero;
                    return;
                }
                case ChiselPathTangentMode.AutoSmooth:
                {
                    AutoTangents(index, out tangentIn, out tangentOut);
                    return;
                }
                default:
                {
                    tangentIn  = point.tangentIn;
                    tangentOut = point.tangentOut;
                    return;
                }
            }
        }

        void AutoTangents(int index, out Vector3 tangentIn, out Vector3 tangentOut)
        {
            var count    = segments.Length;
            var position = segments[index].position;
            var hasPrev  = HasSegmentIn(index);
            var hasNext  = HasSegmentOut(index);
            var prev     = hasPrev ? segments[(index + count - 1) % count].position : position;
            var next     = hasNext ? segments[(index + 1) % count].position : position;
            if (hasPrev && hasNext)
            {
                tangentOut = (next - prev) * kAutoSmoothTension;
                tangentIn  = -tangentOut;
            } else
            {
                tangentOut = hasNext ? (next - position) / 3 : Vector3.zero;
                tangentIn  = hasPrev ? (prev - position) / 3 : Vector3.zero;
            }
        }

        /// <summary>A point as the path goes through it: an AutoSmooth one with the tangents made for it</summary>
        internal ChiselPathPoint Facing(int index)
        {
            var point = segments[index];
            GetTangents(index, out point.tangentIn, out point.tangentOut);
            return point;
        }

        /// <summary>The control points of the segment from point segment to the next, and whether it is curved: a curve
        /// leaves and reaches its points along their tangents</summary>
        public bool GetCurve(int segment, out Vector3 p0, out Vector3 p1, out Vector3 p2, out Vector3 p3)
        {
            var a = Facing(segment);
            var b = Facing((segment + 1) % segments.Length);
            p0 = a.position;
            p3 = b.position;
            p1 = p0 + a.tangentOut;
            p2 = p3 + b.tangentIn;
            return a.tangentOut.sqrMagnitude > 0 || b.tangentIn.sqrMagnitude > 0;
        }

        /// <summary>How the shape is turned at a point, its roll included: x along the shape's x, y the way the point's
        /// plane faces, z along the shape's y</summary>
        public Quaternion OrientationAt(int index)
        {
            return Quaternion.Inverse(ChiselPathBlob.Resolve(this, withRoll: true)[index].rotation) * Quaternion.LookRotation(Vector3.up);
        }

        /// <summary>A point's tangent mode set: a point without tangents of its own (Linear, AutoSmooth) that is given
        /// them starts with the ones AutoSmooth makes</summary>
        public void SetTangentMode(int index, ChiselPathTangentMode mode)
        {
            var point = segments[index];
            var hasOwn = point.tangentMode != ChiselPathTangentMode.Linear && point.tangentMode != ChiselPathTangentMode.AutoSmooth;
            var getsOwn = mode != ChiselPathTangentMode.Linear && mode != ChiselPathTangentMode.AutoSmooth;
            if (getsOwn && !hasOwn)
                AutoTangents(index, out point.tangentIn, out point.tangentOut);
            point.SetTangentMode(mode);
            segments[index] = point;
        }

        /// <summary>A tangent (side 0: in, 1: out) of a point set, the other kept with it as its mode says; an AutoSmooth
        /// point keeps its made tangents, in line (Continuous)</summary>
        public void SetTangent(int index, int side, Vector3 value)
        {
            var point = segments[index];
            if (point.tangentMode == ChiselPathTangentMode.AutoSmooth)
            {
                GetTangents(index, out point.tangentIn, out point.tangentOut);
                point.tangentMode = ChiselPathTangentMode.Continuous;
            }
            point.SetTangent(side, value);
            segments[index] = point;
        }

        // de Casteljau: the curve split at t, its point there, and the control points of the halves on either side of it
        static Vector3 Split(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t, out Vector3 q0, out Vector3 r0, out Vector3 r1, out Vector3 q2)
        {
            q0 = Vector3.Lerp(p0, p1, t);
            var q1 = Vector3.Lerp(p1, p2, t);
            q2 = Vector3.Lerp(p2, p3, t);
            r0 = Vector3.Lerp(q0, q1, t);
            r1 = Vector3.Lerp(q1, q2, t);
            return Vector3.Lerp(r0, r1, t);
        }

        /// <summary>Where the segment from point segment to the next is at t</summary>
        public Vector3 PositionOn(int segment, float t)
        {
            GetCurve(segment, out var p0, out var p1, out var p2, out var p3);
            return Split(p0, p1, p2, p3, t, out _, out _, out _, out _);
        }

        // how much of the segment's length is before t
        float LengthBefore(int segment, float t)
        {
            const int kSamples = 64;
            float before = 0, after = 0;
            var from = PositionOn(segment, 0);
            for (int n = 1; n <= 2 * kSamples; n++)
            {
                var to = PositionOn(segment, n <= kSamples ? t * n / kSamples : Mathf.Lerp(t, 1, (n - kSamples) / (float)kSamples));
                if (n <= kSamples) before += Vector3.Distance(from, to);
                else               after  += Vector3.Distance(from, to);
                from = to;
            }
            return before + after > 0 ? before / (before + after) : t;
        }

        /// <summary>A point put into the segment from point segment to the next, t along it, the path kept as it was: a
        /// curved segment is split there (the tangents of the points at its ends shortened to the halves), a straight one
        /// gets a point sized and rolled as the segment is there. Returns the new point's index</summary>
        public int InsertPoint(int segment, float t)
        {
            var count = segments.Length;
            var next  = (segment + 1) % count;
            var a = segments[segment];
            var b = segments[next];
            var inserted = new ChiselPathPoint(Vector3.Lerp(a.position, b.position, t), Mathf.Lerp(a.scale, b.scale, t)) { roll = Mathf.Lerp(a.roll, b.roll, t) };

            if (GetCurve(segment, out var p0, out var p1, out var p2, out var p3))
            {
                // the roll and size change evenly along the curve
                var along = LengthBefore(segment, t);
                inserted.roll  = Mathf.Lerp(a.roll, b.roll, along);
                inserted.scale = Mathf.Lerp(a.scale, b.scale, along);
                // the points at its ends, and their tangents on the other side, as the path has them
                a = Facing(segment);
                b = Facing(next);
                inserted.position    = Split(p0, p1, p2, p3, t, out var q0, out var r0, out var r1, out var q2);
                inserted.tangentIn   = r0 - inserted.position;
                inserted.tangentOut  = r1 - inserted.position;
                inserted.tangentMode = ChiselPathTangentMode.Continuous;
                a = Shortened(a, a.tangentIn, q0 - a.position);
                b = Shortened(b, q2 - b.position, b.tangentOut);
            }

            var points = new ChiselPathPoint[count + 1];
            System.Array.Copy(segments, 0, points, 0, segment + 1);
            System.Array.Copy(segments, segment + 1, points, segment + 2, count - segment - 1);
            points[segment]     = a;
            points[segment + 1] = inserted;
            if (next != 0) points[segment + 2] = b;
            else           points[0] = b;
            segments = points;
            return segment + 1;
        }

        // a point at the end of a split segment: its tangents as they were (made ones kept), the one along the segment
        // shortened, which leaves them in line at most. A Linear one keeps the one the curve had there (GetCurve)
        static ChiselPathPoint Shortened(ChiselPathPoint point, Vector3 tangentIn, Vector3 tangentOut)
        {
            point.tangentIn  = tangentIn;
            point.tangentOut = tangentOut;
            if (point.tangentMode == ChiselPathTangentMode.Linear)
                point.tangentMode = ChiselPathTangentMode.Broken;
            if (point.tangentMode == ChiselPathTangentMode.AutoSmooth ||
                point.tangentMode == ChiselPathTangentMode.Mirrored)
                point.tangentMode = ChiselPathTangentMode.Continuous;
            return point;
        }

        /// <summary>The way an open path's end (its first point, atStart) faces outward, as the shape there does</summary>
        public Vector3 EndDirection(bool atStart)
        {
            var resolved = ChiselPathBlob.Resolve(this, withRoll: false);
            var end      = resolved[atStart ? 0 : resolved.Length - 1];
            var faces    = (Vector3)Unity.Mathematics.math.rotate(Unity.Mathematics.math.inverse(end.rotation), new Unity.Mathematics.float3(0, 0, -1));
            return atStart ? -faces.normalized : faces.normalized;
        }

        /// <summary>Where an open path's point before its start (atStart) or after its end is: where it was put, or while
        /// none was, straight on as far from the end as the neighbouring point is</summary>
        public Vector3 PointPastEnd(bool atStart)
        {
            var index  = atStart ? 0 : segments.Length - 1;
            var offset = atStart ? beforeStart : afterEnd;
            var end    = segments[index].position;
            if (offset != Vector3.zero)
                return end + offset;
            var distance = Vector3.Distance(end, segments[atStart ? 1 : index - 1].position);
            return end + EndDirection(atStart) * distance;
        }

        /// <summary>An open path's point before its start (atStart) or after its end put at position; on the end itself,
        /// none</summary>
        public void SetPointPastEnd(bool atStart, Vector3 position)
        {
            var offset = position - segments[atStart ? 0 : segments.Length - 1].position;
            if (offset.magnitude < ChiselGeneratorLimits.kMinSize)
                offset = Vector3.zero;
            if (atStart) beforeStart = offset;
            else         afterEnd    = offset;
        }

        /// <summary>A point added on an open path's end (its first point, atStart), to be dragged out from it: sized and
        /// rolled as that end is, straight. Returns its index, or -1 for a closed path, which has no ends</summary>
        public int Extend(bool atStart)
        {
            if (closed || segments.Length < 2)
                return -1;
            var count = segments.Length;
            var end   = Facing(atStart ? 0 : count - 1);
            var added = new ChiselPathPoint(end.position, end.scale) { roll = end.roll };
            var points = new ChiselPathPoint[count + 1];
            System.Array.Copy(segments, 0, points, atStart ? 1 : 0, count);
            var index = atStart ? 0 : count;
            points[index] = added;
            segments = points;
            return index;
        }

        /// <summary>A point's tangent mode cycled, as a 2D shape's point's is when clicked: Linear, Mirrored, Broken and
        /// back; an end of an open path, with only one tangent, from Linear to Broken and back. A mode only set in the
        /// inspector goes on to Broken</summary>
        public void CycleTangentMode(int index)
        {
            var isEnd = !HasSegmentIn(index) || !HasSegmentOut(index);
            var mode = segments[index].tangentMode switch
            {
                ChiselPathTangentMode.Linear => isEnd ? ChiselPathTangentMode.Broken : ChiselPathTangentMode.Mirrored,
                ChiselPathTangentMode.Broken => ChiselPathTangentMode.Linear,
                _                            => isEnd ? ChiselPathTangentMode.Linear : ChiselPathTangentMode.Broken
            };
            SetTangentMode(index, mode);
        }

        /// <summary>Where a point added at an end (from), dragged to position, goes: only forward, the way the end faces
        /// (direction), so dragged back it stops on the end</summary>
        public static Vector3 ForwardOnly(Vector3 from, Vector3 direction, Vector3 position)
        {
            return Vector3.Dot(position - from, direction) < 0 ? from : position;
        }

        // a point no further from its neighbour than this is on it: the smallest size, as far as one dropped on it is put
        const float kOnNeighbourDistance = ChiselGeneratorLimits.kMinSize * 1.001f;

        /// <summary>A point taken out of the path when it's on a point next to it (as one added at an end and not dragged
        /// out from it is), when at least two are left</summary>
        public bool RemoveIfOnNeighbour(int index)
        {
            if (index < 0 || index >= segments.Length || segments.Length <= 2)
                return false;
            var position = segments[index].position;
            var onPrevious = HasSegmentIn(index)  && Vector3.Distance(position, segments[(index + segments.Length - 1) % segments.Length].position) <= kOnNeighbourDistance;
            var onNext     = HasSegmentOut(index) && Vector3.Distance(position, segments[(index + 1) % segments.Length].position) <= kOnNeighbourDistance;
            return (onPrevious || onNext) && RemovePoint(index);
        }

        /// <summary>Points taken out of the path, when at least two are left</summary>
        public bool RemovePoints(System.Collections.Generic.IReadOnlyCollection<int> indices)
        {
            var removed = new bool[segments.Length];
            var count = 0;
            foreach (var index in indices)
            {
                if (index < 0 || index >= segments.Length || removed[index])
                    continue;
                removed[index] = true;
                count++;
            }
            if (count == 0 || segments.Length - count < 2)
                return false;
            var points = new ChiselPathPoint[segments.Length - count];
            for (int i = 0, n = 0; i < segments.Length; i++)
            {
                if (!removed[i])
                    points[n++] = segments[i];
            }
            segments = points;
            return true;
        }

        /// <summary>A point taken out of the path, if it has more than two</summary>
        public bool RemovePoint(int index)
        {
            if (segments.Length <= 2 || index < 0 || index >= segments.Length)
                return false;
            var points = new ChiselPathPoint[segments.Length - 1];
            System.Array.Copy(segments, 0, points, 0, index);
            System.Array.Copy(segments, index + 1, points, index, segments.Length - index - 1);
            segments = points;
            return true;
        }
	}


	/// <summary>How the tangents of a point of a path go together (as Unity Splines' tangent modes)</summary>
	public enum ChiselPathTangentMode
	{
		Linear,         // no tangents: the segments on either side are straight
		AutoSmooth,     // tangents made from the points before and after it, so the path curves through it
		Mirrored,       // one tangent the other the other way round, the same length
		Continuous,     // in line, each its own length
		Broken          // each its own
	}

	[Serializable]
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	public struct ChiselPathPoint
	{
		static Vector3 kDefaultDirection = Vector3.up;
		public static Vector3 DefaultDirection { get { return kDefaultDirection; } }

		public ChiselPathPoint(Vector3 position, float scale = 1)
		{
			this.position = position;
			this.scale = scale;
			this.tangentIn = Vector3.zero;
			this.tangentOut = Vector3.zero;
			this.tangentMode = ChiselPathTangentMode.Linear;
			this.roll = 0;
		}

		[PositionValue] public Vector3 position;
		// how large the shape is here
		[ScaleValue] public float scale;
		// from the point towards the one before it and the one after it, as offsets; a segment is straight when the
		// tangents of the points at either end of it towards each other are both none
		[DistanceValue] public Vector3 tangentIn;
		[DistanceValue] public Vector3 tangentOut;
		public ChiselPathTangentMode tangentMode;
		// how far the shape is rolled round the way the path goes here, in degrees, from how the path brings it there
		[AngleValue] public float roll;

		/// <summary>A tangent (0: in, 1: out) set, the other kept with it as its mode says; a point without tangents
		/// (Linear, or AutoSmooth, whose tangents are made) gets them, broken</summary>
		public void SetTangent(int index, Vector3 value)
		{
			if (tangentMode == ChiselPathTangentMode.Linear || tangentMode == ChiselPathTangentMode.AutoSmooth)
				tangentMode = ChiselPathTangentMode.Broken;
			var other = index == 0 ? tangentOut : tangentIn;
			switch (tangentMode)
			{
				case ChiselPathTangentMode.Mirrored:   other = -value; break;
				case ChiselPathTangentMode.Continuous: other = value.sqrMagnitude > 0 ? -value.normalized * other.magnitude : other; break;
			}
			if (index == 0) { tangentIn = value; tangentOut = other; }
			else            { tangentOut = value; tangentIn = other; }
		}

		/// <summary>The tangents put together as the mode says: Linear has none, Mirrored and Continuous are in line</summary>
		public void SetTangentMode(ChiselPathTangentMode mode)
		{
			tangentMode = mode;
			switch (mode)
			{
				case ChiselPathTangentMode.Linear:
				case ChiselPathTangentMode.AutoSmooth: tangentIn = Vector3.zero; tangentOut = Vector3.zero; break;
				case ChiselPathTangentMode.Mirrored:   tangentIn = -tangentOut; break;
				case ChiselPathTangentMode.Continuous: tangentIn = tangentOut.sqrMagnitude > 0 ? -tangentOut.normalized * tangentIn.magnitude : tangentIn; break;
			}
		}
	}
}
