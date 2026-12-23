using System;
using System.Collections.Generic;

using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    public enum LineMode
    {
        ZTest,
        NoZTest,
    }

    public interface IChiselHandleRenderer
    {
        Matrix4x4 matrix { get; set; }
        Matrix4x4 inverseMatrix { get; }
        Color color { get; set; }
        bool disabled { get; }
        bool backfaced { get; set; }
        bool IsIn2DMode { get; }

        Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced);

        void RenderBox(Bounds bounds);
        void RenderBoxMeasurements(Bounds bounds);
        void RenderCylinder(Bounds bounds, int segments);
        void RenderDistanceMeasurement(Vector3 from, Vector3 to);
        // a direction keeps it off the two points, the same on screen
        void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null, Vector3 offsetDirection = default);
        // with a second length on a line under the first in its label
        void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName);
        // a text in the scene, next to a point on the side it's put toward
        void RenderLabel(Vector3 position, Vector3 toward, string text);
        void RenderShape(Curve2D shape, float height);

        void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);
        void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f);

        /// <summary>A line on a side of a shape that faces outward, drawn only where that side faces the camera</summary>
        void DrawFrontFacingLine(Vector3 from, Vector3 to, Vector3 outward, LineMode lineMode, float thickness, float dashSize)
        {
            var camera = Camera.current;
            if (camera != null)
            {
                var view = camera.orthographic ? -inverseMatrix.MultiplyVector(camera.transform.forward)
                                               : inverseMatrix.MultiplyPoint(camera.transform.position) - from;
                if (math.dot((float3)view, (float3)outward) <= 0)
                    return;
            }
            DrawLine(from, to, lineMode, thickness, dashSize);
        }

        /// <summary>What draw draws for definition. A renderer can keep the lines it drew, for as long as the definition's
        /// input hash and the renderer's color stay the same, and draw them again all at once; draw has to depend on nothing
        /// else, and the same draw is the same instance every time (a lambda that captures nothing)</summary>
        void DrawCachedOutline<T>(T definition, Action<IChiselHandleRenderer, T> draw) where T : class, IChiselNodeGenerator
        {
            draw(this, definition);
        }
    }

    public static class IChiselHandleRendererExtensions
	{

		public static bool DoBoundsHandle(this IChiselHandles handles, ref MinMaxAABB box, Vector3? snappingSteps = null, string undoMessage = null)
		{
			var bounds = box.ToBounds();
			var result = handles.DoBoundsHandle(ref bounds, snappingSteps, undoMessage);
			box = bounds.ToMinMaxAABB();
			return result;
		}

		public static bool DoTurnHandle(this IChiselHandles handles, ref MinMaxAABB box, string undoMessage = null)
		{
			var bounds = box.ToBounds();
			var result = handles.DoTurnHandle(ref bounds, undoMessage);
			box = bounds.ToMinMaxAABB();
			return result;
		}

		public static bool DoBoxMeasurements(this IChiselHandles handles, ref MinMaxAABB box, string undoMessage = null)
		{
			var bounds = box.ToBounds();
			if (!handles.DoBoxMeasurements(ref bounds, undoMessage))
				return false;
			box = bounds.ToMinMaxAABB();
			return true;
		}

		// A circle's diameter, along a line off it so it isn't in front of the shape; can be typed in. A bottom circle has it on
		// the side nearest the camera looking down on the circle and furthest looking up at it, a top circle the reverse
		public static void DoDiameterMeasurement(this IChiselHandles handles, ref float diameter, Vector3 center, bool isTop, string name = "Diameter")
		{
			var camera = Camera.current;
			if (camera == null || diameter <= 0)
				return;
			var toCamera = camera.orthographic ? -handles.inverseMatrix.MultiplyVector(camera.transform.forward)
			                                   : handles.inverseMatrix.MultiplyPoint(camera.transform.position) - center;
			var lookingDown = toCamera.y >= 0;
			toCamera.y = 0;
			var distance = camera.orthographic ? float.PositiveInfinity : toCamera.magnitude;
			toCamera = toCamera.sqrMagnitude > 1e-8f ? toCamera.normalized : Vector3.forward;
			var onFarSide = lookingDown == isTop;
			if (onFarSide)
				toCamera = -toCamera;
			var radius   = diameter * 0.5f;
			var nearest  = center + toCamera * radius;
			var awayFrom = (toCamera + (isTop ? Vector3.up : Vector3.down)).normalized;
			var along    = Vector3.Cross(Vector3.up, toCamera);
			// on the far side as wide as the circle looks: its ends on the lines from the camera that just touch the circle, on
			// the horizon
			var halfWidth = radius;
			if (onFarSide && !float.IsInfinity(distance) && distance > radius)
			{
				var touchSide = radius * Mathf.Sqrt(1 - (radius * radius) / (distance * distance));
				var touchAt   = (radius * radius) / distance;
				halfWidth     = touchSide * (distance + radius) / (distance - touchAt);
			}
			handles.DoDistanceMeasurement(ref diameter, nearest - along * halfWidth, nearest + along * halfWidth, "Change Diameter", offsetDirection: awayFrom, name: name);
		}

		// One diameter for a cylinder's two circles of the same size: on the one nearest the camera, or the bottom one with the
		// camera in between them; or, when asked, with the camera past either, the one furthest from it
		public static void DoDiameterMeasurement(this IChiselHandles handles, ref float diameter, Vector3 topCenter, Vector3 bottomCenter, bool furthest = false, string name = "Diameter")
		{
			var camera = Camera.current;
			if (camera == null || diameter <= 0)
				return;
			var cameraY = handles.inverseMatrix.MultiplyPoint(camera.transform.position).y;
			var aboveTop    = cameraY > topCenter.y;
			var belowBottom = cameraY < bottomCenter.y;
			var useTop      = furthest ? belowBottom : aboveTop;
			handles.DoDiameterMeasurement(ref diameter, useTop ? topCenter : bottomCenter, useTop, name);
		}

		// The height of something round, along its outline on the right as seen from the camera, just outside it; can be typed in
		public static bool DoHeightMeasurement(this IChiselHandles handles, ref float height, Vector3 bottomCenter, Vector3 topCenter, float radius, string undoMessage = "Change Height")
		{
			var camera = Camera.current;
			if (camera == null || radius <= 0)
				return false;
			var middle   = (bottomCenter + topCenter) * 0.5f;
			var toCamera = camera.orthographic ? -handles.inverseMatrix.MultiplyVector(camera.transform.forward)
			                                   : handles.inverseMatrix.MultiplyPoint(camera.transform.position) - middle;
			toCamera.y = 0;
			var distance = camera.orthographic ? float.PositiveInfinity : toCamera.magnitude;
			toCamera = toCamera.sqrMagnitude > 1e-8f ? toCamera.normalized : Vector3.forward;
			var side = Vector3.Cross(Vector3.up, toCamera);
			if (Vector3.Dot(side, handles.inverseMatrix.MultiplyVector(camera.transform.right)) < 0)
				side = -side;
			// where the line from the camera just touches the circle
			var outline = side * radius;
			if (!float.IsInfinity(distance) && distance > radius)
				outline = toCamera * (radius * radius / distance) + side * (radius * Mathf.Sqrt(1 - (radius * radius) / (distance * distance)));
			var from = new Vector3(bottomCenter.x + outline.x, bottomCenter.y, bottomCenter.z + outline.z);
			var to   = new Vector3(bottomCenter.x + outline.x, topCenter.y,    bottomCenter.z + outline.z);
			return handles.DoDistanceMeasurement(ref height, from, to, undoMessage, offsetDirection: new Vector3(outline.x, 0, outline.z).normalized, name: "Height");
		}

		/// <summary>The height from a bottom to a top after their handles were dragged; false when it would be flat (less
		/// than ChiselGeneratorLimits.kMinSize either way), which isn't taken: a drag that did that is refused</summary>
		public static bool TryGetHeight(this IChiselHandles handles, float bottom, float top, bool dragged, out float height)
		{
			height = top - bottom;
			if (math.abs(height) >= ChiselGeneratorLimits.kMinSize)
				return true;
			if (dragged)
				handles.RefuseChange();
			return false;
		}

		// the difference in width and depth, in meters, that something round can have from where its sides were drawn
		const float kRoundTolerance = 1e-4f;

		/// <summary>Whether something of this size is as deep as it is wide: then it has a diameter</summary>
		public static bool IsRound(Vector3 size) { return math.abs(math.abs(size.x) - math.abs(size.z)) <= kRoundTolerance; }

		/// <summary>The sizes of something round the up axis that fills a box: its diameter and its height, or of a ball
		/// (isSphere, as high as it's wide) its diameter alone. The lengths of the box when it isn't as deep as it is wide.
		/// Each can be typed in; only the box's size is changed then.</summary>
		public static bool DoRoundMeasurements(this IChiselHandles handles, ref Bounds box, bool isSphere = false, string diameterName = "Diameter")
		{
			if (!IsRound(box.size))
				return handles.DoBoxMeasurements(ref box);
			var size     = (Vector3)math.abs(box.size);
			var isBall   = isSphere && math.abs(size.y - size.x) <= kRoundTolerance;
			var bottom   = box.center - new Vector3(0, size.y * 0.5f, 0);
			var top      = box.center + new Vector3(0, size.y * 0.5f, 0);
			var diameter = size.x;
			handles.DoDiameterMeasurement(ref diameter, top, bottom, name: diameterName);
			if (diameter != size.x)
			{
				box.size = new Vector3(diameter, isBall ? diameter : size.y, diameter);
				return true;
			}
			var height = size.y;
			if (isBall || height == 0 || !handles.DoHeightMeasurement(ref height, bottom, top, size.x * 0.5f))
				return false;
			box.size = new Vector3(size.x, height, size.z);
			return true;
		}

		// Whether a side of a flat convex loop at an end of a shape is behind where the loop's outline turns, seen from inside
		// the shape: past the end's plane on the side away from outward
		public static bool IsEdgeBehind(this IChiselHandles handles, Vector3 from, Vector3 to, Vector3 center, Vector3 outward)
		{
			var camera = Camera.current;
			if (camera == null || outward == Vector3.zero)
				return false;
			outward = outward.normalized;
			Vector3 onPlane;
			if (camera.orthographic)
			{
				var view = handles.inverseMatrix.MultiplyVector(camera.transform.forward);
				if (Vector3.Dot(view, outward) <= 0)
					return false;
				var flat = -view - outward * Vector3.Dot(-view, outward);
				if (flat.sqrMagnitude < 1e-8f)
					return false;
				onPlane = center + flat.normalized * 1e6f;
			} else
			{
				var cameraPosition = handles.inverseMatrix.MultiplyPoint(camera.transform.position);
				var height = Vector3.Dot(cameraPosition - center, outward);
				if (height >= 0)
					return false;
				onPlane = cameraPosition - outward * height;
			}
			var middle = (from + to) * 0.5f;
			var side   = Vector3.Cross(to - from, outward);
			if (Vector3.Dot(side, middle - center) < 0)
				side = -side;
			return Vector3.Dot(onPlane - middle, side) <= 0;
		}

		// The two points on a flat circle around the up axis where the lines from the camera just touch it
		public static bool TryGetHorizonPoints(this IChiselHandles handles, Vector3 center, float radius, out Vector3 left, out Vector3 right)
		{
			left = right = center;
			if (radius <= 0)
				return false;
			return TryGetHorizonPoints(handles, center, radius, out left, out right, out _);
		}

		// The same, also for a circle without a size: both points on its center. side: across the view, from left to right
		public static bool TryGetHorizonPoints(this IChiselHandles handles, Vector3 center, float radius, out Vector3 left, out Vector3 right, out Vector3 side)
		{
			left = right = center;
			side = Vector3.zero;
			var camera = Camera.current;
			if (camera == null)
				return false;
			var toCamera = camera.orthographic ? -handles.inverseMatrix.MultiplyVector(camera.transform.forward)
			                                   : handles.inverseMatrix.MultiplyPoint(camera.transform.position) - center;
			return HorizonPoints(center, radius, toCamera, camera.orthographic, out left, out right, out side);
		}

		// The horizon points of a circle round the up axis, seen from toCamera (a point's offset from center, or for an
		// orthographic camera the way back along its view)
		public static bool HorizonPoints(Vector3 center, float radius, Vector3 toCamera, bool orthographic, out Vector3 left, out Vector3 right, out Vector3 side)
		{
			left = right = center;
			side = Vector3.zero;
			if (radius < 0)
				return false;
			toCamera.y = 0;
			var distance = orthographic ? float.PositiveInfinity : toCamera.magnitude;
			if (toCamera.sqrMagnitude < 1e-8f || distance <= radius)
				return false;
			toCamera.Normalize();
			side       = Vector3.Cross(Vector3.up, toCamera);
			var toward = float.IsInfinity(distance) ? 0 : radius * radius / distance;
			var across = float.IsInfinity(distance) ? radius : radius * Mathf.Sqrt(1 - (radius * radius) / (distance * distance));
			left  = center + toCamera * toward - side * across;
			right = center + toCamera * toward + side * across;
			return true;
		}

		/// <summary>The most lines HorizonLines finds: two ellipses have no more tangents in common</summary>
		public const int kMaxHorizonLines = 4;

		/// <summary>The lines from bottom to top on the horizon of the sides of a cylinder, cone or frustum round the up axis:
		/// its ends are ellipses around bottom and top, their radii along x and z (zero for a cone's tip). Returns how many
		/// lines it put in from (on the bottom) and to (on the top): most often two, none when only an end is seen or from
		/// inside, and up to kMaxHorizonLines when its ends are seen crossing each other.</summary>
		/// <param name="camera">where the camera is or, orthographic, the way it looks</param>
		public static int HorizonLines(Vector3 bottom, float2 bottomRadii, Vector3 top, float2 topRadii, Vector3 camera, bool orthographic, Span<Vector3> from, Span<Vector3> to)
		{
			const int kSteps       = 72;
			const int kBisections  = 24;
			var height = top.y - bottom.y;
			if (height == 0)
				return 0;

			// A plane through the camera that touches both ends has the horizon between where it touches them. Facing along
			// angle seen from above, it touches both at the height of the camera that far out from the axis: as far as the
			// two ends reach that way, carried on to that height
			float2 position;
			float  bottomPart, topPart;
			if (orthographic)
			{
				position   = new float2(-camera.x, -camera.z);
				bottomPart =  camera.y / height;
				topPart    = -camera.y / height;
			} else
			{
				var along  = (camera.y - bottom.y) / height;
				position   = new float2(camera.x - bottom.x, camera.z - bottom.z);
				bottomPart = 1 - along;
				topPart    = along;
			}
			// positive where the camera is outside of that plane
			float Outside(float angle)
			{
				math.sincos(angle, out var sin, out var cos);
				var facing = new float2(cos, sin);
				return math.dot(facing, position) - bottomPart * math.length(bottomRadii * facing) - topPart * math.length(topRadii * facing);
			}
			static Vector3 Touching(Vector3 center, float2 radii, float angle)
			{
				math.sincos(angle, out var sin, out var cos);
				var facing = new float2(cos, sin);
				var reach  = math.length(radii * facing);
				var offset = reach > 0 ? radii * radii * facing / reach : float2.zero;
				return center + new Vector3(offset.x, 0, offset.y);
			}

			// from where the camera is: there it's furthest outside, or straight across from there furthest inside
			var start  = math.atan2(position.y, position.x);
			var count  = 0;
			var angle0 = start;
			var outside0 = Outside(angle0);
			for (int i = 1; i <= kSteps && count < kMaxHorizonLines; i++)
			{
				var angle1   = start + i * (2 * math.PI / kSteps);
				var outside1 = Outside(angle1);
				if ((outside0 > 0) != (outside1 > 0))
				{
					var low  = angle0;
					var high = angle1;
					for (int b = 0; b < kBisections; b++)
					{
						var middle = (low + high) * 0.5f;
						if ((Outside(middle) > 0) == (outside0 > 0)) low = middle; else high = middle;
					}
					from[count] = Touching(bottom, bottomRadii, low);
					to[count]   = Touching(top, topRadii, low);
					count++;
				}
				angle0   = angle1;
				outside0 = outside1;
			}
			return count;
		}

		/// <summary>The same as seen by the camera that is drawing, in the space handles are in</summary>
		public static int HorizonLines(this IChiselHandleRenderer renderer, Vector3 bottom, float2 bottomRadii, Vector3 top, float2 topRadii, Span<Vector3> from, Span<Vector3> to)
		{
			var camera = Camera.current;
			if (camera == null)
				return 0;
			var view = camera.orthographic ? renderer.inverseMatrix.MultiplyVector(camera.transform.forward)
			                               : renderer.inverseMatrix.MultiplyPoint(camera.transform.position);
			return HorizonLines(bottom, bottomRadii, top, topRadii, view, camera.orthographic, from, to);
		}

		// A line on the horizon of something round around the up axis, from its bottom to its top, dragged out or in to
		// resize it; returns how much its diameter changes. While it has focus it's lit up, and given a radiusName, its radius
		// is shown where the mouse is: for what shows no diameter meanwhile. On the axis (no size) it is dragged out along
		// outwardOnAxis, and has no handle without it. Without renderLine it's only drawn while it has focus
		public static float DoHorizonLineHandle(this IChiselHandles handles, Vector3 bottom, Vector3 top, Vector3 axisPoint, string radiusName = null, float innerRadius = 0, string innerName = null,
		                                        Vector3 outwardOnAxis = default, bool renderLine = true)
		{
			var outward = bottom - axisPoint; outward.y = 0;
			if (outward.sqrMagnitude < 1e-8f)
				outward = new Vector3(outwardOnAxis.x, 0, outwardOnAxis.z);
			if (outward.sqrMagnitude < 1e-8f)
				return 0;
			outward.Normalize();
			var change = 0.0f;
			if (handles.DoEdgeHandle1DOffset(out Vector3 moved, Axis.X, bottom, top, outward, renderLine: renderLine, undoMessage: "Change Diameter"))
				change = 2 * Vector3.Dot(moved, outward);
			if (!handles.lastHandleHadFocus)
				return change;

			var prevColor = handles.color;
			handles.color = handles.GetStateColor(prevColor, hasFocus: true, isBackfaced: false);
			handles.DrawLine(bottom, top, lineMode: LineMode.NoZTest, thickness: 3.0f);
			handles.color = prevColor;
			if (string.IsNullOrEmpty(radiusName))
				return change;

			// at the height where the mouse is along the line
			var ray   = handles.mouseRay;
			var along = top - bottom;
			var cross = Vector3.Cross(along, ray.direction);
			var t     = 0.5f;
			if (cross.sqrMagnitude > 1e-8f)
				t = Mathf.Clamp01(Vector3.Dot(Vector3.Cross(ray.origin - bottom, ray.direction), cross) / cross.sqrMagnitude);
			var at     = bottom + along * t;
			var onAxis = new Vector3(axisPoint.x, at.y, axisPoint.z);
			RenderRadius(handles, onAxis, at, Vector3.Distance(onAxis, at), radiusName, innerRadius, innerName);
			return change;
		}

		// A radius; with something inside the circle, what's between the two, like a step's width, on a second line of its label
		static void RenderRadius(IChiselHandles handles, Vector3 center, Vector3 onCircle, float radius, string radiusName, float innerRadius, string innerName)
		{
			if (string.IsNullOrEmpty(innerName) || radius <= innerRadius)
				handles.RenderDistanceMeasurement(center, onCircle, radius, radiusName);
			else
				handles.RenderDistanceMeasurement(center, onCircle, radius, radiusName, radius - innerRadius, innerName);
		}

		// A circle to drag; while it has focus, its radius
		public static void DoDraggableCircle(this IChiselHandles handles, ref float diameter, Vector3 center, IChiselEllipsoidHandle circle, string radiusName = "Radius", Vector3 outward = default, float innerRadius = 0, string innerName = null)
		{
			circle.Center    = center;
			circle.Normal    = Vector3.up;
			circle.Outward   = outward;
			circle.DiameterX = diameter;
			circle.DiameterZ = diameter;
			handles.DoDistanceHandle(ref diameter, center, Vector3.up, circle);
			diameter = math.abs(diameter);
			if (handles.lastHandleHadFocus && handles.TryGetClosestPoint(circle, out var closest, interpolate: false))
				RenderRadius(handles, center, closest, diameter * 0.5f, radiusName, innerRadius, innerName);
		}

		// The four quarters of an ellipse round normal, for DoDraggableEllipse: the two that drag its x diameter, then the
		// two that drag its z diameter
		public static IChiselEllipsoidHandle[] CreateEllipseQuarters(this IChiselHandleAllocation handles, Vector3 normal)
		{
			return new[]
			{
				handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: +45f,        angles: 90),
				handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: +45f + 180f, angles: 90),
				handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: -45f,        angles: 90),
				handles.CreateEllipsoidHandle(Vector3.zero, normal, 0, 0, startAngle: -45f + 180f, angles: 90),
			};
		}

		// The quarters put round center at the ellipse's size; outward as an end's (zero for none)
		public static void PlaceEllipseQuarters(IChiselEllipsoidHandle[] quarters, Vector3 center, Vector3 normal, Vector3 outward, float diameterX, float diameterZ)
		{
			foreach (var quarter in quarters)
			{
				quarter.Center    = center;
				quarter.Normal    = normal;
				quarter.Outward   = outward;
				quarter.DiameterX = diameterX;
				quarter.DiameterZ = diameterZ;
			}
		}

		// An ellipse's quarters (CreateEllipseQuarters) to drag, each changing one diameter alone: x along xVector, z along
		// zVector. Its sizes are shown by its box's measurements. Returns whether one has focus
		public static bool DoDraggableEllipse(this IChiselHandles handles, ref float diameterX, ref float diameterZ, Vector3 center, Vector3 xVector, Vector3 zVector, IChiselHandle[] quarters)
		{
			Debug.Assert(quarters.Length == 4);
			var focus = false;
			diameterX = -diameterX; handles.DoSlider1DHandle(ref diameterX, center, xVector, quarters[1]); focus |= handles.lastHandleHadFocus;
			diameterX = -diameterX; handles.DoSlider1DHandle(ref diameterX, center, xVector, quarters[0]); focus |= handles.lastHandleHadFocus;
			diameterZ = -diameterZ; handles.DoSlider1DHandle(ref diameterZ, center, zVector, quarters[3]); focus |= handles.lastHandleHadFocus;
			diameterZ = -diameterZ; handles.DoSlider1DHandle(ref diameterZ, center, zVector, quarters[2]); focus |= handles.lastHandleHadFocus;
			diameterX = math.abs(diameterX);
			diameterZ = math.abs(diameterZ);
			return focus;
		}

        public static void RenderBox(this IChiselHandleRenderer renderer, MinMaxAABB bounds)           { renderer.RenderBox(bounds.ToBounds()); }
        public static void RenderBoxMeasurements(this IChiselHandleRenderer renderer, MinMaxAABB bounds)   { renderer.RenderBoxMeasurements(bounds.ToBounds()); }
        public static void RenderCylinder(this IChiselHandleRenderer renderer, MinMaxAABB bounds, int segments) { renderer.RenderCylinder(bounds.ToBounds(), segments); }

        // The look of every generator's outline, while it's edited and while it's placed: dashed through everything, then
        // whole where nothing is in front, which covers the dashes there
        const float kOutlineThickness = 1.0f;
        const float kHiddenThickness  = 0.5f;
        const float kHiddenDashSize   = 2.0f;

        /// <summary>A line of a generator's outline, in the renderer's color</summary>
        public static void RenderLine(this IChiselHandleRenderer renderer, Vector3 from, Vector3 to)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawLine(from, to, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawLine(from, to, LineMode.ZTest, kOutlineThickness);
        }

        public static void RenderLine(this IChiselHandleRenderer renderer, float3 from, float3 to) { renderer.RenderLine((Vector3)from, (Vector3)to); }

        /// <summary>A line of a generator's outline that is no edge, as it is inside a flat part made of more segments:
        /// dashed, also where nothing is in front of it. Not drawn when that part, which faces outward, faces away from the
        /// camera</summary>
        public static void RenderFlatLine(this IChiselHandleRenderer renderer, float3 from, float3 to, float3 outward)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawFrontFacingLine(from, to, outward, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawFrontFacingLine(from, to, outward, LineMode.ZTest, kOutlineThickness, kHiddenDashSize);
        }

        /// <summary>A generator's outline (<see cref="IChiselNodeGenerator.DrawOutline"/>), from the lines the renderer cached
        /// of it when it can</summary>
        public static void DrawGeneratorOutline(this IChiselHandleRenderer renderer, IChiselNodeGenerator definition)
        {
            renderer.DrawCachedOutline(definition, static (r, d) => d.DrawOutline(r));
        }

        /// <summary>Lines of a generator's outline from each of count points, from startIndex, to the next</summary>
        public static void RenderLines(this IChiselHandleRenderer renderer, Vector3[] points, int startIndex, int count)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawContinuousLines(points, startIndex, count, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawContinuousLines(points, startIndex, count, LineMode.ZTest, kOutlineThickness);
        }

        public static void RenderLines(this IChiselHandleRenderer renderer, float3[] points, int startIndex, int count)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawContinuousLines(points, startIndex, count, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawContinuousLines(points, startIndex, count, LineMode.ZTest, kOutlineThickness);
        }

        /// <summary>A closed loop of a generator's outline, through count points from startIndex</summary>
        public static void RenderOutline(this IChiselHandleRenderer renderer, Vector3[] points, int startIndex, int count)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawLineLoop(points, startIndex, count, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawLineLoop(points, startIndex, count, LineMode.ZTest, kOutlineThickness);
        }

        public static void RenderOutline(this IChiselHandleRenderer renderer, float3[] points, int startIndex, int count)
        {
            var color = renderer.color;
            renderer.color = ChiselHandleColors.Hidden(color);
            renderer.DrawLineLoop(points, startIndex, count, LineMode.NoZTest, kHiddenThickness, kHiddenDashSize);
            renderer.color = color;
            renderer.DrawLineLoop(points, startIndex, count, LineMode.ZTest, kOutlineThickness);
        }

        /// <summary>An arrow from from to to, drawn as RenderLine draws: the sides of its head headSize long, spread along side</summary>
        public static void RenderArrow(this IChiselHandleRenderer renderer, Vector3 from, Vector3 to, Vector3 side, float headSize)
        {
            var along = to - from;
            if (along.sqrMagnitude == 0)
                return;
            var back   = -along.normalized * headSize;
            var spread = side.normalized * (headSize * 0.5f);
            renderer.RenderLine(from, to);
            renderer.RenderLine(to, to + back + spread);
            renderer.RenderLine(to, to + back - spread);
        }

        static readonly Vector3[] kUnitCircle = CreateUnitCircle(72);
        static Vector3[] CreateUnitCircle(int segments)
        {
            var points = new Vector3[segments];
            for (int i = 0; i < segments; i++)
            {
                math.sincos(i * (2 * math.PI / segments), out var sin, out var cos);
                points[i] = new Vector3(sin, 0, cos);
            }
            return points;
        }

        /// <summary>A smooth ellipse flat around center, drawn as RenderOutline draws; none without a size</summary>
        public static void RenderEllipse(this IChiselHandleRenderer renderer, Vector3 center, float2 radii)
        {
            if (math.all(radii == 0))
                return;
            var matrix = renderer.matrix;
            renderer.matrix = matrix * Matrix4x4.TRS(center, Quaternion.identity, new Vector3(radii.x, 1, radii.y));
            renderer.RenderOutline(kUnitCircle, 0, kUnitCircle.Length);
            renderer.matrix = matrix;
        }
        
        public static void RenderDistanceMeasurement(this IChiselHandleRenderer renderer, float3 from, float3 to) { renderer.RenderDistanceMeasurement((Vector3)from, (Vector3)to); }
        public static void RenderDistanceMeasurement(this IChiselHandleRenderer renderer, float3 from, float3 to, float forceValue) { renderer.RenderDistanceMeasurement((Vector3)from, (Vector3)to, forceValue); }
        
        public static void DrawLine(this IChiselHandleRenderer renderer, float3 from, float3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { renderer.DrawLine((Vector3)from, (Vector3)to, lineMode, thickness, dashSize); }

    }

    public interface IChiselHandle
    {
        Color       Color       { get; set; }
        bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true);
    }
    
    public interface IChiselCircleHandle : IChiselHandle
    {
        Vector3     Center      { get; set; }
        Vector3     Normal      { get; set; }
        float       Diameter    { get; set; }
        float       StartAngle  { get; set; }
        float       TotalAngles { get; set; }
    }
    
    public interface IChiselEllipsoidHandle : IChiselHandle
    {
        Vector3     Center      { get; set; }
        Vector3     Normal      { get; set; }
        float       DiameterX   { get; set; }
        float       DiameterZ   { get; set; }
        float       Rotation    { get; set; }
        float       StartAngle  { get; set; }
        float       TotalAngles { get; set; }
        // the side of the circle that's outside the shape it's an end of; seen from the other side, the part of it behind
        // where its outline turns is fainter. Zero for a circle that isn't an end of something
        Vector3     Outward     { get; set; }
    }

    public interface IChiselLineHandle : IChiselHandle
    {
        Vector3     From        { get; set; }
        Vector3     To          { get; set; }
    }

    public interface IChiselPolygonHandle : IChiselHandle
    {
        Vector3[]   Vertices    { get; set; }
    }

    public interface IChiselLineLoopHandle : IChiselHandle
    {
        Vector3[]   Vertices    { get; set; }
        int         Offset      { get; set; }
        int         Count       { get; set; }
    }

    public interface IChiselNormalHandle : IChiselHandle
    {
        Vector3     Origin      { get; set; }
        Vector3     Normal      { get; set; }
        float       DashSize    { get; set; }
    }


    public interface IChiselHandleAllocation
    {
        IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, Color color, float startAngle = 0, float angles = 360);
        IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, float startAngle = 0, float angles = 360);

        IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, Color color, float rotation = 0, float startAngle = 0, float angles = 360);
        IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, float rotation = 0, float startAngle = 0, float angles = 360);

        IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, Color color, bool highlightOnly = false);
        IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, bool highlightOnly = false);

        IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, Color color);
        IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices);

        IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count, Color color);
        IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count);

        IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, Color color, float dashSize = 0);
        IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, float dashSize = 0);
    }
        
    public interface IChiselHandles : IChiselHandleRenderer, IChiselHandleAllocation
    {
        bool modified { get; }
        bool lastHandleHadFocus { get; }
        bool lastHandleIsDragged { get; }
        // the change a handle just made isn't taken: a drag leaves what is edited as its last step did, not as it was when
        // the drag began
        void RefuseChange();

        Vector3 moveSnappingSteps { get; }

        object generatorState { get; set; }

        bool TryGetClosestPoint(IChiselHandle[] handles, out Vector3 closestPoint, bool interpolate = true);
        bool TryGetClosestPoint(IChiselHandle handle, out Vector3 closestPoint, bool interpolate = true);
        // the ray under the mouse, in the space handles are in
        Ray mouseRay { get; }
        // how big a handle at this point is, in the space handles are in: the same on screen however far away it is
        float GetHandleSize(Vector3 position);
        // a measurement is being typed in: measurements aren't hidden then, so it isn't either
        bool isEditingMeasurement { get; }
        void DoRenderHandles(IChiselHandle[] handles);

        bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null);
        bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null);
        bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null);
        bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null);
        bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle handle, string undoMessage = null);
        bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle[] handles, string undoMessage = null);


        bool IsSurfaceBackFaced(Vector3 point, Vector3 normal);

        bool DoBoundsHandle(ref Bounds bounds, Vector3? snappingSteps = null, string undoMessage = null);
        bool DoShapeHandle(ref Curve2D shape, string undoMessage = null);
        bool DoShapeHandle(ref Curve2D shape, Matrix4x4 transformation, string undoMessage = null);
        // Gives what is edited another shape, as dragging it with DoShapeHandle does; false when it can't be changed
        bool DoShapeChange(ref Curve2D shape, Curve2D changed, string undoMessage = null);
        // The handles for what changes the shape other than DoShapeHandle, followed by DoShapeChange: these, or ones that
        // only show it when the shape is a shared one that can't be changed from here
        IChiselHandles shapeHandles { get; }
        bool DoRadiusHandle(ref float outerRadius, Vector3 direction, Vector3 position, bool renderDisc = true, string undoMessage = null);
        bool DoRadius2DHandle(ref Vector3 radius1, ref Vector3 radius2, Vector3 center, Vector3 up, float minRadius1 = 0, float minRadius2 = 0, float maxRadius1 = float.PositiveInfinity, float maxRadius2 = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null);
        bool DoRadius2DHandle(ref Vector3 radius, Vector3 center, Vector3 up, float minRadius = 0, float maxRadius = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null);
        bool DoDirectionHandle(ref Vector3 position, Vector3 direction, float snappingStep = 0, string undoMessage = null);
        // an angle around an axis, at zero along zeroDirection: a knob to drag around a ring just outside the radius,
        // with the angle, and its name, beside the knob while it's hovered or dragged
        // round an ellipse, sideRadius is its radius square to zeroDirection; lineFrom is where a line to the knob starts
        bool DoAngleRingHandle(ref float angle, Vector3 center, Vector3 axis, Vector3 zeroDirection, float radius, string undoMessage = null, string name = null, Vector3? lineFrom = null, float sideRadius = 0);
        // The same with a position on an outline instead of an angle, its x along zeroDirection; the ring is the outline
        // moved out. ring: how many rings further out than the first one it is on, to keep knobs on the same plane apart
        bool DoAngleRingHandle(ref float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, RingOutline outline, string undoMessage = null, string name = null, Vector3? lineFrom = null, int ring = 0);
        bool DoTurnHandle(ref Bounds bounds, string undoMessage = null);
        // a big label, such as an arrow, out from the position in the direction, that is clicked like a button; true
        // when it is, the change it makes then recorded for undo
        bool DoLabelButton(Vector3 position, Vector3 direction, string text, string undoMessage = null);
        // the bounds' lengths, each of which can be clicked and typed in
        bool DoBoxMeasurements(ref Bounds bounds, string undoMessage = null);
        // a length between two points, which can be clicked and typed in; a direction keeps it off them, the same on screen
        bool DoDistanceMeasurement(ref float distance, Vector3 from, Vector3 to, string undoMessage = null, Vector3 offsetDirection = default, string name = null);

        // An edge dragged along an axis or a direction. Without a thickness it's drawn as a generator's outline is; without
        // renderLine only while it has focus, for an edge that is already drawn
        bool DoEdgeHandle1D(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, string undoMessage = null, float thickness = 0);
        bool DoEdgeHandle1DOffset(out Vector3 offset, Axis axis, Vector3 from, Vector3 to, Vector3 direction, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null, float thickness = 0);
        bool DoEdgeHandle1DOffset(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null);


        // shown at a point of the generator, it moves the whole of it, as the generator's transform
        bool DoMoveGizmo(Vector3 point);
        bool DoPathPointHandle(ref ChiselPathPoint pathPoint, string undoMessage = null);
        // a path, drawn as its steps cut it, edited as a 2D shape is: its points and segments dragged on
        // the grid (the selection's move gizmo for height), a click on a point cycling its tangent mode, Shift-click on a
        // segment putting a point there, Delete removing the selected points. With endShape, the shape at each end of an
        // open path is dragged to push that end along the way the path goes there, or with Shift to add a point past it.
        // Made before any handles whose number follows the path's points: a scene view control is known from one event to
        // the next by the order it's made in, and a point added by a press would otherwise lose the drag it started
        bool DoPathHandle(ref ChiselPath path, Curve2D endShape = null, string undoMessage = null);
        bool DoPositionHandle(ref Vector3 position, Quaternion rotation, string undoMessage = null);
        // one scale, the same along every axis
        bool DoScaleHandle(ref float scale, Vector3 position, Quaternion rotation, string undoMessage = null);
    }

    public enum MessageDestination
    {
        Hierarchy,
        Inspector
    }

    public interface IChiselMessageHandler
    {
		MessageDestination Destination { get; }
		void SetTitle(string name, UnityEngine.Object reference);
        void Warning(string message, Action buttonAction, string buttonText);
        void Warning(string message);
	}

    public interface IChiselMessageProvider
    {
		void GetMessages(IChiselMessageHandler messageHandler);
	}

    public static class ChiselMessages
	{
		public static void ShowMessages(UnityEngine.Object[] targets, IChiselMessageHandler messageHandler)
		{
			if (targets.Length == 1)
			{
                var target = targets[0];
				if (target is not IChiselMessageProvider generator)
					return;
				if (generator is MonoBehaviour component && !component.isActiveAndEnabled)
					return;
				generator?.GetMessages(messageHandler);
				return;
			}
			foreach (var target in targets)
			{
				if (target is not IChiselMessageProvider generator)
					continue;
                if (target is MonoBehaviour component && !component.isActiveAndEnabled)
                    continue;
				messageHandler.SetTitle(target.name, target);
				generator.GetMessages(messageHandler);
			}
		}

		public static void ShowMessages(List<UnityEngine.Object> targets, IChiselMessageHandler messageHandler)
		{
			if (targets.Count == 1)
			{
				var target = targets[0];
				if (target is not IChiselMessageProvider generator)
					return;
				if (generator is MonoBehaviour component && !component.isActiveAndEnabled)
					return;
				generator.GetMessages(messageHandler);
				return;
			}
			foreach (var target in targets)
			{
				if (target is not IChiselMessageProvider generator)
					continue;
				if (generator is MonoBehaviour component && !component.isActiveAndEnabled)
					continue;
				messageHandler.SetTitle(target.name, target);
				generator.GetMessages(messageHandler);
			}
		}
	}
}
