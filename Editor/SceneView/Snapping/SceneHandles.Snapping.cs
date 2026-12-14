using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Chisel.Core;

namespace Chisel.Editors
{
    [Flags]
    public enum SnapSettings
    {
        None                    = 0,

        GeometryPivotToGrid     = 1,
        GeometryBoundsToGrid    = 2,
        GeometryVertex          = 4,
        GeometryEdge            = 8,
        GeometrySurface         = 16,

        AllGeometry             = GeometryPivotToGrid | GeometryBoundsToGrid | GeometryVertex | GeometryEdge | GeometrySurface,

        UVGeometryGrid          = 32,
        UVGeometryEdges         = 64,
        UVGeometryVertices      = 128,
        UVGrid                  = 256,
        UVBounds                = 512,

        AllUV                   = UVGeometryGrid | UVGeometryEdges | UVGeometryVertices | UVGrid | UVBounds,

        All                     = ~0
    }

    [Flags]
    public enum ActiveTransformSnapping
    {
        None                    = 0,

        Scale                   = 1,
        Rotate                  = 2,
        Translate               = 4,

        All                     = ~0
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class Snapping
    {
        public static event Action SnappingSettingsModified;
        public delegate bool GetCustomSnappingPointsRayDelegate(Vector3 worldRayStart, Vector3 worldRayDirection, int contextIndex, List<Vector3> foundWorldspacePoints);
        public delegate bool GetCustomSnappingPointsDelegate(Vector3 startWorldPoint, Vector3 currentWorldPoint, Grid worldSlideGrid, int contextIndex, List<Vector3> foundWorldspacePoints);
        public delegate void CustomSnappedEventDelegate(int index, int context);

        public static GetCustomSnappingPointsRayDelegate FindCustomSnappingPointsRayMethod;
        public static GetCustomSnappingPointsDelegate FindCustomSnappingPointsMethod;
        public static CustomSnappedEventDelegate CustomSnappedEvent;

        public static bool GetCustomSnappingPoints(Vector3 worldRayStart, Vector3 worldRayDirection, int contextIndex, List<Vector3> foundWorldspacePoints)
        {
            foundWorldspacePoints.Clear();
            return Snapping.FindCustomSnappingPointsRayMethod == null ? false :
                    Snapping.FindCustomSnappingPointsRayMethod(worldRayStart, worldRayDirection, contextIndex, foundWorldspacePoints)
                    && foundWorldspacePoints.Count > 0;
        }

        public static bool GetCustomSnappingPoints(Vector3 startWorldPoint, Vector3 currentWorldPoint, Grid worldSlideGrid, int contextIndex, List<Vector3> foundWorldspacePoints)
        {
            foundWorldspacePoints.Clear();
            return Snapping.FindCustomSnappingPointsMethod == null ? false :
                    Snapping.FindCustomSnappingPointsMethod(startWorldPoint, currentWorldPoint, worldSlideGrid, contextIndex, foundWorldspacePoints)
                    && foundWorldspacePoints.Count > 0;
        }


        public static SnapSettings SnapMask { get; set; } = SnapSettings.All;
        public static SnapSettings SnapSettings { get; set; } = SnapSettings.All;

        static bool IsFlagEnabled(SnapSettings flag) { return (SnapSettings & flag) == flag; }
        static void SetFlagEnabled(SnapSettings flag, bool enabled)
        {
            var prevEnabled = IsFlagEnabled(flag);
            if (prevEnabled == enabled)
                return;
            if (enabled)
                SnapSettings |= flag;
            else
                SnapSettings &= ~flag;
            SnappingSettingsModified?.Invoke();
        }
        static bool IsFlagActive(SnapSettings flag) { return ((SnapSettings & SnapMask) & flag) == flag; }
        

        public static ActiveTransformSnapping TransformSettings { get; set; } = ActiveTransformSnapping.All;
        static bool IsFlagEnabled(ActiveTransformSnapping flag) { return (TransformSettings & flag) == flag; }
        static void SetFlagEnabled(ActiveTransformSnapping flag, bool enabled)
        {
            var prevEnabled = IsFlagEnabled(flag);
            if (prevEnabled == enabled)
                return;
            if (enabled)
                TransformSettings |= flag;
            else
                TransformSettings &= ~flag;
        }

        // the action key toggles snapping, unless a tool uses it for something else while it is held
        internal static bool	SnappingToggled			{ get { return EditorGUI.actionKey && !ActionKeyTaken; } }
        internal static bool    ActionKeyTaken;

        #region BoundsSnappingEnabled
        public static bool		BoundsSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.GeometryBoundsToGrid);
            }
            set
            {
                SetFlagEnabled(SnapSettings.GeometryBoundsToGrid, value);
            }
        }
        #endregion
        public static bool		BoundsSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                if (SnappingToggled)
                    return !(IsFlagActive(SnapSettings.GeometryBoundsToGrid) || IsFlagActive(SnapSettings.GeometryPivotToGrid));
                return IsFlagActive(SnapSettings.GeometryBoundsToGrid);
            }
        }

        #region PivotSnappingEnabled
        public static bool		PivotSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.GeometryPivotToGrid);
            }
            set
            {
                SetFlagEnabled(SnapSettings.GeometryPivotToGrid, value);
            }
        }
        #endregion
        public static bool		PivotSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                if (SnappingToggled)
                    return !(IsFlagActive(SnapSettings.GeometryBoundsToGrid) || IsFlagActive(SnapSettings.GeometryPivotToGrid));
                return IsFlagActive(SnapSettings.GeometryPivotToGrid);
            }
        }

        
        public static bool GridSnappingActive
        {
            get
            {
                return BoundsSnappingActive || PivotSnappingActive;
            }
        }



        #region VertexSnappingEnabled
        public static bool VertexSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.GeometryVertex);
            }
            set
            {
                SetFlagEnabled(SnapSettings.GeometryVertex, value);
            }
        }
        #endregion
        public static bool VertexSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return IsFlagActive(SnapSettings.GeometryVertex);
            }
        }

        #region EdgeSnappingEnabled
        public static bool  EdgeSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.GeometryEdge);
            }
            set
            {
                SetFlagEnabled(SnapSettings.GeometryEdge, value);
            }
        }
        #endregion
        public static bool  EdgeSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return IsFlagActive(SnapSettings.GeometryEdge);
            }
        }

        #region SurfaceSnappingEnabled
        public static bool  SurfaceSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.GeometrySurface);
            }
            set
            {
                SetFlagEnabled(SnapSettings.GeometrySurface, value);
            }
        }
        #endregion
        public static bool  SurfaceSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return IsFlagActive(SnapSettings.GeometrySurface);
            }
        }



        #region RotateSnappingEnabled
        public static bool	RotateSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(ActiveTransformSnapping.Rotate);
            }
            set
            {
                SetFlagEnabled(ActiveTransformSnapping.Rotate, value);
            }
        }
        #endregion
        public static bool	RotateSnappingActive
        {
            get
            {
                return RotateSnappingEnabled != SnappingToggled;
            }
        }
        
        #region ScaleSnappingEnabled
        public static bool	ScaleSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(ActiveTransformSnapping.Scale);
            }
            set
            {
                SetFlagEnabled(ActiveTransformSnapping.Scale, value);
            }
        }
        #endregion
        public static bool	ScaleSnappingActive
        {
            get
            {
                return ScaleSnappingEnabled != SnappingToggled;
            }
        }


        #region TranslateSnappingEnabled
        public static bool TranslateSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(ActiveTransformSnapping.Translate);
            }
            set
            {
                SetFlagEnabled(ActiveTransformSnapping.Translate, value);
            }
        }
        #endregion
        
        #region UVGridSnappingEnabled
        public static bool UVGridSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.UVGeometryGrid);
            }
            set
            {
                SetFlagEnabled(SnapSettings.UVGeometryGrid, value);
            }
        }
        #endregion
        public static bool UVGridSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return UVGridSnappingEnabled;
            }
        }

        #region UVVertexSnappingEnabled
        public static bool UVVertexSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.UVGeometryVertices);
            }
            set
            {
                SetFlagEnabled(SnapSettings.UVGeometryVertices, value);
            }
        }
        #endregion
        public static bool UVVertexSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return UVVertexSnappingEnabled;
            }
        }

        #region UVEdgeSnappingEnabled
        public static bool UVEdgeSnappingEnabled
        {
            get
            {
                return IsFlagEnabled(SnapSettings.UVGeometryEdges);
            }
            set
            {
                SetFlagEnabled(SnapSettings.UVGeometryEdges, value);
            }
        }
        #endregion
        public static bool UVEdgeSnappingActive
        {
            get
            {
                if (!TranslateSnappingEnabled)
                    return false;
                return UVEdgeSnappingEnabled;
            }
        }


        #region MoveSnappingSteps
        public static Vector3	MoveSnappingSteps
        {
            get
            {
                return UnityEditor.EditorSnapSettings.gridSize;
            }
            set
            {
                if (UnityEditor.EditorSnapSettings.gridSize == value)
                    return;
                UnityEditor.EditorSnapSettings.gridSize = value;
				SnappingSettingsModified?.Invoke();
			}
        }
        #endregion

        #region RotateSnappingStep
        public static float		RotateSnappingStep
        {
            get
            {
                return UnityEditor.EditorSnapSettings.rotate;
            }
            set
            {
                if (UnityEditor.EditorSnapSettings.rotate == value)
                    return;
                UnityEditor.EditorSnapSettings.rotate = value;
				SnappingSettingsModified?.Invoke();
			}
        }
        #endregion

        #region ScaleSnappingStep
        public static float		ScaleSnappingStep
        {
            get
            {
                return UnityEditor.EditorSnapSettings.scale;
            }
            set
            {
                if (UnityEditor.EditorSnapSettings.scale == value)
                    return;
                UnityEditor.EditorSnapSettings.scale = value;
				SnappingSettingsModified?.Invoke();
			}
        }
        #endregion
        

        public static Vector3 SnapPoint(Vector3 position, Grid grid, Axes enabledAxes = Axes.XYZ)
        {
            return SnappingUtility.SnapPoint3D(position, grid.Spacing, grid.Right, grid.Up, grid.Forward, grid.Center, enabledAxes);
        }

        public static Vector3 SnapPoint(Vector3 position, Axes enabledAxes = Axes.XYZ)
        {
            return SnapPoint(position, Grid.DefaultGrid, enabledAxes);
        }

        public static (float, float, float, float) SnapBounds(Extents1D currentExtents, float snappingStep)
        {
            if (!Snapping.BoundsSnappingActive)
                return (float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

            // Snap current extents against the grid (we're in grid space, so simple snap)
            var snappedExtents          = currentExtents;
            snappedExtents.min		    = SnappingUtility.SnapValue(snappedExtents.min, snappingStep);
            snappedExtents.max		    = SnappingUtility.SnapValue(snappedExtents.max, snappingStep);

            // Determine the offset relative to the current extents
            var snappedExtentsOffset    = currentExtents - snappedExtents;
            var quantized_min_extents   = SnappingUtility.Quantize(snappedExtentsOffset.min);
            var quantized_max_extents   = SnappingUtility.Quantize(snappedExtentsOffset.max);
            var abs_min_extents         = Mathf.Abs(quantized_min_extents);
            var abs_max_extents         = Mathf.Abs(quantized_max_extents);

            // Use the smallest distance as the best snap distance
            if (abs_min_extents < abs_max_extents)
                return (abs_min_extents, snappedExtentsOffset.min, quantized_min_extents, quantized_max_extents);
            else
                return (abs_max_extents, snappedExtentsOffset.max, quantized_min_extents, quantized_max_extents);
        }

        public static (float, float, float) SnapPoint(float currentPivot, float snappingStep)
        {
            if (!Snapping.PivotSnappingActive)
                return (float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

            // Snap current pivot position against the grid (we're in grid space, so simple snap)
            var snappedPivot            = SnappingUtility.SnapValue(currentPivot, snappingStep);
            var snappedPivotOffset	    = currentPivot - snappedPivot;

            // Determine the offset relative to the current extents
            var quantized_pivot         = SnappingUtility.Quantize(snappedPivotOffset);
            var abs_pivot               = Mathf.Abs(quantized_pivot);

            return (abs_pivot, snappedPivotOffset, quantized_pivot);
        }

        public static (float, float) SnapCustom(List<Vector3> customSnapPoints, float currentPosition, Vector3 slideDirection, float minPointSnap, List<float> customDistances)
        {
            if (customSnapPoints.Count == 0)
                return (float.PositiveInfinity, float.PositiveInfinity);

            float smallest_abs_distance = float.PositiveInfinity;
            float smallest_distance     = float.PositiveInfinity;

            customDistances.Clear();
            for (int i = 0; i < customSnapPoints.Count; i++)
            {
                var snappedPoint        = SnappingUtility.WorldPointToDistance(customSnapPoints[i], slideDirection);

                // Determine the offset between the current position and the point we want to snap against
                var snappedPointOffset  = currentPosition - snappedPoint;
                var quantized_distance  = SnappingUtility.Quantize(snappedPointOffset);
                var abs_distance        = Mathf.Abs(quantized_distance);

                customDistances.Add(quantized_distance);

                // Use the smallest distance as the best snap distance
                if (smallest_abs_distance > abs_distance)
                {
                    smallest_abs_distance = abs_distance;
                    smallest_distance = snappedPointOffset;
                }
            }

            if (float.IsInfinity(smallest_abs_distance) || smallest_abs_distance > minPointSnap)
                return (float.PositiveInfinity, float.PositiveInfinity);

            return (smallest_abs_distance, smallest_distance);
        }
        
        public static (Vector3, Vector3) SnapCustom(List<Vector3> customSnapPoints, Vector3 currentPosition, Axes enabledAxes, float minPointSnap, List<Vector3> customDistances)
        {
            if (customSnapPoints.Count == 0)
                return (new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity),
                        new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity));

            Vector3 smallest_abs_distance = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 smallest_distance     = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);

            if ((enabledAxes & Axes.X) != Axes.X) currentPosition.x = 0;
            if ((enabledAxes & Axes.Y) != Axes.Y) currentPosition.y = 0;
            if ((enabledAxes & Axes.Z) != Axes.Z) currentPosition.z = 0;

            customDistances.Clear();
            for (int i = 0; i < customSnapPoints.Count; i++)
            {
                var snappedPoint        = customSnapPoints[i];
                if ((enabledAxes & Axes.X) != Axes.X) snappedPoint.x = 0;
                if ((enabledAxes & Axes.Y) != Axes.Y) snappedPoint.y = 0;
                if ((enabledAxes & Axes.Z) != Axes.Z) snappedPoint.z = 0;

                // Determine the offset between the current position and the point we want to snap against
                var snappedPointOffset  = currentPosition - snappedPoint;
                var quantized_distance  = SnappingUtility.Quantize(snappedPointOffset);
                var abs_distance        = new Vector3(Mathf.Abs(quantized_distance.x), Mathf.Abs(quantized_distance.y), Mathf.Abs(quantized_distance.z));

                customDistances.Add(quantized_distance);

                // Use the smallest distance as the best snap distance
                if (smallest_abs_distance.sqrMagnitude > abs_distance.sqrMagnitude)
                {
                    smallest_abs_distance = abs_distance;
                    smallest_distance = snappedPointOffset;
                }
            }
            if (float.IsInfinity(smallest_abs_distance.x) || 
                smallest_abs_distance.magnitude > minPointSnap)
                return (new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), 
                        new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity));

            return (smallest_abs_distance, smallest_distance);
        }
        
        public static void SendCustomSnappedEvents(float quantizedDistance, List<float> customDistances, int context)
        {
            for (int i = 0; i< customDistances.Count; i++)
            {
                if (quantizedDistance == customDistances[i])
                    Snapping.CustomSnappedEvent(i, context);
            }
        }

        public static void SendCustomSnappedEvents(Vector3 quantizedDistance, List<Vector3> customDistances, int context)
        {
            for (int i = 0; i < customDistances.Count; i++)
            {
                if (quantizedDistance == customDistances[i])
                    Snapping.CustomSnappedEvent(i, context);
            }
        }
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class Snapping1D
    {
        private Vector2			startMousePosition; 
        
        private Vector3			slideStart;             
        private Vector3			slideOrigin;            // A point on the line that is snapped to the grid
        private float			startOffset;            // Distance from slideOrigin to start world position along the line
        private Vector3			slideOffset;            // Delta from slideOrigin to start world position
        private Extents1D		slideExtents;           // Extents of points along line relative to slideOrigin

        private Vector3			slidePosition;          // Current unsnapped position on the line, relative to slideOrigin
        private Vector3			snappedPosition;        // Current snapped position on the line, relative to slideOrigin

        private Vector3			slideDirection;         // Direction of the line we're snapping on
        private float			snappingStep;           // Steps of the grid along the line

        private SnapResult1D	snapResult;

        public Vector3			WorldPosition			{ get { return slidePosition + this.slideOffset; } }
        public Vector3			WorldOffset				{ get { return slidePosition - this.slideOrigin; } }
        public float			WorldMagnitude			{ get { return (slidePosition - this.slideOrigin).magnitude; } }
        
        public Vector3			SlideDirection			{ get { return slideDirection; } }
            
        public Vector3			WorldSnappedPosition	{ get { return snappedPosition + this.slideOffset; } }
        public Vector3			WorldSnappedOffset		{ get { return snappedPosition - this.slideOrigin; } }
        public float			WorldSnappedMagnitude	{ get { return (snappedPosition - this.slideOrigin).magnitude; } }

        Vector3 min,max;
        
        public Vector3			Min						{ get { return min; } }
        public Vector3			Max						{ get { return max; } }
        public Extents1D		WorldSnappedExtents		{ get { return slideExtents + WorldSnappedMagnitude; } }

        public SnapResult1D		SnapResult				{ get { return snapResult; } }

        // The steps of the grid along the line. A handle that snaps at the size of Unity's grid sets it
        // again on every drag, so the grid size hotkeys take effect while the handle is held
        public float			SnappingStep			{ get { return snappingStep; } set { snappingStep = value; } }


        public void Initialize(Vector2 currentMousePosition, Vector3 slideStart, Vector3 slideDirection, float snappingStep)
        {
            this.slideDirection		= slideDirection.normalized;
            this.snappingStep		= snappingStep;

            this.slideStart         = slideStart;
            this.slideOrigin		=  SceneHandleUtility.ProjectPointRay(Grid.ActiveGrid.Center, slideStart, this.slideDirection);
            this.slideExtents.min	= 			
            this.slideExtents.max	= 0;
            
            this.snappedPosition	= this.slideOrigin;
            
            this.slidePosition		= this.slideOrigin;
            this.slideOffset		= slideStart - this.slideOrigin;
            this.startOffset		= SnappingUtility.WorldPointToDistance(slideStart - this.slidePosition, this.slideDirection);

            this.startMousePosition = currentMousePosition;
            
            this.snapResult			= SnapResult1D.None;
            this.min = slideStart + SnappingUtility.DistanceToWorldPoint (slideExtents.min, this.slideDirection);
            this.max = slideStart + SnappingUtility.DistanceToWorldPoint (slideExtents.max, this.slideDirection);
        }
        
        // Distances along the line in world space, so a scaled handle matrix doesn't scale them
        static Extents1D GetExtentsOfPointArray(Matrix4x4 localToWorld, Vector3[] points, Vector3 slideOrigin, Vector3 slideDirection)
        {
            var min = float.PositiveInfinity;
            var max = float.NegativeInfinity;
            for (var i = 0; i < points.Length; i++)
            {
                var distance = SnappingUtility.WorldPointToDistance(localToWorld.MultiplyPoint(points[i]), slideDirection, slideOrigin);
                min = Mathf.Min(min, distance);
                max = Mathf.Max(max, distance);
            }
            return new Extents1D(min, max); 
        }

        public void CalculateExtents(Matrix4x4 matrix, Vector3[] points)
        {
            this.slideExtents = GetExtentsOfPointArray(matrix, points, this.slideOrigin, this.slideDirection);
        }
        
        readonly static List<Vector3>       s_CustomSnapPoints    = new List<Vector3>();
        readonly static List<float>         s_CustomDistances     = new List<float>();
        
        public Vector3 SnapExtents1D(Vector3 currentPosition)
        {
            this.snapResult = SnapResult1D.None;

            var boundsActive    = Snapping.BoundsSnappingActive;
            var pivotActive     = Snapping.PivotSnappingActive;

            // Get custom snapping positions along the ray
            var haveCustomSnapping = Snapping.GetCustomSnappingPoints(this.slideOffset + slidePosition, this.slideDirection, 0, s_CustomSnapPoints);
            if (!boundsActive && !pivotActive && !haveCustomSnapping)
                return currentPosition;


            const float kMinPointSnap = 0.25f;
            float minPointSnap = !(boundsActive || pivotActive) ? kMinPointSnap : float.PositiveInfinity;


            // Offset to snapped position relative to the unsnapped position 
            // (used to determine which snap value is closest to unsnapped position)
            // Smallest value is used
            float snappedOffsetDistance     = float.PositiveInfinity;
            float snappedOffsetAbsDistance  = float.PositiveInfinity;


            var deltaToOrigin		= currentPosition - this.slideOrigin;
            var distanceToOrigin	= SnappingUtility.WorldPointToDistance(deltaToOrigin, this.slideDirection);

            var quantized_min_extents   = float.PositiveInfinity;
            var quantized_max_extents   = float.PositiveInfinity;
            var snappedExtents          = Extents1D.Empty;
            if (boundsActive)
            {
                (float abs_distance, float snappedOffset, float quantized_min, float quantized_max) = Snapping.SnapBounds(this.slideExtents + distanceToOrigin, this.snappingStep);
                quantized_min_extents = quantized_min;
                quantized_max_extents = quantized_max;
                snappedExtents.min = this.slideExtents.min + distanceToOrigin + Mathf.Abs(quantized_min_extents);
                snappedExtents.max = this.slideExtents.min + distanceToOrigin + Mathf.Abs(quantized_max_extents);
                if (snappedOffsetAbsDistance > abs_distance) { snappedOffsetAbsDistance = abs_distance; snappedOffsetDistance = snappedOffset; }
            }

            var quantized_pivot = float.PositiveInfinity;
            if (pivotActive)
            {
                (float abs_distance, float snappedOffset, float quantized) = Snapping.SnapPoint(this.startOffset + distanceToOrigin, this.snappingStep);
                quantized_pivot = quantized;
                if (snappedOffsetAbsDistance > abs_distance) { snappedOffsetAbsDistance = abs_distance; snappedOffsetDistance = snappedOffset; }
            }

            if (haveCustomSnapping)
            {
                (float abs_distance, float snappedOffset) = Snapping.SnapCustom(s_CustomSnapPoints, this.startOffset + distanceToOrigin, this.slideDirection, minPointSnap, s_CustomDistances);
                if (snappedOffsetAbsDistance > abs_distance) { snappedOffsetAbsDistance = abs_distance; snappedOffsetDistance = snappedOffset; }
            }

            // If we didn't actually snap, just return the actual unsnapped position
            if (float.IsInfinity(snappedOffsetDistance))
                return currentPosition;

            // Snap against drag start position
            if (Mathf.Abs(snappedOffsetDistance) > Mathf.Abs(distanceToOrigin)) 
                snappedOffsetDistance = distanceToOrigin; 

            var quantizedDistance = SnappingUtility.Quantize(snappedOffsetDistance);

            // Figure out what kind of snapping visualization to show, this needs to be done afterwards since 
            // while we're snapping each type of snap can override the next one. 
            // Yet at the same time it's possible to snap with multiple snap-types at the same time.

            if (boundsActive)
            {
                if (quantizedDistance == quantized_min_extents) this.snapResult |= SnapResult1D.Min;
                if (quantizedDistance == quantized_max_extents) this.snapResult |= SnapResult1D.Max;

                min = this.slideOrigin + SnappingUtility.DistanceToWorldPoint(snappedExtents.min, this.slideDirection);
                max = this.slideOrigin + SnappingUtility.DistanceToWorldPoint(snappedExtents.max, this.slideDirection);
            }

            if (pivotActive)
            {
                if (quantizedDistance == quantized_pivot) this.snapResult |= SnapResult1D.Pivot;
            }

            if (haveCustomSnapping)
                Snapping.SendCustomSnappedEvents(quantizedDistance, s_CustomDistances, 0);


            // Calculate the new position based on the snapped offset
            var newOffset = distanceToOrigin - snappedOffsetDistance;
            var snappedDistance = SnappingUtility.DistanceToWorldPoint (newOffset, this.slideDirection);
            var snappedPosition = (snappedDistance + this.slideOrigin);
            return snappedPosition;
        }

        public bool Move(Vector2 currentMousePosition)
        {
            var distanceOnLine	= SceneHandleUtility.CalcLineTranslation(this.startMousePosition, currentMousePosition, this.slideStart, this.slideDirection);
            if (distanceOnLine == 0)
                return false;

            var delta = this.slideDirection * distanceOnLine;
            if (delta.sqrMagnitude == 0)
                return false;

            
            this.slidePosition	= this.slideOrigin + delta;

            var newSnappedPosition  = this.slidePosition;            
            newSnappedPosition	    = SnapExtents1D(newSnappedPosition);

            if ((this.snappedPosition - newSnappedPosition).sqrMagnitude == 0)
                return false;

            this.snappedPosition = newSnappedPosition;
            return true;
        }
    }

    public enum SnappingMode
    {
        Default,
        Always,
        Never
    }

    public class Snapping2D
    {
        private Vector3     startWorldPlanePosition;
        private Plane       worldSlidePlane;
        private Grid        worldSlideGrid;

        private Extents3D	gridSlideExtents;
        private Vector3		worldSlideOrigin;

        private Vector3     worldSlidePosition;
        private Vector3     worldSnappedPosition;

        private Matrix4x4   localToWorldMatrix;

        private SnapResult3D  snapResult;
        
        public Grid			WorldSlideGrid			{ get { return worldSlideGrid; } }

        public Vector3		WorldPosition			{ get { return worldSlidePosition; } }
        public Vector3		WorldOffset				{ get { return worldSlidePosition - worldSlideOrigin; } }
        public float		WorldMagnitude			{ get { return (worldSlidePosition - worldSlideOrigin).magnitude; } }

        public Vector3		WorldSnappedPosition	{ get { return worldSnappedPosition; } }
        public Vector3		WorldSnappedDelta		{ get { return worldSnappedPosition - worldSlideOrigin; } }
        public float		WorldSnappedMagnitude	{ get { return (worldSnappedPosition - worldSlideOrigin).magnitude; } }
        
        public Vector3		GridSnappedDelta		{ get { if (worldSlideGrid == null) { return worldSlideOrigin; } return worldSlideGrid.WorldToGridSpace.MultiplyVector(worldSnappedPosition - worldSlideOrigin); } }
        public Vector3		GridSnappedPosition		{ get { if (worldSlideGrid == null) { return worldSlideOrigin; } return worldSlideGrid.WorldToGridSpace.MultiplyPoint(worldSnappedPosition); } }
        
        public Extents3D	WorldSnappedExtents		{ get { return gridSlideExtents + GridSnappedDelta; } }

        public SnapResult3D	SnapResult				{ get { return snapResult; } }

        
        public void Initialize(Grid worldSlideGrid, Vector2 currentGUIPosition, Vector3 localSlideOrigin, Matrix4x4 localToWorldMatrix)
        {
            this.localToWorldMatrix		= localToWorldMatrix;
            this.worldSlideGrid			= worldSlideGrid;
            
            var worldSlideOrigin		= this.localToWorldMatrix.MultiplyPoint(localSlideOrigin);
            var gridSlideOrigin			= this.worldSlideGrid.WorldToGridSpace.MultiplyPoint(worldSlideOrigin);
            this.worldSlidePosition		= worldSlideOrigin;
            this.gridSlideExtents.min	= gridSlideOrigin;
            this.gridSlideExtents.max	= gridSlideOrigin;
            this.worldSlideOrigin		= worldSlideOrigin;
            this.worldSnappedPosition	= worldSlideOrigin;

            this.worldSlidePlane		= this.worldSlideGrid.PlaneXZ;
            
            this.snapResult				= SnapResult3D.None;

            GetPlaneIntersection(currentGUIPosition, out startWorldPlanePosition);
        }

        public void Reset()
        {
            startWorldPlanePosition = Vector3.zero;
            worldSlidePlane         = new Plane(Vector3.up, 0);
            worldSlideGrid          = null;

            gridSlideExtents        = new Extents3D(Vector3.zero);
            worldSlideOrigin        = Vector3.zero;

            worldSlidePosition      = Vector3.zero;
            worldSnappedPosition    = Vector3.zero;

            localToWorldMatrix      = Matrix4x4.identity;

            snapResult              = SnapResult3D.None;
        }

        public void CalculateExtents(Vector3[] localPoints)
        {
            this.gridSlideExtents = this.worldSlideGrid.GetGridExtentsOfPointArray(localToWorldMatrix, localPoints);
        }
        
        // how many times further from the camera something can be dragged than where its drag started
        const float kFarthestDrag = 10;

        // Where a mouse ray meets a plane. Towards the plane's horizon that gets endlessly far away, and past it they don't
        // meet: it goes no further than maxDistance along the ray, and stays there. An orthographic view has no horizon, and
        // what's dragged may be behind where its rays start. False when the ray doesn't say where on the plane it would be
        internal static bool TryGetDragPoint(Plane plane, Ray ray, bool orthographic, float maxDistance, out Vector3 point)
        {
            var facing = Vector3.Dot(plane.normal, ray.direction);
            var height = plane.GetDistanceToPoint(ray.origin);
            var dist   = Mathf.Abs(facing) > 1e-6f ? (-height / facing) : float.PositiveInfinity;
            if (orthographic ? !float.IsInfinity(dist) : (dist >= 0 && dist <= maxDistance))
            {
                point = ray.GetPoint(dist);
                return true;
            }
            var along = ray.direction - (plane.normal * facing);
            if (orthographic || along.sqrMagnitude < 1e-6f)
            {
                point = Vector3.zero;
                return false;
            }
            // as far from the point of the plane below the camera as a ray of that length gets
            var reach = Mathf.Sqrt(Mathf.Max(0, (maxDistance * maxDistance) - (height * height)));
            point = ray.origin - (plane.normal * height) + (along.normalized * reach);
            return true;
        }

        private bool GetPlaneIntersection(Vector2 guiPosition, out Vector3 worldPlanePosition)
        {
            worldPlanePosition = worldSlideOrigin;
            if (worldSlideGrid == null)
                return false;

            var camera      = Camera.current;
            var forward     = camera.transform.forward;
            var worldRay    = UnityEditor.HandleUtility.GUIPointToWorldRay(guiPosition);
            var maxDistance = kFarthestDrag * Vector3.Distance(camera.transform.position, worldSlideOrigin);
            var normal      = worldSlidePlane.normal;
            var edgeOn      = Mathf.Abs(Vector3.Dot(normal, forward)) < 0.125f;

            // seen edge on, it's dragged over the plane that faces the camera the most instead, turned into its own plane
            var facingNormal = edgeOn ? worldSlideGrid.GetClosestAxisVector(forward) : normal;
            if (!TryGetDragPoint(new Plane(facingNormal, worldSlideOrigin), worldRay, camera.orthographic, maxDistance, out var point))
                return false;
            if (edgeOn)
            {
                var tangent = Vector3.Cross(normal, facingNormal);
                if (tangent.sqrMagnitude < 0.0001f)
                    return false;
                tangent.Normalize();
                var fromQuaternion = Quaternion.LookRotation(tangent, facingNormal);
                var toQuaternion   = Quaternion.LookRotation(tangent, normal);
                var rotation       = fromQuaternion * Quaternion.Inverse(toQuaternion);
                point = (rotation * (point - worldSlideOrigin)) + worldSlideOrigin;
            }
            worldPlanePosition = point;
            return true;
        }

        // snapToStart: whether a coordinate the drag has barely moved stays where the drag started, rather than snapping.
        // Off for a handle that doesn't start on the grid, which it would otherwise keep off it
        public bool DragTo(Vector2 currentGUIPosition, SnappingMode snappingMode = SnappingMode.Default, bool snapToStart = true)
        {
            if (worldSlideGrid == null)
            {
                this.worldSnappedPosition = this.worldSlideOrigin;
                Debug.Log($"({(Decimal)worldSnappedPosition.x}, {(Decimal)worldSnappedPosition.y}, {(Decimal)worldSnappedPosition.z})");
                return false;
            }

            Vector3 worldPlanePosition;
            if (!GetPlaneIntersection(currentGUIPosition, out worldPlanePosition))
                return false;

            var worldDelta = worldPlanePosition - this.startWorldPlanePosition;
            if ((snappingMode != SnappingMode.Always) && worldDelta.sqrMagnitude == 0)
                return false;
            
            this.worldSlidePosition = this.worldSlideOrigin + worldDelta;
            var newWorldPosition	= (snappingMode == SnappingMode.Never) ? worldSlidePosition :
                    this.worldSlideGrid.SnapExtents3D(this.gridSlideExtents, this.worldSlidePosition, this.worldSlideOrigin, this.worldSlideGrid, out this.snapResult, ignoreStartPoint: (snappingMode == SnappingMode.Always) || !snapToStart);
                        
            if ((snappingMode != SnappingMode.Always) && (this.worldSnappedPosition - newWorldPosition).sqrMagnitude == 0)
                return false;
            
            this.worldSnappedPosition = newWorldPosition;
            return true;
        }
    }

}
