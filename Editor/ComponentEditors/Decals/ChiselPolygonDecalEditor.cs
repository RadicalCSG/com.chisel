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
        static readonly GUIContent kTargetBrushContent   = new GUIContent("Brush", "The brush whose surface the shape is drawn on.");
        static readonly GUIContent kTargetSurfaceContent = new GUIContent("Surface", "The brush's surface the shape is on, as its surface array numbers them.");
        static readonly GUIContent kDepthContent         = new GUIContent("Depth", "How far the shape reaches either side of its surface, together.");
        static readonly GUIContent kSurfaceUVsContent    = new GUIContent("Surface UVs", "The texture coordinates of the surface it is on instead of its own, so its material lines up with the surface's texturing.");
        static readonly GUIContent kExtrudeHeightContent = new GUIContent("Extrude Height", "How far Extrude Out and Push In take the shape out of or into its surface.");
        static readonly GUIContent kExtrudeOutContent    = new GUIContent("Extrude Out", "The shape becomes a brush on its surface, Extrude Height tall, that adds to its brush.");
        static readonly GUIContent kPushInContent        = new GUIContent("Push In", "The shape becomes a brush, Extrude Height deep, that cuts into its brush.");
        const string kNoTargetMessage = "The shape isn't on a surface: set the brush it is drawn on.";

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
            MaterialField(material);
            ChiselDecalEditor.TransparencyFields(settings, null);
            if (material.objectReferenceValue == null && !material.hasMultipleDifferentValues)
                EditorGUILayout.HelpBox(ChiselDecalEditor.kNoMaterialMessage, MessageType.Info);

            SurfaceFields(settings);

            ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvScale)), ChiselDecalEditor.kUVScaleContent, ChiselVectorFields.kUV);
            ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvOffset)), ChiselDecalEditor.kUVOffsetContent, ChiselVectorFields.kUV);
            ChiselDecalEditor.RotateButtons(serializedObject, swapSize: false);

            ExtrudeButtons();

            ChiselEditability.TryApply(serializedObject);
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
                if (brush.objectReferenceValue == null)
                    EditorGUILayout.HelpBox(kNoTargetMessage, MessageType.Warning);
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

        void OnDisable() => ChiselDecalMoveGizmo.RestoreUnityHandle();

        static readonly int kExtrudeHandleHash = "ChiselDecalExtrude".GetHashCode();
        // how far the extrude arrow is dragged out of the surface (into it: below zero)
        static float s_DragHeight;

        // Arrows along the surface, in the surface's space whatever the handle rotation, and a square to slide it in the
        // surface's plane; the arrow out of the surface extrudes the shape when let go, out of it or into it
        static void SurfaceHandles(ChiselPolygonDecalComponent decal)
        {
            var transform = decal.transform;
            var position  = transform.position;
            var normal    = -transform.forward;
            var size      = HandleUtility.GetHandleSize(position);
            var snap      = EditorSnapSettings.move;

            MoveHandles(decal);
            CornerHandles(decal);

            var id = GUIUtility.GetControlID(kExtrudeHandleHash, FocusType.Passive);
            var wasDragging = GUIUtility.hotControl == id;
            Handles.color = ChiselColors.DecalHandles.Value;
            // while dragged the arrow is where it was dragged to: the slider only moves it on drag events
            var at  = wasDragging ? position + normal * s_DragHeight : position;
            var tip = Handles.Slider(id, at, Vector3.zero, normal, size, Handles.ArrowHandleCap, snap.y);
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

        // Its move gizmo: arrows along the surface and a square to slide it in the surface's plane
        static void MoveHandles(ChiselPolygonDecalComponent decal)
        {
            var transform = decal.transform;
            var position  = transform.position;
            var right     = transform.right;
            var up        = transform.up;
            var normal    = -transform.forward;
            var size      = HandleUtility.GetHandleSize(position);
            var snap      = EditorSnapSettings.move;

            EditorGUI.BeginChangeCheck();
            Handles.color = Handles.xAxisColor;
            var alongRight = Handles.Slider(position, right, size, Handles.ArrowHandleCap, snap.x);
            Handles.color = Handles.yAxisColor;
            var alongUp = Handles.Slider(position, up, size, Handles.ArrowHandleCap, snap.y);
            Handles.color = Handles.zAxisColor;
            var squareOffset = (right + up) * (size * 0.2f);
            var inPlane = Handles.Slider2D(position + squareOffset, normal, right, up, size * 0.1f, PlaneHandleCap,
                                           new Vector2(snap.x, snap.y)) - squareOffset;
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

        static readonly int kCornerHandleHash ="ChiselDecalCorner".GetHashCode();
        static readonly List<Vector2> s_Corners = new();
        static readonly List<Vector3> s_Outline = new();
        // How near (in pixels) the surface's corners and edges pull a dragged corner onto them
        const float kSnapPixels = 10;

        // A shape's corners where its surface has them: dragged along the surface (onto its edges and corners, where they
        // stay), Ctrl-click takes one away, the dot halfway along a side adds one there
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
            var snap = EditorSnapSettings.move;
            var evt  = Event.current;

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
                Handles.color = decal.AnchorOf(i).IsAnchored ? Handles.selectedColor : ChiselColors.DecalHandles.Value;
                EditorGUI.BeginChangeCheck();
                var moved = Handles.Slider2D(id, world, Vector3.zero, normal, right, up, size * 0.06f, Handles.DotHandleCap,
                                             new Vector2(snap.x, snap.y), false);
                if (EditorGUI.EndChangeCheck())
                {
                    var reach = size * kSnapPixels / 80.0f;
                    if (onSurface && ChiselSurfaceShapes.NearestOnOutline(s_Outline, moved, reach, reach * 1.5f, out var snapped))
                        moved = snapped;
                    s_Corners[i] = frame.inverse.MultiplyPoint3x4(moved);
                    SetCorners(decal, frame, "Move Polygon Decal Corner");
                }
            }

            for (int i = 0; i < count; i++)
            {
                var a = frame.MultiplyPoint3x4(s_Corners[i]);
                var b = frame.MultiplyPoint3x4(s_Corners[(i + 1) % count]);
                var middle = (a + b) * 0.5f;
                var size = HandleUtility.GetHandleSize(middle);
                Handles.color = ChiselColors.DecalHandles.Value;
                if (Handles.Button(middle, Quaternion.LookRotation(normal), size * 0.03f, size * 0.05f, Handles.DotHandleCap))
                {
                    s_Corners.Insert(i + 1, frame.inverse.MultiplyPoint3x4(middle));
                    SetCorners(decal, frame, "Add Polygon Decal Corner");
                    GUIUtility.ExitGUI();
                }
            }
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
                ChiselDecalMoveGizmo.RestoreUnityHandle();
                if (Event.current.type == EventType.Repaint)
                    ChiselLockGUI.SceneLabel(decal.transform.position);
                return;
            }

            // with the Move tool its own handles stand in for Unity's; while editing only its move gizmo, as the Chisel
            // Global toggle says
            ChiselDecalMoveGizmo.HideUnityHandle(Tools.current == Tool.Move);
            if (Tools.current == Tool.Move)
                SurfaceHandles(decal);
            else if (ChiselDecalMoveGizmo.Shown(Tools.current, ChiselEditGeneratorTool.IsActive()))
                MoveHandles(decal);
        }
    }
}
