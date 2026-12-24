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
        static readonly GUIContent kCurveSegmentsContent = new GUIContent("Curve Segments", "How many straight pieces each curve of the shape is made of.");

        /// <summary>Whether a polygon decal takes a material: a surface's, never a decal's</summary>
        internal static bool AcceptsMaterial(Material material) => ChiselMaterialField.Accepts(material, decals: false);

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
            var replacing = ReplaceSurfaceField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.transparent)));
            // how it lies over its surface; one that replaces its surface is the surface there
            if (!replacing)
                DepthFields(settings);
            ChiselDecalEditor.FadeAndBorderFields(settings, targets);

            ChiselSharedDataGUI.EditIn2D(targets);
            if (System.Array.Exists(targets, decal => ((ChiselPolygonDecalComponent)decal).Shape.HasCurves))
                EditorGUILayout.PropertyField(serializedObject.FindProperty(ChiselPolygonDecalComponent.kCurveSegmentsName), kCurveSegmentsContent);
            SurfaceFields();

            var surfaceUVs = settings.FindPropertyRelative(nameof(ChiselDecalSettings.surfaceUVs));
            EditorGUILayout.PropertyField(surfaceUVs, kSurfaceUVsContent);
            // its own texture coordinates aren't used with the surface's
            if (!surfaceUVs.boolValue || surfaceUVs.hasMultipleDifferentValues)
            {
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvScale)), ChiselDecalEditor.kUVScaleContent, ChiselVectorFields.kUV);
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvOffset)), ChiselDecalEditor.kUVOffsetContent, ChiselVectorFields.kUV);
                ChiselDecalEditor.RotateButtons(serializedObject, swapSize: false);
            }

            ChiselEditability.TryApply(serializedObject);
        }

        // A decal material says this for its decals; a surface's material has no such setting. Whether all of them replace it
        static bool ReplaceSurfaceField(SerializedProperty transparent)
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
            return !transparent.boolValue && !transparent.hasMultipleDifferentValues;
        }

        // which faces of a surface with several, such as a round side, it is drawn on
        static void DepthFields(SerializedProperty settings)
        {
            var depth = settings.FindPropertyRelative(nameof(ChiselDecalSettings.size)).FindPropertyRelative("z");
            ChiselValueFieldGUI.Layout(depth, kDepthContent, ChiselValueKind.Distance);
            ChiselValueFieldGUI.AngleSliderLayout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.maxAngle)), 0, 180, ChiselDecalEditor.kMaxAngleContent);
        }

        // The surface it is drawn on
        void SurfaceFields()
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
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(brush, kTargetBrushContent);
                EditorGUILayout.PropertyField(first.FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.surfaceIndex)), kTargetSurfaceContent);
                // another surface than the side it followed
                if (EditorGUI.EndChangeCheck())
                {
                    first.FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.side)).intValue       = 0;
                    first.FindPropertyRelative(nameof(ChiselDecalSurfaceTarget.sideBefore)).intValue = 0;
                }
            }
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

        /// <summary>While editing (the Edit Generator tool) its shape, and its move gizmo as the Chisel View Options toggle says;
        /// with any other tool nothing</summary>
        internal static ShownHandles HandlesFor(bool editing, bool showMoveGizmo)
        {
            if (!editing)
                return ShownHandles.None;
            return showMoveGizmo ? ShownHandles.Shape | ShownHandles.MoveGizmo : ShownHandles.Shape;
        }

        // Its corners and edges, and an arrow out of the surface that extrudes the shape when let go, out of it or into it.
        // They snap as Chisel's handles do
        internal static void ShapeHandles(ChiselPolygonDecalComponent decal, bool moveGizmo)
        {
            var transform = decal.transform;
            var position  = transform.position;
            var normal    = -transform.forward;
            var size      = HandleUtility.GetHandleSize(position);
            // before the controls whose number may change: a drag is lost when the id it started with changes
            s_ShapeID     = GUIUtility.GetControlID(SceneHandles.kCurve2DDHash, FocusType.Keyboard);

            if (moveGizmo)
                MoveHandles(decal);
            ShapeHandle(decal);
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

        static int s_ShapeID;
        static readonly List<Vector3> s_Outline = new();

        // The shape where its surface has it, with the handle every 2D shape has: its points, sides, tangents and radiuses
        // are dragged along the surface, a click on a point changes how its sides meet, and Shift on a side adds a point.
        // When snapping, a point goes onto the surface's edges and corners, where it stays. Ctrl-click takes a point away
        static void ShapeHandle(ChiselPolygonDecalComponent decal)
        {
            ChiselSurfaceShapes.Resolve(decal, out var frame, out var shape);
            if (shape.controlPoints.Length < 3)
                return;
            var evt = Event.current;
            // as the last layout found it, which the handle also goes by
            var pressed = evt.type == EventType.MouseDown && evt.button == 0 && !evt.alt && GUIUtility.hotControl == 0;
            if (pressed && (evt.control || evt.command) && SceneHandles.Curve2DHandleLogic.PointUnderMouse(s_ShapeID) is var point && point >= 0)
            {
                evt.Use();
                // the last outline keeps three
                if (shape.WithoutPoints(new[] { point }) is { } without)
                    SetShape(decal, frame, without, "Remove Polygon Decal Corner");
                return;
            }
            var side = pressed && evt.shift ? SceneHandles.Curve2DHandleLogic.SideUnderMouse(s_ShapeID) : -1;
            SceneHandles.Color = ChiselColors.DecalHandles.Value;
            var changed = SceneHandles.Curve2DHandle(s_ShapeID, frame, shape);
            // the handle adds a point once it is dragged; a click adds it too, where the drag starts
            if (side >= 0 && changed == shape && GUIUtility.hotControl == s_ShapeID &&
                SceneHandles.Curve2DHandleLogic.TryGetAddedPointPlace(s_ShapeID, out var place))
                changed = shape.WithPointOnSide(side, place, out _);
            if (changed == shape)
                return;
            SetShape(decal, frame, SnappedToOutline(decal, frame, shape, changed), "Edit Polygon Decal");
        }

        // The one point that was moved on the corner or edge of the surface it is near, when snapping
        static Curve2D SnappedToOutline(ChiselPolygonDecalComponent decal, Matrix4x4 frame, Curve2D before, Curve2D after)
        {
            var moved = MovedPoint(before, after);
            if (moved < 0 || !decal.TryGetSurface(out var surface) ||
                !ChiselSurfaceShapes.SurfaceOutline(surface.brush, surface.surfaceIndex, s_Outline, out _) ||
                !ChiselPolygonDecalTool.TrySnapToOutline(s_Outline, frame.MultiplyPoint3x4(after.controlPoints[moved].position), out var snapped))
                return after;
            var points = (CurveControlPoint2D[])after.controlPoints.Clone();
            points[moved].position = frame.inverse.MultiplyPoint3x4(snapped);
            return after.WithPoints(points);
        }

        /// <summary>The only point of a shape that is elsewhere than before; -1 for none, or more than one</summary>
        internal static int MovedPoint(Curve2D before, Curve2D after)
        {
            if (before.controlPoints.Length != after.controlPoints.Length)
                return -1;
            var moved = -1;
            for (int i = 0; i < after.controlPoints.Length; i++)
            {
                if (before.controlPoints[i].position.Equals(after.controlPoints[i].position))
                    continue;
                if (moved >= 0)
                    return -1;
                moved = i;
            }
            return moved;
        }

        // A shape in the frame its surface has it in, as the decal's own: held again on the edges its points lie on
        static void SetShape(ChiselPolygonDecalComponent decal, Matrix4x4 frame, Curve2D shape, string undoName)
        {
            if (ChiselLockGUI.TryRecord(decal, undoName))
                decal.Shape = shape.Transformed(decal.transform.worldToLocalMatrix * frame);
        }

        // The outline of the brush being dragged, over it
        static void DrawExtrusion(ChiselPolygonDecalComponent decal, Vector3 offset)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var shape = decal.Shape;
            ChiselPolygonDecalLines.Get(shape, s_Lines);
            using var scope = new Handles.DrawingScope(ChiselColors.DecalHandles.Value, decal.transform.localToWorldMatrix);
            offset = decal.transform.InverseTransformVector(offset);
            foreach (var line in s_Lines)
            {
                for (int i = 0; i + 1 < line.Length; i++)
                    Handles.DrawLine(line[i] + offset, line[i + 1] + offset);
            }
            foreach (var point in shape.controlPoints)
            {
                // a rounded corner is no longer where its point is
                if (!point.IsRounded)
                    Handles.DrawLine(point.position, (Vector3)point.position + offset);
            }
        }

        static readonly List<Vector3[]> s_Lines = new();

        // The brush being dragged out of or into the surface, from the undo group it began in
        static ChiselExtrudedShapeComponent s_Dragged;
        static int s_DragUndoGroup = -1;

        // The brush is made as soon as the arrow leaves the surface, and follows it
        static void DragExtrusion(ChiselPolygonDecalComponent decal, float height)
        {
            if (Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint)
                ExtrudeTo(decal, height);
        }

        internal static void ExtrudeTo(ChiselPolygonDecalComponent decal, float height)
        {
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
        internal static bool FinishExtrusion(ChiselPolygonDecalComponent decal)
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
