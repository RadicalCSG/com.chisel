using System;
using Chisel.Components;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
#if true
	[CustomPropertyDrawer(typeof(ChiselMaterial))]
	public sealed class ChiselMaterialPropertyDrawer : PropertyDrawer
	{
		readonly static int kBrushMaterialEditorHashCode = (nameof(ChiselMaterialPropertyDrawer) + "Material").GetHashCode();
		
		readonly static GUIContent kRenderMaterialContents = new("Material");

#if !UNITY_2023_1_OR_NEWER
        public override bool CanCacheInspectorGUI(SerializedProperty property) { return true; }
#endif

		// How high the material block is with a field this wide: its flags go one to a row when they don't fit two
		internal static float HeightFor(float fieldWidth)
		{
			return ChiselUVToolCommon.MaterialPropHeight(fieldWidth);
		}

		// the field's width is only known when it's drawn, so the last one is used; before that, the view's less the label
		// and margins
		float lastFieldWidth;
		float FieldWidth => lastFieldWidth > 0 ? lastFieldWidth : EditorGUIUtility.currentViewWidth - EditorGUIUtility.labelWidth - 24;

		// The first surface with this material, when the material has a hotspot layout: its tile is shown
		static SurfaceReference FirstHotspotSurface(SerializedProperty chiselMaterialProp)
		{
			var materialProp = chiselMaterialProp.FindPropertyRelative(ChiselMaterial.kMaterialFieldName);
			if (materialProp == null || HotspotTransformGUI.LayoutOf(materialProp.objectReferenceValue as Material) == null)
				return null;
			var surfaces = SurfaceDetailsPropertyDrawer.SurfacesOf(chiselMaterialProp);
			return surfaces.Count > 0 ? surfaces[0] : null;
		}

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			return HeightFor(FieldWidth);
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			if (ChiselNodeEditorBase.InSceneSettingsContext)
			{
				EditorGUI.BeginProperty(position, label, property);
				EditorGUI.EndProperty();
				return;
			}

			var chiselMaterialProp = property;
			ChiselUVToolCommon.UpdateChiselMaterials(chiselMaterialProp);

			EditorGUI.BeginProperty(position, label, property);
			try
			{
				var originalPosition = position;				
				var previewSize = originalPosition.height;
				var materialPrefixRect = originalPosition;
				materialPrefixRect.height = EditorGUIUtility.singleLineHeight;

				var hasLabel = ChiselGUIUtility.LabelHasContent(label);

				EditorGUI.BeginChangeCheck();
				{
					var materialLabelID = EditorGUIUtility.GetControlID(kBrushMaterialEditorHashCode, FocusType.Keyboard, materialPrefixRect);
					Rect propRect = EditorGUI.PrefixLabel(materialPrefixRect, materialLabelID, !hasLabel ? GUIContent.none : kRenderMaterialContents);
					if (Event.current.type == EventType.Repaint && propRect.width > 1 && !Mathf.Approximately(propRect.width, lastFieldWidth))
					{
						var neededBefore = HeightFor(FieldWidth);
						lastFieldWidth = propRect.width;
						if (!Mathf.Approximately(HeightFor(lastFieldWidth), neededBefore))
							UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
					}

					propRect.height = previewSize;
					ChiselUVToolCommon.ShowMaterialProp(propRect, chiselMaterialProp, FirstHotspotSurface(chiselMaterialProp));
				}
				if (EditorGUI.EndChangeCheck())
				{
#if MATERIAL_IS_SCRIPTABLEOBJECT
                    ChiselEditability.TryApply(materialObject);
#else
					ChiselEditability.TryApply(chiselMaterialProp.serializedObject);
#endif
				}
			}
			catch (ExitGUIException) { }
			catch (Exception ex) { Debug.LogException(ex); }

			EditorGUI.EndProperty();
		}
	}
#endif
}
