using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Chisel.Editors
{
    [CustomEditor(typeof(ChiselDecalComponent)), CanEditMultipleObjects]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselDecalEditor : ChiselEditorBase
    {
        const string kCreateMenuPath = "GameObject/Chisel/" + ChiselDecalComponent.kNodeTypeName;

        // its dots only: the lines are the decal's gizmo's (ChiselDecalBoundsLines), with or without the dots
        static readonly BoxBoundsHandle s_BoxHandle = new BoxBoundsHandle { wireframeColor = Color.clear, midpointHandleDrawFunction = SizeDotCap };

        // in handle sizes
        const float kSizeDotLine = 0.6f;

        // A dot, and while the mouse is on it or drags it, a line out of the side it moves: so a dot isn't mistaken for
        // the surface behind it, where a drag slides the decal
        static void SizeDotCap(int controlID, Vector3 position, Quaternion rotation, float size, EventType eventType)
        {
            Handles.DotHandleCap(controlID, position, rotation, size, eventType);
            if (eventType != EventType.Repaint ||
                (GUIUtility.hotControl != controlID && (GUIUtility.hotControl != 0 || HandleUtility.nearestControl != controlID)))
                return;
            var outward = rotation * Vector3.forward;
            if (Vector3.Dot(outward, position - s_BoxHandle.center) < 0)
                outward = -outward;
            using (new Handles.DrawingScope(SceneHandles.PreSelectionColor))
            {
                Handles.DotHandleCap(controlID, position, rotation, size, eventType);
                Handles.DrawAAPolyLine(4.0f, position, position + outward * (HandleUtility.GetHandleSize(position) * kSizeDotLine));
            }
        }

        static readonly GUIContent kMaterialContent      = new GUIContent("Material", "What the decal draws with. A decal without a material draws nothing.");
        static readonly GUIContent kCenterContent        = new GUIContent("Center", "The center of the box, in the decal's own space.");
        static readonly GUIContent kRotateContent        = new GUIContent("Rotate", "Turns the image a quarter turn. A box decal's width and height swap with it, so the image keeps its shape; on a trim decal what ran along the edge runs across it.");
        static readonly GUIContent kRotateMinusContent   = new GUIContent("-90\u00B0", "A quarter turn counter-clockwise, as seen looking at the surface.");
        static readonly GUIContent kRotatePlusContent    = new GUIContent("+90\u00B0", "A quarter turn clockwise, as seen looking at the surface.");
        static readonly GUIContent kSizeContent           = new GUIContent("Size", "X and Y are the image's width and height (for a perspective decal: at the center of the box), Z is how deep the decal reaches.");
        static readonly GUIContent kOmniSizeContent       = new GUIContent("Size", "X and Y are the image's width and height on each surface; Z is the diameter of the sphere it reaches in, or its cube's edge.");
        static readonly GUIContent kReachContent          = new GUIContent("Reach", "Sphere: every surface no further from the center than half of Size Z takes the decal. Cube: every surface passing through the cube of Size Z, turned with the decal.");
        static readonly GUIContent kSkewContent           = new GUIContent("Skew", "Shears the decal so its image is a parallelogram, in degrees: X leans the image's sides, Y its top and bottom. For slanted geometry such as stair stringers and ramps.");
        static readonly GUIContent kProjectionContent    = new GUIContent("Projection", "Orthographic keeps the image's size at every depth; perspective projects it from a point behind the box, like a projector. Omni goes out from the center in every direction: every surface it reaches takes the whole image, laid flat on it and turned as the decal is.");
        static readonly GUIContent kFieldOfViewContent   = new GUIContent("Field Of View", "The perspective projection's vertical angle, in degrees.");
        static readonly GUIContent kFadeDistanceContent  = new GUIContent("Fade Distance", "X: how far from the camera the decal starts to fade, Y: where it is gone (at a 60 degree field of view). A Y of 0 never fades. The decal becomes a renderer of its own, cross-faded by a LODGroup; its material's shader has to support LOD cross-fading, as URP's Lit does.");
        static readonly GUIContent kSurfaceOffsetContent = new GUIContent("Surface Offset", "How far the decal is drawn above the surfaces it covers, so the two don't flicker. Only shown for decals that don't cut their surfaces: one that cuts them lies exactly on them and needs no offset.");
        static readonly GUIContent kCutsSurfaceContent   = new GUIContent("Cut Surface", "Cuts the surfaces along the decal's outline and draws it on the part it covers, which stays. The decal then lies exactly on its surfaces without flickering, so it needs no Surface Offset, but it adds triangles to them.");
        internal static readonly GUIContent kMaxAngleContent      = new GUIContent("Max Angle", "Surfaces turned further than this from the direction the image comes from don't take the decal. 180 takes every surface that doesn't face away from the box's center.");
        internal static readonly GUIContent kUVScaleContent       = new GUIContent("UV Scale", "How many times the image fits in its size, along U and V: 2 shows it twice, 0.5 half of it. Negative mirrors it.");
        internal static readonly GUIContent kUVOffsetContent      = new GUIContent("UV Offset", "Moves the image along U and V, in images: 0.5 is half an image.");
        static readonly GUIContent kBoxShapeContent      = new GUIContent("Box", "The image is projected through the box.");
        static readonly GUIContent kTrimShapeContent     = new GUIContent("Trim", "The image lies on the edge between two surfaces, its lower half on the first, its upper half on the second.");
        internal static readonly GUIContent[] kShapeOptions       = { kBoxShapeContent, kTrimShapeContent };
        internal static readonly GUIContent[] kProjectionOptions  = { new GUIContent("Orthographic"), new GUIContent("Perspective"), new GUIContent("Omni") };
        static readonly GUIContent kHotspotBorderContent = new GUIContent("Hotspot Border", "On a hotspot mapped surface: its border runs round the decal too, as round a hole in it. Off, the mapping goes on under the decal as if it weren't there.");
        static readonly GUIContent[] kTrimFillOptions    =
        {
            new GUIContent("Stretch", "One image over the whole edge."),
            new GUIContent("Repeat",  "The image repeated at its length, the last one cut short."),
            new GUIContent("Fit",     "The whole number of images nearest to what fits, stretched to fill the edge."),
            new GUIContent("Single",  "One image at its length, round the decal's position (move the decal along the edge to place it).")
        };
        static readonly GUIContent kShapeContent           = new GUIContent("Shape", "Box: the image is projected through the box. Trim: the image lies on the edge between two surfaces, its lower half on the first, its upper half on the second.");
        static readonly GUIContent kImageContent         = new GUIContent("Image", "The whole texture, or a tile of the material's hotspot layout (an image in a trim sheet). A tile can't repeat by wrapping, so it is a piece of its own for every image it repeats.");
        static readonly GUIContent kImagePreviewContent  = new GUIContent(string.Empty, "The decal's image. Click to pick another.");
        static readonly GUIContent kWholeTextureContent  = new GUIContent("Whole Texture", "The image is the whole texture");
        static readonly GUIContent kTrimMirrorContent     = new GUIContent("Mirror", "The image's lower half on both surfaces, mirrored across the edge, so the trim is the same on either side of it.");
        static readonly GUIContent kTrimFillContent       = new GUIContent("Fill", "Stretch: one image over the whole edge. Repeat: the image repeated at its length, the last one cut short. Fit: the whole number of images nearest to what fits, stretched to fill the edge. Single: one image at its length, round the decal's position (move the decal along the edge to place it).");
        static readonly GUIContent kTrimEdgeContent      = new GUIContent("Edge", "The edge between two surfaces the trim lies on. In the Scene view the trim can also be dragged along its edge and onto others.");
        static readonly GUIContent kPickEdgeContent      = new GUIContent("Pick Edge", "Click an edge in the Scene view to put the trim on it. With Shift held every edge clicked is added, so the trim goes on round corners, until Shift is released. Escape stops.");
        static readonly GUIContent kTrimLengthContent    = new GUIContent("Edge Length", "The image's length along the edge.");
        static readonly GUIContent kTrimHeightContent    = new GUIContent("Size", "The image's size across the edge, over both surfaces: each half reaches half of it into its surface.");
        static readonly ChiselComponentInspectorMessageHandler s_Messages = new();

        // why the decals draw nothing, as the hierarchy shows it too
        internal static void ShowMessages(UnityEngine.Object[] targets)
        {
            s_Messages.StartWarnings();
            ChiselMessages.ShowMessages(targets, s_Messages);
            s_Messages.EndWarnings();
        }

        [MenuItem(kCreateMenuPath, false, ChiselNodeEditorBase.kGameObjectMenuDecalPriority)]
        static void CreateDecal(MenuCommand menuCommand)
        {
            var parent = menuCommand.context as GameObject;
            var parentTransform = parent ? parent.transform : null;
            var gameObject = ChiselEditability.TryCreateGameObject(ChiselDecalComponent.kNodeTypeName, parentTransform, "Create " + ChiselDecalComponent.kNodeTypeName);
            if (!gameObject)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(parentTransform));
                return;
            }
            GameObjectUtility.SetParentAndAlign(gameObject, parent);
            if (parent == null && SceneView.lastActiveSceneView != null)
                gameObject.transform.position = SceneView.lastActiveSceneView.pivot;
            ChiselEditability.TryAddComponent(gameObject, typeof(ChiselDecalComponent));
            Selection.activeObject = gameObject;
        }

        // The part of a generator the decal is on ("Linear Stairs > Step 3 from the start"), and which of that role's brushes
        // it keeps to: the one counted from the start, the one counted from the end (so it stays the top step when steps
        // are added), or every one of them
        void PartField()
        {
            if (targets.Length != 1 || target is not ChiselDecalComponent decal || decal.Targets.Count == 0)
                return;
            var first = decal.Targets[0];
            if (!first.part.valid || first.brush is not ChiselGeneratorComponent generator ||
                ChiselGeneratorParts.CountOf(generator, first.part.role) < 2)
                return;
            var own = first.part;
            own.all = false;
            // the generator's name selects it; the part's name brings the decal into view
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("Part");
                if (EditorGUILayout.LinkButton(generator.name))
                {
                    Selection.activeGameObject = generator.gameObject;
                    EditorGUIUtility.PingObject(generator.gameObject);
                }
                GUILayout.Label(">", GUILayout.ExpandWidth(false));
                if (EditorGUILayout.LinkButton(ChiselGeneratorParts.NameOf(generator, own)))
                    FrameDecal(decal);
                GUILayout.FlexibleSpace();
            }

            var role     = ChiselGeneratorParts.RoleName(generator, first.part.role);
            var options  = new[] { "From Start", "From End", $"Every {role}" };
            var selected = first.part.all ? 2 : (first.part.fromEnd ? 1 : 0);
            EditorGUI.BeginChangeCheck();
            var chosen = EditorGUILayout.Popup("Counted", selected, options);
            if (!EditorGUI.EndChangeCheck() || chosen == selected || !ChiselLockGUI.TryRecord(decal, "Change decal part"))
                return;
            if (chosen == 2)
                decal.OnEveryPart = true;
            else
            {
                decal.OnEveryPart = false;
                decal.CountPartFrom(chosen == 1);
            }
            EditorUtility.SetDirty(decal);
        }

        // The scene view brought round to the decal's box
        static void FrameDecal(ChiselDecalComponent decal)
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null)
                return;
            var toWorld = decal.transform.localToWorldMatrix;
            var size    = decal.Size;
            var half    = Vector3.Max(new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)) * 0.5f, Vector3.one * 0.05f);
            var bounds  = new Bounds(toWorld.MultiplyPoint3x4(decal.Center), Vector3.zero);
            for (int c = 0; c < 8; c++)
            {
                var corner = decal.Center + Vector3.Scale(half, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                bounds.Encapsulate(toWorld.MultiplyPoint3x4(corner));
            }
            sceneView.Frame(bounds, false);
        }

        const float kPreviewGap = 4;
        Texture2D checker;
        ChiselKeptPreviews keptPreviews;

        // What the decal draws with: a preview, and in lines beside it Chisel's material field (listing only decal
        // materials), the image when the material has a hotspot layout, and a trim decal's Mirror
        void MaterialFields(SerializedProperty property, SerializedProperty tile, SerializedProperty mirror)
        {
            const int kPreviewLines = 3;
            var line     = EditorGUIUtility.singleLineHeight;
            var step     = line + EditorGUIUtility.standardVerticalSpacing;
            var material = property.hasMultipleDifferentValues ? null : property.objectReferenceValue as Material;
            var layout   = HotspotTransformGUI.LayoutOf(material);
            var image    = layout != null ? tile.intValue : 0;
            var previews = material != null && (layout == null || !tile.hasMultipleDifferentValues);
            var lines    = previews ? kPreviewLines : 1 + (layout != null ? 1 : 0) + (mirror != null ? 1 : 0);
            var block    = EditorGUILayout.GetControlRect(true, lines * step - EditorGUIUtility.standardVerticalSpacing);
            var row      = new Rect(block.x, block.y, block.width, line);

            var label  = EditorGUI.BeginProperty(row, kMaterialContent, property);
            var field  = EditorGUI.PrefixLabel(row, label);
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            var preview = new Rect(field.x, block.y, 0, block.height);
            if (previews)
            {
                preview.width = preview.height;
                field.xMin   += preview.width + kPreviewGap;
            }
            ChiselMaterialField.Draw(field, property, decals: true);
            EditorGUI.EndProperty();

            var pick = false;
            if (layout != null)
            {
                field.y += step;
                pick = ImageField(field, layout, tile);
                if (previews)
                {
                    EditorGUIUtility.AddCursorRect(preview, MouseCursor.Link);
                    pick |= GUI.Button(preview, kImagePreviewContent, GUIStyle.none);
                }
            }
            var imageField = field;
            field.y += step;
            if (mirror != null)
                ToggleLeft(field, mirror, kTrimMirrorContent);
            EditorGUI.indentLevel = indent;

            if (previews)
            {
                var painting = Event.current.type == EventType.Repaint;
                // square, as a material's preview is, with the image fitted into it
                if (painting)
                    EditorGUI.DrawRect(preview, ChiselEditorColors.ThumbnailBackground);
                if (layout == null)
                {
                    if (!ChiselMaterialThumbnail.Draw(preview, material, Checker, keptPreviews))
                        Repaint();
                } else if (painting)
                    ChiselMaterialThumbnail.DrawDecalImage(preview, material, image, Checker);
            }
            if (Event.current.type == EventType.Repaint)
                keptPreviews.EndPaint();
            if (pick)
                PopupWindow.Show(imageField, new DecalImagePicker(System.Array.ConvertAll(targets, target => target as ChiselDecalComponent), material, layout));
        }

        // The image of a hotspot layout: the whole texture or one of its tiles; true when it is clicked to pick another
        static bool ImageField(Rect field, ChiselHotspotLayout layout, SerializedProperty tile)
        {
            using (new EditorGUI.PropertyScope(field, kImageContent, tile))
            {
                var name = tile.hasMultipleDifferentValues ? HotspotTileChoice.kDash : tile.intValue == 0 ? kWholeTextureContent.text : HotspotTileChoice.NameOf(layout, tile.intValue);
                if (string.IsNullOrEmpty(name))
                    name = "Missing Tile " + tile.intValue;
                return GUI.Button(field, new GUIContent(name, kImageContent.tooltip), EditorStyles.popup);
            }
        }

        Texture2D Checker
        {
            get
            {
                if (checker == null)
                    checker = HotspotSheetView.CreateChecker();
                return checker;
            }
        }

        protected override void OnChiselInspectorGUI()
        {
            serializedObject.Update();

            var settings = serializedObject.FindProperty(ChiselDecalComponent.kSettingsName);
            var material = serializedObject.FindProperty(ChiselDecalComponent.kMaterialName);
            var shapeValue = serializedObject.FindProperty(ChiselDecalComponent.kShapeName);
            var isTrim = !shapeValue.hasMultipleDifferentValues && shapeValue.enumValueIndex == (int)ChiselDecalShape.Trim;
            ShowMessages(targets);
            MaterialFields(material, serializedObject.FindProperty(ChiselDecalComponent.kImageTileName),
                           isTrim ? serializedObject.FindProperty(ChiselDecalComponent.kTrimMirrorName) : null);
            FadeAndBorderFields(settings, targets);

            var shape    = serializedObject.FindProperty(ChiselDecalComponent.kShapeName);
            EnumToggles(shape, kShapeContent, kShapeOptions, kShapeOptions.Length);
            var trim    = !shape.hasMultipleDifferentValues && shape.enumValueIndex == (int)ChiselDecalShape.Trim;
            PartField();
            if (trim)
            {
                EnumToggles(serializedObject.FindProperty(ChiselDecalComponent.kTrimFillName), kTrimFillContent, kTrimFillOptions, 2);
                PickEdgeField();
                var size = settings.FindPropertyRelative(nameof(ChiselDecalSettings.size));
                ChiselValueFieldGUI.Layout(size.FindPropertyRelative("x"), kTrimLengthContent, ChiselValueKind.Distance);
                ChiselValueFieldGUI.Layout(size.FindPropertyRelative("y"), kTrimHeightContent, ChiselValueKind.Distance);
            } else
            {
                var projection = settings.FindPropertyRelative(nameof(ChiselDecalSettings.projection));
                ProjectionField(projection);
                var omni = !projection.hasMultipleDifferentValues && projection.enumValueIndex == (int)ChiselDecalProjection.Omni;
                if (projection.hasMultipleDifferentValues || projection.enumValueIndex == (int)ChiselDecalProjection.Perspective)
                {
                    ChiselValueFieldGUI.AngleSliderLayout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.fieldOfView)),
                                                          ChiselDecalSettings.kMinFieldOfView, ChiselDecalSettings.kMaxFieldOfView, kFieldOfViewContent);
                }
                if (omni)
                    EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.reach)), kReachContent);
                else
                    ChiselValueFieldGUI.AngleSliderLayout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.maxAngle)), 0, 180, kMaxAngleContent);

                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.center)), kCenterContent, null, ChiselValueKind.Distance);
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.size)), omni ? kOmniSizeContent : kSizeContent, null, ChiselValueKind.Distance);
                if (!omni)
                {
                    ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.skew)), kSkewContent, null, ChiselValueKind.Angle);
                }
            }

            if (System.Array.Exists(targets, target => target is ChiselDecalComponent { TakesUVScale: true }))
            {
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvScale)), kUVScaleContent, ChiselVectorFields.kUV);
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvOffset)), kUVOffsetContent, ChiselVectorFields.kUV);
            }
            RotateButtons(serializedObject, swapSize: !trim);

            ChiselEditability.TryApply(serializedObject);
        }

        // Starts picking a trim decal's edge in the scene view; pressed while it is picked, and stops it again
        void PickEdgeField()
        {
            if (targets.Length != 1 || target is not ChiselDecalComponent decal)
                return;
            var rect    = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), kTrimEdgeContent);
            var picking = IsPickingEdgeOf(decal);
            if (GUI.Toggle(rect, picking, kPickEdgeContent, EditorStyles.miniButton) == picking)
                return;
            if (picking)
                StopPickingEdge();
            else
                StartPickingEdge(decal, removeIfCancelled: false);
        }

        // A box decal's projections; a polygon decal (ChiselPolygonDecalComponent) has its own
        static void ProjectionField(SerializedProperty projection)
        {
            var rect = EditorGUILayout.GetControlRect();
            using (new EditorGUI.PropertyScope(rect, kProjectionContent, projection))
            {
                var index = projection.hasMultipleDifferentValues ? -1 : projection.enumValueIndex;
                EditorGUI.BeginChangeCheck();
                index = EditorGUI.Popup(rect, kProjectionContent, index < kProjectionOptions.Length ? index : 0, kProjectionOptions);
                if (EditorGUI.EndChangeCheck())
                    projection.enumValueIndex = index;
            }
        }

        internal static void RotateButtons(SerializedObject serializedObject, bool swapSize)
        {
            var rect = EditorGUILayout.GetControlRect();
            rect = EditorGUI.PrefixLabel(rect, kRotateContent);
            var left  = new Rect(rect.x, rect.y, rect.width * 0.5f, rect.height);
            var right = new Rect(left.xMax, rect.y, rect.width - left.width, rect.height);
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            var turn = 0;
            if (GUI.Button(left, kRotateMinusContent, EditorStyles.miniButtonLeft))  turn = kMinusTurns;
            if (GUI.Button(right, kRotatePlusContent, EditorStyles.miniButtonRight))  turn = kPlusTurns;
            EditorGUI.indentLevel = indent;
            if (turn != 0)
                TurnImage(serializedObject, turn, swapSize);
        }

        // The quarter turns of the rotate buttons; one turns the image counter-clockwise as the surface is seen
        internal const int kMinusTurns = 1;
        internal const int kPlusTurns  = 3;

        // Quarter turns of the image; with swapSize (a box decal) its width and height swap, so the image keeps its shape
        // (UV Scale is along the image's own U and V, so it turns with it)
        internal static void TurnImage(SerializedObject serializedObject, int turn, bool swapSize)
        {
            ChiselEditability.TryApply(serializedObject);
            foreach (var decalObject in serializedObject.targetObjects)
            {
                using var decal = new SerializedObject(decalObject);
                var decalSettings = decal.FindProperty(ChiselDecalBaseComponent.kSettingsName);
                var turns = decalSettings.FindPropertyRelative(nameof(ChiselDecalSettings.imageTurns));
                turns.intValue = (turns.intValue + turn) & 3;
                if (swapSize)
                {
                    var size = decalSettings.FindPropertyRelative(nameof(ChiselDecalSettings.size));
                    var sizeX = size.FindPropertyRelative("x");
                    var sizeY = size.FindPropertyRelative("y");
                    (sizeX.floatValue, sizeY.floatValue) = (sizeY.floatValue, sizeX.floatValue);
                }
                ChiselEditability.TryApply(decal);
            }
            serializedObject.Update();
        }

        // Drawn over its surface: faded with distance, and whether it cuts it or how far it is off it. When it replaces a
        // hotspot mapped one, the border round it
        internal static void FadeAndBorderFields(SerializedProperty settings, Object[] decals)
        {
            if (System.Array.Exists(decals, decal => decal is ChiselDecalBaseComponent { ReplacesSurface: false }))
            {
                ChiselVectorFields.Layout(settings.FindPropertyRelative(nameof(ChiselDecalSettings.fadeDistance)), kFadeDistanceContent, null, ChiselValueKind.Distance);
                var cutsSurface = settings.FindPropertyRelative(nameof(ChiselDecalSettings.cutsSurface));
                EditorGUILayout.PropertyField(cutsSurface, kCutsSurfaceContent);
                // one that cuts its surfaces lies on them
                if (!cutsSurface.boolValue || cutsSurface.hasMultipleDifferentValues)
                    SurfaceOffsetField(settings);
            }
            if (System.Array.Exists(decals, decal => decal is ChiselDecalBaseComponent { ReplacesSurface: true }))
                EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.hotspotBorder)), kHotspotBorderContent);
        }

        static void SurfaceOffsetField(SerializedProperty settings)
        {
            var offset = settings.FindPropertyRelative(nameof(ChiselDecalSettings.surfaceOffset));
            EditorGUI.BeginChangeCheck();
            ChiselValueFieldGUI.Layout(offset, kSurfaceOffsetContent, ChiselValueKind.Distance);
            // below the surface it couldn't be seen
            if (EditorGUI.EndChangeCheck() && offset.floatValue < 0)
                offset.floatValue = 0;
        }

        static void ToggleLeft(Rect rect, SerializedProperty property, GUIContent label)
        {
            using (new EditorGUI.PropertyScope(rect, label, property))
            {
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
                var value = EditorGUI.ToggleLeft(rect, label, property.boolValue);
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                    property.boolValue = value;
            }
        }

        // An enum as toggles, one of them on (none while the selection differs), perRow to a line
        static void EnumToggles(SerializedProperty property, GUIContent label, GUIContent[] options, int perRow)
        {
            var mixed = property.hasMultipleDifferentValues;
            var rows  = (options.Length + perRow - 1) / perRow;
            var line  = EditorGUIUtility.singleLineHeight;
            var rect  = EditorGUILayout.GetControlRect(true, rows * line + (rows - 1) * EditorGUIUtility.standardVerticalSpacing);
            using (new EditorGUI.PropertyScope(rect, label, property))
            {
                rect = EditorGUI.PrefixLabel(new Rect(rect.x, rect.y, rect.width, line), label);
                var indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                for (int i = 0; i < options.Length; i++)
                {
                    int row = i / perRow, column = i % perRow;
                    var width  = rect.width / perRow;
                    var button = new Rect(rect.x + column * width, rect.y + row * (line + EditorGUIUtility.standardVerticalSpacing), width, line);
                    var style  = perRow == 1 ? EditorStyles.miniButton : column == 0 ? EditorStyles.miniButtonLeft : column == perRow - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                    var on     = !mixed && property.enumValueIndex == i;
                    if (GUI.Toggle(button, on, options[i], style) && !on)
                        property.enumValueIndex = i;
                }
                EditorGUI.indentLevel = indent;
            }
        }

        void OnSceneGUI()
        {
            var decal = target as ChiselDecalComponent;
            if (decal == null)
                return;

            if (decal.Shape == ChiselDecalShape.Box)
                ChiselDecalBoundsLines.DrawWithoutGizmo(decal, ChiselColors.DecalHandles.Value);

            // a locked decal shows where it lies, without a handle that could change it
            if (ChiselEditability.IsLocked(decal))
            {
                ChiselDecalMoveGizmo.RestoreUnityHandle();
                if (decal.Shape == ChiselDecalShape.Trim)
                    ChiselTrimHandles.DrawOutline(decal, ChiselColors.DecalHandles.Value);
                if (Event.current.type == EventType.Repaint)
                    ChiselLockGUI.SceneLabel(decal.transform.position);
                return;
            }

            // a trim decal follows its edge, not its transform: its outline shows where it lies
            if (decal.Shape == ChiselDecalShape.Trim)
            {
                var picking = IsPickingEdgeOf(decal);
                // shift copies a dragged trim, so Unity's move handle isn't in its way
                ChiselDecalMoveGizmo.HideUnityHandle(!picking && !ChiselDecalSlide.ShowsControlPoints(Event.current));
                if (picking)
                {
                    PickEdge(decal);
                    ChiselTrimHandles.DrawOutline(decal, ChiselColors.DecalHandles.Value);
                    return;
                }
                ChiselTrimHandles.Handle(decal);
                ChiselDecalSlide.Handle(decal);
                return;
            }
            var settings = decal.Settings;
            var controlPoints = ChiselDecalSlide.ShowsControlPoints(Event.current);
            // with the Move tool Unity's move handle, unless shift hides it
            ChiselDecalMoveGizmo.HideUnityHandle(!controlPoints);
            // the box handle in the decal's unsheared space, so a skewed decal's handle is its parallelogram
            var skew = settings.projection == ChiselDecalProjection.Omni ? Unity.Mathematics.float2.zero : settings.skew;
            if (controlPoints)
            {
                using (new Handles.DrawingScope(ChiselColors.DecalHandles.Value, decal.transform.localToWorldMatrix * (Matrix4x4)ChiselDecalSettings.SkewMatrix(skew)))
                {
                    s_BoxHandle.center = settings.center;
                    s_BoxHandle.size   = settings.size;
                    EditorGUI.BeginChangeCheck();
                    s_BoxHandle.DrawHandle();
                    if (EditorGUI.EndChangeCheck() && ChiselLockGUI.TryRecord(decal, "Resize Decal"))
                    {
                        settings.center = s_BoxHandle.center;
                        settings.size   = s_BoxHandle.size;
                        decal.Settings  = settings;
                    }
                }
            }
            ChiselDecalRotateHandle.Handle(decal, ChiselEditGeneratorTool.IsActive());
            ChiselDecalSlide.Handle(decal);
            if (controlPoints)
                ChiselDecalMoveGizmo.DrawWhileEditing(decal.transform);
        }

        void OnEnable()
        {
            EditorApplication.modifierKeysChanged += RepaintSceneViews;
            keptPreviews = new ChiselKeptPreviews();
        }

        void OnDisable()
        {
            if (checker != null)
                DestroyImmediate(checker);
            EditorApplication.modifierKeysChanged -= RepaintSceneViews;
            keptPreviews?.Dispose();
            ChiselDecalMoveGizmo.RestoreUnityHandle();
            // selecting something else stops picking, so it doesn't go on when the decal is selected again
            if (s_PickingFor != null && !Selection.Contains(s_PickingFor.gameObject))
                StopPickingEdge();
        }

        // shift shows and hides the control points
        static void RepaintSceneViews() => SceneView.RepaintAll();

        // Picking a trim decal's edge in the scene view (Pick Edge in its inspector and in the surface browser)
        static ChiselDecalComponent s_PickingFor;
        static bool s_RemoveIfUnplaced;
        // an edge was clicked with shift held: releasing shift ends picking
        static bool s_PickedWithShift;

        /// <summary>Whether a trim decal's edge is being picked in the scene view</summary>
        internal static bool IsPickingEdgeOf(ChiselDecalComponent decal) => decal != null && s_PickingFor == decal;

        // the edge found under the mouse the last time one was looked for, whether or not a trim can be put on it
        static Vector3 s_HoverFrom, s_HoverTo;
        static bool s_HasHover;

        /// <summary>The edge under the mouse the last look found, in world space, a trim decal or not</summary>
        internal static bool LastHoveredEdge(out Vector3 from, out Vector3 to)
        {
            from = s_HoverFrom;
            to   = s_HoverTo;
            return s_HasHover;
        }

        /// <summary>Whether there is an edge near a point of the scene view a trim decal can be put on</summary>
        internal static bool HasEdgeAt(Vector2 mousePosition) => FindEdge(mousePosition).valid;

        /// <summary>Puts a trim decal on the edge nearest a point of the scene view; false when there is none</summary>
        internal static bool PlaceTrimAt(ChiselDecalComponent decal, Vector2 mousePosition, bool recordUndo = true)
        {
            var candidate = FindEdge(mousePosition);
            if (!candidate.valid)
                return false;
            if (recordUndo && !ChiselLockGUI.TryRecord(new Object[] { decal, decal.transform }, "Place Trim Decal"))
                return false;
            SetEdge(decal, candidate);
            PutInModelOf(decal, candidate.a.brush, recordUndo);
            if (recordUndo)
                EditorUtility.SetDirty(decal);
            return true;
        }

        /// <summary>A trim decal on one edge, at the point of it that was found; on every brush of its part as it was</summary>
        internal static void SetEdge(ChiselDecalComponent decal, in EdgeCandidate candidate)
        {
            var every = decal.OnEveryPart;
            decal.SetTargets(new[] { candidate.a, candidate.b });
            decal.SetTrimEdge(false, candidate.edgeIndex);
            decal.OnEveryPart = every;
            decal.transform.position = candidate.at;
        }

        /// <summary>Whether a decal under this node can stay there when its trim goes onto an edge: the node is a brush
        /// of the edge, or holds brushes (a model, a composite) of the edge's own model</summary>
        internal static bool StaysUnder(ChiselNodeComponent node, in EdgeCandidate candidate)
        {
            if (node == null)
                return false;
            if (node == candidate.a.brush || node == candidate.b.brush)
                return true;
            return node is not ChiselGeneratorComponent && ModelOf(node) == ModelOf(candidate.a.brush);
        }

        static ChiselModelComponent ModelOf(ChiselNodeComponent node) => node.GetComponentInParent<ChiselModelComponent>(true);

        /// <summary>A decal outside any model is put under the brush it lies on, so it draws on that brush's model</summary>
        internal static void PutInModelOf(ChiselDecalComponent decal, ChiselNodeComponent brush, bool recordUndo)
        {
            if (brush == null || decal.GetComponentInParent<ChiselModelComponent>() != null)
                return;
            if (recordUndo)
            {
                if (!ChiselEditability.TrySetParent(decal.transform, brush.transform, "Place Trim Decal"))
                    return;
            } else
                decal.transform.SetParent(brush.transform, true);
            ChiselDecalManager.HierarchyChanged();
        }

        /// <summary>Selects a trim decal and starts picking its edge in the scene view; removeIfCancelled: a decal made
        /// only to be placed, removed again when Escape cancels</summary>
        internal static void StartPickingEdge(ChiselDecalComponent decal, bool removeIfCancelled)
        {
            s_PickingFor       = decal;
            s_RemoveIfUnplaced = removeIfCancelled;
            s_PickedWithShift  = false;
            s_Candidate        = default;
            Selection.activeGameObject = decal.gameObject;
            SceneView.lastActiveSceneView?.Focus();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>Ends picking; what was picked stays</summary>
        internal static void StopPickingEdge()
        {
            s_PickingFor       = null;
            s_RemoveIfUnplaced = false;
            s_PickedWithShift  = false;
            s_Candidate        = default;
            // the inspector's button shows whether an edge is picked
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>An edge clicked while picking: the trim goes onto it, which ends picking; with shift the edge is
        /// added to the ones it lies on, and picking goes on. Without an edge there nothing happens.</summary>
        internal static void ClickEdge(ChiselDecalComponent decal, in EdgeCandidate candidate, bool shift)
        {
            if (!candidate.valid)
                return;
            const string kUndoName = "Pick Trim Edge";
            if (shift && decal.Targets.Count >= 2)
            {
                if (!ChiselLockGUI.TryRecord(decal, kUndoName))
                    return;
                decal.AddTrimEdge(candidate.a, candidate.b, false, candidate.edgeIndex);
            } else
            {
                if (ChiselEditability.IsLocked(decal))
                    return;
                // the parent first: its undo record holds the decal's transform as it is now
                var node = decal.transform.parent != null ? decal.transform.parent.GetComponentInParent<ChiselNodeComponent>(true) : null;
                if (!StaysUnder(node, candidate) && ChiselEditability.TrySetParent(decal.transform, candidate.a.brush.transform, kUndoName))
                    ChiselDecalManager.HierarchyChanged();
                if (!ChiselLockGUI.TryRecord(new Object[] { decal, decal.transform }, kUndoName))
                    return;
                SetEdge(decal, candidate);
            }
            EditorUtility.SetDirty(decal);
            if (shift)
                s_PickedWithShift = true;
            else
                StopPickingEdge();
        }

        /// <summary>The mouse moved while picking: after a shift click, with shift released, picking ends</summary>
        internal static void PickingWithShift(bool shift)
        {
            if (s_PickedWithShift && !shift)
                StopPickingEdge();
        }

        static EdgeCandidate s_Candidate;

        internal struct EdgeCandidate
        {
            public bool valid;
            public ChiselDecalSurfaceTarget a, b;
            public Vector3 from, to;    // the edge, in world space
            public Vector3 at;          // the point on it nearest to where was clicked
            public Plane plane;         // the clicked surface's, in world space
            public int edgeIndex;       // its number along a's outline
        }

        static void PickEdge(ChiselDecalComponent decal)
        {
            var id  = GUIUtility.GetControlID(FocusType.Passive);
            var evt = Event.current;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                    HandleUtility.AddDefaultControl(id);
                    break;
                case EventType.MouseMove:
                    PickingWithShift(evt.shift);
                    if (IsPickingEdgeOf(decal))
                        s_Candidate = FindEdge(evt.mousePosition);
                    HandleUtility.Repaint();
                    break;
                case EventType.MouseDown:
                    if (evt.button != 0 || evt.alt)
                        break;
                    ClickEdge(decal, FindEdge(evt.mousePosition), evt.shift);
                    s_Candidate = default;
                    evt.Use();
                    break;
                case EventType.KeyDown:
                    if (evt.keyCode != KeyCode.Escape)
                        break;
                    // a decal made only to be placed goes again when placing is cancelled
                    if (s_RemoveIfUnplaced && decal.Targets.Count < 2)
                        ChiselEditability.TryDestroy(decal.gameObject);
                    StopPickingEdge();
                    evt.Use();
                    break;
                case EventType.Repaint:
                    if (s_Candidate.valid)
                    {
                        using (new Handles.DrawingScope(ChiselColors.TrimEdge.Value))
                            Handles.DrawAAPolyLine(6.0f, s_Candidate.from, s_Candidate.to);
                    }
                    break;
            }
        }

        static readonly List<ChiselIntersection> s_Intersections = new();

        // The nearest brush surface under a point of the scene view (a decal in front of it is passed by)
        static bool PickSurface(Vector2 position, out ChiselIntersection surface)
        {
            surface = default;
            ChiselSelectionManager.GetOverlappingObjects(position, s_Intersections);
            foreach (var intersection in s_Intersections)
            {
                if (intersection.treeNode != null && intersection.model != null && intersection.brushIntersection.brush.Valid)
                {
                    surface = intersection;
                    return true;
                }
            }
            return false;
        }

        // The edge of the clicked surface nearest to where it was clicked, and the surface that meets it there: the one
        // just across the edge when it lies along it (a floor under a wall), else the same brush's surface on the edge's
        // other side (a box's edge)
        static EdgeCandidate FindEdge(Vector2 mousePosition)
        {
            s_HasHover = false;
            if (!PickSurface(mousePosition, out var hit))
                return default;
            return FindEdge(hit, Camera.current != null ? Camera.current.transform.forward : Vector3.zero,
                            (Vector3 at, out ChiselIntersection surface) => PickSurface(HandleUtility.WorldToGUIPoint(at), out surface));
        }

        /// <summary>The edge nearest to where a ray (in world space) hits a brush's surface, cast against the brushes,
        /// so without waiting for the GPU as picking what is drawn does</summary>
        internal static EdgeCandidate FindEdge(Ray ray)
        {
            s_HasHover = false;
            if (!ChiselDecalSlide.SurfaceAlong(ray, out var hit))
                return default;
            var distance = Vector3.Dot(hit.worldPlaneIntersection - ray.origin, ray.direction);
            return FindEdge(hit, ray.direction,
                            (Vector3 at, out ChiselIntersection surface) => ChiselDecalSlide.SurfaceAlong(new Ray(at - ray.direction * distance, ray.direction), out surface));
        }

        // the surface seen at a point in world space
        delegate bool SurfaceAt(Vector3 at, out ChiselIntersection surface);

        static EdgeCandidate FindEdge(in ChiselIntersection hit, Vector3 viewDirection, SurfaceAt surfaceAt)
        {
            var brush   = hit.brushIntersection.brush;
            var polygon = hit.brushIntersection.surfaceIndex;
            var point   = (Unity.Mathematics.float3)hit.brushIntersection.surfaceIntersection.treePlaneIntersection;
            if (!ChiselTrimDecals.NearestEdge(brush, polygon, point, out var from, out var to, out var otherPolygon, out var edgeIndex))
                return default;
            s_HoverFrom = default; s_HoverTo = default; s_HasHover = false;
            var drawnFound = ChiselTrimDecals.NearestDrawnEdge(hit.model, brush, polygon, point, out var drawnFrom, out var drawnTo);
            // the edge of what is drawn of it: where the surface meets another brush (the bottom of a riser, on the step
            // below) is no edge of its own; there the edge is found from where the surfaces meet
            if (drawnFound && !ChiselTrimDecals.OnLine(drawnFrom, drawnTo, from, to))
            {
                from = drawnFrom;
                to   = drawnTo;
                edgeIndex    = -1;
                otherPolygon = -1;
            }
            var edge    = to - from;
            var nearest = from + edge * Unity.Mathematics.math.saturate(Unity.Mathematics.math.dot(point - from, edge) / Unity.Mathematics.math.max(Unity.Mathematics.math.lengthsq(edge), 1e-12f));
            var modelToWorld = hit.model.transform.localToWorldMatrix;
            var worldNearest = modelToWorld.MultiplyPoint3x4(nearest);

            s_HoverFrom = modelToWorld.MultiplyPoint3x4(from);
            s_HoverTo   = modelToWorld.MultiplyPoint3x4(to);
            s_HasHover  = true;
            var b = default(ChiselDecalSurfaceTarget);
            var across = nearest - point;
            var acrossLength = Unity.Mathematics.math.length(across);
            if (acrossLength > 1e-5f)
            {
                var probe = nearest + across / acrossLength * ((Camera.current != null ? HandleUtility.GetHandleSize(worldNearest) * 0.05f : 0.02f));
                if (surfaceAt(modelToWorld.MultiplyPoint3x4(probe), out var beyond) &&
                    !(beyond.brushIntersection.brush == brush && beyond.brushIntersection.surfaceIndex == polygon) &&
                    beyond.model == hit.model &&
                    ChiselTrimDecals.IsDrawn(hit.model, beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex) &&
                    ChiselTrimDecals.PlaneHolds(beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex, from, to))
                    b = ChiselGeneratorParts.TargetOfPolygon(beyond.treeNode, beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex);
            }
            // the click past the edge can miss (it depends on the zoom and the angle): then another brush's drawn surface
            // that goes on across the edge, and only failing that the clicked brush's own face there, when it is drawn
            if (b.brush == null && acrossLength > 1e-5f && viewDirection != Vector3.zero)
            {
                var modelView   = (Unity.Mathematics.float3)hit.model.transform.InverseTransformDirection(viewDirection);
                var beyondPoint = nearest + across / acrossLength * 0.02f;
                if (ChiselTrimDecals.SurfaceAcross(hit.model, hit.treeNode, from, to, beyondPoint, modelView, out var acrossTarget))
                    b = acrossTarget;
            }
            // a surface across the edge that can't be seen from here (under a tread's nose, above a riser)
            if (b.brush == null && ChiselTrimDecals.DrawnSurfaceOnEdge(hit.model, hit.treeNode, brush, polygon, from, to, out var hidden))
                b = hidden;
            if (b.brush == null && otherPolygon >= 0 && ChiselTrimDecals.IsDrawn(hit.model, brush, otherPolygon))
                b = ChiselGeneratorParts.TargetOfPolygon(hit.treeNode, brush, otherPolygon);
            if (b.brush == null || b.surfaceIndex < 0)
                return default;
            return new EdgeCandidate
            {
                valid = true,
                a     = ChiselGeneratorParts.TargetOfPolygon(hit.treeNode, brush, polygon),
                b     = b,
                from  = modelToWorld.MultiplyPoint3x4(from),
                to    = modelToWorld.MultiplyPoint3x4(to),
                at    = worldNearest,
                plane = hit.worldPlane,
                edgeIndex = edgeIndex
            };
        }
    }
}
