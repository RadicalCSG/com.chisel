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
        const string kCreateMenuPath = "GameObject/Chisel/Create Decal";

        static readonly BoxBoundsHandle s_BoxHandle = new BoxBoundsHandle();

        static readonly GUIContent kMaterialContent      = new GUIContent("Material", "What the decal draws with. A decal without a material draws nothing.");
        static readonly GUIContent kCenterContent        = new GUIContent("Center", "The center of the box, in the decal's own space.");
        static readonly GUIContent kRotateContent        = new GUIContent("Rotate", "Turns the image a quarter turn. A box decal's width and height swap with it, so the image keeps its shape; on a trim decal what ran along the edge runs across it.");
        static readonly GUIContent kRotateLeftContent    = new GUIContent("90\u00B0 Left", "A quarter turn counter-clockwise, as seen looking at the surface.");
        static readonly GUIContent kRotateRightContent   = new GUIContent("90\u00B0 Right", "A quarter turn clockwise, as seen looking at the surface.");
        static readonly GUIContent kSizeContent           = new GUIContent("Size", "X and Y are the image's width and height (for a perspective decal: at the center of the box), Z is how deep the decal reaches.");
        static readonly GUIContent kOmniSizeContent       = new GUIContent("Size", "X and Y are the image's width and height on each surface; Z is the diameter of the sphere it reaches in, or its cube's edge.");
        static readonly GUIContent kReachContent          = new GUIContent("Reach", "Sphere: every surface no further from the center than half of Size Z takes the decal. Cube: every surface passing through the cube of Size Z, turned with the decal.");
        static readonly GUIContent kSkewContent           = new GUIContent("Skew", "Shears the decal so its image is a parallelogram, in degrees: X leans the image's sides, Y its top and bottom. For slanted geometry such as stair stringers and ramps.");
        static readonly GUIContent kProjectionContent    = new GUIContent("Projection", "Orthographic keeps the image's size at every depth; perspective projects it from a point behind the box, like a projector. Omni goes out from the center in every direction: every surface it reaches takes the whole image, laid flat on it and turned with its texture, like Source's infodecal.");
        static readonly GUIContent kFieldOfViewContent   = new GUIContent("Field Of View", "The perspective projection's vertical angle, in degrees.");
        static readonly GUIContent kFadeDistanceContent  = new GUIContent("Fade Distance", "X: how far from the camera the decal starts to fade, Y: where it is gone (at a 60 degree field of view). A Y of 0 never fades. The decal becomes a renderer of its own, cross-faded by a LODGroup; its material's shader has to support LOD cross-fading, as URP's Lit does.");
        static readonly GUIContent kTransparentContent   = new GUIContent("Transparent", "A transparent decal is drawn over the surfaces it covers. An opaque decal replaces them in the rendered mesh; the collider keeps them.");
        static readonly GUIContent kMaxAngleContent      = new GUIContent("Max Angle", "Surfaces turned further than this from the direction the image comes from don't take the decal. 180 takes every surface that doesn't face away from the box's center.");
        static readonly GUIContent kUVScaleContent       = new GUIContent("UV Scale", "The texture coordinates are UV Offset + UV Scale * p, where p runs from (0,0) at the image's lower left to (1,1) at its upper right.");
        static readonly GUIContent kUVOffsetContent      = new GUIContent("UV Offset");
        static readonly GUIContent kBoxShapeContent      = new GUIContent("Box", "The image is projected through the box.");
        static readonly GUIContent kTrimShapeContent     = new GUIContent("Trim", "The image lies on the edge between two surfaces, its lower half on the first, its upper half on the second.");
        static readonly GUIContent kPolygonShapeContent  = new GUIContent("Polygon", "The image fills an outline drawn on a surface (the Surface Shape tool), and replaces or covers only that surface.");
        internal static readonly GUIContent[] kShapeOptions       = { kBoxShapeContent, kTrimShapeContent, kPolygonShapeContent };
        internal static readonly GUIContent[] kProjectionOptions  = { new GUIContent("Orthographic"), new GUIContent("Perspective"), new GUIContent("Omni") };
        static readonly GUIContent kTargetBrushContent   = new GUIContent("Brush", "The brush whose surface the shape is drawn on.");
        static readonly GUIContent kTargetSurfaceContent = new GUIContent("Surface", "The brush's surface the shape is on, as its surface array numbers them.");
        static readonly GUIContent kDepthContent         = new GUIContent("Depth", "How far the shape reaches either side of its surface, together.");
        static readonly GUIContent kSurfaceUVsContent    = new GUIContent("Surface UVs", "The texture coordinates of the surface it is on instead of the image's, so its material lines up with the surface's texturing.");
        static readonly GUIContent kHotspotBorderContent = new GUIContent("Hotspot Border", "On a hotspot mapped surface: its border runs round the decal too, as round a hole in it. Off, the mapping goes on under the decal as if it weren't there.");
        static readonly GUIContent kExtrudeHeightContent = new GUIContent("Extrude Height", "How far Extrude Out and Push In take the shape out of or into its surface.");
        static readonly GUIContent kExtrudeOutContent    = new GUIContent("Extrude Out", "The shape becomes a brush on its surface, Extrude Height tall, that adds to its brush.");
        static readonly GUIContent kPushInContent        = new GUIContent("Push In", "The shape becomes a brush, Extrude Height deep, that cuts into its brush.");
        const string kNoTargetMessage = "The shape isn't on a surface: set the brush it is drawn on.";
        static readonly GUIContent[] kTrimFillOptions    =
        {
            new GUIContent("Stretch", "One image over the whole edge."),
            new GUIContent("Repeat",  "The image repeated at its length, the last one cut short."),
            new GUIContent("Fit",     "The whole number of images nearest to what fits, stretched to fill the edge."),
            new GUIContent("Single",  "One image at its length, round the decal's position (move the decal along the edge to place it).")
        };
        static readonly GUIContent kShapeContent           = new GUIContent("Shape", "Box: the image is projected through the box. Trim: the image lies on the edge between two surfaces, its lower half on the first, its upper half on the second.");
        static readonly GUIContent kImageContent         = new GUIContent("Image", "The whole texture, or a tile of the material's hotspot layout (an image in a trim sheet). A tile can't repeat by wrapping, so it is a piece of its own for every image it repeats.");
        static readonly GUIContent kWholeTextureContent  = new GUIContent("Whole Texture", "The image is the whole texture");
        static readonly GUIContent kRepeatContent        = new GUIContent("Repeat", "How many times the image repeats across the box, in x and y. A perspective decal shows a trim sheet's image once.");
        static readonly GUIContent kTrimMirrorContent     = new GUIContent("Mirror", "The image's lower half on both surfaces, mirrored across the edge, so the trim is the same on either side of it.");
        static readonly GUIContent kTrimFillContent       = new GUIContent("Fill", "Stretch: one image over the whole edge. Repeat: the image repeated at its length, the last one cut short. Fit: the whole number of images nearest to what fits, stretched to fill the edge. Single: one image at its length, round the decal's position (move the decal along the edge to place it).");
        static readonly GUIContent kTrimLengthContent    = new GUIContent("Edge Length", "The image's length along the edge.");
        static readonly GUIContent kTrimHeightContent    = new GUIContent("Size", "The image's size across the edge, over both surfaces: each half reaches half of it into its surface.");
        const string kTrimNeedsTwoMessage = "A trim decal lies on the edge between two surfaces: place it on one from the surface browser.";
        const string kNoMaterialMessage = "A decal without a material draws nothing.";

        [MenuItem(kCreateMenuPath, false, -2)]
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

        // Chisel's material field, listing only decal materials
        static void MaterialField(SerializedProperty material)
        {
            var rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            var label = EditorGUI.BeginProperty(rect, kMaterialContent, material);
            var field = EditorGUI.PrefixLabel(rect, label);
            var prevIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            ChiselMaterialField.Draw(field, material, decals: true);
            EditorGUI.indentLevel = prevIndent;
            EditorGUI.EndProperty();
        }

        protected override void OnChiselInspectorGUI()
        {
            serializedObject.Update();

            var settings = serializedObject.FindProperty(ChiselDecalComponent.kSettingsName);
            var material = serializedObject.FindProperty(ChiselDecalComponent.kMaterialName);
            var transparent = settings.FindPropertyRelative(nameof(ChiselDecalSettings.transparent));
            var shapeValue = serializedObject.FindProperty(ChiselDecalComponent.kShapeName);
            var isTrim = !shapeValue.hasMultipleDifferentValues && shapeValue.enumValueIndex == (int)ChiselDecalShape.Trim;
            MaterialField(material);
            MaterialToggles(transparent, isTrim ? serializedObject.FindProperty(ChiselDecalComponent.kTrimMirrorName) : null);
            // opaque decals replace the surface below, so only transparent ones fade
            if (transparent.boolValue || transparent.hasMultipleDifferentValues)
                EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.fadeDistance)), kFadeDistanceContent);
            // an opaque decal cuts its surface: a hotspot mapped one could draw its border round it
            if (!transparent.boolValue || transparent.hasMultipleDifferentValues)
                EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.hotspotBorder)), kHotspotBorderContent);
            if (material.objectReferenceValue == null && !material.hasMultipleDifferentValues)
                EditorGUILayout.HelpBox(kNoMaterialMessage, MessageType.Info);

            var shape    = serializedObject.FindProperty(ChiselDecalComponent.kShapeName);
            EnumToggles(shape, kShapeContent, kShapeOptions, 3);
            var trim    = !shape.hasMultipleDifferentValues && shape.enumValueIndex == (int)ChiselDecalShape.Trim;
            var polygon = !shape.hasMultipleDifferentValues && shape.enumValueIndex == (int)ChiselDecalShape.Polygon;
            if (!polygon)
                PartField();
            if (polygon)
                PolygonFields(settings);
            else if (trim)
            {
                EnumToggles(serializedObject.FindProperty(ChiselDecalComponent.kTrimFillName), kTrimFillContent, kTrimFillOptions, 2);
                var size = settings.FindPropertyRelative(nameof(ChiselDecalSettings.size));
                EditorGUILayout.PropertyField(size.FindPropertyRelative("x"), kTrimLengthContent);
                EditorGUILayout.PropertyField(size.FindPropertyRelative("y"), kTrimHeightContent);
            } else
            {
                var projection = settings.FindPropertyRelative(nameof(ChiselDecalSettings.projection));
                ProjectionField(projection);
                var omni = !projection.hasMultipleDifferentValues && projection.enumValueIndex == (int)ChiselDecalProjection.Omni;
                if (projection.hasMultipleDifferentValues || projection.enumValueIndex == (int)ChiselDecalProjection.Perspective)
                {
                    EditorGUILayout.Slider(settings.FindPropertyRelative(nameof(ChiselDecalSettings.fieldOfView)),
                                           ChiselDecalSettings.kMinFieldOfView, ChiselDecalSettings.kMaxFieldOfView, kFieldOfViewContent);
                }
                if (omni)
                    EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.reach)), kReachContent);
                else
                    EditorGUILayout.Slider(settings.FindPropertyRelative(nameof(ChiselDecalSettings.maxAngle)), 0, 180, kMaxAngleContent);

                EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.center)), kCenterContent);
                EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.size)), omni ? kOmniSizeContent : kSizeContent);
                if (!omni)
                {
                    EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.skew)), kSkewContent);
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(ChiselDecalComponent.kRepeatName), kRepeatContent);
                }
            }
            ImageField(material, serializedObject.FindProperty(ChiselDecalComponent.kImageTileName));


            RotateButtons(settings, trim);
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvScale)), kUVScaleContent);
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.uvOffset)), kUVOffsetContent);

            if (trim && !serializedObject.isEditingMultipleObjects && ((ChiselDecalComponent)target).Targets.Count < 2)
                EditorGUILayout.HelpBox(kTrimNeedsTwoMessage, MessageType.Info);

            ChiselEditability.TryApply(serializedObject);
        }

        // A box decal's projections; a polygon decal's own is set from its shape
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

        // A polygon decal: the surface it is drawn on, how deep it reaches, and its texturing
        void PolygonFields(SerializedProperty settings)
        {
            var targetList = serializedObject.FindProperty(ChiselDecalComponent.kTargetsName);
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
            EditorGUILayout.PropertyField(depth, kDepthContent);
            EditorGUILayout.Slider(settings.FindPropertyRelative(nameof(ChiselDecalSettings.maxAngle)), 0, 180, kMaxAngleContent);
            EditorGUILayout.PropertyField(settings.FindPropertyRelative(nameof(ChiselDecalSettings.surfaceUVs)), kSurfaceUVsContent);

            if (serializedObject.isEditingMultipleObjects)
                return;
            s_ExtrudeHeight = Mathf.Max(0.001f, EditorGUILayout.FloatField(kExtrudeHeightContent, s_ExtrudeHeight));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(GUIContent.none);
                var height = 0f;
                if (GUILayout.Button(kExtrudeOutContent, EditorStyles.miniButtonLeft))
                    height = s_ExtrudeHeight;
                if (GUILayout.Button(kPushInContent, EditorStyles.miniButtonRight))
                    height = -s_ExtrudeHeight;
                // the decal is gone: nothing more of this inspector
                if (height != 0 && ExtrudeIntoBrush((ChiselDecalComponent)target, height) != null)
                    GUIUtility.ExitGUI();
            }
        }

        static float s_ExtrudeHeight = 0.25f;

        // The shape becomes a brush that adds to or cuts into its surface, in place of the decal: one undo
        // Null, with nothing made, when the decal is locked: it would have to go
        internal static ChiselExtrudedShapeComponent ExtrudeIntoBrush(ChiselDecalComponent decal, float height)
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
            Undo.SetCurrentGroupName(height > 0 ? "Extrude Surface Shape" : "Push In Surface Shape");
            Selection.activeGameObject = extruded.gameObject;
            return extruded;
        }

        // The image: the whole texture, or a tile picked from the material's hotspot layout (only with a layout)
        void ImageField(SerializedProperty material, SerializedProperty tile)
        {
            var layout = material.hasMultipleDifferentValues ? null : HotspotTransformGUI.LayoutOf(material.objectReferenceValue as Material);
            if (layout == null)
                return;
            var rect = EditorGUILayout.GetControlRect();
            using (new EditorGUI.PropertyScope(rect, kImageContent, tile))
            {
                var field = EditorGUI.PrefixLabel(rect, kImageContent);
                var name  = tile.hasMultipleDifferentValues ? HotspotTileChoice.kDash : tile.intValue == 0 ? kWholeTextureContent.text : HotspotTileChoice.NameOf(layout, tile.intValue);
                if (string.IsNullOrEmpty(name))
                    name = "Missing Tile " + tile.intValue;
                if (!GUI.Button(field, name, EditorStyles.popup))
                    return;
                var decals = System.Array.ConvertAll(targets, target => target as ChiselDecalComponent);
                PopupWindow.Show(field, new DecalImagePicker(decals, (Material)material.objectReferenceValue, layout));
            }
        }

        // A quarter turn of the image; a box decal's width and height (and repeats) swap, so the image keeps its shape
        void RotateButtons(SerializedProperty settings, bool trim)
        {
            var rect = EditorGUILayout.GetControlRect();
            rect = EditorGUI.PrefixLabel(rect, kRotateContent);
            var left  = new Rect(rect.x, rect.y, rect.width * 0.5f, rect.height);
            var right = new Rect(left.xMax, rect.y, rect.width - left.width, rect.height);
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            var turn = 0;
            if (GUI.Button(left, kRotateLeftContent, EditorStyles.miniButtonLeft))   turn = 1;
            if (GUI.Button(right, kRotateRightContent, EditorStyles.miniButtonRight)) turn = 3;
            EditorGUI.indentLevel = indent;
            if (turn == 0)
                return;
            ChiselEditability.TryApply(serializedObject);
            foreach (var decalObject in serializedObject.targetObjects)
            {
                using var decal = new SerializedObject(decalObject);
                var decalSettings = decal.FindProperty(ChiselDecalComponent.kSettingsName);
                var turns = decalSettings.FindPropertyRelative(nameof(ChiselDecalSettings.imageTurns));
                turns.intValue = (turns.intValue + turn) & 3;
                if (!trim)
                {
                    var size = decalSettings.FindPropertyRelative(nameof(ChiselDecalSettings.size));
                    var sizeX = size.FindPropertyRelative("x");
                    var sizeY = size.FindPropertyRelative("y");
                    (sizeX.floatValue, sizeY.floatValue) = (sizeY.floatValue, sizeX.floatValue);
                    var repeat = decal.FindProperty(ChiselDecalComponent.kRepeatName);
                    repeat.vector2Value = new Vector2(repeat.vector2Value.y, repeat.vector2Value.x);
                }
                ChiselEditability.TryApply(decal);
            }
            serializedObject.Update();
        }

        // Under the material, on one line: Transparent, and for a trim decal Mirror
        static void MaterialToggles(SerializedProperty transparent, SerializedProperty mirror)
        {
            var rect = EditorGUILayout.GetControlRect();
            rect.xMin += EditorGUIUtility.labelWidth;
            var half = rect.width * 0.5f;
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            ToggleLeft(new Rect(rect.x, rect.y, half, rect.height), transparent, kTransparentContent);
            if (mirror != null)
                ToggleLeft(new Rect(rect.x + half, rect.y, rect.width - half, rect.height), mirror, kTrimMirrorContent);
            EditorGUI.indentLevel = indent;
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

        // Unity's move handle, hidden while a polygon decal shows its own
        static bool s_HidTools;

        static void HideTools()
        {
            if (Tools.hidden)
                return;
            Tools.hidden = true;
            s_HidTools = true;
        }

        static void RestoreTools()
        {
            if (!s_HidTools)
                return;
            Tools.hidden = false;
            s_HidTools = false;
        }

        void OnDisable() => RestoreTools();

        static readonly int kExtrudeHandleHash = "ChiselDecalExtrude".GetHashCode();
        // how far the extrude arrow is dragged out of the surface (into it: below zero)
        static float s_DragHeight;

        // Arrows along the surface, in the surface's space whatever the handle rotation, and a square to slide it in the
        // surface's plane; the arrow out of the surface extrudes the shape when let go, out of it or into it
        static void SurfaceHandles(ChiselDecalComponent decal)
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
            if (EditorGUI.EndChangeCheck() && ChiselLockGUI.TryRecord(transform, "Move Surface Shape"))
            {
                transform.position = position + (alongRight - position) + (alongUp - position) + (inPlane - position);
            }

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
        static void CornerHandles(ChiselDecalComponent decal)
        {
            ChiselSurfaceShapes.Resolve(decal, out var frame, s_Corners);
            var count = s_Corners.Count;
            if (count < 3)
                return;
            var normal  = -(Vector3)frame.GetColumn(2).normalized;
            var right   = ((Vector3)frame.GetColumn(0)).normalized;
            var up      = ((Vector3)frame.GetColumn(1)).normalized;
            var targets = decal.Targets;
            var onSurface = targets.Count > 0 && targets[0].brush != null &&
                            ChiselSurfaceShapes.SurfaceOutline(targets[0].brush, targets[0].surfaceIndex, s_Outline, out _);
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
                    SetCorners(decal, frame, "Remove Surface Shape Corner");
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
                    SetCorners(decal, frame, "Move Surface Shape Corner");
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
                    SetCorners(decal, frame, "Add Surface Shape Corner");
                    GUIUtility.ExitGUI();
                }
            }
        }

        // The corners, in the frame their surface has them in, as the decal's own: anchored again where they lie on edges
        static void SetCorners(ChiselDecalComponent decal, Matrix4x4 frame, string undoName)
        {
            var toDecal = decal.transform.worldToLocalMatrix * frame;
            var corners = new List<Vector2>(s_Corners.Count);
            foreach (var corner in s_Corners)
                corners.Add(toDecal.MultiplyPoint3x4(corner));
            if (ChiselLockGUI.TryRecord(decal, undoName))
                decal.SetPolygon(corners);
        }

        // The outline of the brush being dragged, over it
        static void DrawExtrusion(ChiselDecalComponent decal, Vector3 offset)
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
        static void DragExtrusion(ChiselDecalComponent decal, float height)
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
            if (!ChiselLockGUI.TryRecord(s_Dragged, "Extrude Surface Shape"))
                return;
            // never flat: it is taken away when let go on the surface
            ChiselDecalComponent.SetExtrusionHeight(s_Dragged, Mathf.Abs(height) > 1e-3f ? height : (height < 0 ? -1e-3f : 1e-3f));
        }

        // Let go: the brush in the shape's place, one undo; let go on the surface: no brush
        static bool FinishExtrusion(ChiselDecalComponent decal)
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
            Undo.SetCurrentGroupName(height > 0 ? "Extrude Surface Shape" : "Push In Surface Shape");
            Selection.activeGameObject = extruded.gameObject;
            return true;
        }

        void OnSceneGUI()
        {
            var decal = target as ChiselDecalComponent;
            if (decal == null)
                return;

            // a locked decal shows where it lies, without a handle that could change it
            if (ChiselEditability.IsLocked(decal))
            {
                RestoreTools();
                if (decal.Shape == ChiselDecalShape.Trim)
                    DrawTrimOutline(decal);
                if (Event.current.type == EventType.Repaint)
                    ChiselLockGUI.SceneLabel(decal.transform.position);
                return;
            }

            // a polygon decal lies on its surface: it moves in the surface's plane, and out of it is extruding
            if (decal.Shape == ChiselDecalShape.Polygon)
            {
                if (Tools.current == Tool.Move)
                {
                    HideTools();
                    SurfaceHandles(decal);
                } else
                    RestoreTools();
                return;
            }
            RestoreTools();

            // a trim decal follows its edge, not its transform: its outline shows where it lies
            if (decal.Shape == ChiselDecalShape.Trim)
            {
                if (s_PickingFor == decal)
                    PickEdge(decal);
                DrawTrimOutline(decal);
                return;
            }
            var settings = decal.Settings;
            // the box handle in the decal's unsheared space, so a skewed decal's handle is its parallelogram
            var skew = settings.projection == ChiselDecalProjection.Omni ? Unity.Mathematics.float2.zero : settings.skew;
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

        // Picking a trim decal's edge in the scene view (the surface browser's Pick Edge)
        static ChiselDecalComponent s_PickingFor;
        static bool s_RemoveIfUnplaced;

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
            decal.SetTargets(new[] { candidate.a, candidate.b });
            decal.SetTrimEdge(false, candidate.edgeIndex);
            decal.transform.position = candidate.at;
            PutInModelOf(decal, candidate.a.brush, recordUndo);
            if (recordUndo)
                EditorUtility.SetDirty(decal);
            return true;
        }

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
            Selection.activeGameObject = decal.gameObject;
            SceneView.lastActiveSceneView?.Focus();
        }
        static EdgeCandidate s_Candidate;

        struct EdgeCandidate
        {
            public bool valid;
            public ChiselDecalSurfaceTarget a, b;
            public Vector3 from, to;    // the edge, in world space
            public Vector3 at;          // the point on it nearest to where was clicked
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
                    s_Candidate = FindEdge(evt.mousePosition);
                    HandleUtility.Repaint();
                    break;
                case EventType.MouseDown:
                    if (evt.button != 0 || evt.alt)
                        break;
                    s_Candidate = FindEdge(evt.mousePosition);
                    // shift adds the edge to the chain, and goes on picking
                    var addToChain = evt.shift && decal.Targets.Count >= 2;
                    if (s_Candidate.valid && ChiselLockGUI.TryRecord(new Object[] { decal, decal.transform }, "Pick Trim Edge"))
                    {
                        if (addToChain)
                            decal.AddTrimEdge(s_Candidate.a, s_Candidate.b, false, s_Candidate.edgeIndex);
                        else
                        {
                            decal.SetTargets(new[] { s_Candidate.a, s_Candidate.b });
                            decal.SetTrimEdge(false, s_Candidate.edgeIndex);
                            decal.transform.position = s_Candidate.at;
                            PutInModelOf(decal, s_Candidate.a.brush, recordUndo: true);
                        }
                        EditorUtility.SetDirty(decal);
                    }
                    if (!addToChain)
                    {
                        s_PickingFor = null;
                        s_RemoveIfUnplaced = false;
                    }
                    s_Candidate  = default;
                    evt.Use();
                    break;
                case EventType.KeyDown:
                    if (evt.keyCode != KeyCode.Escape)
                        break;
                    // a decal made only to be placed goes again when placing is cancelled
                    if (s_RemoveIfUnplaced && decal.Targets.Count < 2)
                        ChiselEditability.TryDestroy(decal.gameObject);
                    s_RemoveIfUnplaced = false;
                    s_PickingFor = null;
                    s_Candidate  = default;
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
                var probe = nearest + across / acrossLength * (HandleUtility.GetHandleSize(worldNearest) * 0.05f);
                if (PickSurface(HandleUtility.WorldToGUIPoint(modelToWorld.MultiplyPoint3x4(probe)), out var beyond) &&
                    !(beyond.brushIntersection.brush == brush && beyond.brushIntersection.surfaceIndex == polygon) &&
                    beyond.model == hit.model &&
                    ChiselTrimDecals.IsDrawn(hit.model, beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex) &&
                    ChiselTrimDecals.PlaneHolds(beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex, from, to))
                    b = ChiselGeneratorParts.TargetOfPolygon(beyond.treeNode, beyond.brushIntersection.brush, beyond.brushIntersection.surfaceIndex);
            }
            // the click past the edge can miss (it depends on the zoom and the angle): then another brush's drawn surface
            // that goes on across the edge, and only failing that the clicked brush's own face there, when it is drawn
            if (b.brush == null && acrossLength > 1e-5f && Camera.current != null)
            {
                var viewDirection = (Unity.Mathematics.float3)hit.model.transform.InverseTransformDirection(Camera.current.transform.forward);
                var beyondPoint = nearest + across / acrossLength * 0.02f;
                if (ChiselTrimDecals.SurfaceAcross(hit.model, hit.treeNode, from, to, beyondPoint, viewDirection, out var acrossTarget))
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
                edgeIndex = edgeIndex
            };
        }

        static readonly List<ChiselTrimDecals.Half> s_OutlineHalves = new();

        static void DrawTrimOutline(ChiselDecalComponent decal)
        {
            if (!ChiselTrimDecals.TryDescribe(decal, 0, 0, SurfaceDestinationFlags.None, out var model, s_OutlineHalves, out var edgeFrom, out var edgeTo) || model == null)
                return;
            var modelToWorld = model.transform.localToWorldMatrix;
            foreach (var half in s_OutlineHalves)
            {
                var settings = half.decal.settings;
                using (new Handles.DrawingScope(ChiselColors.DecalHandles.Value, modelToWorld * (Matrix4x4)half.decal.decalToTree))
                    Handles.DrawWireCube(settings.center, settings.size);
            }
            using (new Handles.DrawingScope(ChiselColors.DecalHandles.Value, modelToWorld))
                Handles.DrawAAPolyLine(4.0f, edgeFrom, edgeTo);
        }
    }
}
