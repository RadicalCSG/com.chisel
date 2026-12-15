using System;
using System.Buffers;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Overlays;

using UnityEngine;
using Snapping = Chisel.Editors.Snapping;
#if !UNITY_2020_2_OR_NEWER
using ToolManager = UnityEditor.EditorTools;
#endif

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselEditorHandles : IChiselHandles
    {
        public void Start(ChiselNodeComponent generator, SceneView sceneView = null)
        {
            this.focusControl = Chisel.Editors.SceneHandleUtility.FocusControl;
            this.disabled = Chisel.Editors.SceneHandles.Disabled;
            this.generator = generator;
            this.modified = false;
            this.lastHandleHadFocus = false;
            if (generator)
                this.generatorTransform = this.generator.transform;
            else
                this.generatorTransform = null;
            this.sceneView = sceneView;
            if (sceneView)
                this.camera = sceneView.camera;
            else
                this.camera = null;
            this.mouseCursor = null;
            this.moveGizmoShown = false;
            s_HighlightHandles.Clear();
            s_EditorHandlesToDraw.Clear();
            if (Event.current != null)
                s_InternalMouseRay = UnityEditor.HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
        }

        // While a handle of a generator is dragged: which one, the generator, and the generator's definition as it was when the
        // drag began
        int                 dragControl;
        ChiselNodeComponent dragGenerator;
        string              dragStart;
        bool                changeRefused;

        public void RefuseChange() { changeRefused = true; }

        // Edits a generator with its handles. Each step of a drag starts from the generator as it was when the drag began, so
        // what a step changes besides the value dragged, or validating it corrects, isn't kept in the next one: dragged back
        // to where it started, the generator is as it was. Handles give a drag's value from where it started for this, not from
        // where the last step left it
        internal void EditDefinition<DefinitionType>(ChiselNodeGeneratorComponent<DefinitionType> generator)
            where DefinitionType : IChiselNodeGenerator, new()
        {
            if (dragControl != GUIUtility.hotControl)
            {
                dragControl   = GUIUtility.hotControl;
                dragGenerator = null;
                dragStart     = null;
            }

            // a point put on a side of its shape: the sides keep their surfaces, before validating grows them
            var shaped       = generator as IChiselShapeSides;
            var pointsBefore = shaped?.Shape?.controlPoints;

            // only one generator has the handle that is dragged: once known, the others have nothing to start from
            if (Event.current.type == EventType.MouseDrag && dragControl != 0 && (dragGenerator == null || dragGenerator == generator))
            {
                var before    = JsonUtility.ToJson(generator.definition);
                // recorded as the last step left it, as that is what this step changes
                var fromStart = dragStart != null && dragStart != before && RecordUndo(Undo.GetCurrentGroupName(), generator);
                if (fromStart)
                {
                    pointsBefore = pointsBefore?.Clone() as CurveControlPoint2D[];
                    JsonUtility.FromJsonOverwrite(dragStart, generator.definition);
                }

                changeRefused = false;
                EditorGUI.BeginChangeCheck();
                generator.definition.OnEdit(this);
                var changed = EditorGUI.EndChangeCheck();
                if (changed && dragStart == null)
                {
                    dragGenerator = generator;
                    dragStart     = before;
                }
                if (fromStart && (!changed || changeRefused))
                    JsonUtility.FromJsonOverwrite(before, generator.definition);
            } else
                generator.definition.OnEdit(this);

            var pointsAfter = shaped?.Shape?.controlPoints;
            if (!ReferenceEquals(pointsBefore, pointsAfter))
                generator.KeepSurfacesOfSides(pointsBefore, pointsAfter, shaped.FirstSideSurface);
        }

        public void End()
        {
            if (s_EditorHandlesToDraw.Count > 0)
            {
                foreach (var handle in s_EditorHandlesToDraw)
                {
                    var focus = s_HighlightHandles.Contains(handle);
                    handle.Draw(this, focus);
                }
            }
            if (this.mouseCursor.HasValue)
            {
                var rect = sceneView.position;
                rect.min = Vector2.zero;
                EditorGUIUtility.AddCursorRect(rect, this.mouseCursor.Value);
            }
            s_HighlightHandles.Clear();
            s_EditorHandlesToDraw.Clear();
            this.focusControl = 0;
            this.disabled = true;
            this.generator = null;
            this.modified = false;
            this.lastHandleHadFocus = false;
            this.generatorTransform = null;
            this.sceneView = null;
            this.camera = null;
            this.mouseCursor = null;

        }

        static Ray s_InternalMouseRay;
        public Ray mouseRay => MouseRay;
        public float GetHandleSize(Vector3 position) => UnityEditor.HandleUtility.GetHandleSize(position);
        public bool isEditingMeasurement => Measurements.IsEditing;

        static Ray MouseRay
        {
            get
            {
                var matrix = Handles.inverseMatrix;
                var mouseRay = s_InternalMouseRay;
                mouseRay.origin = matrix.MultiplyPoint(mouseRay.origin);
                mouseRay.direction = matrix.MultiplyVector(mouseRay.direction);
                return mouseRay;
            }
        }

        readonly static HashSet<IChiselEditorHandle> s_EditorHandlesToDraw = new();
        readonly static HashSet<IChiselEditorHandle> s_HighlightHandles = new();

        public bool IsIn2DMode
        {
            get
            {
                return sceneView != null && sceneView.isRotationLocked && camera.orthographic;
            }
        }

        int focusControl;

        ChiselNodeComponent generator;
        Transform generatorTransform;
        public bool modified { get; private set; }

        public MouseCursor? mouseCursor { get; set; }
        public Matrix4x4 matrix { get { return Handles.matrix; } set { Handles.matrix = value; } }
        public Matrix4x4 inverseMatrix { get { return Handles.inverseMatrix; } }
        public SceneView sceneView { get; private set; }
        public Camera camera { get; private set; }

        public bool lastHandleHadFocus { get; private set; }
        // while something is dragged, the handle with focus is the one being dragged
        public bool lastHandleIsDragged => lastHandleHadFocus && GUIUtility.hotControl != 0;
        public bool disabled { get; private set; }

        public bool backfaced { get; set; }
        public Color color
        {
            get { return Handles.color; }
            set { Handles.color = value; }
        }

        public Vector3 moveSnappingSteps
        {
            get
            {
                return Chisel.Editors.Snapping.MoveSnappingSteps;
            }
        }

        public readonly Dictionary<ChiselNodeComponent, object> generatorStateLookup = new Dictionary<ChiselNodeComponent, object>();

        public object generatorState 
        { 
            get
            {
                if (!generator)
                    return null;
                if (generatorStateLookup.TryGetValue(generator, out object val))
                    return val;
                return null;
            }
            set
            {
                if (generator)
                    generatorStateLookup[generator] = value;
            } 
        }



        static float3[] s_CircleVertices;
        static void GenerateCircleVertices()
        {
            if (s_CircleVertices == null)
                BrushMeshFactory.GetCircleVertices(1.0f, 1.0f, 72, ref s_CircleVertices);
        }


        public bool IsSufaceBackFaced(Vector3 point, Vector3 normal)
        {
            var inverseMatrix = UnityEditor.Handles.inverseMatrix;
            var cameraLocalPos = inverseMatrix.MultiplyPoint(camera.transform.position);
            var cameraLocalForward = inverseMatrix.MultiplyVector(camera.transform.forward);
            var isCameraOrthographic = camera.orthographic;

            var cosV = isCameraOrthographic ? Vector3.Dot(normal, -cameraLocalForward) :
                                              Vector3.Dot(normal, (cameraLocalPos - point));

            return (cosV < -0.0001f);
        }

        const float kVertexHandleSize = 0.005f;

        interface IChiselEditorHandle
        {
            float MouseDistance();
            void Draw(IChiselHandles handles, bool focus);
        }

        struct LineHandle : IChiselEditorHandle, IChiselLineHandle
        {
            public Vector3 From { get; set; }
            public Vector3 To { get; set; }
            public Color Color { get; set; }
            public float DashSize { get; set; }
            public bool HighlightOnly { get; set; }

            const float kDefaultThickness = 1.0f;

            public readonly void Draw(IChiselHandles handles, bool focus)
            {
                handles.color = handles.GetStateColor(Color, focus, false);
                ChiselOutlineRenderer.DrawLine(From, To, LineMode.ZTest, kDefaultThickness, DashSize);
                handles.color = handles.GetStateColor(Color, focus, true);
                ChiselOutlineRenderer.DrawLine(From, To, LineMode.NoZTest, kDefaultThickness, DashSize);
            }

            public readonly float MouseDistance()
            {
                if (HighlightOnly)
                    return float.PositiveInfinity;
                return HandleUtility.DistanceToLine(From, To);
            }

            public readonly bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true)
            {
                if (interpolate)
                {
                    closestPoint = HandleUtility.ClosestPointToPolyLine(From, To);
                    return true;
                }
                var dist1 = HandleUtility.DistanceToCircle(From, HandleUtility.GetHandleSize(From) * kVertexHandleSize);
                var dist2 = HandleUtility.DistanceToCircle(To, HandleUtility.GetHandleSize(To) * kVertexHandleSize);
                if (dist1 < dist2)
                    closestPoint = From;
                else
                    closestPoint = To;
                return true;
            }
        }

        struct PolygonHandle : IChiselEditorHandle, IChiselPolygonHandle
        {
            Vector3[] vertices3D;
            Vector2[] vertices2D;
            Plane plane;
            Vector3 tangent;
            Vector3 binormal;

            public Vector3[] Vertices
            {
                get { return vertices3D; }
                set { SetVertices(value); }
            }
            public Color Color { get; set; }
            public float DashSize { get; set; }

            const float kDefaultThickness = 1.0f;

            void SetVertices(Vector3[] input)
            {
                vertices3D = input;
                if (input == null ||
                    input.Length < BrushMesh.kMinimumVertices)
                {
                    vertices2D = null;
                    return;
                }

                if (vertices2D == null ||
                    vertices2D.Length != vertices3D.Length)
                    vertices2D = new Vector2[vertices3D.Length];

                plane = MathExtensions.CalculatePlane(input);
				Chisel.Editors.GeometryUtility.CalculateTangents(plane.normal, out tangent, out binormal);

                for (int i = 0; i < vertices2D.Length; i++)
                {
                    var vertex = vertices3D[i];
                    var x = Vector3.Dot(tangent, vertex);
                    var y = Vector3.Dot(binormal, vertex);
                    vertices2D[i] = new Vector2(x, y);
                }
            }

            public void Draw(IChiselHandles handles, bool focus)
            {
                if (Vertices == null || Vertices.Length < BrushMesh.kMinimumVertices)
                    return;

                handles.color = handles.GetStateColor(Color, focus, false);
                ChiselOutlineRenderer.DrawLineLoop(Vertices, 0, Vertices.Length, LineMode.ZTest, kDefaultThickness, DashSize);

                handles.color = handles.GetStateColor(Color, focus, true);
                ChiselOutlineRenderer.DrawLineLoop(Vertices, 0, Vertices.Length, LineMode.NoZTest, kDefaultThickness, DashSize);
            }

            public float MouseDistance()
            {
                if (Vertices == null || Vertices.Length < BrushMesh.kMinimumVertices)
                    return float.PositiveInfinity;

                var mouseRay = MouseRay;
                if (plane.Raycast(mouseRay, out var intersectionDist))
                {
                    var intersectionPoint = mouseRay.GetPoint(intersectionDist);

                    var x = Vector3.Dot(tangent, intersectionPoint);
                    var y = Vector3.Dot(binormal, intersectionPoint);
                    var planePoint = new Vector2(x, y);

                    if (MathExtensions.ContainsPoint(vertices2D, planePoint))
                        return 0;
                }

                var minDistance = HandleUtility.DistanceToLine(Vertices[Vertices.Length - 1], Vertices[0]);
                for (int i = 1; i < Vertices.Length; i++)
                    minDistance = Mathf.Min(minDistance, HandleUtility.DistanceToLine(Vertices[i - 1], Vertices[i]));
                return minDistance;
            }

            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true)
            {
                closestPoint = Vector3.zero;
                if (Vertices == null || Vertices.Length < BrushMesh.kMinimumVertices)
                    return false;

                if (interpolate)
                {
                    closestPoint = HandleUtility.ClosestPointToPolyLine(Vertices);
                    return true;
                }

                var mouseRay = MouseRay;
                if (plane.Raycast(mouseRay, out var intersectionDist))
                {
                    var intersectionPoint = mouseRay.GetPoint(intersectionDist);

                    var x = Vector3.Dot(tangent, intersectionPoint);
                    var y = Vector3.Dot(binormal, intersectionPoint);
                    var planePoint = new Vector2(x, y);

                    if (MathExtensions.ContainsPoint(vertices2D, planePoint))
                    {
                        closestPoint = intersectionPoint;
                        return true;
                    }
                }

                var vertex = Vertices[0];
                var dist = HandleUtility.DistanceToCircle(vertex, HandleUtility.GetHandleSize(vertex) * kVertexHandleSize);
                closestPoint = vertex;
                for (int i = 1; i < Vertices.Length; i++)
                {
                    vertex = Vertices[i];
                    var newDist = HandleUtility.DistanceToCircle(vertex, HandleUtility.GetHandleSize(vertex) * kVertexHandleSize);
                    if (newDist < dist)
                        closestPoint = vertex;
                }
                return true;
            }
        }

        struct LineLoopHandle : IChiselEditorHandle, IChiselLineLoopHandle
        {
            public Vector3[] Vertices { get; set; }
            public int Offset { get; set; }
            public int Count { get; set; }
            public Color Color { get; set; }
            public float DashSize { get; set; }

            const float kDefaultThickness = 1.0f;

            public void Draw(IChiselHandles handles, bool focus)
            {
                if (Vertices == null || Vertices.Length == 0)
                    return;
                handles.color = handles.GetStateColor(Color, focus, false);
                ChiselOutlineRenderer.DrawLineLoop(Vertices, Offset, Count, LineMode.ZTest, kDefaultThickness, DashSize);
                handles.color = handles.GetStateColor(Color, focus, true);
                ChiselOutlineRenderer.DrawLineLoop(Vertices, Offset, Count, LineMode.NoZTest, kDefaultThickness, DashSize);
            }

            public float MouseDistance()
            {
                if (Vertices == null || Vertices.Length == 0)
                    return float.PositiveInfinity;
                if (Count < 2)
                    return float.PositiveInfinity;
                var minDistance = HandleUtility.DistanceToLine(Vertices[Offset + Count - 1], Vertices[Offset + 0]);
                for (int i = 1; i < Count; i++)
                    minDistance = Mathf.Min(minDistance, HandleUtility.DistanceToLine(Vertices[Offset + i - 1], Vertices[Offset + i]));
                return minDistance;
            }

            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true)
            {
                closestPoint = Vector3.zero;
                if (Vertices == null || Vertices.Length == 0)
                    return false;

                if (interpolate)
                {
                    if (Count < 2)
                        return false;
                    closestPoint = HandleUtility.ClosestPointToPolyLine(Vertices);
                    return true;
                }

                if (Count < 1)
                    return false;

                var vertex = Vertices[Offset];
                var dist = HandleUtility.DistanceToCircle(vertex, HandleUtility.GetHandleSize(vertex) * kVertexHandleSize);
                closestPoint = vertex;
                for (int i = 1; i < Count; i++)
                {
                    vertex = Vertices[Offset + i];
                    var newDist = HandleUtility.DistanceToCircle(vertex, HandleUtility.GetHandleSize(vertex) * kVertexHandleSize);
                    if (newDist < dist)
                        closestPoint = vertex;
                }
                return true;
            }
        }

        struct NormalHandle : IChiselEditorHandle, IChiselNormalHandle
        {
            public Vector3 Origin { get; set; }
            public Vector3 Normal { get; set; }
            public Color Color { get; set; }
            public float DashSize { get; set; }


            float HandleSize { get { return UnityEditor.HandleUtility.GetHandleSize(Origin) * 0.05f; } }

            const float kDefaultThickness = 1.0f;

            public void Draw(IChiselHandles handles, bool focus)
            {
                var size = HandleSize;
                if (focus)
                {
                    handles.color = handles.GetStateColor(Color, focus, false);
                    UnityEditor.Handles.ArrowHandleCap(0, Origin, Quaternion.LookRotation(Normal), size * 20, EventType.Repaint);
                    SceneHandles.RenderBorderedCircle(Origin, size);
                } else
                {
                    var dstPoint = Origin + (Normal.normalized * size * 10);
                    handles.color = handles.GetStateColor(Color, focus, false);
                    ChiselOutlineRenderer.DrawLine(Origin, dstPoint, LineMode.ZTest, kDefaultThickness, DashSize);
                    handles.color = handles.GetStateColor(Color, focus, true);
                    ChiselOutlineRenderer.DrawLine(Origin, dstPoint, LineMode.NoZTest, kDefaultThickness, DashSize);
                }
                SceneHandles.RenderBorderedCircle(Origin, size);
            }

            public float MouseDistance()
            {
                var size = HandleSize;
                return Math.Min(UnityEditor.HandleUtility.DistanceToCircle(Origin, size),
                                UnityEditor.HandleUtility.DistanceToLine(Origin, Origin + (Normal.normalized * size * 10)));
            }

            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true)
            {
                closestPoint = Origin;
                return true;
            }
        }

        struct EllipsoidHandle : IChiselEditorHandle, IChiselCircleHandle, IChiselEllipsoidHandle
        {
            float diameterX;
            float diameterZ;
            float rotation;
            float startAngle;
            float totalAngles;

            public Vector3 Center { get; set; }
            public Vector3 Normal { get; set; }
            public float Diameter { get => Mathf.Max(diameterX, diameterZ); set => diameterX = diameterZ = Mathf.Abs(value); }
            public float DiameterX { get => diameterX; set => diameterX = Mathf.Abs(value); }
            public float DiameterZ { get => diameterZ; set => diameterZ = Mathf.Abs(value); }
            public float Rotation { get => rotation; set => rotation = value % 360.0f; }
            public float StartAngle { get => startAngle; set => startAngle = value % 360.0f; }
            public float TotalAngles { get => totalAngles; set => totalAngles = Mathf.Clamp(value, 1, 360.0f); }
            public Color Color { get; set; }
            public float DashSize { get; set; }
            public Vector3 Outward { get; set; }

            const float kDefaultThickness = 1.0f;

            // Seen from inside the shape, the part of the circle behind the points where the lines from the camera just
            // touch it; in the circle's own space, where it's a circle of radius 1 around the origin
            bool IsBehind(Matrix4x4 toWorld, out Vector3 toCamera, out float chord)
            {
                toCamera = Vector3.zero;
                chord = 0;
                var camera = Camera.current;
                if (camera == null || Outward == Vector3.zero)
                    return false;
                var handlesMatrix = Handles.matrix;
                var camInHandles  = handlesMatrix.inverse.MultiplyPoint(camera.transform.position);
                var inside = camera.orthographic ? Vector3.Dot(handlesMatrix.inverse.MultiplyVector(camera.transform.forward), Outward) > 0
                                                 : Vector3.Dot(camInHandles - Center, Outward) < 0;
                if (!inside)
                    return false;
                var toLocal = toWorld.inverse;
                if (camera.orthographic)
                {
                    toCamera = toLocal.MultiplyVector(-camera.transform.forward);
                    toCamera.y = 0;
                    if (toCamera.sqrMagnitude < 1e-8f)
                        return false;
                    toCamera.Normalize();
                    return true;
                }
                toCamera = toLocal.MultiplyPoint(camera.transform.position);
                toCamera.y = 0;
                var distance = toCamera.magnitude;
                // above the circle itself all of it is in view
                if (distance <= 1.0f)
                    return false;
                toCamera /= distance;
                chord = 1.0f / distance;
                return true;
            }

            Matrix4x4 StartAngleTransform
            {
                get
                {
                    if (startAngle == 0 || totalAngles == 360.0f)
                        return Matrix4x4.identity;
                    return Matrix4x4.TRS(Vector3.zero, Quaternion.AngleAxis(startAngle, Vector3.up), Vector3.one);
                }
            }

            Matrix4x4 WorldTransform
            {
                get
                {
                    return Matrix4x4.TRS(Center, Quaternion.AngleAxis(rotation, Normal), new Vector3(diameterX * 0.5f, 1.0f, diameterZ * 0.5f));
                }
            }

            Matrix4x4 EllipsoidTransform
            {
                get
                {
                    return WorldTransform *
                            StartAngleTransform;
                }
            }

            public Vector3 GetPointAtDegree(float degree)
            {
                GenerateCircleVertices();
                degree = degree % 360;
                degree = (360 + degree) % 360;
                var index = Mathf.RoundToInt((degree / 360) * s_CircleVertices.Length);

                var transform = EllipsoidTransform;
                return transform.MultiplyPoint(s_CircleVertices[index]);
            }

            public void Draw(IChiselHandles handles, bool focus)
            {
                GenerateCircleVertices();

                var maxLines = s_CircleVertices.Length;
                var count = Mathf.Clamp(Mathf.CeilToInt((maxLines / 360.0f) * totalAngles) + 1, 1, maxLines);

                var prevMatrix = Handles.matrix;
                var transform = this.EllipsoidTransform;
                var hasBehind = IsBehind(prevMatrix * transform, out var toCamera, out var chord);
                Handles.matrix = prevMatrix * transform;

                if (hasBehind)
                {
                    // segment by segment: the part behind fainter, the rest as it always is
                    var front  = handles.GetStateColor(Color, focus, false);
                    var faint  = front; faint.a *= 0.3f;
                    var hidden = handles.GetStateColor(Color, focus, true);
                    var hiddenFaint = hidden; hiddenFaint.a *= 0.3f;
                    var segments = count < maxLines ? count - 1 : maxLines;
                    for (int i = 0; i < segments; i++)
                    {
                        var from   = s_CircleVertices[i];
                        var to     = s_CircleVertices[(i + 1) % maxLines];
                        var behind = Vector3.Dot((from + to) * 0.5f, toCamera) < chord;
                        handles.color = behind ? faint : front;
                        ChiselOutlineRenderer.DrawLine(from, to, LineMode.ZTest, kDefaultThickness, DashSize);
                        handles.color = behind ? hiddenFaint : hidden;
                        ChiselOutlineRenderer.DrawLine(from, to, LineMode.NoZTest, kDefaultThickness, DashSize);
                    }
                    Handles.matrix = prevMatrix;
                    return;
                }

                handles.color = handles.GetStateColor(Color, focus, false);
                if (count < maxLines)
                {
                    ChiselOutlineRenderer.DrawContinuousLines(s_CircleVertices, 0, count, LineMode.ZTest, kDefaultThickness, DashSize);
                } else
                    ChiselOutlineRenderer.DrawLineLoop(s_CircleVertices, 0, count, LineMode.ZTest, kDefaultThickness, DashSize);

                handles.color = handles.GetStateColor(Color, focus, true);
                if (count < maxLines)
                {
                    ChiselOutlineRenderer.DrawContinuousLines(s_CircleVertices, 0, count, LineMode.NoZTest, kDefaultThickness, DashSize);
                } else
                    ChiselOutlineRenderer.DrawLineLoop(s_CircleVertices, 0, count, LineMode.NoZTest, kDefaultThickness, DashSize);

                Handles.matrix = prevMatrix;
            }

            public float MouseDistance()
            {
                GenerateCircleVertices();

                var prevMatrix = Handles.matrix;
                var transform = prevMatrix * this.EllipsoidTransform;
                Handles.matrix = transform;
                try
                {
                    if (TotalAngles != 360)
                        return HandleUtility.DistanceToArc(Vector3.zero, Vector3.up, Vector3.forward, totalAngles, 1.0f);
                    return HandleUtility.DistanceToDisc(Vector3.zero, Vector3.up, 1.0f);
                }
                finally
                {
                    Handles.matrix = prevMatrix;
                }
            }

            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true)
            {
                var mouseRay = MouseRay;
                var plane = new Plane(Normal, Center);
                closestPoint = Vector3.zero;
                if (!plane.Raycast(mouseRay, out var intersectionDist))
                    return false;

                var intersectionPoint = mouseRay.GetPoint(intersectionDist);

                var transform = EllipsoidTransform;
                var invTransform = transform.inverse;

                var closestPointOnCircle = invTransform.MultiplyPoint(intersectionPoint).normalized;

                if (interpolate)
                {
                    var angle = (720 + Vector3.SignedAngle(closestPointOnCircle, Vector3.right, Vector3.up)) % 360;
                    if (angle < 0 || angle >= totalAngles)
                        return false;
                    closestPoint = transform.MultiplyPoint(closestPointOnCircle);
                    return true;
                }

                var maxLines = s_CircleVertices.Length;
                var count = Mathf.Clamp(Mathf.CeilToInt((maxLines / 360.0f) * totalAngles) + 1, 1, maxLines);

                var cmpClosestPoint = transform.MultiplyPoint(closestPointOnCircle);
                var currVertex = transform.MultiplyPoint(s_CircleVertices[0]);
                var currDist = math.length(cmpClosestPoint - currVertex);
                closestPoint = currVertex;
                for (int i = 1; i < count; i++)
                {
                    currVertex = transform.MultiplyPoint(s_CircleVertices[i]);
                    var newDist = math.length(cmpClosestPoint - currVertex);
                    if (newDist < currDist)
                    {
                        closestPoint = currVertex;
                        currDist = newDist;
                    }
                }
                return true;
            }
        }

        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, Color color, float rotation = 0, float startAngle = 0, float angles = 360, float dashSize = 0) { return new EllipsoidHandle { Center = center, Normal = normal, DiameterX = diameterX, DiameterZ = diameterZ, Color = color, Rotation = rotation, StartAngle = startAngle, TotalAngles = angles, DashSize = dashSize }; }
        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, float rotation = 0, float startAngle = 0, float angles = 360, float dashSize = 0) { return new EllipsoidHandle { Center = center, Normal = normal, DiameterX = diameterX, DiameterZ = diameterZ, Color = color, Rotation = rotation, StartAngle = startAngle, TotalAngles = angles, DashSize = dashSize }; }

        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, Color color, float startAngle = 0, float angles = 360, float dashSize = 0) { return new EllipsoidHandle { Center = center, Normal = normal, DiameterX = diameter, DiameterZ = diameter, Color = color, StartAngle = startAngle, TotalAngles = angles, DashSize = dashSize }; }
        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, float startAngle = 0, float angles = 360, float dashSize = 0) { return new EllipsoidHandle { Center = center, Normal = normal, DiameterX = diameter, DiameterZ = diameter, Color = color, StartAngle = startAngle, TotalAngles = angles, DashSize = dashSize }; }

        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, Color color, float dashSize = 0, bool highlightOnly = false) { return new LineHandle { From = from, To = to, Color = color, DashSize = dashSize, HighlightOnly = highlightOnly }; }
        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, float dashSize = 0, bool highlightOnly = false) { return new LineHandle { From = from, To = to, Color = this.color, DashSize = dashSize, HighlightOnly = highlightOnly }; }

        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, Color color, float dashSize = 0) { return new LineLoopHandle { Vertices = vertices, Offset = 0, Count = vertices.Length, Color = color, DashSize = dashSize }; }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, float dashSize = 0) { return new LineLoopHandle { Vertices = vertices, Offset = 0, Count = vertices.Length, Color = this.color, DashSize = dashSize }; }

        public IChiselPolygonHandle CreatePolygonHandle(Vector3[] vertices, Color color, float dashSize = 0) { return new PolygonHandle { Vertices = vertices, Color = color, DashSize = dashSize }; }
        public IChiselPolygonHandle CreatePolygonHandle(Vector3[] vertices, float dashSize = 0) { return new PolygonHandle { Vertices = vertices, Color = this.color, DashSize = dashSize }; }

        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count, Color color, float dashSize = 0) { return new LineLoopHandle { Vertices = vertices, Offset = offset, Count = count, Color = color, DashSize = dashSize }; }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count, float dashSize = 0) { return new LineLoopHandle { Vertices = vertices, Offset = offset, Count = count, Color = this.color, DashSize = dashSize }; }

        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, Color color, float dashSize = 0) { return new NormalHandle { Origin = origin, Normal = normal, Color = color, DashSize = dashSize }; }
        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, float dashSize = 0) { return new NormalHandle { Origin = origin, Normal = normal, Color = this.color, DashSize = dashSize }; }



        bool TryGetClosestPoint(IChiselHandle[] handles, int handleCount, out Vector3 closestPoint, bool interpolate = true)
        {
            Vector3? foundClosestPoint = null;
            if (handles != null && handleCount > 0)
            {
                var mouseRay = MouseRay;
                var lineDistance = float.PositiveInfinity;
                for (int i = 0; i < handleCount; i++)
                {
                    if (!handles[i].TryGetClosestPoint(out Vector3 point, interpolate))
                        continue;

                    var newLineDistance = HandleUtility.DistancePointLine(point, mouseRay.origin, mouseRay.direction * 10000);
                    if (newLineDistance > lineDistance)
                        continue;

                    if (foundClosestPoint.HasValue &&
                        Mathf.Abs(newLineDistance - lineDistance) < float.Epsilon)
                    {
                        if ((foundClosestPoint.Value - mouseRay.origin).sqrMagnitude < (point - mouseRay.origin).sqrMagnitude)
                            continue;
                    }

                    lineDistance = newLineDistance;
                    foundClosestPoint = point;
                }
            }
            closestPoint = foundClosestPoint ?? Vector3.zero;
            return foundClosestPoint.HasValue;
        }

		public bool TryGetClosestPoint(IChiselHandle[] handles, out Vector3 closestPoint, bool interpolate = true)
		{
			return TryGetClosestPoint(handles, handles.Length, out closestPoint, interpolate);
		}

		public bool TryGetClosestPoint(IChiselHandle handle, out Vector3 closestPoint, bool interpolate = true)
        {
            var singleHandleArray = ArrayPool<IChiselHandle>.Shared.Rent(1);
            try
            {
                singleHandleArray[0] = handle;
                return TryGetClosestPoint(singleHandleArray, 1, out closestPoint, interpolate);
            }
            finally
            {
				ArrayPool<IChiselHandle>.Shared.Return(singleHandleArray);
			}
        }

        void DoRenderHandles(IChiselHandle[] handles, int handleCount)
        {
            var id = GUIUtility.GetControlID(kDoSlider1DHandleHash, FocusType.Passive);
            switch (Event.current.GetTypeForControl(id))
            {
                case EventType.Repaint:
                {
                    var hot = (GUIUtility.hotControl == id);
                    var focus = lastHandleHadFocus || hot;
                    for (int i = 0; i < handleCount; i++)
                    {
                        if (focus) s_HighlightHandles.Add((IChiselEditorHandle)handles[i]);
                        s_EditorHandlesToDraw.Add((IChiselEditorHandle)handles[i]);
                    }
                    break;
                }
            }
        }

        public void DoRenderHandles(IChiselHandle[] handles)
        {
            DoRenderHandles(handles, handles.Length);
		}


		internal static int kDoSlider1DHandleHash = "DoSlider1DHandle".GetHashCode();
        bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle[] handles, int handleCount, float snappingStep = 0, string undoMessage = null)
        {
            if (handles != null && handleCount == 0)
                return false;
            
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kDoSlider1DHandleHash, FocusType.Passive);
            
            var axis = Axis.Y;
            if (snappingStep == 0)
                snappingStep = Chisel.Editors.Snapping.MoveSnappingSteps[(int)axis];
            var capFunction = (handles == null) ? null : Chisel.Editors.SceneHandles.NullCap;
            var newPosition = Chisel.Editors.SceneHandles.Slider1DHandle(id, axis, position, direction, snappingStep, 1.0f, capFunction);
            this.lastHandleHadFocus = focusControl == id;
            if (lastHandleHadFocus)
                mouseCursor = Chisel.Editors.SceneHandleUtility.GetCursorForDirection(Vector3.zero, direction);
            if (handles != null &&
				handleCount > 0)
            {
                switch (Event.current.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        var minDistance = ((IChiselEditorHandle)handles[0]).MouseDistance();
                        for (int i = 1; i < handleCount; i++)
                            minDistance = Mathf.Min(minDistance, ((IChiselEditorHandle)handles[i]).MouseDistance());
                        UnityEditor.HandleUtility.AddControl(id, minDistance);
                        break;
                    }
                    case EventType.Repaint:
                    {
                        var hot   = (GUIUtility.hotControl == id);
                        var focus = lastHandleHadFocus || hot;
                        for (int i = 0; i < handleCount; i++)
                        {
                            if (focus) s_HighlightHandles.Add((IChiselEditorHandle)handles[i]);
                            s_EditorHandlesToDraw.Add((IChiselEditorHandle)handles[i]);
                        }
                        break;
                    }
                }
            }
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            position = newPosition;
            this.modified = true;
            return true;
        }

		public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null)
        {
            return DoSlider1DHandle(ref position, direction, handles, handles.Length, snappingStep, undoMessage);

		}


        public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null)
		{
			var singleHandleArray = ArrayPool<IChiselHandle>.Shared.Rent(1);
			try
			{
			    singleHandleArray[0] = handle;
                return DoSlider1DHandle(ref position, direction, singleHandleArray, 1, snappingStep, undoMessage);
			}
			finally
			{
				ArrayPool<IChiselHandle>.Shared.Return(singleHandleArray);
			}
		}


		public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null)
        {
            return DoSlider1DHandle(ref distance, center, direction, handles, handles.Length, snappingStep, undoMessage);

		}

		bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle[] handles, int handleCount, float snappingStep = 0, string undoMessage = null)
        {
            if (handles != null && handleCount == 0)
                return false;

            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kDoSlider1DHandleHash, FocusType.Passive);

            var axis = Axis.Y;
            if (snappingStep == 0)
                snappingStep = Chisel.Editors.Snapping.MoveSnappingSteps[(int)axis];
            var capFunction = (handles == null) ? null : Chisel.Editors.SceneHandles.NullCap;
            direction.Normalize();
            var position = center + (direction * distance);
            var newPosition = Chisel.Editors.SceneHandles.Slider1DHandle(id, axis, position, direction, snappingStep, 1.0f, capFunction);
            this.lastHandleHadFocus = focusControl == id;
            if (lastHandleHadFocus)
                mouseCursor = Chisel.Editors.SceneHandleUtility.GetCursorForDirection(Vector3.zero, direction);
            if (handles != null &&
				handleCount > 0)
            {
                switch (Event.current.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        var minDistance = ((IChiselEditorHandle)handles[0]).MouseDistance();
                        for (int i = 1; i < handleCount; i++)
                            minDistance = Mathf.Min(minDistance, ((IChiselEditorHandle)handles[i]).MouseDistance());
                        UnityEditor.HandleUtility.AddControl(id, minDistance);
                        break;
                    }
                    case EventType.Repaint:
                    {
                        var hot = (GUIUtility.hotControl == id);
                        var focus = lastHandleHadFocus || hot;
                        for (int i = 0; i < handleCount; i++)
                        {
                            if (focus) s_HighlightHandles.Add((IChiselEditorHandle)handles[i]);
                            s_EditorHandlesToDraw.Add((IChiselEditorHandle)handles[i]);
                        }
                        break;
                    }
                }
            }
			//Chisel.Editors.SceneHandles.OutlinedDotHandleCap(-1, position, Quaternion.LookRotation(direction), UnityEditor.HandleUtility.GetHandleSize(position) * 0.05f, Event.current.type);
			//Chisel.Editors.SceneHandles.OutlinedDotHandleCap(-1, newPosition, Quaternion.LookRotation(direction), UnityEditor.HandleUtility.GetHandleSize(newPosition) * 0.05f, Event.current.type);
			if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            distance = Vector3.Dot(newPosition - center, direction); 
            //Debug.Log(distance);
            this.modified = true;
            return true;
        }

        public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null)
		{
			var singleHandleArray = ArrayPool<IChiselHandle>.Shared.Rent(1);
			try
			{
			    singleHandleArray[0] = handle;
                return DoSlider1DHandle(ref distance, center, direction, singleHandleArray, 1, snappingStep, undoMessage);
			}
			finally
			{
				ArrayPool<IChiselHandle>.Shared.Return(singleHandleArray);
			}
        }


        public bool DoCircleRotationHandle(ref float angle, Vector3 center, Vector3 normal, IChiselHandle handle, string undoMessage = null)
		{
			var singleHandleArray = ArrayPool<IChiselHandle>.Shared.Rent(1);
			try
			{
			    singleHandleArray[0] = handle;
                return DoCircleRotationHandle(ref angle, center, normal, singleHandleArray, 1, undoMessage);
			}
			finally
			{
				ArrayPool<IChiselHandle>.Shared.Return(singleHandleArray);
			}
        }

        internal static int kDoCircleRotationHandleHash = "DoCircleRotationHandle".GetHashCode();
        internal static Vector3 s_RotationVector = Vector3.forward;
        bool DoCircleRotationHandle(ref float angle, Vector3 center, Vector3 normal, IChiselHandle[] handles, int handleCount, string undoMessage = null)
        {
            if (handles != null && handleCount == 0)
                return false;
            
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kDoCircleRotationHandleHash, FocusType.Passive);
            
            var capFunction = (handles == null) ? null : Chisel.Editors.SceneHandles.NullCap;

            var rotation = Quaternion.AngleAxis(angle, normal);
            if (GUIUtility.hotControl == 0)
            {
                var vectorForward   = (rotation * Vector3.forward).normalized;
                var vectorBackward  = (rotation * Vector3.back).normalized;
                var vectorLeft      = (rotation * Vector3.left).normalized;
                var vectorRight     = (rotation * Vector3.right).normalized;

                var mouseRay        = MouseRay;
                var plane           = new Plane(normal, center);
                if (!plane.Raycast(mouseRay, out var intersectionDist))
                    return false;
                var intersectionPoint   = mouseRay.GetPoint(intersectionDist);
                var mouseAngle          = (intersectionPoint - center).normalized;

				//Chisel.Editors.SceneHandles.DrawLine(mouseRay.origin, mouseRay.origin + mouseRay.direction);
				//Chisel.Editors.SceneHandles.OutlinedDotHandleCap(-1, intersectionPoint, Quaternion.LookRotation(normal), UnityEditor.HandleUtility.GetHandleSize(intersectionPoint) * 0.05f, Event.current.type);

				s_RotationVector = Vector3.forward;
                var testDotA = Vector3.Dot(vectorForward, mouseAngle);
                var currDot  = testDotA;

                var testDotB = Vector3.Dot(vectorBackward, mouseAngle);
                if (testDotB > currDot) { s_RotationVector = Vector3.back; currDot = testDotB;  }

                var testDotC = Vector3.Dot(vectorLeft, mouseAngle);
                if (testDotC > currDot) { s_RotationVector = Vector3.left; currDot = testDotC; }

                var testDotD = Vector3.Dot(vectorRight, mouseAngle);
                if (testDotD > currDot) { s_RotationVector = Vector3.right; currDot = testDotA; }
            }
            
            Vector3 originalVector;
            originalVector      = (rotation * s_RotationVector).normalized;
            var currVector      = originalVector;

            var position    = center + currVector;
			Chisel.Editors.GeometryUtility.CalculateTangents(normal, out var right, out var forward);
            position = Chisel.Editors.SceneHandles.Slider2DHandle(id, position, Vector3.zero, normal, forward, right, 1.0f, capFunction, noSnapping: true);
            currVector = position - center;


			//Chisel.Editors.SceneHandles.OutlinedDotHandleCap(-1, position, Quaternion.LookRotation(normal), UnityEditor.HandleUtility.GetHandleSize(position) * 0.05f, Event.current.type);
			//Chisel.Editors.SceneHandles.DrawLine(center, center + currVector);
			//Chisel.Editors.SceneHandles.DrawLine(center, center + originalVector);

			var angleDiff   = MathExtensions.SignedAngle(originalVector, currVector.normalized, normal);
            var newAngle    = (angle + angleDiff);
            if (Snapping.RotateSnappingActive && Snapping.RotateSnappingStep != 0)
                newAngle = (int)(newAngle / Snapping.RotateSnappingStep) * Snapping.RotateSnappingStep;
            this.lastHandleHadFocus = focusControl == id;
            if (lastHandleHadFocus)
                mouseCursor = Chisel.Editors.SceneHandleUtility.GetCursorForCircleTangent(center, normal);
            if (handles != null &&
				handleCount > 0)
            {
                switch (Event.current.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        var minDistance = ((IChiselEditorHandle)handles[0]).MouseDistance();
                        for (int i = 1; i < handleCount; i++)
                            minDistance = Mathf.Min(minDistance, ((IChiselEditorHandle)handles[i]).MouseDistance());
                        UnityEditor.HandleUtility.AddControl(id, minDistance);
                        break;
                    }
                    case EventType.Repaint:
                    {
                        var hot   = (GUIUtility.hotControl == id);
                        var focus = lastHandleHadFocus || hot;
                        for (int i = 0; i < handleCount; i++)
                        {
                            if (focus) s_HighlightHandles.Add((IChiselEditorHandle)handles[i]);
                            s_EditorHandlesToDraw.Add((IChiselEditorHandle)handles[i]);
                        }
                        break;
                    }
                }
            }
            if (!EditorGUI.EndChangeCheck() || angle == newAngle)
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            angle = newAngle;
            this.modified = true;
            return true;
        }


		public bool DoCircleRotationHandle(ref float angle, Vector3 center, Vector3 normal, IChiselHandle[] handles, string undoMessage = null)
        {
            return DoCircleRotationHandle(ref angle, center, normal, handles, handles.Length, undoMessage);
		}


		public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle handle, string undoMessage = null)
		{
			var singleHandleArray = ArrayPool<IChiselHandle>.Shared.Rent(1);
			try
			{
			    singleHandleArray[0] = handle;
                return DoDistanceHandle(ref distance, center, normal, singleHandleArray, 1, undoMessage);
			}
			finally
			{
				ArrayPool<IChiselHandle>.Shared.Return(singleHandleArray);
			}
        }

        internal static int kDoDistanceHandleHash = "DoDistanceHandle".GetHashCode();
        bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle[] handles, int handleCount, string undoMessage = null)
        {
            if (handles != null && handleCount == 0)
                return false;
            
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kDoDistanceHandleHash, FocusType.Passive);
            
            var capFunction = (handles == null) ? null : Chisel.Editors.SceneHandles.NullCap;

            if (GUIUtility.hotControl == 0)
            {
                var mouseRay = MouseRay;
                var plane    = new Plane(normal, center);
                if (!plane.Raycast(mouseRay, out var intersectionDist))
                    return false;
                var intersectionPoint   = mouseRay.GetPoint(intersectionDist);
                s_RotationVector = (intersectionPoint - center).normalized;
            } else
            {
                var mouseRay = MouseRay;
                var plane = new Plane(normal, center);
                if (plane.Raycast(mouseRay, out var intersectionDist))
                {
                    var intersectionPoint = mouseRay.GetPoint(intersectionDist);
                    s_RotationVector = (intersectionPoint - center).normalized;
                }
            }

            var originalVector  = s_RotationVector;
            var currVector      = originalVector * distance;

            var position        = center + currVector;

#if true
			Chisel.Editors.GeometryUtility.CalculateTangents(normal, out var right, out var forward);
#else

            var delta       = (position - center).normalized;
            var activeGrid  = Grid.ActiveGrid;
            var currentAxis = Axis.X;
            var direction   = activeGrid.Right;
            var axisDot     = Mathf.Abs(Vector3.Dot(delta, direction));
            
            var testDirection   = activeGrid.Forward;
            var testAxisDot     = Mathf.Abs(Vector3.Dot(delta, testDirection));
            if (testAxisDot < axisDot) { axisDot = testAxisDot; currentAxis = Axis.Z; }
            
            testDirection   = activeGrid.Up;
            testAxisDot     = Mathf.Abs(Vector3.Dot(delta, testDirection));
            if (testAxisDot < axisDot) { axisDot = testAxisDot; currentAxis = Axis.Y; }

            //position        = Chisel.Editors.SceneHandles.Slider1DHandle(id, currentAxis, position, direction, capFunction);
            Vector3 right, forward;
            switch (currentAxis)
            {
                default:        { Chisel.Editors.GeometryUtility.CalculateTangents(normal, out right, out forward); break; }
                case Axis.X:    { right = activeGrid.Up;    forward = activeGrid.Forward; break; }
                case Axis.Y:    { right = activeGrid.Right; forward = activeGrid.Forward; break; }
                case Axis.Z:    { right = activeGrid.Right; forward = activeGrid.Up; break; }
            }
#endif
			position = Chisel.Editors.SceneHandles.Slider2DHandle(id, position, Vector3.zero, normal, forward, right, 1.0f, capFunction);
            currVector      = position - center;

            var newDistance = Vector3.Dot(originalVector, currVector);
            this.lastHandleHadFocus = focusControl == id;
            if (lastHandleHadFocus)
                mouseCursor = Chisel.Editors.SceneHandleUtility.GetCursorForDirection(center, originalVector);
            if (handles != null &&
				handleCount > 0)
            {
                switch (Event.current.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        var minDistance = ((IChiselEditorHandle)handles[0]).MouseDistance();
                        for (int i = 1; i < handleCount; i++)
                            minDistance = Mathf.Min(minDistance, ((IChiselEditorHandle)handles[i]).MouseDistance());
                        UnityEditor.HandleUtility.AddControl(id, minDistance);
                        break;
                    }
                    case EventType.Repaint:
                    {
                        var hot   = (GUIUtility.hotControl == id);
                        var focus = lastHandleHadFocus || hot;
                        for (int i = 0; i < handleCount; i++)
                        {
                            if (focus) s_HighlightHandles.Add((IChiselEditorHandle)handles[i]);
                            s_EditorHandlesToDraw.Add((IChiselEditorHandle)handles[i]);
                        }
                        break;
                    }
                }
            }
            if (!EditorGUI.EndChangeCheck() || distance == newDistance)
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            distance = newDistance;
            this.modified = true;
            return true;
        }

		public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle[] handles, string undoMessage = null)
        {
            return DoDistanceHandle(ref distance, center, normal, handles, handles.Length, undoMessage);

		}





		internal static int kDoDirectionHandleHash = "DoDirectionHandle".GetHashCode();
        public bool DoDirectionHandle(ref Vector3 position, Vector3 direction, float snappingStep = 0, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kDoDirectionHandleHash, FocusType.Passive);
            this.lastHandleHadFocus = focusControl == id;
            var prevColor = color;
            color = GetStateColor(color, lastHandleHadFocus, backfaced);
            var newPosition = Chisel.Editors.SceneHandles.DirectionHandle(id, position, direction, snappingStep: snappingStep);
            color = prevColor;
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            position = newPosition;
            this.modified = true;
            return true;
        }




        public void RenderBox(Bounds bounds) { HandleRendering.RenderBox(matrix, bounds); }
        public void RenderBoxMeasurements(Bounds bounds) { HandleRendering.RenderBoxMeasurements(matrix, bounds); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to) { Measurements.DrawLength(from, to); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null) { Measurements.DrawLength(from, to, forceValue, name); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName) { Measurements.DrawLength(from, to, forceValue, name, secondValue, secondName); }
        public void RenderLabel(Vector3 position, Vector3 toward, string text)
        {
            var prevColor = SceneHandles.Color;
            SceneHandles.Color = SceneHandles.StateColor(SceneHandles.MeasureColor);
            Measurements.DrawLabel(position, toward, 2, text);
            SceneHandles.Color = prevColor;
        }
        public void RenderCylinder(Bounds bounds, int segments) { HandleRendering.RenderCylinder(matrix, bounds, segments); }
        public void RenderOutline(Vector3[] points, int startIndex, int count) { HandleRendering.RenderOutline(matrix, points, startIndex, count); }
        public void RenderLine(Vector3 from, Vector3 to) { HandleRendering.RenderLine(matrix, from, to); }
        public void RenderShape(Curve2D shape, float height) { HandleRendering.RenderShape(matrix, shape, height); }

        public Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced)
        {
            var nonSelectedColor = baseColor;
            if (isBackfaced) nonSelectedColor.a *= Chisel.Editors.SceneHandles.BackfaceAlphaMultiplier;
            var focusColor = (hasFocus) ? Chisel.Editors.SceneHandles.SelectedColor : nonSelectedColor;
            return disabled ? Color.Lerp(focusColor, Chisel.Editors.SceneHandles.StaticColor, Chisel.Editors.SceneHandles.StaticBlend) : focusColor;
        }

        public void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawLine(from, to, lineMode, thickness, dashSize);
        }

        public void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize);
        }

        public void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize);
        }

        public void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize);
        }

        public void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize);
        }

        public void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize);
        }

        public void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize);
        }

        public void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize);
        }

        public void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            ChiselOutlineRenderer.DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize);
        }

        // Every change a handle makes goes through here, before it is made: false when it may not be made (a target is
        // locked, or checking it out failed)
        bool RecordUndo(string undoMessage, params UnityEngine.Object[] targets)
        {
            return ChiselEditability.TryRecord(targets, undoMessage);
        }

        // without a generator (a placement tool's preview) there is nothing to record or lock
        bool RecordUndo(string undoMessage)
        {
            return !generator || RecordUndo(undoMessage ?? $"Modified {generator.ChiselNodeTypeName}", generator);
        }

        public bool DoBoundsHandle(ref Bounds bounds, Vector3? snappingSteps = null, string undoMessage = null, bool fixedBottom = false)
        {
            EditorGUI.BeginChangeCheck();
            var newBounds = Chisel.Editors.SceneHandles.BoundsHandle(bounds, Quaternion.identity, snappingSteps: snappingSteps, fixedBottom: fixedBottom);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            bounds = newBounds;
            this.modified = true;
            return true;
        }

        public bool DoShapeHandle(ref Curve2D shape, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var newShape = Chisel.Editors.SceneHandles.Curve2DHandle(Matrix4x4.TRS(Vector3.zero, Quaternion.AngleAxis(90, Vector3.right), Vector3.one), shape);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            shape = newShape;
            this.modified = true;
            return true;
        }

        public bool DoShapeHandle(ref Curve2D shape, Matrix4x4 transformation, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var newShape = Chisel.Editors.SceneHandles.Curve2DHandle(transformation, shape);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            shape = newShape;
            this.modified = true;
            return true;
        }

        public bool DoRadiusHandle(ref float outerRadius, Vector3 normal, Vector3 position, bool renderDisc = true, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var newOuterRadius = Chisel.Editors.SceneHandles.RadiusHandle(normal, position, outerRadius, renderDisc: !renderDisc);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            outerRadius = newOuterRadius;
            this.modified = true;
            return true;
        }

        public bool DoRadius2DHandle(ref Vector3 radius, Vector3 center, Vector3 up, float minRadius = 0, float maxRadius = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var newRadius = radius;
            this.lastHandleHadFocus = Chisel.Editors.SceneHandles.Radius2DHandle(center, up, ref newRadius, ref newRadius, minRadius, minRadius, maxRadius, maxRadius, renderDisc);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            radius = newRadius;
            this.modified = true;
            return true;
        }

        public bool DoRadius2DHandle(ref Vector3 radius1, ref Vector3 radius2, Vector3 center, Vector3 up, float minRadius1 = 0, float minRadius2 = 0, float maxRadius1 = float.PositiveInfinity, float maxRadius2 = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var newRadius1 = radius1;
            var newRadius2 = radius2;
            this.lastHandleHadFocus = Chisel.Editors.SceneHandles.Radius2DHandle(center, up, ref newRadius1, ref newRadius2, minRadius1, minRadius2, maxRadius1, maxRadius2, renderDisc);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            radius1 = newRadius1;
            radius2 = newRadius2;
            this.modified = true;
            return true;
        }

        readonly static int kAngleRingHandleHash = "DoAngleRingHandle".GetHashCode();
        public bool DoAngleRingHandle(ref float angle, Vector3 center, Vector3 axis, Vector3 zeroDirection, float radius, string undoMessage = null, string name = null, Vector3? lineFrom = null, float sideRadius = 0)
        {
            var outline  = new RingOutline(new float2(radius, sideRadius > 0 ? sideRadius : radius), float2.zero);
            var position = outline.Position(angle, 0);
            if (!DoAngleRingHandle(ref position, center, axis, zeroDirection, outline, undoMessage, name, lineFrom))
                return false;
            angle = RingOutline.Angle(position);
            return true;
        }

        public bool DoAngleRingHandle(ref float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, RingOutline outline, string undoMessage = null, string name = null, Vector3? lineFrom = null, int ring = 0)
        {
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kAngleRingHandleHash, FocusType.Passive);
            this.lastHandleHadFocus = focusControl == id;
            var prevColor = color;
            color = GetStateColor(color, lastHandleHadFocus, backfaced);
            var newPosition = AngleRingHandle.DoHandle(id, position, center, axis, zeroDirection, outline, name, lineFrom, ring);
            color = prevColor;
            if (!EditorGUI.EndChangeCheck() || newPosition == position)
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            position = newPosition;
            this.modified = true;
            return true;
        }

        static readonly GUIContent s_LabelButtonContent = new();
        public bool DoLabelButton(Vector3 position, Vector3 direction, string text, string undoMessage = null)
        {
            s_LabelButtonContent.text = text;
            bool clicked;
            using (new Handles.DrawingScope(SceneHandles.MeasureColor))
                clicked = SceneHandles.ClickableLabel(position, direction, s_LabelButtonContent, fontSize: 32, fontStyle: FontStyle.Bold);
            if (!clicked)
                return false;
            if (!RecordUndo(undoMessage))
                return false;
            GUI.changed = true;
            this.modified = true;
            return true;
        }

        public bool DoBoxMeasurements(ref Bounds bounds, string undoMessage = null)
        {
            bool changed;
            using (new UnityEditor.Handles.DrawingScope(SceneHandles.MeasureColor, matrix))
                changed = Measurements.DrawLengths(ref bounds, editable: true);
            if (!changed)
                return false;
            if (!RecordUndo(undoMessage ?? "Typed a length"))
                return false;
            GUI.changed = true;
            this.modified = true;
            return true;
        }

        // a generator that shows none of its own gets one at its position
        bool moveGizmoShown;
        public void DoDefaultMoveGizmo()
        {
            if (!moveGizmoShown)
                DoMoveGizmo(Vector3.zero);
        }

        public bool DoMoveGizmo(Vector3 point)
        {
            moveGizmoShown = true;
            if (!generatorTransform || !ChiselEditorSettings.ShowMoveGizmo)
                return false;
            return MoveGizmo(generatorTransform, point, "Move Generator");
        }

        /// <summary>A move gizmo at a point, in the space of the handles' matrix, which is transform's: dragged, it moves
        /// transform as far. True when it was moved.</summary>
        internal static bool MoveGizmo(Transform transform, Vector3 point, string undoName)
        {
            var rotation = Tools.pivotRotation == PivotRotation.Local ? Quaternion.identity : Quaternion.Inverse(transform.rotation);
            EditorGUI.BeginChangeCheck();
            var moved = UnityEditor.Handles.PositionHandle(point, rotation);
            if (!EditorGUI.EndChangeCheck())
                return false;
            if (!ChiselEditability.TryRecord(transform, undoName))
                return false;
            transform.position += UnityEditor.Handles.matrix.MultiplyVector(moved - point);
            return true;
        }

        public bool DoDistanceMeasurement(ref float distance, Vector3 from, Vector3 to, string undoMessage = null, Vector3 offsetDirection = default, string name = null)
        {
            if (!Measurements.DoLength(from, to, ref distance, offsetDirection, name))
                return false;
            if (!RecordUndo(undoMessage ?? "Typed a length"))
                return false;
            GUI.changed = true;
            this.modified = true;
            return true;
        }

        public bool DoTurnHandle(ref Bounds bounds, string undoMessage = null)
        {
            if (!generator || !generatorTransform)
                return false;
            var min = new Vector3(Mathf.Min(bounds.min.x, bounds.max.x), Mathf.Min(bounds.min.y, bounds.max.y), Mathf.Min(bounds.min.z, bounds.max.z));
            var max = new Vector3(Mathf.Max(bounds.min.x, bounds.max.x), Mathf.Max(bounds.min.y, bounds.max.y), Mathf.Max(bounds.min.z, bounds.max.z));

            var center = (max + min) * 0.5f;

            switch (TurnHandle.DoHandle(bounds))
            {
                case TurnState.ClockWise:
                {
                    if (!RecordUndo(undoMessage ?? "Rotated transform", generatorTransform, generator))
                        return false;
                    var newSize = bounds.size;
                    var t = newSize.x; newSize.x = newSize.z; newSize.z = t;
                    bounds.size = newSize;
                    GUI.changed = true;
                    this.modified = true;
                    /*
                    if (generator is ChiselGeneratorComponent)
                        generatorTransform.RotateAround(generatorTransform.TransformPoint(center + ((ChiselGeneratorComponent)generator).PivotOffset), generatorTransform.up, 90);
                    else*/
                    if (generator is ChiselGeneratorComponent)
                        generatorTransform.RotateAround(generatorTransform.TransformPoint(center + ((ChiselGeneratorComponent)generator).PivotOffset), generatorTransform.up, 90);
                    return true;
                }
                case TurnState.AntiClockWise:
                {
                    if (!RecordUndo(undoMessage ?? "Rotated transform", generatorTransform, generator))
                        return false;
                    var newSize = bounds.size;
                    var t = newSize.x; newSize.x = newSize.z; newSize.z = t;
                    bounds.size = newSize;
                    GUI.changed = true;
                    this.modified = true;
                    /*
                    if (generator is ChiselGeneratorComponent)
                        generatorTransform.RotateAround(generatorTransform.TransformPoint(center + ((ChiselGeneratorComponent)generator).PivotOffset), generatorTransform.up, -90);
                    else*/
                    if (generator is ChiselGeneratorComponent)
                        generatorTransform.RotateAround(generatorTransform.TransformPoint(center + ((ChiselGeneratorComponent)generator).PivotOffset), generatorTransform.up, -90);
                    return true;
                }
            }
            return false;
        }

        public bool DoEdgeHandle1D(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, string undoMessage = null, float thickness = 3.0f)
        {
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kEdgeHandleHash, FocusType.Keyboard);
            this.lastHandleHadFocus = focusControl == id;
            // no point on it: the line itself lights up while it's hovered or dragged
            var prevColor = color;
            color = GetStateColor(color, lastHandleHadFocus, backfaced);
            var position  = (from + to) * 0.5f;
            var direction = (Vector3)Matrix4x4.identity.GetColumn((int)axis);
            offset = SceneHandles.Edge1DHandleOffset(id, axis, from, to, position, direction, snappingStep, handleSize, capFunction: null, thickness)[(int)axis] + position[(int)axis];
            color = prevColor;
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            this.modified = true;
            return true;
        }

        public bool DoEdgeHandle1DOffset(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kEdgeHandleHash, FocusType.Keyboard);
            this.lastHandleHadFocus = focusControl == id;
            // no point on it: the line itself lights up while it's hovered or dragged
            var prevColor = color;
            color = GetStateColor(color, lastHandleHadFocus, backfaced);
            offset = SceneHandles.Edge1DHandleOffset(id, axis, from, to, snappingStep, handleSize, capFunction: null);
            color = prevColor;
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            this.modified = true;
            return true;
        }

        readonly static int kEdgeHandleHash = "DoEdgeHandle1DOffset".GetHashCode();
        public bool DoEdgeHandle1DOffset(out Vector3 offset, Axis axis, Vector3 from, Vector3 to, Vector3 direction, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null, float thickness = 3.0f)
        {
            EditorGUI.BeginChangeCheck();
            var id = GUIUtility.GetControlID(kEdgeHandleHash, FocusType.Keyboard);
            this.lastHandleHadFocus = focusControl == id;
            // no point on it: the line itself lights up while it's hovered or dragged
            var prevColor = color;
            color = GetStateColor(color, lastHandleHadFocus, backfaced);
            offset = SceneHandles.Edge1DHandleOffset(id, axis, from, to, (from + to) * 0.5f, direction, snappingStep, handleSize, capFunction: null, thickness);
            color = prevColor;
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            this.modified = true;
            return true;
        }

        public bool DoPathPointHandle(ref ChiselPathPoint pathPoint, string undoMessage = null)
		{
			switch (Tools.current)
            {
                default:
                case Tool.Move:     return DoPositionHandle(ref pathPoint.position, Quaternion.identity, undoMessage);
                case Tool.Scale:    return DoScaleHandle(ref pathPoint.scale, pathPoint.position, Quaternion.identity, undoMessage);
            }
        }

        readonly static int kPathCurveHash   = "PathCurve".GetHashCode();
        readonly static int kPathCapHash     = "PathCap".GetHashCode();
        readonly static int kPathPointHash   = "PathPoint".GetHashCode();
        readonly static int kPathTangentHash = "PathTangent".GetHashCode();
        readonly static int kPathPastEndHash = "PathPastEnd".GetHashCode();
        const float kPathPointSize      = 0.05f;
        const float kPathTangentSize    = 0.04f;
        const float kPathCurveThickness = 2.0f;
        const float kPathHoverThickness = 4.0f;
        const float kPathTangentDots    = 4.0f;
        // the arrows out of a path's ends, as long as a move gizmo's
        const float kPathArrowSize      = 1.0f;
        // the samples along a segment it is picked by
        const int   kPathPickSamples    = 16;
        // in pixels: a segment is picked this close to it, as a 2D shape's side is
        const float kPathSegmentPickDistance = 6.0f;
        // in pixels: the mouse over an end's shape picks it, unless a point or a side of that shape is closer than this
        const float kPathCapInsideDistance   = 4.0f;

        // the path being edited: the generator it belongs to, its selected points, and what a press on it started
        ChiselNodeComponent pathOwner;
        bool[]      pathSelection = Array.Empty<bool>();
        int[]       pathPointIds  = Array.Empty<int>();
        int[]       pathTangentIds = Array.Empty<int>();
        readonly int[] pathPastEndIds = new int[2];
        readonly List<int> pathDragged = new();
        Vector3     pathDragOrigin;
        Vector3     pathCapDirection;
        int         pathPressedPoint = -1;
        bool        pathPressMoved;
        int         pathAddedPoint   = -1;
        // what the mouse is over on the curve, as the last layout found
        int         pathHoverSegment = -1;
        float       pathHoverT;
        Vector3     pathHoverPosition;
        Vector3[]   pathCurvePoints;
        int         pathCurvePointCount;
        Matrix4x4   pathStartMatrix, pathEndMatrix;
        Vector3[]   pathCapOutline;
        SceneHandles.PositionHandleIDs pathPositionHandleIDs;

        public bool DoPathHandle(ref ChiselPath path, Curve2D endShape = null, string undoMessage = null)
        {
            if (path?.segments == null || path.segments.Length < 2)
                return false;
            var count = path.segments.Length;
            if (pathOwner != generator || pathSelection.Length != count)
            {
                pathOwner     = generator;
                pathSelection = new bool[count];
            }
            if (pathPointIds.Length != count)
            {
                pathPointIds   = new int[count];
                pathTangentIds = new int[count * 2];
            }

            // drawn in a color of its own, to tell it apart from the shape drawn along it
            var callerColor = color;
            color = ChiselColors.Path.Value;

            var evt     = Event.current;
            var hasCaps = !path.closed && endShape?.controlPoints != null && endShape.controlPoints.Length >= 3;
            var curveId    = GUIUtility.GetControlID(kPathCurveHash, FocusType.Passive);
            var startCapId = GUIUtility.GetControlID(kPathCapHash, FocusType.Passive);
            var endCapId   = GUIUtility.GetControlID(kPathCapHash, FocusType.Passive);
            for (int i = 0; i < count; i++)
                pathPointIds[i] = GUIUtility.GetControlID(kPathPointHash, FocusType.Passive);
            for (int i = 0; i < count * 2; i++)
                pathTangentIds[i] = GUIUtility.GetControlID(kPathTangentHash, FocusType.Passive);
            for (int i = 0; i < pathPastEndIds.Length; i++)
                pathPastEndIds[i] = GUIUtility.GetControlID(kPathPastEndHash, FocusType.Passive);

            if (evt.type == EventType.Layout || evt.type == EventType.Repaint)
                SamplePath(path);

            var changed = false;
            switch (evt.type)
            {
                case EventType.Layout:
                {
                    if (SceneHandles.InCameraOrbitMode)
                        break;
                    var overCap = false;
                    if (hasCaps)
                    {
                        UnityEditor.HandleUtility.AddControl(startCapId, CapDistance(endShape, pathStartMatrix, ref overCap));
                        UnityEditor.HandleUtility.AddControl(endCapId,   CapDistance(endShape, pathEndMatrix, ref overCap));
                    }
                    if (!path.closed)
                    {
                        EndArrow(path, atStart: true,  startCapId, EventType.Layout);
                        EndArrow(path, atStart: false, endCapId,   EventType.Layout);
                    }
                    // the line along the path runs on behind an end's shape: over the shape, the end is picked, not the line
                    var segmentDistance = PickSegment(path);
                    if (segmentDistance < kPathSegmentPickDistance && !overCap)
                        UnityEditor.HandleUtility.AddControl(curveId, segmentDistance);
                    break;
                }
                case EventType.MouseDown:
                {
                    if (evt.button != 0 || evt.alt || GUIUtility.hotControl != 0 || SceneHandles.InCameraOrbitMode)
                        break;
                    changed |= PressPath(ref path, UnityEditor.HandleUtility.nearestControl, curveId, startCapId, endCapId, evt, undoMessage);
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (IsPathControl(GUIUtility.hotControl, curveId, startCapId, endCapId))
                        pathPressMoved = true;
                    break;
                }
                case EventType.MouseUp:
                {
                    if (evt.button != 0)
                        break;
                    var hot = GUIUtility.hotControl;
                    // an end Shift-dragged, but left on the end it was added at (or not dragged at all): no point is added
                    // after all, as points on top of each other can't be told apart
                    if (pathAddedPoint >= 0 && (hot == startCapId || hot == endCapId))
                    {
                        var withoutIt = new ChiselPath(path);
                        if (withoutIt.RemoveIfOnNeighbour(pathAddedPoint) && RecordUndo(undoMessage ?? "Extended a path"))
                        {
                            path = withoutIt;
                            pathSelection = new bool[path.segments.Length];
                            changed = true;
                        }
                        pathAddedPoint = -1;
                        break;
                    }
                    if (pathPressMoved)
                        break;
                    // clicked, not dragged: a point is selected on its own and its tangent mode cycled, as a 2D shape's is
                    if (pathPressedPoint >= 0 && pathPressedPoint < count && hot == pathPointIds[pathPressedPoint] &&
                        SelectionUtility.GetCurrentSelectionType(evt) == SelectionType.Replace)
                    {
                        Array.Clear(pathSelection, 0, pathSelection.Length);
                        pathSelection[pathPressedPoint] = true;
                        if (evt.modifiers == EventModifiers.None && RecordUndo(undoMessage ?? "Changed a path point's tangent mode"))
                        {
                            path = new ChiselPath(path);
                            path.CycleTangentMode(pathPressedPoint);
                            changed = true;
                        }
                    }
                    break;
                }
                case EventType.ValidateCommand:
                case EventType.ExecuteCommand:
                {
                    // Delete removes the selected points, while two are left
                    if (evt.commandName != PointDrawing.kSoftDeleteCommand || !CanRemoveSelectedPoints(count))
                        break;
                    if (evt.type == EventType.ExecuteCommand && RecordUndo(undoMessage ?? "Removed path points"))
                    {
                        path = new ChiselPath(path);
                        path.RemovePoints(SelectedPathPoints());
                        pathSelection = new bool[path.segments.Length];
                        changed = true;
                    }
                    evt.Use();
                    break;
                }
            }

            changed |= DragPath(ref path, curveId, startCapId, endCapId, undoMessage);
            changed |= DoPathTangentHandles(ref path, undoMessage);
            changed |= DoPathPastEndHandles(ref path, undoMessage);

            if (evt.type == EventType.Repaint)
                PaintPath(path, endShape, hasCaps, curveId, startCapId, endCapId);

            changed |= DoPathSelectionGizmo(ref path, undoMessage);

            // the points last, so one under the move gizmo's middle is picked before it: a click on it still cycles its mode
            if (evt.type == EventType.Layout && !SceneHandles.InCameraOrbitMode)
            {
                for (int i = 0; i < path.segments.Length && i < pathPointIds.Length; i++)
                {
                    var position = path.segments[i].position;
                    UnityEditor.HandleUtility.AddControl(pathPointIds[i], UnityEditor.HandleUtility.DistanceToCircle(position, UnityEditor.HandleUtility.GetHandleSize(position) * kPathPointSize));
                }
            }

            color = callerColor;
            if (changed)
                this.modified = true;
            return changed;
        }

        bool IsPathControl(int id, int curveId, int startCapId, int endCapId)
        {
            if (id == 0)
                return false;
            if (id == curveId || id == startCapId || id == endCapId)
                return true;
            return Array.IndexOf(pathPointIds, id) >= 0;
        }

        List<int> SelectedPathPoints()
        {
            var selected = new List<int>();
            for (int i = 0; i < pathSelection.Length; i++)
            {
                if (pathSelection[i])
                    selected.Add(i);
            }
            return selected;
        }

        bool CanRemoveSelectedPoints(int count)
        {
            var selected = 0;
            foreach (var isSelected in pathSelection)
                selected += isSelected ? 1 : 0;
            return selected > 0 && count - selected >= 2;
        }

        void SelectPathPoint(int index, SelectionType selectionType)
        {
            switch (selectionType)
            {
                case SelectionType.Replace:     if (!pathSelection[index]) { Array.Clear(pathSelection, 0, pathSelection.Length); pathSelection[index] = true; } break;
                case SelectionType.Additive:    pathSelection[index] = true;  break;
                case SelectionType.Subtractive: pathSelection[index] = false; break;
            }
        }

        // a press on the path: what it selects, and what a drag from it moves
        bool PressPath(ref ChiselPath path, int nearest, int curveId, int startCapId, int endCapId, Event evt, string undoMessage)
        {
            if (!IsPathControl(nearest, curveId, startCapId, endCapId))
                return false;

            var changed = false;
            var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
            pathDragged.Clear();
            pathPressedPoint = -1;
            pathAddedPoint   = -1;
            pathPressMoved   = false;

            if (nearest == startCapId || nearest == endCapId)
            {
                // an end pushed along the way the path goes there; with Shift, a point added on it and dragged out
                var atStart = nearest == startCapId;
                var index   = atStart ? 0 : path.segments.Length - 1;
                pathCapDirection = path.EndDirection(atStart);
                if (evt.shift)
                {
                    if (!RecordUndo(undoMessage ?? "Extended a path"))
                        return false;
                    path  = new ChiselPath(path);
                    index = pathAddedPoint = path.Extend(atStart);
                    pathSelection = new bool[path.segments.Length];
                    pathSelection[index] = true;
                    changed = true;
                }
                pathDragged.Add(index);
                pathDragOrigin = path.segments[index].position;
                return changed;
            }

            if (nearest == curveId)
            {
                if (pathHoverSegment < 0)
                    return false;
                if (evt.shift)
                {
                    // a point put on the segment under the mouse, and dragged
                    if (!RecordUndo(undoMessage ?? "Inserted a path point"))
                        return false;
                    path = new ChiselPath(path);
                    var inserted = path.InsertPoint(pathHoverSegment, pathHoverT);
                    pathSelection = new bool[path.segments.Length];
                    pathSelection[inserted] = true;
                    pathDragged.Add(inserted);
                    pathDragOrigin = path.segments[inserted].position;
                    return true;
                }
                var a = pathHoverSegment;
                var b = (pathHoverSegment + 1) % path.segments.Length;
                if (selectionType == SelectionType.Replace && !(pathSelection[a] && pathSelection[b]))
                    Array.Clear(pathSelection, 0, pathSelection.Length);
                pathSelection[a] = pathSelection[b] = selectionType != SelectionType.Subtractive;
                pathDragOrigin = pathHoverPosition;
            } else
            {
                var index = Array.IndexOf(pathPointIds, nearest);
                SelectPathPoint(index, selectionType);
                pathPressedPoint = index;
                pathDragOrigin   = path.segments[index].position;
            }

            if (selectionType != SelectionType.Subtractive)
                pathDragged.AddRange(SelectedPathPoints());
            else
                evt.Use();  // only deselected: nothing is dragged, and the click isn't the scene's
            return changed;
        }

        // the dragged points moved: on the grid, or an end along the way the path goes there
        bool DragPath(ref ChiselPath path, int curveId, int startCapId, int endCapId, string undoMessage)
        {
            var evt = Event.current;
            var id  = GUIUtility.hotControl;
            if (id == 0 && evt.type == EventType.MouseDown)
                id = UnityEditor.HandleUtility.nearestControl;
            if (!IsPathControl(id, curveId, startCapId, endCapId) || pathDragged.Count == 0)
                return false;
            // repainted while dragged, for the snapping it shows
            var isMouse = evt.type == EventType.MouseDown || evt.type == EventType.MouseDrag || evt.type == EventType.MouseUp;
            if (!isMouse && !(evt.type == EventType.Repaint && GUIUtility.hotControl == id))
                return false;

            var points = new Vector3[pathDragged.Count];
            for (int i = 0; i < points.Length; i++)
                points[i] = path.segments[pathDragged[i]].position;

            EditorGUI.BeginChangeCheck();
            if (id == startCapId || id == endCapId)
            {
                var axis = Grid.ActiveGrid.GetClosestAxis(UnityEditor.Handles.matrix.MultiplyVector(pathCapDirection));
                points = SceneHandles.Slider1D.Do(id, axis, points, points.Length, pathDragOrigin, pathCapDirection, pathCapDirection, handleSize: -1);
                // an extrusion only goes forward
                if (pathAddedPoint >= 0)
                    points[0] = ChiselPath.ForwardOnly(pathDragOrigin, pathCapDirection, points[0]);
            } else
            {
                GridPlane(out var normal, out var slideDir1, out var slideDir2);
                points = SceneHandles.Slider2D.Do(id, points, points.Length, pathDragOrigin, Vector3.zero, normal, slideDir1, slideDir2, handleSize: -1, capFunction: null);
            }
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage ?? "Moved path points"))
                return false;
            path = new ChiselPath(path);
            for (int i = 0; i < points.Length; i++)
                path.segments[pathDragged[i]].position = points[i];
            return true;
        }

        // the plane of the grid, in the space handles are in: points slide on it, at their own height
        void GridPlane(out Vector3 normal, out Vector3 slideDir1, out Vector3 slideDir2)
        {
            var grid = Grid.ActiveGrid;
            var toLocal = UnityEditor.Handles.inverseMatrix;
            normal    = toLocal.MultiplyVector(grid.Up).normalized;
            slideDir1 = toLocal.MultiplyVector(grid.Right).normalized;
            slideDir2 = toLocal.MultiplyVector(grid.Forward).normalized;
        }

        // the tangents of every point that has its own, each a handle at its end slid on the grid
        bool DoPathTangentHandles(ref ChiselPath path, string undoMessage)
        {
            var changed = false;
            GridPlane(out var normal, out var slideDir1, out var slideDir2);
            for (int index = 0; index < path.segments.Length; index++)
            {
                var mode = path.segments[index].tangentMode;
                if (mode == ChiselPathTangentMode.Linear || mode == ChiselPathTangentMode.AutoSmooth)
                    continue;
                for (int side = 0; side < 2; side++)
                {
                    if (side == 0 ? !path.HasSegmentIn(index) : !path.HasSegmentOut(index))
                        continue;
                    var origin   = path.segments[index].position;
                    var tangent  = side == 0 ? path.segments[index].tangentIn : path.segments[index].tangentOut;
                    var position = origin + tangent;
                    if (Event.current.type == EventType.Repaint)
                        SceneHandles.DrawDottedLine(origin, position, kPathTangentDots);

                    var id   = pathTangentIds[index * 2 + side];
                    var size = UnityEditor.HandleUtility.GetHandleSize(position) * kPathTangentSize;
                    EditorGUI.BeginChangeCheck();
                    var moved = SceneHandles.Slider2D.Do(id, position, position, Vector3.zero, normal, slideDir1, slideDir2, size, TangentCap);
                    if (!EditorGUI.EndChangeCheck())
                        continue;

                    if (!RecordUndo(undoMessage ?? "Moved a path tangent"))
                        continue;
                    path = new ChiselPath(path);
                    path.SetTangent(index, side, moved - origin);
                    changed = true;
                }
            }
            return changed;
        }

        // an open path's points before its start and after its end, each a handle at the end of a dotted line from its
        // end, slid on the grid: the shape's plane at that end is halfway between the end's segment and it
        bool DoPathPastEndHandles(ref ChiselPath path, string undoMessage)
        {
            if (path.closed)
                return false;
            var changed = false;
            GridPlane(out var normal, out var slideDir1, out var slideDir2);
            for (int end = 0; end < pathPastEndIds.Length; end++)
            {
                var atStart  = end == 0;
                var origin   = path.segments[atStart ? 0 : path.segments.Length - 1].position;
                var position = path.PointPastEnd(atStart);
                if (Event.current.type == EventType.Repaint)
                    SceneHandles.DrawDottedLine(origin, position, kPathTangentDots);

                var size = UnityEditor.HandleUtility.GetHandleSize(position) * kPathPointSize;
                EditorGUI.BeginChangeCheck();
                var moved = SceneHandles.Slider2D.Do(pathPastEndIds[end], position, position, Vector3.zero, normal, slideDir1, slideDir2, size, PastEndCap);
                if (!EditorGUI.EndChangeCheck())
                    continue;

                if (!RecordUndo(undoMessage ?? "Moved a path's point past its end"))
                    continue;
                path = new ChiselPath(path);
                path.SetPointPastEnd(atStart, moved);
                changed = true;
            }
            return changed;
        }

        static void PastEndCap(int controlID, Vector3 position, Quaternion rotation, float size, EventType eventType)
        {
            switch (eventType)
            {
                case EventType.Layout:
                case EventType.MouseMove:  UnityEditor.HandleUtility.AddControl(controlID, UnityEditor.HandleUtility.DistanceToCircle(position, size)); break;
                case EventType.Repaint:    SceneHandles.RenderBordererdTriangle(position, size); break;
            }
        }

        static void TangentCap(int controlID, Vector3 position, Quaternion rotation, float size, EventType eventType)
        {
            switch (eventType)
            {
                case EventType.Layout:
                case EventType.MouseMove:  UnityEditor.HandleUtility.AddControl(controlID, UnityEditor.HandleUtility.DistanceToCircle(position, size)); break;
                case EventType.Repaint:    SceneHandles.RenderBordererdDiamond(position, size); break;
            }
        }

        // the selected points' gizmo: with the move tool, at their middle, moving them all (its up arrow lifts them off the
        // grid); with the rotate or scale tool, a single selected point's
        bool DoPathSelectionGizmo(ref ChiselPath path, string undoMessage)
        {
            var selected = SelectedPathPoints();
            if (selected.Count == 0)
                return false;

            if (Tools.current == Tool.Move)
            {
                var center = Vector3.zero;
                foreach (var index in selected)
                    center += path.segments[index].position;
                center /= selected.Count;
                SceneHandles.Initialize(ref pathPositionHandleIDs);
                EditorGUI.BeginChangeCheck();
                var offset = SceneHandles.PositionHandleOffset(ref pathPositionHandleIDs, center);
                if (!EditorGUI.EndChangeCheck())
                    return false;
                if (!RecordUndo(undoMessage ?? "Moved path points"))
                    return false;
                path = new ChiselPath(path);
                foreach (var index in selected)
                    path.segments[index].position += offset;
                return true;
            }

            if (selected.Count != 1)
                return false;
            var only = selected[0];
            var position = path.segments[only].position;
            switch (Tools.current)
            {
                case Tool.Scale:
                {
                    var scale = path.segments[only].scale;
                    if (!DoScaleHandle(ref scale, position, path.OrientationAt(only), undoMessage ?? "Scaled a path point"))
                        return false;
                    path = new ChiselPath(path);
                    path.segments[only].scale = scale;
                    return true;
                }
            }
            return false;
        }

        // the path cut into its steps (drawn), and the matrices at its ends (where its end shapes are)
        void SamplePath(ChiselPath path)
        {
            var pathBlob = ChiselPathBlob.Convert(path, Unity.Collections.Allocator.Temp);
            var matrices = pathBlob.Value.GetUnsafeMatrices(Unity.Collections.Allocator.Temp);
            try
            {
                if (pathCurvePoints == null || pathCurvePoints.Length < matrices.Length)
                    pathCurvePoints = new Vector3[matrices.Length];
                for (int n = 0; n < matrices.Length; n++)
                    pathCurvePoints[n] = matrices[n].c3.xyz;
                pathCurvePointCount = matrices.Length;
                pathStartMatrix = matrices[0];
                pathEndMatrix   = matrices[matrices.Length - 1];
            }
            finally
            {
                matrices.Dispose();
                pathBlob.Dispose();
            }
        }

        // how far the mouse is from the path's nearest segment, in pixels, and where on it it is
        float PickSegment(ChiselPath path)
        {
            pathHoverSegment = -1;
            var closest = float.PositiveInfinity;
            for (int s = 0; s < path.SegmentCount; s++)
            {
                var from = path.PositionOn(s, 0);
                for (int k = 1; k <= kPathPickSamples; k++)
                {
                    var to = path.PositionOn(s, k / (float)kPathPickSamples);
                    var distance = UnityEditor.HandleUtility.DistanceToLine(from, to);
                    if (distance < closest)
                    {
                        closest = distance;
                        var onLine = UnityEditor.HandleUtility.ClosestPointToPolyLine(from, to);
                        var length = Vector3.Distance(from, to);
                        var along  = length > 0 ? Vector3.Distance(from, onLine) / length : 0;
                        pathHoverSegment  = s;
                        pathHoverT        = Mathf.Clamp01((k - 1 + along) / kPathPickSamples);
                        pathHoverPosition = path.PositionOn(s, pathHoverT);
                    }
                    from = to;
                }
            }
            return closest;
        }

        // how far the mouse is from an end's shape, in pixels: just under the pick distance when over it, so its points
        // and sides, and the path's end point, are picked before it
        float CapDistance(Curve2D shape, Matrix4x4 matrix, ref bool overCap)
        {
            var controlPoints = shape.controlPoints;
            if (pathCapOutline == null || pathCapOutline.Length < controlPoints.Length + 1)
                pathCapOutline = new Vector3[controlPoints.Length + 1];
            for (int c = 0; c < controlPoints.Length; c++)
                pathCapOutline[c] = matrix.MultiplyPoint(controlPoints[c].position);
            pathCapOutline[controlPoints.Length] = pathCapOutline[0];

            var closest = float.PositiveInfinity;
            for (int c = 0; c < controlPoints.Length; c++)
                closest = Mathf.Min(closest, UnityEditor.HandleUtility.DistanceToLine(pathCapOutline[c], pathCapOutline[c + 1]));

            var ray   = mouseRay;
            var plane = new Plane(matrix.MultiplyVector(Vector3.forward), matrix.MultiplyPoint(Vector3.zero));
            if (!plane.Raycast(ray, out var enter))
                return closest;
            Vector2 local = matrix.inverse.MultiplyPoint(ray.GetPoint(enter));
            var inside = false;
            for (int c = 0, p = controlPoints.Length - 1; c < controlPoints.Length; p = c, c++)
            {
                var a = controlPoints[c].position;
                var b = controlPoints[p].position;
                if ((a.y > local.y) != (b.y > local.y) &&
                    local.x < (b.x - a.x) * (local.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            overCap |= inside;
            return inside ? Mathf.Min(closest, kPathCapInsideDistance) : closest;
        }

        // an arrow out of an open path's end, the way its shape faces: dragged (as its shape is) to push that end along,
        // or with Shift to add a point past it
        void EndArrow(ChiselPath path, bool atStart, int id, EventType eventType)
        {
            var position = path.segments[atStart ? 0 : path.segments.Length - 1].position;
            var size     = UnityEditor.HandleUtility.GetHandleSize(position) * kPathArrowSize;
            SceneHandles.ArrowHandleCap(id, position, Quaternion.LookRotation(path.EndDirection(atStart)), size, eventType);
        }

        void PaintPath(ChiselPath path, Curve2D endShape, bool hasCaps, int curveId, int startCapId, int endCapId)
        {
            var baseColor = color;
            var hot       = GUIUtility.hotControl;
            var nearest   = UnityEditor.HandleUtility.nearestControl;
            bool Focused(int id) => hot == id || (hot == 0 && nearest == id);

            // the line along the path, through each step it's cut into
            color = GetStateColor(baseColor, false, true);
            DrawContinuousLines(pathCurvePoints, 0, pathCurvePointCount, LineMode.NoZTest, kPathCurveThickness);
            color = GetStateColor(baseColor, false, false);
            DrawContinuousLines(pathCurvePoints, 0, pathCurvePointCount, LineMode.ZTest, kPathCurveThickness);

            // the segment under the mouse, and with Shift, where a point would be put on it
            if (Focused(curveId) && pathHoverSegment >= 0 && pathHoverSegment < path.SegmentCount)
            {
                var samples = new Vector3[kPathPickSamples + 1];
                for (int k = 0; k <= kPathPickSamples; k++)
                    samples[k] = path.PositionOn(pathHoverSegment, k / (float)kPathPickSamples);
                SceneHandles.Color = SceneHandles.StateColor(baseColor, disabled, false, true);
                SceneHandles.DrawAAPolyLine(kPathHoverThickness, samples);
                if (Event.current.shift && hot == 0)
                    SceneHandles.RenderBorderedSquareFrame(pathHoverPosition, UnityEditor.HandleUtility.GetHandleSize(pathHoverPosition) * kPathPointSize);
            }

            if (!path.closed)
            {
                SceneHandles.Color = SceneHandles.StateColor(baseColor, disabled, false, Focused(startCapId));
                EndArrow(path, atStart: true, startCapId, EventType.Repaint);
                SceneHandles.Color = SceneHandles.StateColor(baseColor, disabled, false, Focused(endCapId));
                EndArrow(path, atStart: false, endCapId, EventType.Repaint);
            }

            // an end's shape under the mouse
            if (hasCaps)
            {
                for (int end = 0; end < 2; end++)
                {
                    if (!Focused(end == 0 ? startCapId : endCapId))
                        continue;
                    var matrix = end == 0 ? pathStartMatrix : pathEndMatrix;
                    var controlPoints = endShape.controlPoints;
                    var outline = new Vector3[controlPoints.Length + 1];
                    for (int c = 0; c < controlPoints.Length; c++)
                        outline[c] = matrix.MultiplyPoint(controlPoints[c].position);
                    outline[controlPoints.Length] = outline[0];
                    SceneHandles.Color = SceneHandles.StateColor(baseColor, disabled, false, true);
                    SceneHandles.DrawAAPolyLine(kPathHoverThickness, outline);
                }
            }

            // hollow squares, told apart from the shape's points
            for (int i = 0; i < path.segments.Length; i++)
            {
                var position = path.segments[i].position;
                var size     = UnityEditor.HandleUtility.GetHandleSize(position) * kPathPointSize;
                SceneHandles.Color = SceneHandles.StateColor(baseColor, disabled, pathSelection[i], Focused(pathPointIds[i]));
                SceneHandles.RenderBorderedSquareFrame(position, size);
            }
            color = baseColor;
        }

        public bool DoPositionHandle(ref Vector3 position, Quaternion rotation, string undoMessage = null)
		{
			EditorGUI.BeginChangeCheck();
            var newPosition = Chisel.Editors.SceneHandles.PositionHandle(position, rotation);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            position = newPosition;
            this.modified = true;
            return true;
        }

        public bool DoScaleHandle(ref float scale, Vector3 position, Quaternion rotation, string undoMessage = null)
        {
            EditorGUI.BeginChangeCheck();
            var size     = UnityEditor.HandleUtility.GetHandleSize(position);
            var newScale = UnityEditor.Handles.ScaleValueHandle(scale, position, rotation, size, UnityEditor.Handles.CubeHandleCap, 0);
            if (!EditorGUI.EndChangeCheck())
                return false;

            if (!RecordUndo(undoMessage))
                return false;
            scale = newScale;
            this.modified = true;
            return true;
        }
    }

    // Collects a node's messages while the inspector asks for them, and shows each once as a help box
    public sealed class ChiselComponentInspectorMessageHandler : IChiselMessageHandler
    {
        struct Entry
        {
            public string title;
            public UnityEngine.Object reference;
            public string message;
            public Action buttonAction;
            public string buttonText;
        }

        readonly List<Entry> entries = new();
        readonly HashSet<(UnityEngine.Object, string)> shown = new();
        string titleName;
        UnityEngine.Object titleReference;

        public MessageDestination Destination => MessageDestination.Inspector;

        public void StartWarnings()
        {
            entries.Clear();
            shown.Clear();
            titleName = null;
            titleReference = null;
        }

        public void SetTitle(string name, UnityEngine.Object reference)
        {
            titleName = name;
            titleReference = reference;
        }

        public void Warning(string message, Action buttonAction, string buttonText)
        {
            if (string.IsNullOrEmpty(message) || !shown.Add((titleReference, message)))
                return;
            entries.Add(new Entry { title = titleName, reference = titleReference, message = message, buttonAction = buttonAction, buttonText = buttonText });
        }

        public void Warning(string message) { Warning(message, null, null); }

        public void EndWarnings()
        {
            var indentLevel = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            UnityEngine.Object lastReference = null;
            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.title) && entry.reference != lastReference)
                {
                    if (GUILayout.Button(entry.title, EditorStyles.miniBoldLabel) && entry.reference)
                        EditorGUIUtility.PingObject(entry.reference);
                    lastReference = entry.reference;
                }
                if (entry.buttonAction == null)
                {
                    EditorGUILayout.HelpBox(entry.message, MessageType.Warning);
                    continue;
                }
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.HelpBox(entry.message, MessageType.Warning);
                if (GUILayout.Button(entry.buttonText, GUILayout.ExpandWidth(false), GUILayout.ExpandHeight(true)))
                    entry.buttonAction();
                EditorGUILayout.EndHorizontal();
            }
            EditorGUI.indentLevel = indentLevel;
            entries.Clear();
            shown.Clear();
        }
    }
}
