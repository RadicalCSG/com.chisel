using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselPolygonDecalComponent)), CanEditMultipleObjects]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselPolygonDecalEditor : ChiselEditorBase
    {
        static readonly GUIContent kMaterialContent      = new GUIContent("Material", "What the region of the surface is drawn with: a surface's material, not a decal's. Without one it draws nothing.");
        static readonly GUIContent kReplaceSurfaceContent = new GUIContent("Replace Surface", "The shape takes the place of the surface it covers, which is cut away under it. Off: it is drawn over the surface. The collider keeps the surface.");
        static readonly GUIContent kTargetBrushContent   = new GUIContent("Brush", "The brush whose surface the shape is drawn on.");
        static readonly GUIContent kTargetSurfaceContent = new GUIContent("Surface", "The brush's surface the shape is on, as its surface array numbers them.");
        static readonly GUIContent kDepthContent         = new GUIContent("Depth", "How far the shape reaches either side of its surface, together.");
        static readonly GUIContent kSurfaceUVsContent    = new GUIContent("Surface UVs", "The texture coordinates of the surface it is on instead of its own, so its material lines up with the surface's texturing.");
        static readonly GUIContent kExtrudeHeightContent = new GUIContent("Extrude Height", "How far Extrude Out and Push In take the shape out of or into its surface.");
        static readonly GUIContent kExtrudeOutContent    = new GUIContent("Extrude Out", "The shape becomes a brush on its surface, Extrude Height tall, that adds to its brush.");
        static readonly GUIContent kPushInContent        = new GUIContent("Push In", "The shape becomes a brush, Extrude Height deep, that cuts into its brush.");

        /// <summary>Whether a polygon decal takes a material: a surface's, never a decal's</summary>
        internal static bool TakesMaterial(Material material) => ChiselMaterialField.Takes(material, decals: false);

        static void MaterialField(SerializedProperty material)
        {
            var rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            var label = EditorGUI.BeginProperty(rect, kMaterialContent, material);
            var field = EditorGUI.PrefixLabel(rect, label);
            var prevIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            ChiselMaterialField.Draw(field, material, decals: false);
            EditorGUI.indentLevel = prevIndent;
            EditorGUI.EndProperty();
        }

        protected override void OnChiselInspectorGUI()
        {
            serializedObject.Update();

            var settings = serializedObject.FindProperty(ChiselDecalBaseComponent.kSettingsName);
            var material = serializedObject.FindProperty(ChiselDecalBaseComponent.kMaterialName);
            ChiselDecalEditor.ShowMessages(targets);
            MaterialField(material);
            ReplaceSurfaceField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.transparent)));
            ChiselDecalEditor.FadeAndBorderFields(settings, targets);

            SurfaceFields(settings);

            ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvScale)), ChiselDecalEditor.kUVScaleContent, ChiselVectorFields.kUV);
            ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvOffset)), ChiselDecalEditor.kUVOffsetContent, ChiselVectorFields.kUV);
            ChiselDecalEditor.RotateButtons(serializedObject, swapSize: false);

            ExtrudeButtons();

            ChiselEditability.TryApply(serializedObject);
        }

        // A decal material says this for its decals; a surface's material has no such setting
        static void ReplaceSurfaceField(SerializedProperty transparent)
        {
            var rect = EditorGUILayout.GetControlRect();
            using (new EditorGUI.PropertyScope(rect, kReplaceSurfaceContent, transparent))
            {
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = transparent.hasMultipleDifferentValues;
                var replaces = EditorGUI.Toggle(rect, kReplaceSurfaceContent, !transparent.boolValue);
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                    transparent.boolValue = !replaces;
            }
        }

        // The surface it is drawn on, how deep it reaches, and its texturing
        void SurfaceFields(SerializedProperty settings)
        {
            var targetList = serializedObject.FindProperty(ChiselDecalBaseComponent.kTargetsName);
            if (!serializedObject.isEditingMultipleObjects)
            {
                if (targetList.arraySize == 0)
                {
                    targetList.arraySize = 1;
                    targetList.GetArrayElementAtIndex(0).FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.surfaceIndex)).intValue = 0;
                }
                var first = targetList.GetArrayElementAtIndex(0);
                var brush = first.FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.brush));
                EditorGUILayout.PropertyField(brush, kTargetBrushContent);
                EditorGUILayout.PropertyField(first.FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.surfaceIndex)), kTargetSurfaceContent);
            }
            var depth = settings.FindPropertyRelative(nameof(ChiselDecalSettings.size)).FindPropertyRelative("z");
            ChiselValueFieldGUI.Layout(depth, kDepthContent, ChiselValueKind.Distance);
            ChiselValueFieldGUI.AngleSliderLayout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.maxAngle)), 0, 180, ChiselDecalEditor.kMaxAngleContent);
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.surfaceUVs)), kSurfaceUVsContent);
        }

        void ExtrudeButtons()
        {
            if (serializedObject.isEditingMultipleObjects)
                return;
            s_ExtrudeHeight = Mathf.Max(0.001f, ChiselValueFieldGUI.Layout(kExtrudeHeightContent, s_ExtrudeHeight, ChiselValueKind.Distance));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(GUIContent.none);
                var height = 0f;
                if (GUILayout.Button(kExtrudeOutContent, EditorStyles.miniButtonLeft))
                    height = s_ExtrudeHeight;
                if (GUILayout.Button(kPushInContent, EditorStyles.miniButtonRight))
                    height = -s_ExtrudeHeight;
                // the decal is gone: nothing more of this inspector
                if (height != 0 && ExtrudeIntoBrush((ChiselPolygonDecalComponent)target, height) != null)
                    GUIUtility.ExitGUI();
            }
        }

        static float s_ExtrudeHeight = 0.25f;

        // The shape becomes a brush that adds to or cuts into its surface, in place of the decal: one undo
        // Null, with nothing made, when the decal is locked: it would have to go
        internal static ChiselExtrudedShapeComponent ExtrudeIntoBrush(ChiselPolygonDecalComponent decal, float height)
        {
            if (!ChiselEditability.TryMakeEditable(new Object[] { decal.gameObject }))
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(decal));
                return null;
            }
            var group = Undo.GetCurrentGroup();
            var extruded = decal.ExtrudeIntoBrush(height);
            if (extruded == null)
                return null;
            ChiselEditability.TryDestroy(decal.gameObject);
            Undo.CollapseUndoOperations(group);
            Undo.SetCurrentGroupName(height > 0 ? "Extrude Polygon Decal" : "Push In Polygon Decal");
            Selection.activeGameObject = extruded.gameObject;
            return extruded;
        }

        void OnEnable()  => EditorApplication.modifierKeysChanged += RepaintSceneViews;
        void OnDisable() => EditorApplication.modifierKeysChanged -= RepaintSceneViews;

        // shift shows and hides where a click on an edge adds a corner
        static void RepaintSceneViews() => SceneView.RepaintAll();

        static readonly int kExtrudeHandleHash = "ChiselDecalExtrude".GetHashCode();
        // how far the extrude arrow is dragged out of the surface (into it: below zero)
        static float s_DragHeight;

        /// <summary>What a selected polygon decal shows in the scene view</summary>
        [System.Flags]
        internal enum ShownHandles
        {
            None      = 0,
            Shape     = 1,  // its corners, edges and extrude arrow
            MoveGizmo = 2   // arrows and a square that slide it in its surface's plane
        }

        /// <summary>While editing (the Edit Generator tool) its shape, and its move gizmo as the Chisel Global toggle says;
        /// with any other tool nothing</summary>
        internal static ShownHandles HandlesFor(bool editing, bool showMoveGizmo)
        {
            if (!editing)
                return ShownHandles.None;
            return showMoveGizmo ? ShownHandles.Shape | ShownHandles.MoveGizmo : ShownHandles.Shape;
        }

        // Its corners and edges, and an arrow out of the surface that extrudes the shape when let go, out of it or into it.
        // They snap as Chisel's handles do
        static void ShapeHandles(ChiselPolygonDecalComponent decal, bool moveGizmo)
        {
            var transform = decal.transform;
            var position  = transform.position;
            var normal    = -transform.forward;
            var size      = HandleUtility.GetHandleSize(position);

            if (moveGizmo)
                MoveHandles(decal);
            CornerHandles(decal);
            ChiselDecalRotateHandle.Handle(decal, editing: true);

            var id = GUIUtility.GetControlID(kExtrudeHandleHash, FocusType.Passive);
            var wasDragging = GUIUtility.hotControl == id;
            SceneHandles.Color = ChiselColors.DecalHandles.Value;
            // while dragged the arrow is where it was dragged to: the slider only moves it on drag events
            var at  = wasDragging ? position + normal * s_DragHeight : position;
            var tip = SceneHandles.Slider1DHandle(id, Axis.Y, at, normal, SceneHandles.ArrowHandleCap, Snapping.MoveSnappingSteps.y, size);
            if (GUIUtility.hotControl == id)
            {
                s_DragHeight = Vector3.Dot(tip - position, normal);
                DragExtrusion(decal, s_DragHeight);
                DrawExtrusion(decal, normal * s_DragHeight);
            } else if (wasDragging)
            {
                s_DragHeight = 0;
                if (FinishExtrusion(decal))
                    GUIUtility.ExitGUI();
            }
        }

        static readonly int kMoveHandleHash = "ChiselPolygonDecalMove".GetHashCode();

        // Its move gizmo: arrows along the surface and a square to slide it in the surface's plane
        static void MoveHandles(ChiselPolygonDecalComponent decal)
        {
            var transform = decal.transform;
            var position  = transform.position;
            var right     = transform.right;
            var up        = transform.up;
            var normal    = -transform.forward;
            var size      = HandleUtility.GetHandleSize(position);
            var rightID   = GUIUtility.GetControlID(kMoveHandleHash, FocusType.Passive);
            var upID      = GUIUtility.GetControlID(kMoveHandleHash, FocusType.Passive);
            var planeID   = GUIUtility.GetControlID(kMoveHandleHash, FocusType.Passive);

            EditorGUI.BeginChangeCheck();
            SceneHandles.Color = SceneHandles.XAxisColor;
            var alongRight = SceneHandles.Slider1DHandle(rightID, Axis.X, position, right, SceneHandles.ArrowHandleCap, Snapping.MoveSnappingSteps.x, size);
            SceneHandles.Color = SceneHandles.YAxisColor;
            var alongUp = SceneHandles.Slider1DHandle(upID, Axis.Y, position, up, SceneHandles.ArrowHandleCap, Snapping.MoveSnappingSteps.y, size);
            SceneHandles.Color = SceneHandles.ZAxisColor;
            var squareOffset = (right + up) * (size * 0.2f);
            var inPlane = SceneHandles.Slider2DHandle(planeID, position + squareOffset, Vector3.zero, normal, right, up, size * 0.1f, PlaneHandleCap) - squareOffset;
            if (EditorGUI.EndChangeCheck() && ChiselLockGUI.TryRecord(transform, "Move Polygon Decal"))
            {
                transform.position = position + (alongRight - position) + (alongUp - position) + (inPlane - position);
            }
        }

        // A filled square, as Unity's move gizmo has between two of its arrows: brighter while hovered or dragged
        static void PlaneHandleCap(int controlID, Vector3 position, Quaternion rotation, float size, EventType eventType)
        {
            switch (eventType)
            {
                case EventType.Layout:
                case EventType.MouseMove:
                    HandleUtility.AddControl(controlID, HandleUtility.DistanceToRectangle(position, rotation, size));
                    break;
                case EventType.Repaint:
                {
                    var right = rotation * Vector3.right * size;
                    var up    = rotation * Vector3.up * size;
                    var corners = new[] { position - right - up, position + right - up, position + right + up, position - right + up };
                    var active  = GUIUtility.hotControl == controlID || HandleUtility.nearestControl == controlID;
                    var outline = Handles.color;
                    var face    = outline;
                    face.a = active ? 0.5f : 0.2f;
                    Handles.DrawSolidRectangleWithOutline(corners, face, outline);
                    break;
                }
            }
        }

        static readonly int kCornerHandleHash = "ChiselDecalCorner".GetHashCode();
        static readonly List<Vector2> s_Corners = new();
        static readonly List<Vector3> s_Outline = new();
        // How near (in pixels) the surface's corners and edges pull a dragged corner onto them
        const float kSnapPixels = 10;
        const float kCornerSize = 0.06f;

        static readonly int kEdgeHandleHash = "ChiselDecalEdge".GetHashCode();
        // Added to an edge's distance from the mouse, so a corner at its end is picked before it
        const float kEdgePickBias = 1;
        // The edge nearest the mouse, and the point on it there, in the surface's frame: where Shift-click adds a corner
        static int     s_HoverEdge = -1;
        static Vector2 s_HoverEdgePoint;
        // The corners being dragged by the edges' control: an edge's two, or the one Shift-click added
        static int s_DraggedCorner = -1, s_DraggedCount;
        static readonly Vector3[] s_DragOne = new Vector3[1];
        static readonly Vector3[] s_DragTwo = new Vector3[2];

        /// <summary>Adds a corner after an edge's first one, at the point of the edge nearest to where it was clicked</summary>
        internal static void AddCorner(List<Vector2> corners, int edge, Vector2 clicked)
        {
            corners.Insert(edge + 1, NearestOnEdge(corners, edge, clicked));
        }

        // The point of an edge nearest to a point, in the plane of the corners
        static Vector2 NearestOnEdge(List<Vector2> corners, int edge, Vector2 point)
        {
            var a = corners[edge];
            var b = corners[(edge + 1) % corners.Count];
            var along = b - a;
            var lengthSq = along.sqrMagnitude;
            var t = lengthSq > 0 ? Mathf.Clamp01(Vector2.Dot(point - a, along) / lengthSq) : 0;
            return a + along * t;
        }

        // Where the mouse points on the surface's plane, in the surface's frame
        static bool MouseOnPlane(Matrix4x4 frame, Vector3 normal, Vector2 mousePosition, out Vector2 point)
        {
            point = default;
            var ray = HandleUtility.GUIPointToWorldRay(mousePosition);
            var plane = new Plane(normal, frame.MultiplyPoint3x4(Vector3.zero));
            if (!plane.Raycast(ray, out var distance))
                return false;
            point = frame.inverse.MultiplyPoint3x4(ray.GetPoint(distance));
            return true;
        }

        // A shape's corners where its surface has them: dragged along the surface (onto its edges and corners, where they
        // stay), Ctrl-click takes one away; its edges dragged by their line, and with Shift held a dot on the edge under
        // the mouse shows where a click adds a corner, which the drag then moves
        static void CornerHandles(ChiselPolygonDecalComponent decal)
        {
            ChiselSurfaceShapes.Resolve(decal, out var frame, s_Corners);
            var count = s_Corners.Count;
            if (count < 3)
                return;
            var normal  = -(Vector3)frame.GetColumn(2).normalized;
            var right   = ((Vector3)frame.GetColumn(0)).normalized;
            var up      = ((Vector3)frame.GetColumn(1)).normalized;
            var onSurface = decal.TryGetSurface(out var surface) &&
                            ChiselSurfaceShapes.SurfaceOutline(surface.brush, surface.surfaceIndex, s_Outline, out _);
            var evt  = Event.current;
            // before the corners' controls, whose number changes when a corner is added: its id stays the same while the
            // corner it added is dragged
            var edgesID = GUIUtility.GetControlID(kEdgeHandleHash, FocusType.Passive);

            for (int i = 0; i < count; i++)
            {
                var world = frame.MultiplyPoint3x4(s_Corners[i]);
                var size  = HandleUtility.GetHandleSize(world);
                var id    = GUIUtility.GetControlID(kCornerHandleHash, FocusType.Passive);
                if (evt.type == EventType.MouseDown && evt.button == 0 && (evt.control || evt.command) &&
                    HandleUtility.nearestControl == id && count > 3)
                {
                    evt.Use();
                    s_Corners.RemoveAt(i);
                    SetCorners(decal, frame, "Remove Polygon Decal Corner");
                    GUIUtility.ExitGUI();
                }
                SceneHandles.Color = decal.AnchorOf(i).IsAnchored ? Handles.selectedColor : ChiselColors.DecalHandles.Value;
                EditorGUI.BeginChangeCheck();
                var moved = SceneHandles.Slider2DHandle(id, world, Vector3.zero, normal, right, up, size * kCornerSize, SceneHandles.DotHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    var reach = size * kSnapPixels / 80.0f;
                    if (onSurface && ChiselSurfaceShapes.NearestOnOutline(s_Outline, moved, reach, reach * 1.5f, out var snapped))
                        moved = snapped;
                    s_Corners[i] = frame.inverse.MultiplyPoint3x4(moved);
                    SetCorners(decal, frame, "Move Polygon Decal Corner");
                }
            }

            EdgeHandles(decal, frame, normal, right, up, edgesID);
        }

        static void EdgeHandles(ChiselPolygonDecalComponent decal, Matrix4x4 frame, Vector3 normal, Vector3 right, Vector3 up, int id)
        {
            var evt   = Event.current;
            var count = s_Corners.Count;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                {
                    s_HoverEdge = -1;
                    if (SceneHandles.InCameraOrbitMode)
                        break;
                    var nearest = float.PositiveInfinity;
                    for (int i = 0; i < count; i++)
                    {
                        var distance = HandleUtility.DistanceToLine(frame.MultiplyPoint3x4(s_Corners[i]), frame.MultiplyPoint3x4(s_Corners[(i + 1) % count]));
                        if (distance < nearest)
                        {
                            nearest = distance;
                            s_HoverEdge = i;
                        }
                    }
                    if (s_HoverEdge < 0)
                        break;
                    HandleUtility.AddControl(id, nearest + kEdgePickBias);
                    if (MouseOnPlane(frame, normal, evt.mousePosition, out var mouse))
                        s_HoverEdgePoint = NearestOnEdge(s_Corners, s_HoverEdge, mouse);
                    break;
                }
                case EventType.MouseMove:
                    // the dot where a corner would be added follows the mouse
                    if (evt.shift && HandleUtility.nearestControl == id)
                        HandleUtility.Repaint();
                    break;
                case EventType.MouseDown:
                {
                    if (GUIUtility.hotControl != 0 || HandleUtility.nearestControl != id || evt.button != 0 || evt.alt ||
                        s_HoverEdge < 0 || s_HoverEdge >= count)
                        break;
                    if (evt.shift)
                    {
                        AddCorner(s_Corners, s_HoverEdge, s_HoverEdgePoint);
                        SetCorners(decal, frame, "Add Polygon Decal Corner");
                        s_DraggedCorner = s_HoverEdge + 1;
                        s_DraggedCount  = 1;
                    } else
                    {
                        s_DraggedCorner = s_HoverEdge;
                        s_DraggedCount  = 2;
                    }
                    break;
                }
                case EventType.Repaint:
                {
                    var hovered = GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id ? s_HoverEdge : -1;
                    var dragged = GUIUtility.hotControl == id && s_DraggedCount == 2 ? s_DraggedCorner : -1;
                    for (int i = 0; i < count; i++)
                    {
                        var active = i == hovered || i == dragged;
                        Handles.color = active ? SceneHandles.PreSelectionColor : ChiselColors.DecalHandles.Value;
                        Handles.DrawAAPolyLine(active ? 4.0f : 2.0f, frame.MultiplyPoint3x4(s_Corners[i]), frame.MultiplyPoint3x4(s_Corners[(i + 1) % count]));
                    }
                    if (evt.shift && hovered >= 0 && hovered < count)
                    {
                        var at = frame.MultiplyPoint3x4(s_HoverEdgePoint);
                        Handles.color = ChiselColors.DecalHandles.Value;
                        SceneHandles.DotHandleCap(0, at, Quaternion.LookRotation(normal), HandleUtility.GetHandleSize(at) * kCornerSize, EventType.Repaint);
                    }
                    break;
                }
            }

            // the drag itself, snapped as Chisel's handles are
            if (s_DraggedCount == 0 || s_DraggedCorner < 0)
                return;
            if (GUIUtility.hotControl != id && evt.GetTypeForControl(id) != EventType.MouseDown)
            {
                s_DraggedCount = 0;
                return;
            }
            var points = s_DraggedCount == 1 ? s_DragOne : s_DragTwo;
            for (int j = 0; j < points.Length; j++)
                points[j] = frame.MultiplyPoint3x4(s_Corners[(s_DraggedCorner + j) % count]);
            var moved = SceneHandles.Slider2D.Do(id, points, points[0], Vector3.zero, normal, right, up, -1, null);
            if (GUIUtility.hotControl != id)
                s_DraggedCount = 0;
            if (moved == points)
                return;
            var toFrame = frame.inverse;
            for (int j = 0; j < moved.Length; j++)
                s_Corners[(s_DraggedCorner + j) % count] = toFrame.MultiplyPoint3x4(moved[j]);
            SetCorners(decal, frame, points.Length == 1 ? "Add Polygon Decal Corner" : "Move Polygon Decal Edge");
        }

        // The corners, in the frame their surface has them in, as the decal's own: anchored again where they lie on edges
        static void SetCorners(ChiselPolygonDecalComponent decal, Matrix4x4 frame, string undoName)
        {
            var toDecal = decal.transform.worldToLocalMatrix * frame;
            var corners = new List<Vector2>(s_Corners.Count);
            foreach (var corner in s_Corners)
                corners.Add(toDecal.MultiplyPoint3x4(corner));
            if (ChiselLockGUI.TryRecord(decal, undoName))
                decal.SetPolygon(corners);
        }

        // The outline of the brush being dragged, over it
        static void DrawExtrusion(ChiselPolygonDecalComponent decal, Vector3 offset)
        {
            var outline = decal.Polygon;
            if (outline.Count < 3 || Event.current.type != EventType.Repaint)
                return;
            Handles.color = ChiselColors.DecalHandles.Value;
            for (int i = 0; i < outline.Count; i++)
            {
                var a = decal.transform.TransformPoint(outline[i]);
                var b = decal.transform.TransformPoint(outline[(i + 1) % outline.Count]);
                Handles.DrawLine(a + offset, b + offset);
                Handles.DrawLine(a, a + offset);
            }
        }

        // The brush being dragged out of or into the surface, from the undo group it began in
        static ChiselExtrudedShapeComponent s_Dragged;
        static int s_DragUndoGroup = -1;

        // The brush is made as soon as the arrow leaves the surface, and follows it
        static void DragExtrusion(ChiselPolygonDecalComponent decal, float height)
        {
            if (Event.current.type == EventType.Layout || Event.current.type == EventType.Repaint)
                return;
            if (s_Dragged == null)
            {
                if (!(Mathf.Abs(height) > 1e-3f))
                    return;
                s_DragUndoGroup = Undo.GetCurrentGroup();
                s_Dragged = decal.ExtrudeIntoBrush(height);
                return;
            }
            if (!ChiselLockGUI.TryRecord(s_Dragged, "Extrude Polygon Decal"))
                return;
            // never flat: it is taken away when let go on the surface
            ChiselPolygonDecalComponent.SetExtrusionHeight(s_Dragged, Mathf.Abs(height) > 1e-3f ? height : (height < 0 ? -1e-3f : 1e-3f));
        }

        // Let go: the brush in the shape's place, one undo; let go on the surface: no brush
        static bool FinishExtrusion(ChiselPolygonDecalComponent decal)
        {
            var extruded = s_Dragged;
            var height   = extruded ? extruded.definition.path.segments[1].position.y : 0;
            s_Dragged = null;
            if (extruded == null)
                return false;
            if (!(Mathf.Abs(height) > 1e-3f + 1e-6f))
            {
                Undo.RevertAllDownToGroup(s_DragUndoGroup);
                return true;
            }
            if (!ChiselEditability.TryDestroy(decal.gameObject))
            {
                Undo.RevertAllDownToGroup(s_DragUndoGroup);
                ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(decal));
                return true;
            }
            Undo.CollapseUndoOperations(s_DragUndoGroup);
            Undo.SetCurrentGroupName(height > 0 ? "Extrude Polygon Decal" : "Push In Polygon Decal");
            Selection.activeGameObject = extruded.gameObject;
            return true;
        }

        // It lies on its surface: it moves in the surface's plane, and out of it is extruding
        void OnSceneGUI()
        {
            var decal = target as ChiselPolygonDecalComponent;
            if (decal == null)
                return;

            // a locked decal shows where it lies, without a handle that could change it
            if (ChiselEditability.IsLocked(decal))
            {
                if (Event.current.type == EventType.Repaint)
                    ChiselLockGUI.SceneLabel(decal.transform.position);
                return;
            }

            // its shape while editing; dragged it slides over the surfaces, as a box decal does, whatever the tool
            var shown = HandlesFor(ChiselEditGeneratorTool.IsActive(), ChiselEditorSettings.ShowMoveGizmo);
            if ((shown & ShownHandles.Shape) != 0)
                ShapeHandles(decal, (shown & ShownHandles.MoveGizmo) != 0);
            ChiselDecalSlide.Handle(decal);
        }
    }
}
