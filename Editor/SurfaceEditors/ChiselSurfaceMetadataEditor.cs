using UnityEngine;
using UnityEditor;
using System;
using Chisel.Core;
using Chisel.Components;
using UnityEngine.Profiling;

namespace Chisel.Editors
{
	[CustomEditor(typeof(ChiselSurfaceMetadata))]
	public sealed class ChiselSurfaceMetadataEditor : ChiselEditorBase
	{
		static readonly GUIContent   kLightmapContents = new("Lightmap", "How many lightmap texels the surfaces with this material get");
		const string kAutomaticLightmapTooltip = "Texels in proportion to the surface's size, or none when the material's shader can't sample a lightmap (an unlit one)";
		static readonly GUIContent kAutomaticLightmap       = new("Automatic", kAutomaticLightmapTooltip);
		static readonly GUIContent kAutomaticLightmapBySize = new("Automatic (By Size)", kAutomaticLightmapTooltip);
		static readonly GUIContent kAutomaticLightmapNone   = new("Automatic (None: the shader can't sample a lightmap)", kAutomaticLightmapTooltip);
		static readonly GUIContent[] kLightmapOptions  =
		{
			kAutomaticLightmap,
			new("One Texel", "One texel: for a surface that gives off light, whose own lighting doesn't show, but whose light a bake takes from its texels"),
			new("None", "No texels: for a surface that is never lit by a lightmap")
		};

		SerializedProperty surfaceDestinationFlagsProp;
		SerializedProperty outputFlagsProp;
		SerializedProperty physicsMaterialProp;
		SerializedProperty hotspotLayoutProp;
		SerializedProperty hotspotVariantsProp;
		SerializedProperty hotspotSheetsProp;
		static readonly GUIContent kHotspotSheetsContents = new("Other Sheets", "Other materials with a hotspot layout of their own (a trim sheet, say) drawn with this one: matching picks from their tiles too, and a surface given one of theirs is given that material");
		static readonly GUIContent kHotspotVariantsContents = new("Variants", "Other materials drawn on the same layout (another texture of the same tiles): a surface is given this material or one of them, as a variation; Next Variation goes through them too");

		static readonly GUIContent kHotspotContents = new("Hotspot Layout", "Surfaces with this material take their uvs from the tile of this layout that fits them best");

		internal void OnEnable()
		{
			if (!target)
			{
				surfaceDestinationFlagsProp = null;
				outputFlagsProp = null;
				physicsMaterialProp = null;
				hotspotLayoutProp = null;
				return;
			}

			surfaceDestinationFlagsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kDestinationFlagsFieldName);
			outputFlagsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kOutputFlagsName);
			physicsMaterialProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kPhysicsMaterialFieldName);
			hotspotLayoutProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kHotspotLayoutFieldName);
			hotspotVariantsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kHotspotVariantsFieldName);
			hotspotSheetsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kHotspotSheetsFieldName);
			decalDefaultsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kDecalDefaultsFieldName);
			isDecalProp       = decalDefaultsProp?.FindPropertyRelative(nameof(ChiselDecalDefaults.isDecal));
			overrideUVScaleProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kOverrideUVScaleFieldName);
			uvScaleProp         = serializedObject.FindProperty(ChiselSurfaceMetadata.kUVScaleFieldName);
			colliderLayerProp   = serializedObject.FindProperty(ChiselSurfaceMetadata.kColliderLayerFieldName);
		}

		SerializedProperty decalDefaultsProp;
		SerializedProperty isDecalProp;
		SerializedProperty overrideUVScaleProp;
		SerializedProperty uvScaleProp;
		SerializedProperty colliderLayerProp;

		internal void OnDisable()
		{
			surfaceDestinationFlagsProp = null;
			outputFlagsProp = null;
			physicsMaterialProp = null;
			hotspotLayoutProp = null;
			hotspotVariantsProp = null;
			hotspotSheetsProp = null;
			decalDefaultsProp = null;
			isDecalProp = null;
			overrideUVScaleProp = null;
			uvScaleProp = null;
			colliderLayerProp = null;
		}

		void OnDestroy() { OnDisable(); }

        public static void GetSurfaceDestinationFlags(SerializedProperty surfaceDestinationFlagsProp, out bool isRenderable, out bool isCollidable)
		{
			isCollidable = true;
			isRenderable = true;
			if (!surfaceDestinationFlagsProp.hasMultipleDifferentValues)
			{
				SurfaceDestinationFlags flags = (SurfaceDestinationFlags)surfaceDestinationFlagsProp.enumValueFlag;
				isCollidable = (flags & SurfaceDestinationFlags.Collidable) == SurfaceDestinationFlags.Collidable;
				isRenderable = (flags & SurfaceDestinationFlags.Renderable) == SurfaceDestinationFlags.Renderable;
			}
		}

		static readonly GUIContent kDoubleSidedContents = new("Double Sided", "The surfaces are drawn from behind too (a back face that is drawn but doesn't collide)");

		void DoubleSidedGUI()
		{
			var flags = (SurfaceOutputFlags)outputFlagsProp.intValue;
			EditorGUI.showMixedValue = outputFlagsProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			var doubleSided = EditorGUILayout.Toggle(kDoubleSidedContents, (flags & SurfaceOutputFlags.DoubleSided) != 0);
			if (EditorGUI.EndChangeCheck())
				outputFlagsProp.intValue = (int)(doubleSided ? flags | SurfaceOutputFlags.DoubleSided : flags & ~SurfaceOutputFlags.DoubleSided);
			EditorGUI.showMixedValue = false;
		}

		// The lightmap texels the surfaces get (SurfaceOutputFlags.NoLightmap, SingleLightmapTexel), as one choice; left to
		// the shader, what that comes to is shown for a single material
		void LightmapGUI()
		{
			var flags = (SurfaceOutputFlags)outputFlagsProp.intValue;
			var current = ((flags & SurfaceOutputFlags.NoLightmap) != 0) ? 2 : ((flags & SurfaceOutputFlags.SingleLightmapTexel) != 0) ? 1 : 0;
			kLightmapOptions[0] = targets.Length != 1 ? kAutomaticLightmap
								: ChiselMaterialLightmaps.SamplesLightmaps(MaterialOf(target)) ? kAutomaticLightmapBySize : kAutomaticLightmapNone;
			EditorGUI.showMixedValue = outputFlagsProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			var chosen = EditorGUILayout.Popup(kLightmapContents, current, kLightmapOptions);
			if (EditorGUI.EndChangeCheck())
			{
				flags &= ~(SurfaceOutputFlags.NoLightmap | SurfaceOutputFlags.SingleLightmapTexel);
				if (chosen == 1) flags |= SurfaceOutputFlags.SingleLightmapTexel;
				if (chosen == 2) flags |= SurfaceOutputFlags.NoLightmap;
				outputFlagsProp.intValue = (int)flags;
			}
			EditorGUI.showMixedValue = false;
		}

		static readonly GUIContent kUVScaleContents = new("UV Scale", "The scale the uvs of surfaces with this material get before their own UV matrix. When not set, it comes from the texture's aspect, so a texture that isn't square gets square pixels");

		// The material's own uv scale; when it sets none, the one from its texture is shown, greyed out. A hotspot
		// material takes its uvs from its tiles, which are never scaled, so it has none
		void UVScaleGUI()
		{
			var row = EditorGUILayout.GetControlRect(true);
			var field = EditorGUI.PrefixLabel(row, kUVScaleContents);
			var toggle = new Rect(field.x, field.y, EditorGUIUtility.singleLineHeight, field.height);
			var value = new Rect(toggle.xMax + 2, field.y, field.width - toggle.width - 2, field.height);
			var prevIndent = EditorGUI.indentLevel;
			EditorGUI.indentLevel = 0;
			EditorGUI.PropertyField(toggle, overrideUVScaleProp, GUIContent.none);
			if (overrideUVScaleProp.hasMultipleDifferentValues)
			{
				using (new EditorGUI.DisabledScope(true))
					EditorGUI.LabelField(value, HotspotTileChoice.kDash);
			} else if (overrideUVScaleProp.boolValue)
			{
				EditorGUI.BeginChangeCheck();
				EditorGUI.PropertyField(value, uvScaleProp, GUIContent.none);
				if (EditorGUI.EndChangeCheck())
				{
					var scale = uvScaleProp.vector2Value;
					var min = (float)UVMatrix.kMinScale;
					uvScaleProp.vector2Value = new Vector2(Mathf.Max(scale.x, min), Mathf.Max(scale.y, min));
				}
			} else
			{
				using (new EditorGUI.DisabledScope(true))
				{
					if (targets.Length == 1)
						EditorGUI.Vector2Field(value, GUIContent.none, (Vector2)ChiselTextureScale.TextureScaleOf(MaterialOf(target)));
					else
						EditorGUI.LabelField(value, HotspotTileChoice.kDash);
				}
			}
			EditorGUI.indentLevel = prevIndent;
		}

		static readonly GUIContent kColliderLayerContents = new("Collider Layer", "The layer the colliders of surfaces with this material go on, so that they only collide with what that layer collides with (Project Settings > Physics). Model's Layer: the model's own layer");
		const string kModelLayerName = "Model's Layer";

		// The model's layer, then the layers that have a name
		static (GUIContent[] names, int[] layers) LayerChoices()
		{
			var names  = new System.Collections.Generic.List<GUIContent> { new(kModelLayerName) };
			var layers = new System.Collections.Generic.List<int> { SurfaceDestinationParameters.kNoColliderLayer };
			for (int layer = 0; layer < 32; layer++)
			{
				var name = LayerMask.LayerToName(layer);
				if (string.IsNullOrEmpty(name))
					continue;
				names.Add(new GUIContent($"{layer}: {name}"));
				layers.Add(layer);
			}
			return (names.ToArray(), layers.ToArray());
		}

		void ColliderLayerGUI()
		{
			var (names, layers) = LayerChoices();
			var current = colliderLayerProp.intValue;
			var index = System.Array.IndexOf(layers, current);
			if (index < 0)
			{
				// a layer that has lost its name is still shown as what it is
				System.Array.Resize(ref names, names.Length + 1);
				System.Array.Resize(ref layers, layers.Length + 1);
				names[^1] = new GUIContent($"{current}");
				layers[^1] = current;
				index = layers.Length - 1;
			}
			EditorGUI.showMixedValue = colliderLayerProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			index = EditorGUILayout.Popup(kColliderLayerContents, index, names);
			if (EditorGUI.EndChangeCheck())
				colliderLayerProp.intValue = layers[index];
			EditorGUI.showMixedValue = false;
		}

		static Material MaterialOf(UnityEngine.Object metadata)
		{
			return AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GetAssetPath(metadata)) as Material;
		}

		static ChiselHotspotLayout CreateLayoutFor(Material material)
		{
			var folder = material != null ? System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(material)) : "Assets";
			var name   = material != null ? material.name + " Hotspots" : "Hotspot Layout";
			var layout = CreateInstance<ChiselHotspotLayout>();
			layout.texture = material != null ? ChiselTextureScale.MainTextureOf(material) as Texture2D : null;
			if (layout.texture != null)
				layout.size = new Vector2Int(layout.texture.width, layout.texture.height);
			layout.ResetCuts();
			AssetDatabase.CreateAsset(layout, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".asset"));
			return layout;
		}

		// The layout, a new one made from the material's texture, and the editor
		// decal: a decal's images are the layout's tiles; variants and other sheets are only for surfaces
		void HotspotGUI(bool decal)
		{
			EditorGUI.BeginChangeCheck();
			EditorGUILayout.PropertyField(hotspotLayoutProp, kHotspotContents);
			var changed = EditorGUI.EndChangeCheck();
			using (new EditorGUILayout.HorizontalScope())
			{
				GUILayout.FlexibleSpace();
				if (hotspotLayoutProp.objectReferenceValue == null)
				{
					if (!hotspotLayoutProp.hasMultipleDifferentValues && GUILayout.Button("New Layout", EditorStyles.miniButton))
					{
						hotspotLayoutProp.objectReferenceValue = CreateLayoutFor(MaterialOf(target));
						changed = true;
					}
				} else if (GUILayout.Button("Edit Layout", EditorStyles.miniButton))
					ChiselHotspotLayoutWindow.Open((ChiselHotspotLayout)hotspotLayoutProp.objectReferenceValue, MaterialOf(target));
			}
			EditorGUILayout.Space(kButtonSpacing);
			if (!decal && hotspotVariantsProp != null && (hotspotLayoutProp.objectReferenceValue != null || hotspotLayoutProp.hasMultipleDifferentValues))
			{
				EditorGUI.BeginChangeCheck();
				EditorGUILayout.PropertyField(hotspotVariantsProp, kHotspotVariantsContents, true);
				changed |= EditorGUI.EndChangeCheck();
			}
			if (!decal && hotspotSheetsProp != null && (hotspotLayoutProp.objectReferenceValue != null || hotspotLayoutProp.hasMultipleDifferentValues))
			{
				EditorGUI.BeginChangeCheck();
				EditorGUILayout.PropertyField(hotspotSheetsProp, kHotspotSheetsContents, true);
				changed |= EditorGUI.EndChangeCheck();
			}
			if (!changed)
				return;
			ChiselEditability.TryApply(serializedObject);
			foreach (var metadata in targets)
				ChiselHotspotLayoutWindow.RefreshSurfacesUsing(MaterialOf(metadata));
		}

		const float kButtonSpacing = 4;

		static readonly GUIContent kPaintingSettingsContents = new("Painting Settings", "Whether surfaces with this material can be painted: their shader's paint profile");
		static readonly GUIContent kConfigurePaintContents = new("Configure", "Opens Project Settings > Chisel > Paint on the paint profile of the material's shader, adding one when it has none");

		static readonly GUIContent kNeverPaintedContents = new("Mark shader never paintable", "This shader is never painted: stop asking (Project Settings > Chisel > Paint lists such shaders)");

		/// <summary>Whether a material asks about its shader's paintability: not when the shader was said to be never painted</summary>
		internal static bool ShowsPaintability(Material material)
		{
			if (!material || !material.shader)
				return false;
			var settings = ChiselPaintSettings.Project;
			return !(settings && settings.IsNotPaintable(material.shader));
		}

		// Whether the material's shader can be painted, and the way to its paint profile; nothing for a shader said to
		// be never painted
		void PaintGUI()
		{
			var material = MaterialOf(target);
			if (!ShowsPaintability(material))
				return;
			var paintable = ChiselPaintProfiles.Find(material.shader) != null;
			EditorGUILayout.Space(kButtonSpacing);
			// the buttons in the value column, one under the other
			var row = EditorGUILayout.GetControlRect(true);
			var button = EditorGUI.PrefixLabel(row, kPaintingSettingsContents);
			if (GUI.Button(button, kConfigurePaintContents, EditorStyles.miniButton))
				ChiselPaintSettingsProvider.Configure(material.shader);
			if (paintable)
				return;
			row = EditorGUILayout.GetControlRect(true);
			button = new Rect(button.x, row.y, button.width, row.height);
			if (GUI.Button(button, kNeverPaintedContents, EditorStyles.miniButton))
			{
				var settings = ChiselPaintSettings.Project ? ChiselPaintSettings.Project : ChiselPaintSettingsProvider.CreateProjectAsset();
				ChiselPaintSettingsProvider.SetNotPaintable(settings, material.shader, true);
				GUIUtility.ExitGUI();
			}
		}

		static readonly GUIContent kDecalVisibleContents        = new("Visible", "The decals are drawn");
		static readonly GUIContent kDecalReceiveShadowsContents = new("Receive Shadows", "The decals take the shadows falling on them");
		static readonly GUIContent kDecalDefaultsContents       = new("Defaults for new decals", "What a new decal of this material starts from; each placed decal can still be changed on its own");
		static readonly GUIContent kShapeContents      = new("Shape");
		static readonly GUIContent kProjectionContents = new("Projection");
		static readonly GUIContent kReachContents      = new("Reach");
		static readonly GUIContent kBlendContents      = new("Blend", "Transparent: drawn over the surface. Opaque: replaces the surface where it covers it");
		static readonly GUIContent kTrimFillContents   = new("Trim fill");
		static readonly GUIContent kHeightContents     = new("Height", "The image's height; its width follows its aspect");
		static readonly GUIContent kDepthContents      = new("Depth", "How deep a drawn outline reaches");
		static readonly GUIContent[] kBlendOptions     = { new("Transparent"), new("Opaque") };

		// of the destination flags, the two a decal uses (ChiselDecalInstance.destinationFlags)
		void DecalFlagsGUI()
		{
			var flags = (SurfaceDestinationFlags)surfaceDestinationFlagsProp.enumValueFlag;
			EditorGUI.showMixedValue = surfaceDestinationFlagsProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			var visible  = EditorGUILayout.Toggle(kDecalVisibleContents, (flags & SurfaceDestinationFlags.Renderable) != 0);
			bool receive;
			using (new EditorGUI.DisabledScope(!visible))
				receive = EditorGUILayout.Toggle(kDecalReceiveShadowsContents, visible && (flags & SurfaceDestinationFlags.ShadowReceiving) != 0);
			if (EditorGUI.EndChangeCheck())
			{
				flags = visible ? flags | SurfaceDestinationFlags.Renderable : flags & ~SurfaceDestinationFlags.Renderable;
				flags = receive ? flags | SurfaceDestinationFlags.ShadowReceiving : flags & ~SurfaceDestinationFlags.ShadowReceiving;
				surfaceDestinationFlagsProp.intValue = (int)flags;
			}
			EditorGUI.showMixedValue = false;
		}

		// only the rows that apply to the shape are shown
		void DecalDefaultsGUI()
		{
			var shapeProp      = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.shape));
			var projectionProp = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.projection));
			var reachProp      = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.reach));
			var blendProp      = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.transparent));
			var trimFillProp   = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.trimFill));
			var heightProp     = decalDefaultsProp.FindPropertyRelative(nameof(ChiselDecalDefaults.height));

			EditorGUILayout.Space(kButtonSpacing);
			EditorGUILayout.LabelField(kDecalDefaultsContents, EditorStyles.boldLabel);

			// a decal material is placed as a box or a trim; a polygon is drawn with a surface's own material
			EditorGUI.showMixedValue = shapeProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			var newShape = (ChiselDecalShape)EditorGUILayout.EnumPopup(kShapeContents, (ChiselDecalShape)shapeProp.enumValueIndex,
				value => (ChiselDecalShape)value != ChiselDecalShape.Polygon, false);
			EditorGUI.showMixedValue = false;
			var shapeChanged = EditorGUI.EndChangeCheck();
			if (shapeChanged)
				shapeProp.enumValueIndex = (int)newShape;
			if (shapeChanged)
			{
				// changing the shape keeps the projection one it takes
				var shape = (ChiselDecalShape)shapeProp.enumValueIndex;
				var projection = (ChiselDecalProjection)projectionProp.enumValueIndex;
				if (shape == ChiselDecalShape.Polygon)
					projectionProp.enumValueIndex = (int)ChiselDecalProjection.Polygon;
				else if (shape == ChiselDecalShape.Box && projection == ChiselDecalProjection.Polygon)
					projectionProp.enumValueIndex = (int)ChiselDecalProjection.Orthographic;
			}

			var mixedShape = shapeProp.hasMultipleDifferentValues;
			var current    = (ChiselDecalShape)shapeProp.enumValueIndex;
			var trim       = !mixedShape && current == ChiselDecalShape.Trim;
			var polygon    = !mixedShape && current == ChiselDecalShape.Polygon;
			if (!trim && !polygon)
			{
				EditorGUI.showMixedValue = projectionProp.hasMultipleDifferentValues;
				EditorGUI.BeginChangeCheck();
				var projection = (ChiselDecalProjection)EditorGUILayout.EnumPopup(kProjectionContents, (ChiselDecalProjection)projectionProp.enumValueIndex,
					value => ChiselDecalDefaults.AllowsProjection(current, (ChiselDecalProjection)value), false);
				if (EditorGUI.EndChangeCheck())
					projectionProp.enumValueIndex = (int)projection;
				EditorGUI.showMixedValue = false;
			}

			var omni = !mixedShape && current == ChiselDecalShape.Box && !projectionProp.hasMultipleDifferentValues &&
					   (ChiselDecalProjection)projectionProp.enumValueIndex == ChiselDecalProjection.Omni;
			if (omni)
				EditorGUILayout.PropertyField(reachProp, kReachContents);

			EditorGUI.showMixedValue = blendProp.hasMultipleDifferentValues;
			EditorGUI.BeginChangeCheck();
			var blend = EditorGUILayout.Popup(kBlendContents, blendProp.boolValue ? 0 : 1, kBlendOptions);
			if (EditorGUI.EndChangeCheck())
				blendProp.boolValue = blend == 0;
			EditorGUI.showMixedValue = false;

			if (trim)
				EditorGUILayout.PropertyField(trimFillProp, kTrimFillContents);

			EditorGUI.BeginChangeCheck();
			EditorGUILayout.PropertyField(heightProp, polygon ? kDepthContents : kHeightContents);
			if (EditorGUI.EndChangeCheck() && heightProp.floatValue < ChiselDecalDefaults.kMinHeight)
				heightProp.floatValue = ChiselDecalDefaults.kMinHeight;
		}

		float lastWidth;

		// the flags take more rows when the space is narrow; the width is only known when painting, so the last one is used
		void DestinationFlagsGUI()
		{
			var widthRect = EditorGUILayout.GetControlRect(false, 0);
			if (Event.current.type == EventType.Repaint)
			{
				if (!Mathf.Approximately(lastWidth, widthRect.width))
				{
					lastWidth = widthRect.width;
					Repaint();
				}
			}
			var fieldWidth = lastWidth > 0 ? lastWidth - EditorGUIUtility.labelWidth : EditorGUIUtility.currentViewWidth - EditorGUIUtility.labelWidth - 24;
			var rect = EditorGUILayout.GetControlRect(true, SurfaceDestinationFlagsPropertyDrawer.HeightFor(fieldWidth));
			EditorGUI.PropertyField(rect, surfaceDestinationFlagsProp, true);
		}

		static readonly GUIContent kIsDecalContents = new("Use as decal", "The material is placed as decals (listed in the Surface Browser's Decals tab), not put on surfaces: only the settings decals use are shown");

		/// <summary>Whether the edited material is a decal material (mixed counts as not)</summary>
		public bool IsDecal => isDecalProp != null && !isDecalProp.hasMultipleDifferentValues && isDecalProp.boolValue;

		protected override void OnChiselInspectorGUI()
		{
			Profiler.BeginSample("OnInspectorGUI");
			try
			{
				serializedObject.Update();
				EditorGUI.BeginChangeCheck();
				{
					if (isDecalProp != null)
						EditorGUILayout.PropertyField(isDecalProp, kIsDecalContents);
					if (IsDecal)
					{
						// a decal is only drawn: whether it shows and takes shadows, its images and its defaults
						DecalFlagsGUI();
						if (hotspotLayoutProp != null)
							HotspotGUI(decal: true);
						DecalDefaultsGUI();
					} else
					{
						DestinationFlagsGUI();
						GetSurfaceDestinationFlags(surfaceDestinationFlagsProp, out var isRenderable, out var isCollidable);
						if (isRenderable && outputFlagsProp != null)
						{
							DoubleSidedGUI();
							LightmapGUI();
						}
						if (isRenderable && overrideUVScaleProp != null && uvScaleProp != null &&
							hotspotLayoutProp != null && !hotspotLayoutProp.hasMultipleDifferentValues && hotspotLayoutProp.objectReferenceValue == null)
						{
							UVScaleGUI();
						}
						if (isCollidable)
						{
							EditorGUILayout.PropertyField(physicsMaterialProp, true);
							if (colliderLayerProp != null)
								ColliderLayerGUI();
						}
						if (isRenderable && hotspotLayoutProp != null)
						{
							HotspotGUI(decal: false);
						}
					}
				}
				if (EditorGUI.EndChangeCheck())
				{
					ChiselEditability.TryApply(serializedObject);
					// a changed uv scale is measured again, so the surfaces using the material are built with it
					ChiselMaterialWatcher.Refresh();
					// the surfaces drawn with the material take its settings again; nothing else is rebuilt
					foreach (var metadata in targets)
						ChiselHotspotLayoutWindow.RefreshSurfacesUsing(MaterialOf(metadata));
					ChiselDecalManager.SetDirty();
				}
				if (!IsDecal)
					PaintGUI();
			}
			catch (ExitGUIException) { }
			catch (Exception ex) { Debug.LogException(ex); }
			Profiler.EndSample();
		}
	}
}
