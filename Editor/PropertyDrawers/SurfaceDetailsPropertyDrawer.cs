using System;
using Chisel.Components;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(SurfaceDetails))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class SurfaceDetailsPropertyDrawer : PropertyDrawer
    {
        const float kSpacing = 2;
        public readonly static GUIContent	kUV0Contents            = new("UV");
        public readonly static GUIContent	kSurfaceFlagsContents   = new("Surface Flags");
        public readonly static GUIContent	kSmoothingGroupContents = new("Smoothing Groups", SurfaceDetails.kSmoothingGroupTooltip);
        public readonly static GUIContent	kPaintSpacingContents   = new("Paint Spacing", "How far apart the points this surface is painted at are, in metres: the surface is cut at them. Changing it resamples the paint it has.");

        // Whether the material's shader takes paint (has a paint profile)
        public static bool TakesPaint(Material material)
        {
            return material && ChiselPaintProfiles.Find(material.shader) != null;
        }

        static readonly GUIContent kHalveSpacingContents  = new("/2", "Twice as many points: every point painted now keeps its paint");
        static readonly GUIContent kDoubleSpacingContents = new("x2", "Half as many points: the ones kept keep their paint");
        const float kSpacingButtonWidth = 26;

        // A paint spacing field; 0 (not set) shows the default. Halving or doubling it keeps the points that stay exactly.
        public static void PaintSpacingField(Rect position, SerializedProperty spacingProp, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, spacingProp);
            EditorGUI.showMixedValue = spacingProp.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            var current    = spacingProp.floatValue > 0 ? spacingProp.floatValue : ChiselSurface.kDefaultPaintSpacing;
            var fieldRect  = new Rect(position.x, position.y, position.width - 2 * kSpacingButtonWidth, position.height);
            var halveRect  = new Rect(fieldRect.xMax, position.y, kSpacingButtonWidth, position.height);
            var doubleRect = new Rect(halveRect.xMax, position.y, kSpacingButtonWidth, position.height);
            // shown in the distance unit, with the unit after it
            var shown    = ChiselValueFieldGUI.ToShown(ChiselValueKind.Distance, current);
            var newShown = EditorGUI.FloatField(fieldRect, label, shown);
            var spacing  = newShown != shown ? ChiselValueFieldGUI.FromShown(ChiselValueKind.Distance, newShown) : current;
            var numberRect = fieldRect;
            if (ChiselGUIUtility.LabelHasContent(label))
                numberRect.xMin += EditorGUIUtility.labelWidth;
            ChiselValueFieldGUI.DrawSuffix(numberRect, ChiselValueKind.Distance);
            if (GUI.Button(halveRect, kHalveSpacingContents, EditorStyles.miniButtonLeft))
                spacing = current * 0.5f;
            if (GUI.Button(doubleRect, kDoubleSpacingContents, EditorStyles.miniButtonRight))
                spacing = current * 2;
            if (EditorGUI.EndChangeCheck())
                spacingProp.floatValue = Mathf.Max(0.01f, spacing);
            EditorGUI.showMixedValue = false;
            EditorGUI.EndProperty();
        }

        // Resamples the paint of the generators these details are on, after their paint spacing changed
        public static void Respace(System.Collections.Generic.List<SurfaceReference> surfaces, string undoName)
        {
            foreach (var surface in surfaces)
            {
                if (surface.node is not ChiselGeneratorComponent generator || generator.SurfacePaint.Count == 0)
                    continue;
                if (!ChiselEditability.TryRecord(generator, undoName))
                    continue;
                if (ChiselPaintBrush.Respace(generator))
                    EditorUtility.SetDirty(generator);
            }
        }

        // The material beside these details (the first selected surface's)
        static Material MaterialOf(SerializedProperty property)
        {
            var path = property.propertyPath;
            var dot = path.LastIndexOf('.');
            var parent = dot < 0 ? string.Empty : path.Substring(0, dot + 1);
            var materialProp = property.serializedObject.FindProperty(parent + ChiselSurface.kChiselMaterialName + "." + ChiselMaterial.kMaterialFieldName);
            return materialProp != null ? materialProp.objectReferenceValue as Material : null;
        }

        // The hotspot layout of the material beside these details (the first selected surface's), null for none
        static ChiselHotspotLayout LayoutOf(SerializedProperty property)
        {
            var path = property.propertyPath;
            var dot = path.LastIndexOf('.');
            var parent = dot < 0 ? string.Empty : path.Substring(0, dot + 1);
            var materialProp = property.serializedObject.FindProperty(parent + ChiselSurface.kChiselMaterialName + "." + ChiselMaterial.kMaterialFieldName);
            return materialProp != null ? HotspotTransformGUI.LayoutOf(materialProp.objectReferenceValue as Material) : null;
        }

        // The paint spacing beside these details (on their surface)
        static SerializedProperty PaintSpacingOf(SerializedProperty property)
        {
            var path = property.propertyPath;
            var dot = path.LastIndexOf('.');
            var parent = dot < 0 ? string.Empty : path.Substring(0, dot + 1);
            return property.serializedObject.FindProperty(parent + ChiselSurface.kPaintSpacingName);
        }

        static readonly System.Text.RegularExpressions.Regex kDescriptionIndex = new(@"data\[(\d+)\]\.[^.\[]+$");
        static readonly System.Collections.Generic.List<SurfaceReference> s_Surfaces = new();

        // The surfaces connected to the edited one take its hotspot settings (ChiselHotspotGroupEdit)
        static void SpreadToConnected(SerializedProperty property)
        {
            ChiselHotspotGroupEdit.Spread(SurfacesOf(property), "Modified surface");
        }

        // The surfaces this property (a surface's details or material) is of, in every selected generator
        internal static System.Collections.Generic.List<SurfaceReference> SurfacesOf(SerializedProperty property)
        {
            var edited = new System.Collections.Generic.List<SurfaceReference>();
            var match = kDescriptionIndex.Match(property.propertyPath);
            if (!match.Success)
                return edited;
            var descriptionIndex = int.Parse(match.Groups[1].Value);
            foreach (var target in property.serializedObject.targetObjects)
            {
                s_Surfaces.Clear();
                if (target is Chisel.Components.ChiselGeneratorComponent generator &&
                    ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, s_Surfaces))
                {
                    foreach (var surface in s_Surfaces)
                    {
                        if (surface.descriptionIndex == descriptionIndex)
                            edited.Add(surface);
                    }
                }
            }
            return edited;
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (ChiselNodeEditorBase.InSceneSettingsContext)
                return 0;

            var smoothingGroupProp   = property.FindPropertyRelative(nameof(SurfaceDetails.smoothingGroup));
            return  (LayoutOf(property) != null ? HotspotTransformGUI.TileHeight + kSpacing + HotspotTransformGUI.Height : UVMatrixPropertyDrawer.DefaultHeight) +
                    kSpacing + 
                    SurfaceFlagsPropertyDrawer.DefaultHeight +
                    kSpacing + 
                    SmoothingGroupPropertyDrawer.GetDefaultHeight(smoothingGroupProp.propertyPath, true) +
                    (TakesPaint(MaterialOf(property)) && PaintSpacingOf(property) != null ? kSpacing + EditorGUIUtility.singleLineHeight : 0);
        }

        // The object read again, keeping what the inspector changed before it drew the surfaces (the contents, say) and
        // hasn't applied yet
        internal static void Refresh(SerializedObject serializedObject)
        {
            if (serializedObject.hasModifiedProperties)
                ChiselEditability.TryApply(serializedObject);
            serializedObject.Update();
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (ChiselNodeEditorBase.InSceneSettingsContext)
            {
                EditorGUI.BeginProperty(position, label, property);
                EditorGUI.EndProperty();
                return;
            }
            var hasLabel = ChiselGUIUtility.LabelHasContent(label);

            var uv0Prop            = property.FindPropertyRelative(nameof(SurfaceDetails.UV0));
            var detailFlagsProp    = property.FindPropertyRelative(nameof(SurfaceDetails.detailFlags));
            var smoothingGroupProp = property.FindPropertyRelative(nameof(SurfaceDetails.smoothingGroup));

            EditorGUI.BeginProperty(position, label, property);
            bool prevShowMixedValue = EditorGUI.showMixedValue;
            try
            {
                Refresh(property.serializedObject);
                var surfaces = SurfacesOf(property);
                var wasWorld = ChiselTextureLockEdit.WorldSpaceOf(surfaces);
                EditorGUI.BeginChangeCheck();
                {
                    var layout      = LayoutOf(property);
                    var hotspotProp = property.FindPropertyRelative(nameof(SurfaceDetails.hotspot));
                    if (layout != null)
                    {
                        position.height = HotspotTransformGUI.TileHeight;
                        HotspotTransformGUI.TileGUI(position, hotspotProp, hasLabel, ChiselHotspotGroupEdit.MostVariations(surfaces), () => surfaces,
                                                    surfaces.Count > 0 ? surfaces[0].descriptionIndex : 0);
                        position.y += position.height + kSpacing;
                    }

                    position.height = SurfaceFlagsPropertyDrawer.DefaultHeight;
                    EditorGUI.PropertyField(position, detailFlagsProp, !hasLabel ? GUIContent.none : kSurfaceFlagsContents, false);
                    position.y += position.height + kSpacing;

                    if (layout != null)
                    {
                        position.height = HotspotTransformGUI.Height;
                        HotspotTransformGUI.OnGUI(position, hotspotProp, hasLabel);
                    } else
                    {
                        position.height = UVMatrixPropertyDrawer.DefaultHeight;
                        UVMatrixPropertyDrawer.OnGUI(position, uv0Prop, !hasLabel ? GUIContent.none : kUV0Contents,
                                                     surfaces.Count > 0 && ChiselTextureLock.IsDrawnTurned(surfaces[0]));
                    }
                    position.y += position.height + kSpacing;

                    position.height = SmoothingGroupPropertyDrawer.GetDefaultHeight(smoothingGroupProp.propertyPath, true);
                    EditorGUI.PropertyField(position, smoothingGroupProp, !hasLabel ? GUIContent.none : kSmoothingGroupContents, false);

                    var paintSpacingProp = PaintSpacingOf(property);
                    if (paintSpacingProp != null && TakesPaint(MaterialOf(property)))
                    {
                        position.y += position.height + kSpacing;
                        position.height = EditorGUIUtility.singleLineHeight;
                        PaintSpacingField(position, paintSpacingProp, !hasLabel ? GUIContent.none : kPaintSpacingContents);
                    }
                }
                if (EditorGUI.EndChangeCheck())
                {
                    ChiselEditability.TryApply(property.serializedObject);
                    // Lock texture to object toggled: the texture stays where it is
                    if (ChiselTextureLockEdit.KeepLook(surfaces, wasWorld, "Modified surface"))
                        property.serializedObject.Update();
                    SpreadToConnected(property);
                    Respace(surfaces, "Modified surface");
                }
            }
            catch (ExitGUIException) { }
            catch (Exception ex) { Debug.LogException(ex); }
            
            EditorGUI.showMixedValue = prevShowMixedValue;
            EditorGUI.EndProperty();
        }
    }
}
