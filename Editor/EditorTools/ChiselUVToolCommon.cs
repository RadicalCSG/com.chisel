using System;
using System.Collections.Generic;
using System.Linq;
using Chisel.Core;
using Chisel.Components;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using System.Buffers;
using UnityEngine.Pool;

namespace Chisel.Editors
{
    sealed class ChiselSelectedSurface : ScriptableObject
    {
        public const string kSurfaceName = nameof(Surface);
        
        public ChiselSurface  Surface;
        [NonSerialized] public SurfaceReference SurfaceReference;

        public static ChiselSelectedSurface Create(SurfaceReference surfaceReference)
        {
            var container = ScriptableObject.CreateInstance<ChiselSelectedSurface>();
            container.SurfaceReference = surfaceReference;
            container.Surface          = surfaceReference.Surface;
            container.hideFlags        = HideFlags.DontSave;
            return container;
        }

        public void Load()
        {
			Surface.surfaceDetails = SurfaceReference.SurfaceDetails;
        }

        public void Store()
        {
            SurfaceReference.SurfaceDetails = Surface.surfaceDetails;
        }
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    sealed class ChiselUVToolCommon : ScriptableObject
    {
        #region Instance
        static ChiselUVToolCommon s_Instance;
        public static ChiselUVToolCommon Instance
        {
            get
            {
                if (s_Instance)
                    return s_Instance;

                s_Instance = ScriptableObject.CreateInstance<ChiselUVToolCommon>();
                s_Instance.hideFlags = HideFlags.HideAndDontSave;
                return s_Instance;
            }
        }
        #endregion

        internal static bool InEditCameraMode	{ get { return (Tools.viewTool == ViewTool.Pan || Tools.viewTool == ViewTool.None); } }
        internal static bool ToolIsDragging		{ get; set; }
        internal static bool MouseIsDown	    { get; set; }


        public void OnActivate()
        {
            ChiselSurfaceSelectionManager.SelectionChanged -= UpdateSurfaceSelection;
            ChiselSurfaceSelectionManager.SelectionChanged += UpdateSurfaceSelection;

            Reset();
            UpdateSurfaceSelection();
        }

        public void OnDeactivate()
        {
            ChiselSurfaceSelectionManager.SelectionChanged -= UpdateSurfaceSelection;
            Reset();
            DestroyOldSurfaces();
        }

        void Reset()
        {
            if (serializedObject != null)
            {
                serializedObject.Dispose();
                serializedObject = null;
            }
			surfaceFlagsProp = null;
			UV0Prop = null;
			hotspotProp = null;
			paintSpacingProp = null;
			initialized = false;
        }

        void DestroyOldSurfaces()
        {
            if (surfaces != null &&
                surfaces.Length > 0)
            {
                foreach (var surface in surfaces)
                    UnityEngine.Object.DestroyImmediate(surface);
            }
            surfaces = Array.Empty<ChiselSelectedSurface>();
        }

        void UpdateSurfaceSelection()
        {
            DestroyOldSurfaces();
            surfaces = (from reference in ChiselSurfaceSelectionManager.OneFacePerSurface(null) select ChiselSelectedSurface.Create(reference)).ToArray();
            var undoableObjectList = (from surface in surfaces select (UnityEngine.Object)surface.SurfaceReference.node).ToList();                
            undoableObjects = undoableObjectList.ToArray();

            if (surfaces.Length == 0)
            {
                Reset();
                return;
            }

            serializedObject = new SerializedObject(surfaces);
            var surfaceProp = serializedObject.FindProperty(ChiselSelectedSurface.kSurfaceName);
			var surfaceDetailsProp = surfaceProp.FindPropertyRelative(ChiselSurface.kSurfaceDetailsName);
			if (surfaceDetailsProp != null)
            {
                surfaceFlagsProp     = surfaceDetailsProp.FindPropertyRelative(SurfaceDetails.kDetailFlagsName);
                UV0Prop              = surfaceDetailsProp.FindPropertyRelative(SurfaceDetails.kUV0Name);
                hotspotProp          = surfaceDetailsProp.FindPropertyRelative(nameof(SurfaceDetails.hotspot));
			}
			chiselMaterialProp = surfaceProp.FindPropertyRelative(ChiselSurface.kChiselMaterialName);
			paintSpacingProp   = surfaceProp.FindPropertyRelative(ChiselSurface.kPaintSpacingName);
            initialized = true;
        }

        void UpdateAllSurfaces()
        {
            if (surfaces == null)
                return;
            foreach(var surface in surfaces)
                surface.Load();
        }

        bool initialized = false;
        [NonSerialized] float materialWidth;
        SerializedObject serializedObject;
		SerializedProperty chiselMaterialProp;

		SerializedProperty surfaceFlagsProp;
        SerializedProperty UV0Prop;
        SerializedProperty hotspotProp;
        SerializedProperty paintSpacingProp;
        [SerializeField] UnityEngine.Object[]    undoableObjects = Array.Empty<UnityEngine.Object>();
        [SerializeField] ChiselSelectedSurface[] surfaces        = Array.Empty<ChiselSelectedSurface>();

		readonly static int kSliderHash = (nameof(ChiselUVToolCommon) + "Slider").GetHashCode();

		const float kSpacing = 2;

		class Styles { public readonly GUIStyle background = new("CurveEditorBackground"); };
		static Styles s_Styles;

		// The material, its flags in so many columns, and its physics material
		static float MaterialPropHeightOf(int columns)
		{
			return 2 * EditorGUIUtility.singleLineHeight + kSpacing + SurfaceDestinationFlagsPropertyDrawer.HeightOf(columns);
		}

		// The material, its flags and its physics material (ShowMaterialProp) in this width: the flags in as many columns
		// as fit beside a preview as high as all of it
		internal static float MaterialPropHeight(float width)
		{
			for (int columns = SurfaceDestinationFlagsPropertyDrawer.kMostColumns; columns > 1; columns--)
			{
				var height = MaterialPropHeightOf(columns);
				var flagsWidth = width > kMinPreviewWidth ? width - height - kSpacing : width;
				if (flagsWidth >= SurfaceDestinationFlagsPropertyDrawer.WidthFor(columns))
					return height;
			}
			return MaterialPropHeightOf(1);
		}

		// The same with the flags one to a row, which fits every width. The inspector's block always is this high: a height
		// that follows the width goes back and forth with the inspector's scrollbar, which takes some of that width.
		internal static float FixedMaterialPropHeight => MaterialPropHeightOf(1);

		// The least width ShowMaterialProp takes the least height in, with its preview
		internal static float WidthForShortestMaterialProp
		{
			get
			{
				const int columns = SurfaceDestinationFlagsPropertyDrawer.kMostColumns;
				return Mathf.Ceil(MaterialPropHeightOf(columns) + kSpacing + SurfaceDestinationFlagsPropertyDrawer.WidthFor(columns));
			}
		}

		// the room for the flags, between the material and the physics material, in ShowMaterialProp's position
		internal static Rect FlagsRect(Rect position)
		{
			var lineHeight = EditorGUIUtility.singleLineHeight;
			var rect = new Rect(position.x, position.y + lineHeight, position.width, position.height - 2 * lineHeight);
			if (position.width > kMinPreviewWidth)
				rect.xMin += position.height + kSpacing;
			return rect;
		}

		// one line under the material, where the flags would be
		internal static Rect AddMetadataRect(Rect position)
		{
			var rect = FlagsRect(position);
			rect.y     += kSpacing;
			rect.height = EditorGUIUtility.singleLineHeight;
			return rect;
		}

		const float kMinPreviewWidth = 260;

		static void GetAllUnityObjects(SerializedProperty prop, List<UnityEngine.Object> output)
		{
			Debug.Assert(prop.propertyType == SerializedPropertyType.ObjectReference);
			var propertyPath = prop.propertyPath;
			foreach (var target in prop.serializedObject.targetObjects)
			{
				if (target == null)
					continue;
				var targetSerializedObject = new SerializedObject(target);
				if (targetSerializedObject == null)
					continue;
				var targetProp = targetSerializedObject.FindProperty(propertyPath);
				if (targetProp == null)
					continue;
				var obj = targetProp.objectReferenceValue;
                if (obj == null)
                    continue;
				output.Add(obj);
			}
		}

		static IEnumerable<T> IterateOverPropertyUnityObjects<T>(SerializedProperty prop)
            where T : UnityEngine.Object
		{
            Debug.Assert(prop.propertyType == SerializedPropertyType.ObjectReference);
            var propertyPath = prop.propertyPath;
			foreach (var target in prop.serializedObject.targetObjects)
			{
				if (target == null)
					continue;
				var targetSerializedObject = new SerializedObject(target);
				if (targetSerializedObject == null)
					continue;
				var targetRenderMaterialProp = targetSerializedObject.FindProperty(propertyPath);
				if (targetRenderMaterialProp == null)
                    continue;
				yield return targetRenderMaterialProp.objectReferenceValue as T;
			}
		}

		public static void UpdateChiselMaterials(SerializedProperty prop)
		{
			bool modified = false;
			Debug.Assert(prop.propertyType == SerializedPropertyType.Generic);
            if (prop.serializedObject.targetObjects.Length == 1)
            {
                if (prop.boxedValue is ChiselMaterial)
                {
                    var chiselMaterial = (ChiselMaterial)prop.boxedValue;
                    if (chiselMaterial.Update())
                    {
                        prop.boxedValue = chiselMaterial;
                        modified = ChiselEditability.ApplyUnlessLocked(prop.serializedObject);
                    }
                }
            } else
            {
                var propertyPath = prop.propertyPath;
                foreach (var target in prop.serializedObject.targetObjects)
                {
                    if (target == null)
                        continue;
                    var targetSerializedObject = new SerializedObject(target);
                    if (targetSerializedObject == null)
                        continue;
                    var targetProp = targetSerializedObject.FindProperty(propertyPath);
                    if (targetProp == null)
                        continue;
                    if (targetProp.boxedValue is not ChiselMaterial)
                        continue;
                    var chiselMaterial = (ChiselMaterial)targetProp.boxedValue;
                    if (chiselMaterial.Update())
                    {
                        targetProp.boxedValue = chiselMaterial;
                        modified |= ChiselEditability.ApplyUnlessLocked(targetProp.serializedObject);
                    }
                }
            }
            if (modified)
            {
				prop.serializedObject.UpdateIfRequiredOrScript();
			}
		}

        internal readonly static GUIContent kAddMaterialMetadataContent = new("Add Chisel Metadata", "Add Chisel metadata to this material: whether its surfaces are visible, collide and cast or receive shadows, and which physics material they have");

        // Every selected object's material on this surface gets metadata when it has none
        internal static void AddMaterialMetadata(SerializedProperty renderMaterialProp)
        {
            foreach (var material in IterateOverPropertyUnityObjects<Material>(renderMaterialProp))
            {
                if (material == null ||
                    material.HasMetadataOfType<ChiselSurfaceMetadata>())
                    continue;

                material.AddMetadataOfType<ChiselSurfaceMetadata>();
            }
        }

		// surface: the one whose tile is shown instead of the material, when it is drawn with a hotspot tile
		public static void ShowMaterialProp(Rect position, SerializedProperty chiselMaterialProp, SurfaceReference surface = null)
		{
            var previewSize = position.height;
			var lineHeight = EditorGUIUtility.singleLineHeight;
			var renderMaterialPropRect = new Rect(position.x, position.y, position.width, lineHeight);
			var surfaceDestinationFlagsPropRect = new Rect(position.x, position.y + lineHeight + kSpacing, position.width, previewSize - lineHeight + kSpacing);

			var surfacePropRect = position;
			var physicsRect = position;

			var renderMaterialProp = chiselMaterialProp.FindPropertyRelative(ChiselMaterial.kMaterialFieldName);
			var showMaterial = (position.width > kMinPreviewWidth && renderMaterialProp != null);
			if (showMaterial)
			{
				renderMaterialPropRect.xMin += previewSize + kSpacing;
				surfaceDestinationFlagsPropRect.xMin += previewSize + kSpacing;

				surfacePropRect = FlagsRect(position);

				physicsRect.xMin += previewSize + kSpacing;
				physicsRect.yMin = position.yMax - lineHeight;
			} else
            if (renderMaterialProp != null)
			{
				surfacePropRect = FlagsRect(position);
				physicsRect.yMin = position.yMax - lineHeight;
			}

			SerializedProperty metadataProp = chiselMaterialProp.FindPropertyRelative(ChiselMaterial.kSurfaceMetadataFieldName);
			SerializedProperty surfaceDestinationFlagsProp = null, physicsMaterialProp = null;
			if (metadataProp != null)
			{
				if (metadataProp.serializedObject.targetObjects.Length == 1)
				{
                    if (metadataProp.objectReferenceValue != null)
                    {
                        var serializedObject = new SerializedObject(metadataProp.objectReferenceValue);
                        surfaceDestinationFlagsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kDestinationFlagsFieldName);
                        physicsMaterialProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kPhysicsMaterialFieldName);
                    }
				} else
                { 
                    var allMetadata = new List<UnityEngine.Object>();
                    GetAllUnityObjects(metadataProp, allMetadata);
                    if (allMetadata.Count > 0)
				    {
					    var serializedObject = new SerializedObject(allMetadata.ToArray());
                        serializedObject.UpdateIfRequiredOrScript();
                        surfaceDestinationFlagsProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kDestinationFlagsFieldName);
                        physicsMaterialProp = serializedObject.FindProperty(ChiselSurfaceMetadata.kPhysicsMaterialFieldName);
                    }
                }
			}

			var prevIndent = EditorGUI.indentLevel;
			EditorGUI.indentLevel = 0;
			{
				if (renderMaterialProp != null) ChiselMaterialField.Draw(renderMaterialPropRect, renderMaterialProp);
                if (renderMaterialProp != null)
                { 
				    if (surfaceDestinationFlagsProp != null)
				    {
                        using (new EditorGUI.DisabledScope(true))
                        {
                            EditorGUI.PropertyField(surfacePropRect, surfaceDestinationFlagsProp, GUIContent.none, true);
						    using (new EditorGUI.DisabledScope(true))
						    {
							    if (physicsMaterialProp != null)
							    {
								    EditorGUI.PropertyField(physicsRect, physicsMaterialProp, GUIContent.none, true);
							    } else
							    {
									EditorGUI.ObjectField(physicsRect, GUIContent.none, Core.ChiselProjectSettings.DefaultPhysicsMaterial, typeof(PhysicsMaterial), false);
							    }
						    }
					    }
                    } else
                    {
                        if (renderMaterialProp.objectReferenceValue != null)
                        {
                            if (GUI.Button(AddMetadataRect(position), kAddMaterialMetadataContent))
                                AddMaterialMetadata(renderMaterialProp);
                        }
                    }
                }
			}
			EditorGUI.indentLevel = prevIndent;

			// Render material preview
			if (showMaterial)
			{
				var materialPreviewRect = new Rect(position.x, position.y, previewSize, previewSize);
				s_Styles ??= new Styles();
				var material = renderMaterialProp.objectReferenceValue as Material;
				var hasTile  = ChiselHotspotGroupEdit.TryGetDrawnTile(surface, out var tile);
				if (surface != null && Event.current.type == EventType.Repaint)
					HotspotTilePreviews.Drawn(surface, tile);
				if (hasTile)
					OnTilePreviewGUI(materialPreviewRect, s_Styles.background, material, tile);
				else
					OnPreviewGUI(materialPreviewRect, s_Styles.background, material, PreviewDirectionKey(chiselMaterialProp));
			}
		}

		static readonly Vector2 kDefaultPreviewDirection = new(-120, 20);

		// Which way a surface's preview is turned is remembered for that surface, in the inspector and in the overlay apart
		internal static string PreviewDirectionKey(SerializedProperty chiselMaterialProp)
		{
			var target = chiselMaterialProp.serializedObject.targetObject;
			// the overlay makes its objects again for every selection: the surface they are of stays
			if (target is ChiselSelectedSurface selected && selected.SurfaceReference != null)
				return $"Chisel.PreviewDirection.Overlay.{selected.SurfaceReference.node.GetEntityId()}.{selected.SurfaceReference.descriptionIndex}";
			return $"Chisel.PreviewDirection.{target.GetEntityId()}.{chiselMaterialProp.propertyPath}";
		}

		internal static Vector2 GetPreviewDirection(string key) => SessionState.GetVector3(key, kDefaultPreviewDirection);
		internal static void SetPreviewDirection(string key, Vector2 direction) => SessionState.SetVector3(key, direction);

		static Vector2 Drag2D(int id, Vector2 scrollPosition, Rect position)
		{
			Event evt = Event.current;
			switch (evt.GetTypeForControl(id))
			{
				case EventType.MouseDown:
					{
						if (position.Contains(evt.mousePosition) && position.width > 10)
						{
							GUIUtility.hotControl = id;
							evt.Use();
							EditorGUIUtility.SetWantsMouseJumping(1);
						}
						break;
					}
				case EventType.MouseDrag:
					{
						if (GUIUtility.hotControl != id)
							break;

						scrollPosition -= evt.delta * (evt.shift ? 3 : 1) / Mathf.Min(position.width, position.height) * 140.0f;
						scrollPosition.y = Mathf.Clamp(scrollPosition.y, -90, 90);
						evt.Use();
						break;
					}
				case EventType.MouseUp:
					{
						if (GUIUtility.hotControl == id)
							GUIUtility.hotControl = 0;
						EditorGUIUtility.SetWantsMouseJumping(0);
						break;
					}
			}
			return scrollPosition;
		}

		// A hotspot tile, whole and as large as fits, over the preview's background; clicked as the material's preview is
		static void OnTilePreviewGUI(Rect region, GUIStyle background, Material material, in ChiselHotspotGroupEdit.DrawnTile tile)
		{
			PreviewClicks(GUIUtility.GetControlID(kSliderHash, FocusType.Passive), region, material, hasShape: false);
			if (Event.current.type != EventType.Repaint)
				return;
			background.Draw(region, false, false, false, false);
			var texture = ChiselTextureScale.MainTextureOf(tile.material);
			if (texture == null)
				texture = tile.layout.texture;
			if (texture == null)
				return;
			var uvs  = HotspotTileChoice.UVsOf(tile.layout, tile.id);
			var size = uvs.size * (Vector2)tile.layout.size;
			if (size.x <= 0 || size.y <= 0)
				return;
			var scale = Mathf.Min(region.width / size.x, region.height / size.y);
			var shown = new Rect(region.center - size * (scale * 0.5f), size * scale);
			GUI.DrawTextureWithTexCoords(shown, texture, uvs, true);
			// a triangle or another outline is only a part of that
			var shape = tile.layout.tiles[tile.layout.IndexOfTile(tile.id)];
			if (shape.points.Length == 3 || ChiselHotspotLayout.IsShaped(shape))
			{
				var corner = new Vector2(uvs.x, 1 - uvs.yMax) * (Vector2)tile.layout.size;
				var points = new Vector3[shape.points.Length];
				for (int i = 0; i < points.Length; i++)
					points[i] = shown.position + ((Vector2)shape.points[i] - corner) * scale;
				HotspotSheetView.Outline(points, ChiselEditorColors.Highlight, 2);
			}
		}

		// Where the mouse went down on a preview, kept with its control until the button is let go
		sealed class PreviewPress { public Vector2? position; }

		// Clicked as the material's field is: once shows the material, twice opens it; a right click picks the preview's
		// shape, when it has one
		static bool PreviewClicks(int id, Rect region, Material material, bool hasShape = true)
		{
			var evt = Event.current;
			Vector2? pressed = null;
			if (evt.type == EventType.MouseUp)
			{
				var press = (PreviewPress)GUIUtility.GetStateObject(typeof(PreviewPress), id);
				pressed = press.position;
				press.position = null;
			}
			if (!region.Contains(evt.mousePosition))
				return false;
			if (evt.type == EventType.MouseDown && evt.button == 0 && evt.clickCount == 2 && material)
			{
				ChiselMaterialPing.Open(material);
				evt.Use();
				GUIUtility.ExitGUI();
			}
			if (evt.type == EventType.MouseDown && evt.button == 0 && evt.clickCount == 1)
				((PreviewPress)GUIUtility.GetStateObject(typeof(PreviewPress), id)).position = evt.mousePosition;
			if (evt.type == EventType.MouseUp && evt.button == 0 && pressed.HasValue &&
				(evt.mousePosition - pressed.Value).sqrMagnitude < 9 && material)
				ChiselMaterialPing.Show(material);
			if (hasShape && evt.type == EventType.ContextClick)
			{
				var menu = new GenericMenu();
				foreach (PreviewMesh mesh in System.Enum.GetValues(typeof(PreviewMesh)))
				{
					var chosen = mesh;
					menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(mesh.ToString())), PreviewTextureManager.Mesh == mesh, () => PreviewTextureManager.Mesh = chosen);
				}
				menu.ShowAsContext();
				evt.Use();
				return true;
			}
			return false;
		}

		static bool OnPreviewGUI(Rect region, GUIStyle background, Material material, string directionKey)
		{
			var id = GUIUtility.GetControlID(kSliderHash, FocusType.Passive);
			PreviewClicks(id, region, material);
			var direction = GetPreviewDirection(directionKey);
			var dragged   = Drag2D(id, direction, region);
			if (dragged != direction)
				SetPreviewDirection(directionKey, dragged);

			var texture = PreviewTextureManager.GetPreviewTexture(region, dragged, material);
			if (!texture)
			{
				if (Event.current.type == EventType.Repaint)
					background.Draw(region, false, false, false, false);
				return false;
			}
			GUI.DrawTexture(region, texture, ScaleMode.StretchToFill, false);
			return true;
		}

		public void OnSceneSettingsGUI(SceneView sceneView)
        {
            if (!initialized)
                UpdateSurfaceSelection();
            else
                UpdateAllSurfaces();

            if (PreviewTextureManager.Update())
                sceneView.Repaint();

            if (surfaces.Length == 0)
            {
                GUILayout.Box("No surfaces selected. Please select a surface", GUILayout.ExpandWidth(true));
            }

            if (!initialized)
                return;

			serializedObject.UpdateIfRequiredOrScript();
            // read-only, saying why, when one of the selected surfaces is locked
            using var lockScope = new ChiselLockGUI.Scope(undoableObjects);
            var selectedReferences = new List<SurfaceReference>(surfaces.Length);
            foreach (var item in surfaces)
                selectedReferences.Add(item.SurfaceReference);
            var wasWorld = ChiselTextureLockEdit.WorldSpaceOf(selectedReferences);
            EditorGUI.BeginChangeCheck();
			{
				UpdateChiselMaterials(chiselMaterialProp);

				// as high as the flags need in the width the overlay had when it was last drawn
				var desiredHeight   = MaterialPropHeight(materialWidth > 0 ? materialWidth : ChiselSurfaceOverlay.MinWidth);
                var position        = EditorGUILayout.GetControlRect(false, desiredHeight);
				if (Event.current.type == EventType.Repaint && position.width > 1 && !Mathf.Approximately(position.width, materialWidth))
				{
					materialWidth = position.width;
					if (!Mathf.Approximately(MaterialPropHeight(materialWidth), desiredHeight))
						sceneView?.Repaint();
				}
				ShowMaterialProp(position, chiselMaterialProp, surfaces[0].SurfaceReference);

				var prevLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 85;
                var hotspotMapped = hotspotProp != null && HotspotTransformGUI.LayoutOf(surfaces[0].Surface.RenderMaterial) != null;
                if (hotspotMapped)
                {
                    position = EditorGUILayout.GetControlRect(true, HotspotTransformGUI.TileHeight);
                    HotspotTransformGUI.TileGUI(position, hotspotProp, true, ChiselHotspotGroupEdit.MostVariations(ChiselSurfaceSelectionManager.Selection),
                                                () => ChiselSurfaceSelectionManager.Selection, surfaces[0].SurfaceReference.descriptionIndex);
                }
                position = EditorGUILayout.GetControlRect(true, SurfaceFlagsPropertyDrawer.DefaultHeight);
                if (surfaceFlagsProp != null)
                    EditorGUI.PropertyField(position, surfaceFlagsProp, SurfaceDetailsPropertyDrawer.kSurfaceFlagsContents, true);

                // a hotspot material's placement in the rows a planar mapping has
                if (hotspotMapped)
                {
                    position = EditorGUILayout.GetControlRect(true, HotspotTransformGUI.Height);
                    HotspotTransformGUI.OnGUI(position, hotspotProp);
                    ConnectionGUI();
                } else
                {
                    position = EditorGUILayout.GetControlRect(true, UVMatrixPropertyDrawer.DefaultHeight);
                    if (UV0Prop != null)
                        UVMatrixPropertyDrawer.OnGUI(position, UV0Prop, SurfaceDetailsPropertyDrawer.kUV0Contents, ChiselTextureLock.IsDrawnTurned(surfaces[0].SurfaceReference));
                }

                if (paintSpacingProp != null && SurfaceDetailsPropertyDrawer.SupportsPaint(surfaces[0].Surface.RenderMaterial))
                {
                    position = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
                    SurfaceDetailsPropertyDrawer.PaintSpacingField(position, paintSpacingProp, SurfaceDetailsPropertyDrawer.kPaintSpacingContents);
                }

                EditorGUIUtility.labelWidth = prevLabelWidth;
            }
            if (EditorGUI.EndChangeCheck() && undoableObjects.Length > 0)
            {
                if (!ChiselLockGUI.TryRecord(undoableObjects, undoableObjects.Length > 1 ? "Modified materials" : "Modified material"))
                {
                    serializedObject.Update();
                    return;
                }
                ChiselEditability.TryApply(serializedObject);
                foreach (var item in surfaces)
                    item.Store();
                var edited = new List<SurfaceReference>(surfaces.Length);
                foreach (var item in surfaces)
                    edited.Add(item.SurfaceReference);
                // Lock texture to object toggled: the texture stays where it is
                if (ChiselTextureLockEdit.KeepLook(edited, wasWorld, undoableObjects.Length > 1 ? "Modified materials" : "Modified material"))
                {
                    foreach (var item in surfaces)
                        item.Load();
                    serializedObject.Update();
                }
                ChiselHotspotGroupEdit.Spread(edited, undoableObjects.Length > 1 ? "Modified materials" : "Modified material");
                SurfaceDetailsPropertyDrawer.Respace(edited, undoableObjects.Length > 1 ? "Modified materials" : "Modified material");
            }

            // after the edits above are stored, which would put back what it changes
            if (OffersFit(selectedReferences))
            {
                var position = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
                var prevLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 85;
                position = EditorGUI.PrefixLabel(position, kFitContents);
                EditorGUIUtility.labelWidth = prevLabelWidth;
                var width = position.width / 3;
                if (GUI.Button(new Rect(position.x,             position.y, width, position.height), kFitUContents,  EditorStyles.miniButtonLeft))
                    FitSelectedSurfaces(TextureFitAxes.U);
                if (GUI.Button(new Rect(position.x + width,     position.y, width, position.height), kFitVContents,  EditorStyles.miniButtonMid))
                    FitSelectedSurfaces(TextureFitAxes.V);
                if (GUI.Button(new Rect(position.x + width * 2, position.y, width, position.height), kFitUVContents, EditorStyles.miniButtonRight))
                    FitSelectedSurfaces(TextureFitAxes.UV);
            }
        }

        // A hotspot tile already fits its surface
        internal static bool OffersFit(List<SurfaceReference> selected) => selected.Exists(surface => !IsHotspotMapped(surface));

        static readonly GUIContent kFitContents   = new("Fit", "Fit the texture to what is visible of each selected surface");
        static readonly GUIContent kFitUContents  = new("U",   "Scale the texture's U to fit it once across; nothing changes the other way");
        static readonly GUIContent kFitVContents  = new("V",   "Scale the texture's V to fit it once up and down; nothing changes the other way");
        static readonly GUIContent kFitUVContents = new("UV",  "Rotate and scale the texture to fit it once both ways, over the smallest rectangle around the surface");

        // All the faces of a surface are fitted together; a hotspot mapped surface already fits
        internal static void FitSelectedSurfaces(TextureFitAxes axes)
        {
            ChangeSelectedSurfaces(() =>
            {
                if (!ChiselLockGUI.TryRecord(s_SelectedNodes, "Fit UV coordinates"))
                    return;
                foreach (var sharing in ChiselSurfaceSelectionManager.Selection.Where(surface => !IsHotspotMapped(surface))
                                                                               .GroupBy(surface => surface.GeneratorSurface))
                {
                    if (ChiselTextureFit.TryFit(sharing, axes, out var fitted))
                        sharing.First().UV0 = fitted;
                }
            });
        }

        static readonly GUIContent kHotspotConnectionContents = new("Connection", "How the two selected surfaces are mapped where they touch: as one surface (Connected), apart (Disconnected), or as touching coplanar surfaces are by themselves (Automatic)");
        static readonly string[]   kHotspotConnectionNames    = { "Automatic", "Connected", "Disconnected" };
        static readonly GUIContent kHotspotBorderContents     = new("Border", "The border along the edge the two selected surfaces share: none where they are mapped as one and a border where each has its own (Automatic), a border (Shown), or none (Hidden)");
        static readonly string[]   kHotspotBorderNames        = { "Automatic", "Shown", "Hidden" };

        // With two surfaces selected: whether they are mapped as one where they touch
        void ConnectionGUI()
        {
            if (surfaces.Length != 2)
                return;
            var a = surfaces[0].SurfaceReference; var b = surfaces[1].SurfaceReference;
            var model = ChiselHotspotLinks.ModelOfSurfaces(a, b);
            if (!model)
                return;
            var state  = ChiselHotspotLinks.StateOf(a, b);
            var chosen = (ChiselHotspotLinkState)EditorGUILayout.Popup(kHotspotConnectionContents, (int)state, kHotspotConnectionNames);
            if (chosen != state && ChiselLockGUI.TryRecord(model, "Hotspot Connection"))
            {
                ChiselHotspotLinks.SetConnection(a, b, chosen);
                EditorUtility.SetDirty(model);
            }
            var border       = ChiselHotspotLinks.BorderOf(a, b);
            var chosenBorder = (ChiselHotspotBorderState)EditorGUILayout.Popup(kHotspotBorderContents, (int)border, kHotspotBorderNames);
            if (chosenBorder != border && ChiselLockGUI.TryRecord(model, "Hotspot Border"))
            {
                ChiselHotspotLinks.SetBorder(a, b, chosenBorder);
                EditorUtility.SetDirty(model);
            }
        }

        
        #region Snapping

        internal static SnapSettings s_ToolSnapOverrides = SnapSettings.All;
        // What a point on a surface snaps to at the moment
        internal static SnapSettings CurrentSnapSettings =>
            Snapping.TranslateSnappingActive ? Snapping.SnapSettings & SnapSettings.AllUV & s_ToolSnapOverrides : SnapSettings.None;

        internal static bool s_PointHasSnapped     = false;
        internal static bool s_ForceVertexSnapping = false;

        const float kMinSnapDistance    = 0.5f;
        const float kDistanceEpsilon    = 0.0006f;
        const float kAlignmentEpsilon   = 1 - kDistanceEpsilon;


        struct UVSnapState
        {
            public SnapSettings   SnapCause;
            public Vector3          SnapPosition;
            public Vector3          StartEdge;
            public Vector3          EndEdge;
            public SnapAxis         SnapGridAxis;
        }

        static UVSnapState snapState = new UVSnapState();

        static void SnapGridIntersection(SnapSettings snapSettings, SurfaceReference surfaceReference, Vector3 intersectionPoint, float preferenceFactor, ref Vector3 snappedPoint, ref float bestDist, ref UVSnapState snapState)
        {
            if ((snapSettings & SnapSettings.UVGeometryGrid) == SnapSettings.None)
                return;

            var worldPlane = surfaceReference?.WorldPlane ?? null;
            if (worldPlane == null ||
                !worldPlane.HasValue)
                return;

            var worldPlaneValue = worldPlane.Value;

            var grid				= Chisel.Editors.Grid.DefaultGrid;
            var gridSnappedPoint	= Snapping.SnapPoint(intersectionPoint, grid);

            var xAxis       = grid.Right;
            var yAxis       = grid.Up;
            var zAxis       = grid.Forward;
            var snapAxis    = Axis.X | Axis.Y | Axis.Z;
            if (Mathf.Abs(Vector3.Dot(xAxis, worldPlaneValue.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.X;
            if (Mathf.Abs(Vector3.Dot(yAxis, worldPlaneValue.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.Y;
            if (Mathf.Abs(Vector3.Dot(zAxis, worldPlaneValue.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.Z;
            if (Mathf.Abs(worldPlaneValue.GetDistanceToPoint(gridSnappedPoint)) < kDistanceEpsilon)
            {
                var abs_dist = (gridSnappedPoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                if (abs_dist < bestDist)
                {
                    bestDist = abs_dist;
                    snapState.SnapCause = SnapSettings.UVGeometryGrid;
                    snapState.SnapPosition = gridSnappedPoint;
                    snappedPoint = gridSnappedPoint;
                }
            } else
            {
                float dist;
                var ray = new Ray(gridSnappedPoint, xAxis);
                if ((snapAxis & Axis.X) != Axis.None && worldPlaneValue.SignedRaycast(ray, out dist))
                {
                    var planePoint = ray.GetPoint(dist);
                    var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                    if (abs_dist < bestDist)
                    {
                        bestDist = abs_dist;
                        snapState.SnapCause = SnapSettings.UVGeometryGrid;
                        snapState.SnapPosition = planePoint;
                        snappedPoint = planePoint;
                    }
                }
                ray.direction = yAxis;
                if ((snapAxis & Axis.Y) != Axis.None && worldPlaneValue.SignedRaycast(ray, out dist))
                {
                    var planePoint = ray.GetPoint(dist);
                    var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                    if (abs_dist < bestDist)
                    {
                        bestDist = abs_dist;
                        snapState.SnapCause = SnapSettings.UVGeometryGrid;
                        snapState.SnapPosition = planePoint;
                        snappedPoint = planePoint;
                    }
                }
                ray.direction = zAxis;
                if ((snapAxis & Axis.Z) != Axis.None && worldPlaneValue.SignedRaycast(ray, out dist))
                {
                    var planePoint = ray.GetPoint(dist);
                    var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                    if (abs_dist < bestDist)
                    {
                        bestDist = abs_dist;
                        snapState.SnapCause = SnapSettings.UVGeometryGrid;
                        snapState.SnapPosition = planePoint;
                        snappedPoint = planePoint;
                    }
                }
            }
        }

        static bool SnapSurfaceVertices(SnapSettings snapSettings, SurfaceReference surfaceReference, Vector3 intersectionPoint, float preferenceFactor, ref Vector3 snappedPoint, ref float bestDist, ref UVSnapState snapState)
        {
            if (surfaceReference == null)
                return false;

            if ((snapSettings & SnapSettings.UVGeometryVertices) == SnapSettings.None)
                return false;

            var brushMeshBlob = surfaceReference.BrushMeshBlob;
            if (!brushMeshBlob.IsCreated)
                return false;

            ref var brushMesh = ref brushMeshBlob.Value;
            
            var localToWorldSpace	= surfaceReference.LocalToWorldSpace;
            
            var bestDistSqr			= float.PositiveInfinity;
            var bestVertex			= snappedPoint;

            var outline = ChiselOutlineRenderer.GetSurfaceWireframe(surfaceReference);
            if (outline != null)
            {
                var vertices = outline.Vertices;
            
                for (int v = 0; v < vertices.Length; v++)
                {
                    var worldSpaceVertex = localToWorldSpace.MultiplyPoint(vertices[v]);
                    var dist_sqr         = (worldSpaceVertex - intersectionPoint).sqrMagnitude;
                    if (dist_sqr < bestDistSqr)
                    {
                        bestDistSqr = dist_sqr;
                        bestVertex = worldSpaceVertex;
                    }
                }
            } else
            {
                Debug.Assert(surfaceReference.surfaceIndex >= 0 && surfaceReference.surfaceIndex < brushMesh.polygons.Length);

                var polygon             = brushMesh.polygons[surfaceReference.surfaceIndex];
                ref var edges           = ref brushMesh.halfEdges;
                ref var localVertices   = ref brushMesh.localVertices;
                var firstEdge           = polygon.firstEdge;
                var lastEdge            = firstEdge + polygon.edgeCount;
            
                for (int e = firstEdge; e < lastEdge; e++)
                {
                    var worldSpaceVertex = localToWorldSpace.MultiplyPoint(localVertices[edges[e].vertexIndex]);
                    var dist_sqr         = (worldSpaceVertex - intersectionPoint).sqrMagnitude;
                    if (dist_sqr < bestDistSqr)
                    {
                        bestDistSqr = dist_sqr;
                        bestVertex = worldSpaceVertex;
                    }
                }
            }

            if (bestDistSqr >= 0.25f)
                return false;

            var closestVertexDistance = bestDistSqr * preferenceFactor;
            if (closestVertexDistance < bestDist)
            {
                bestDist = closestVertexDistance;
                snapState.SnapCause = SnapSettings.UVGeometryVertices;
                snapState.SnapPosition = bestVertex;
                snappedPoint = bestVertex;
                return true;
            }
            return false;
        }

        static SnapAxis GetSnappedAxi(Grid grid, Vector3 planePoint)
        {
            var gridPlanePoint = planePoint - grid.Center;
            var axisX = Math.Abs(Vector3.Dot(gridPlanePoint, grid.Right  ) % Snapping.MoveSnappingSteps.x) < kDistanceEpsilon;
            var axisY = Math.Abs(Vector3.Dot(gridPlanePoint, grid.Up     ) % Snapping.MoveSnappingSteps.y) < kDistanceEpsilon;
            var axisZ = Math.Abs(Vector3.Dot(gridPlanePoint, grid.Forward) % Snapping.MoveSnappingSteps.z) < kDistanceEpsilon;

            return ((axisX) ? SnapAxis.X : SnapAxis.None) |
                   ((axisY) ? SnapAxis.Y : SnapAxis.None) |
                   ((axisZ) ? SnapAxis.Z : SnapAxis.None);
        }

        static bool SnapSurfaceEdges(SnapSettings snapSettings, SurfaceReference surfaceReference, Vector3 intersectionPoint, float preferenceFactor, ref Vector3 snappedPoint, ref float bestDist, ref UVSnapState snapState)
        {
            if (surfaceReference == null)
                return false;

            if ((snapSettings & SnapSettings.UVGeometryEdges) == SnapSettings.None)
                return false;

            var brushMeshBlob = surfaceReference.BrushMeshBlob;
            if (!brushMeshBlob.IsCreated)
                return false;

            ref var brushMesh = ref brushMeshBlob.Value;
            var localToWorldSpace	= surfaceReference.LocalToWorldSpace;

            Debug.Assert(surfaceReference.surfaceIndex >= 0 && surfaceReference.surfaceIndex < brushMesh.polygons.Length);

            var grid            = Chisel.Editors.Grid.DefaultGrid;
            var xAxis           = grid.Right;
            var yAxis           = grid.Up;
            var zAxis           = grid.Forward;
            var surfacePlane    = surfaceReference.WorldPlane.Value;

            var snapAxis    = Axis.X | Axis.Y | Axis.Z;
            if (Mathf.Abs(Vector3.Dot(xAxis, surfacePlane.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.X;
            if (Mathf.Abs(Vector3.Dot(yAxis, surfacePlane.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.Y;
            if (Mathf.Abs(Vector3.Dot(zAxis, surfacePlane.normal)) >= kAlignmentEpsilon) snapAxis &= ~Axis.Z;

            ref var polygons                = ref brushMesh.polygons;
            var polygon                     = polygons[surfaceReference.surfaceIndex];
            ref var halfEdgePolygonIndices  = ref brushMesh.halfEdgePolygonIndices;
            ref var halfEdges               = ref brushMesh.halfEdges;
            ref var localVertices           = ref brushMesh.localVertices;
            ref var localPlanes             = ref brushMesh.localPlanes;
            var firstEdge                   = polygon.firstEdge;
            var lastEdge                    = firstEdge + polygon.edgeCount;

            bool found = false;
            if ((CurrentSnapSettings & SnapSettings.UVGeometryGrid) != SnapSettings.None)
            {
                var minSnappedPoint = snappedPoint - grid.Center;
                var dotX            = Vector3.Dot(minSnappedPoint, grid.Right);
                var dotY            = Vector3.Dot(minSnappedPoint, grid.Up);
                var dotZ            = Vector3.Dot(minSnappedPoint, grid.Forward);

                dotX = Mathf.Round(dotX / Snapping.MoveSnappingSteps.x) * Snapping.MoveSnappingSteps.x;
                dotY = Mathf.Round(dotY / Snapping.MoveSnappingSteps.y) * Snapping.MoveSnappingSteps.y;
                dotZ = Mathf.Round(dotZ / Snapping.MoveSnappingSteps.z) * Snapping.MoveSnappingSteps.z;

                var axisPlaneX  = new Plane(grid.Right,   -dotX);
                var axisPlaneY  = new Plane(grid.Up,      -dotY);
                var axisPlaneZ  = new Plane(grid.Forward, -dotZ);
                for (int e = firstEdge; e < lastEdge; e++)
                {
                    var twin            = halfEdges[e].twinIndex;
                    var polygonIndex    = halfEdgePolygonIndices[twin];

                    var localPlaneVector = localPlanes[polygonIndex];
                    var edgeLocalPlane   = new Plane(localPlaneVector.xyz, localPlaneVector.w);
                    var edgeWorldPlane   = localToWorldSpace.TransformPlane(edgeLocalPlane);
                    var edgeDirection    = Vector3.Cross(surfacePlane.normal, edgeWorldPlane.normal);

                    var edgeSnapAxis = snapAxis;
                    if (Mathf.Abs(Vector3.Dot(xAxis, edgeDirection)) >= kAlignmentEpsilon) edgeSnapAxis &= ~Axis.X;
                    if (Mathf.Abs(Vector3.Dot(yAxis, edgeDirection)) >= kAlignmentEpsilon) edgeSnapAxis &= ~Axis.Y;
                    if (Mathf.Abs(Vector3.Dot(zAxis, edgeDirection)) >= kAlignmentEpsilon) edgeSnapAxis &= ~Axis.Z;

                    if (edgeSnapAxis == Axis.None)
                        continue;

                    if ((edgeSnapAxis & Axis.X) != Axis.None)
                    {
                        var planePoint  = Chisel.Core.PlaneExtensions.Intersection(surfacePlane, edgeWorldPlane, axisPlaneX);
                        if (!float.IsNaN(planePoint.x) && !float.IsNaN(planePoint.y) && !float.IsNaN(planePoint.z) &&
                            Mathf.Abs(surfacePlane  .GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(edgeWorldPlane.GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(axisPlaneX    .GetDistanceToPoint(planePoint)) < kDistanceEpsilon)
                        { 
                            var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                            if (abs_dist < bestDist)
                            {
                                bestDist = abs_dist;
                                snappedPoint = planePoint;
                                snapState.SnapCause     = SnapSettings.UVGeometryEdges;
                                snapState.SnapPosition  = planePoint;
                                snapState.StartEdge     = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[firstEdge + ((e - firstEdge + polygon.edgeCount - 1) % polygon.edgeCount)].vertexIndex]);
                                snapState.EndEdge       = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[e].vertexIndex]);                                
                                snapState.SnapGridAxis  = GetSnappedAxi(grid, planePoint);
                                found = true;
                            }
                        }
                    }
                    if ((edgeSnapAxis & Axis.Y) != Axis.None)
                    {
                        var planePoint  = Chisel.Core.PlaneExtensions.Intersection(surfacePlane, edgeWorldPlane, axisPlaneY);
                        if (!float.IsNaN(planePoint.x) && !float.IsNaN(planePoint.y) && !float.IsNaN(planePoint.z) &&
                            Mathf.Abs(surfacePlane  .GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(edgeWorldPlane.GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(axisPlaneY    .GetDistanceToPoint(planePoint)) < kDistanceEpsilon)
                        {
                            var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                            if (abs_dist < bestDist)
                            {
                                bestDist = abs_dist;
                                snappedPoint = planePoint;
                                snapState.SnapCause     = SnapSettings.UVGeometryEdges;
                                snapState.SnapPosition  = planePoint;
                                snapState.StartEdge     = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[firstEdge + ((e - firstEdge + polygon.edgeCount - 1) % polygon.edgeCount)].vertexIndex]);
                                snapState.EndEdge       = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[e].vertexIndex]);
                                snapState.SnapGridAxis  = GetSnappedAxi(grid, planePoint);
                                found = true;
                            }
                        }
                    }
                    if ((edgeSnapAxis & Axis.Z) != Axis.None)
                    {
                        var planePoint  = Chisel.Core.PlaneExtensions.Intersection(surfacePlane, edgeWorldPlane, axisPlaneZ);
                        if (!float.IsNaN(planePoint.x) && !float.IsNaN(planePoint.y) && !float.IsNaN(planePoint.z) &&
                            Mathf.Abs(surfacePlane  .GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(edgeWorldPlane.GetDistanceToPoint(planePoint)) < kDistanceEpsilon &&
                            Mathf.Abs(axisPlaneZ    .GetDistanceToPoint(planePoint)) < kDistanceEpsilon)
                        {
                            var abs_dist = (planePoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                            if (abs_dist < bestDist)
                            {
                                bestDist = abs_dist;
                                snappedPoint = planePoint;
                                snapState.SnapCause     = SnapSettings.UVGeometryEdges;
                                snapState.SnapPosition  = planePoint;
                                snapState.StartEdge     = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[firstEdge + ((e - firstEdge + polygon.edgeCount - 1) % polygon.edgeCount)].vertexIndex]);
                                snapState.EndEdge       = localToWorldSpace.MultiplyPoint(localVertices[brushMesh.halfEdges[e].vertexIndex]);
                                snapState.SnapGridAxis  = GetSnappedAxi(grid, planePoint);
                                found = true;
                            }
                        }
                    }
                }
            } else
            {
                var prevVertex = localToWorldSpace.MultiplyPoint(localVertices[halfEdges[lastEdge - 1].vertexIndex]);
                for (int e = firstEdge; e < lastEdge; e++)
                {
                    var localPlaneVector = localPlanes[halfEdgePolygonIndices[halfEdges[e].twinIndex]];
                    var edgeLocalPlane   = new Plane(localPlaneVector.xyz, localPlaneVector.w);
                    var edgeWorldPlane   = localToWorldSpace.TransformPlane(edgeLocalPlane);
                    
                    var currVertex      = localToWorldSpace.MultiplyPoint(localVertices[halfEdges[e].vertexIndex]);
                    var closestPoint    = Chisel.Core.MathExtensions.ProjectPointLine(intersectionPoint, prevVertex, currVertex);
                    var abs_dist        = (closestPoint - intersectionPoint).sqrMagnitude * preferenceFactor;
                    
                    if (abs_dist < bestDist)
                    {
                        bestDist = abs_dist;
                        snappedPoint = closestPoint;
                        snapState.SnapCause     = SnapSettings.UVGeometryEdges;
                        snapState.SnapPosition  = snappedPoint;
                        snapState.StartEdge     = prevVertex;
                        snapState.EndEdge       = currVertex;

                        found = true;
                    }

                    prevVertex = currVertex;
                }
            }
            return found;
        }

        static bool SelectedSnapIntersection(Vector2 mousePosition, Vector3 originalIntersectionPoint, out SurfaceReference surfaceReference, out Vector3 worldIntersectionPoint, ref UVSnapState snapState)
        {
            var bestDist = float.PositiveInfinity;

            worldIntersectionPoint = default;
            surfaceReference = null;

            foreach (var selectedSurface in ChiselSurfaceSelectionManager.Selection)
            {
                if (!selectedSurface.WorldPlane.HasValue)
                    continue;
                if (GetCurrentWorldClick(selectedSurface.WorldPlane.Value, mousePosition, out Vector3 currentWorldIntersection))
                {
                    currentWorldIntersection = SnapIntersection(currentWorldIntersection, selectedSurface, out s_PointHasSnapped, ref snapState);
                    if (s_PointHasSnapped)
                    {
                        var dist = (originalIntersectionPoint - currentWorldIntersection).sqrMagnitude;
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            worldIntersectionPoint = currentWorldIntersection;
                            surfaceReference = selectedSurface;
                        }
                    }
                }
            }
            return surfaceReference != null;
        }


        static Vector3 SnapIntersection(Vector3 intersectionPoint, SurfaceReference surfaceReference, out bool haveWeSnapped, ref UVSnapState snapState)
        {
            if (surfaceReference == null)
            {
                haveWeSnapped = false;
                return intersectionPoint;
            }

            var bestDist			= float.PositiveInfinity;
            var snappedPoint		= intersectionPoint;
            var handleSize          = HandleUtility.GetHandleSize(intersectionPoint);
            // When holding V we force to ONLY and ALWAYS snap against vertices
            var snapSettings        = s_ForceVertexSnapping ? SnapSettings.UVGeometryVertices : CurrentSnapSettings;

            // snap to edges of surface that are closest to the intersection point
            SnapSurfaceEdges(snapSettings, surfaceReference, intersectionPoint, 1.25f, ref snappedPoint, ref bestDist, ref snapState);

            // Snap to closest point on grid
            SnapGridIntersection(snapSettings, surfaceReference, intersectionPoint, 1.5f, ref snappedPoint, ref bestDist, ref snapState);

            // snap to vertices of surface that are closest to the intersection point
            SnapSurfaceVertices(snapSettings, surfaceReference, intersectionPoint, 0.5f, ref snappedPoint, ref bestDist, ref snapState);
            SnapSurfaceVertices(snapSettings, surfaceReference, snappedPoint, 0.5f, ref snappedPoint, ref bestDist, ref snapState);


            var gridSnappingenabled = (CurrentSnapSettings & SnapSettings.UVGeometryGrid) != SnapSettings.None;
            var minSnapDistance     = (s_ForceVertexSnapping || gridSnappingenabled) ? float.PositiveInfinity : (handleSize * kMinSnapDistance);

            if (bestDist < minSnapDistance)
            {
                haveWeSnapped = true;
                intersectionPoint = snappedPoint;
            } else
            {
                snapState.SnapCause = SnapSettings.None;
                haveWeSnapped = false;
            }

            return intersectionPoint;
        }

        internal static float SnapAngle(float rotatedAngle)
        {
            if (!Snapping.RotateSnappingActive)
                return rotatedAngle;
            return ((int)(rotatedAngle / Snapping.RotateSnappingStep)) * Snapping.RotateSnappingStep;
        }

        #endregion

        
        #region Tool Base
        static bool CanEnableTool(int id)
        {
            // Is another control enabled at the moment?
            if (GUIUtility.hotControl != 0)
                return false;
                        
            var evt = Event.current;
            // Is our tool currently the control nearest to the mouse?
            if ((UnityEditor.HandleUtility.nearestControl != id || evt.button != 0) &&
                (GUIUtility.keyboardControl != id || evt.button != 2))
                return false;
            return true;
        }

        internal static bool IsToolEnabled(int id)
        {
            // Is our control enabled at the moment?
            return GUIUtility.hotControl == id;
        }


        static void EnableTool(int id)
        {
            EditorGUIUtility.SetWantsMouseJumping(1);   // enable allowing the user to move the mouse over the bounds of the screen
            s_JumpedMousePosition = Event.current.mousePosition;  // remember the current mouse position so we can update it using Event.current.delta, 
                                                                // since mousePosition won't make sense any more when mouse jumping
            GUIUtility.hotControl = GUIUtility.keyboardControl = id; // set our tool as the active control
            Event.current.Use(); // make sure no-one else can use our event


            s_ToolSnapOverrides = SnapSettings.All;
            s_PointHasSnapped = false;
        }

        static void DisableTool()
        {
            EditorGUIUtility.SetWantsMouseJumping(0); // disable allowing the user to move the mouse over the bounds of the screen
            GUIUtility.hotControl = GUIUtility.keyboardControl = 0; // remove the active control so that the user can use another control
            Event.current.Use(); // make sure no-one else can use our event


            s_ToolSnapOverrides = SnapSettings.All;
            s_PointHasSnapped = false;
        }

        static void CancelToolInProgress()
        {
            DisableTool();
            Undo.RevertAllInCurrentGroup();
        }

        //[Shortcut(kToolShotcutName, ChiselKeyboardDefaults.FreeBuilderModeKey, ChiselKeyboardDefaults.FreeBuilderModeModifiers, displayName = kToolShotcutName)]
        //public static void StartGeneratorMode() { ChiselGeneratorManager.GeneratorType = typeof(ChiselExtrudedShapeGeneratorMode); }

        internal const float kMaxControlDistance = 3.0f;

        // Escape, while nothing is being dragged
        internal static void DeselectOnCancel(Event evt)
        {
            if (!ChiselSurfaceSelectionManager.HaveSelection)
                return;
            var release = evt.type == EventType.KeyUp;
            evt.Use();
            if (!release)
                return;
            ChiselSurfaceSelectionManager.DeselectAll();
            GUIUtility.ExitGUI(); // avoids a nullreference exception in sceneview
        }

        // anySurface: a drag can start on any surface, rather than only on a selected one
        internal static bool SurfaceToolBase(int id, Rect dragArea, bool anySurface = false)
        {
            var canDrag = anySurface ? s_HoverSurfaces.Count > 0 : ChiselSurfaceSelectionManager.IsAnySelected(s_HoverSurfaces);

            var evt = Event.current;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                {
                    // Unless something else is closer, make sure our tool is selected
                    HandleUtility.AddControl(id, kMaxControlDistance);
                    break;
                }

                case EventType.KeyDown:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        if (IsToolEnabled(id))
                        {
                            evt.Use();
                            break;
                        }
                        DeselectOnCancel(evt);
                        break;
                    }
                    if (!EditorGUIUtility.editingTextField)
                    {
                        if (evt.keyCode == KeyCode.V)
                        {
                            s_ForceVertexSnapping = true;
                            evt.Use();
                            break;
                        }
                    }
                    break;
                }
                case EventType.KeyUp:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        if (IsToolEnabled(id))
                        {
                            CancelToolInProgress();
                            evt.Use();
                            GUIUtility.ExitGUI(); // avoids a nullreference exception in sceneview
                            break;
                        }
                        DeselectOnCancel(evt);
                        break;
                    }
                    if (s_ForceVertexSnapping && evt.keyCode == KeyCode.V)
                    {
                        s_ForceVertexSnapping = false;
                        if (!EditorGUIUtility.editingTextField)
                            evt.Use();
                        break;
                    }
                    break;
                }

                case EventType.MouseMove:
                {
                    // In case we somehow missed a MouseUp event, we reset this bool
                    MouseIsDown = false;
                    break;
                }
                case EventType.MouseDown:
                {
                    // We can only use a tool when the mouse cursor is inside the draggable scene area
                    if (!dragArea.Contains(evt.mousePosition))
                        return false;

                    if (!canDrag)
                        return false;

                    if (!CanEnableTool(id))
                        break;

                    // We want to be able to tell the difference between dragging and clicking,
                    // so we keep track if we dragged or not. In this case we haven't started dragging yet.
                    ToolIsDragging = false;
                    MouseIsDown = true;

                    EnableTool(id); 
                    break;
                }
                case EventType.MouseUp:
                {
                    if (!IsToolEnabled(id))
                        break;
                    
                    MouseIsDown = false;

                    ToolIsDragging = false;

                    DisableTool();
                    ResetSelection();
                    break;
                }
                case EventType.Repaint:
                {
                    if (canDrag)
                        RenderIntersection();
                    break;
                }
            }
            return true;
        }

        static SurfaceReference     s_StartSurfaceReference;
        static Vector2              s_JumpedMousePosition;

        // The surface the drag started on
        internal static SurfaceReference StartSurfaceReference => s_StartSurfaceReference;

        // The next or previous variation for every selected hotspot surface that has another, from the keyboard
        const string kNextVariationShortcutName     = "Next Hotspot Variation";
        const string kPreviousVariationShortcutName = "Previous Hotspot Variation";
        [Shortcut(ChiselKeyboardDefaults.ShortCutEditModeBase + kNextVariationShortcutName, typeof(SceneView), KeyCode.N, ShortcutModifiers.Alt, displayName = kNextVariationShortcutName)]
        static void NextHotspotVariation() { StepHotspotVariation(1, kNextVariationShortcutName); }

        [Shortcut(ChiselKeyboardDefaults.ShortCutEditModeBase + kPreviousVariationShortcutName, typeof(SceneView), KeyCode.N, ShortcutModifiers.Alt | ShortcutModifiers.Shift, displayName = kPreviousVariationShortcutName)]
        static void PreviousHotspotVariation() { StepHotspotVariation(-1, kPreviousVariationShortcutName); }

        static void StepHotspotVariation(int step, string undoName)
        {
            var selected = ChiselSurfaceSelectionManager.Selection;
            if (selected == null || selected.Count == 0 ||
                !ChiselLockGUI.TryRecord(ChiselSurfaceSelectionManager.SelectedNodes.ToArray(), undoName))
                return;
            // each surface stepped once
            foreach (var surface in ChiselSurfaceSelectionManager.OneFacePerSurface(null))
            {
                if (!IsHotspotMapped(surface))
                    continue;
                var details = surface.SurfaceDetails;
                var generatorSurface = surface.GeneratorSurface;
                var variations = ChiselHotspotGroupEdit.MostVariations(selected.Where(face => face.GeneratorSurface == generatorSurface));
                if (variations >= 0 ? variations <= 1 : details.hotspot.pinnedTile != 0)
                    continue;
                details.hotspot.seed = HotspotTransformGUI.StepSeed(details.hotspot.seed, surface.descriptionIndex, variations, step);
                surface.SurfaceDetails = details;
            }
            ChiselHotspotGroupEdit.Spread(selected.ToList(), undoName);
            if (s_Instance)
                s_Instance.UpdateAllSurfaces();
        }

        // Whether a surface's material maps it with a hotspot layout
        internal static bool IsHotspotMapped(SurfaceReference surface)
        {
            var material = surface?.RenderMaterial;
            var metadata = material != null ? material.GetMetadataOfType<ChiselSurfaceMetadata>() : null;
            return metadata != null && metadata.hotspotLayout != null;
        }

        static bool GridSnapping => (CurrentSnapSettings & SnapSettings.UVGeometryGrid) != SnapSettings.None;

        // How a hotspot mapped surface's repeats lie, as it was last mapped (its section input): the
        // texture's right and up in its model's space, one repeat along each in units, and its pixels; false when it has
        // no repeats to move (a tile fitted once)
        static bool HotspotRepeatsOf(SurfaceReference surface, out Matrix4x4 worldToModel, out Vector3 right, out Vector3 up, out Vector2 period, out Vector2 pixels)
        {
            worldToModel = Matrix4x4.identity; right = up = default; period = pixels = default;
            if (!ChiselHotspotRepeats.TryGetSectionInput(surface, out var input) || input.count != 4 || !(input.pixelsPerUnit > 0))
                return false;
            var across = math.length(input.t1 - input.t0); var along = math.length(input.t2 - input.t0);
            if (input.Repeated)
            {
                // the whole tile a repeat, as many as fit (the last one in part)
                var countX = math.max(1, input.repeatX - 1 + (input.lastRepeat.x > 0 ? input.lastRepeat.x : 1));
                var countY = math.max(1, input.repeatY - 1 + (input.lastRepeat.y > 0 ? input.lastRepeat.y : 1));
                period = new Vector2(math.length(input.f1 - input.f0) / countX, math.length(input.f2 - input.f0) / countY);
                pixels = new Vector2(across, along);
            } else
            {
                // a bordered tile's interior, repeated at the tile's density (HotspotSections.BuildInteriorRepeats)
                if (!(input.border > 0))
                    return false;
                pixels = new Vector2(math.max(1, across - 2 * input.border), math.max(1, along - 2 * input.border));
                period = pixels / input.pixelsPerUnit;
            }
            worldToModel = ChiselNodeHierarchyManager.FindModelTransformMatrixOfTransform(surface.node.transform).inverse;
            right = (Vector3)input.right;
            up    = (Vector3)input.up;
            return period.x > 0 && period.y > 0;
        }

        // A hotspot surface's texture moved along with the mouse (its offset, in repeats), to whole texels when snapping
        internal static void MoveHotspot(SurfaceReference surface, int index, Vector3 worldTranslation)
        {
            if (!HotspotRepeatsOf(surface, out var worldToModel, out var right, out var up, out var period, out var pixels))
                return;
            var details = surface.SurfaceDetails;
            var offset  = DraggedHotspotOffset(s_SelectedHotspots[index].offset, worldToModel.MultiplyVector(worldTranslation), right, up, period, pixels);
            details.hotspot.offset = offset - math.floor(offset);
            surface.SurfaceDetails = details;
            ChiselHotspotGroupEdit.Spread(new[] { surface }, "Move Hotspot");
        }

        // A hotspot texture's offset after a drag (in repeats, not wrapped round): with the mouse, to whole texels when
        // snapping. translation: in its model's space
        static float2 DraggedHotspotOffset(float2 startOffset, Vector3 translation, Vector3 right, Vector3 up, Vector2 period, Vector2 pixels)
        {
            var offset = startOffset - new float2(Vector3.Dot(translation, right) / period.x, Vector3.Dot(translation, up) / period.y);
            if (GridSnapping)
                offset = math.round(offset * (float2)pixels) / (float2)pixels;
            return offset;
        }

        // The normal, in the world, of the side a surface is drawn on: a room's walls are seen from behind their plane
        internal static Vector3? DrawnNormal(SurfaceReference surface)
        {
            var plane = surface.WorldPlane;
            if (!plane.HasValue)
                return null;
            return ChiselTextureLock.IsDrawnTurned(surface) ? -plane.Value.normal : plane.Value.normal;
        }

        // A hotspot surface's texture turned along with the mouse (degrees, about the drag plane's normal)
        internal static void RotateHotspot(SurfaceReference surface, int index, Vector3 worldNormal, float degrees)
        {
            var start   = s_SelectedHotspots[index];
            var details = surface.SurfaceDetails;
            // its rotation is counter-clockwise as the surface is seen, also mirrored: a negative turn about the normal of
            // the side it is drawn on
            var normal  = DrawnNormal(surface);
            var facing  = normal.HasValue && Vector3.Dot(normal.Value, worldNormal) < 0 ? -1 : 1;
            var rotation = start.rotation - degrees * facing;
            details.hotspot.rotation = rotation - 360 * Mathf.Floor(rotation / 360);
            surface.SurfaceDetails = details;
            ChiselHotspotGroupEdit.Spread(new[] { surface }, "Rotate Hotspot");
        }

        // A hotspot surface's texture scaled along with the mouse (its density the other way round), to powers of two
        // when snapping. squaredScale: the start's distance from the center over the mouse's, squared (as the UV Scale
        // tool measures it)
        internal static void ScaleHotspot(SurfaceReference surface, int index, float squaredScale)
        {
            if (!(squaredScale > 0) || float.IsInfinity(squaredScale))
                return;
            var start   = s_SelectedHotspots[index];
            var details = surface.SurfaceDetails;
            var density = Mathf.Clamp(start.Density * Mathf.Sqrt(squaredScale), 1.0f / 64, 64);
            if (Snapping.ScaleSnappingActive)
                density = Mathf.Pow(2, Mathf.Round(Mathf.Log(density, 2)));
            details.hotspot.density = density;
            surface.SurfaceDetails = details;
            ChiselHotspotGroupEdit.Spread(new[] { surface }, "Scale Hotspot");
        }

        internal static Plane       s_WorldDragPlane;
        internal static Plane       s_WorldProjectionPlane;
        internal static Vector3		s_WorldStartPosition;
        internal static Vector3		s_WorldIntersection;
        internal static Vector3     s_WorldDragDeltaVector;
        
        internal static ChiselNodeComponent[]	s_SelectedNodes;
        internal static UVMatrix[]			    s_SelectedUVMatrices;
        internal static SurfaceReference[]	    s_SelectedSurfaceReferences;
        internal static HotspotSurface[]        s_SelectedHotspots;     // the hotspot settings each had when the drag started

        internal static bool StartToolDragging()
        {
            s_JumpedMousePosition += Event.current.delta;
            Event.current.Use();
            if (ToolIsDragging)
            {
                UpdateDragVector();
                return false;
            }

            // We set ToolIsDragging to true to be able to tell the difference between dragging and clicking
            ToolIsDragging = true;

            // Find the intersecting surfaces
            s_StartSurfaceReference           = s_HoverSurfaceReference;

            // measured on the face dragged for its own surface
            RememberSelectedSurfaces(s_StartSurfaceReference);

            // Find the intersection point/plane in model space
            s_WorldStartPosition	 = s_HoverIntersection.Value.worldPlaneIntersection;
            s_WorldProjectionPlane = s_HoverIntersection.Value.worldPlane;
            s_WorldIntersection    = s_WorldStartPosition;

            // more accurate for small movements
            s_WorldDragPlane		= s_WorldProjectionPlane;

			//worldDragPlane	= new Plane(Camera.current.transform.forward, worldStartPosition); 

			UpdateDragVector();
            return true;
        }

        // What the selected surfaces are like before a tool changes them, each once, on one of its faces
        // (ChiselSurfaceSelectionManager.OneFacePerSurface)
        static void RememberSelectedSurfaces(SurfaceReference preferred, Func<SurfaceReference, float> preference = null)
        {
            s_SelectedSurfaceReferences	    = ChiselSurfaceSelectionManager.OneFacePerSurface(preferred, preference).ToArray();

            // We need all the nodes for all the surfaces we're moving, so that we can record them for an undo
            s_SelectedNodes                   = ChiselSurfaceSelectionManager.SelectedNodes.ToArray();

            // We copy all the original surface uvMatrices, so we always apply rotations and transformations relatively to the original
            // This makes it easier to recover from edge cases and makes it more accurate, floating point wise.
            s_SelectedUVMatrices	 = new UVMatrix[s_SelectedSurfaceReferences.Length];
            s_SelectedHotspots   = new HotspotSurface[s_SelectedSurfaceReferences.Length];
            for (int i = 0; i < s_SelectedSurfaceReferences.Length; i++)
            {
                s_SelectedUVMatrices[i] = s_SelectedSurfaceReferences[i].UV0;
                s_SelectedHotspots[i]   = s_SelectedSurfaceReferences[i].SurfaceDetails.hotspot;
            }
        }

        // Changes the selected surfaces at once, rather than by dragging, each on its face with the highest preference
        internal static bool ChangeSelectedSurfaces(Action change, Func<SurfaceReference, float> preference = null)
        {
            if (ToolIsDragging || !ChiselSurfaceSelectionManager.HaveSelection)
                return false;
            RememberSelectedSurfaces(null, preference);
            try
            {
                change();
            }
            finally
            {
                ResetSelection();
            }
            if (s_Instance)
                s_Instance.UpdateAllSurfaces();
            SceneView.RepaintAll();
            return true;
        }

        private static Vector3 GetCurrentWorldClick(Vector2 mousePosition)
        {
            var startRay = HandleUtility.GUIPointToWorldRay(HandleUtility.WorldToGUIPoint(s_WorldStartPosition));
            var mouseRay = HandleUtility.GUIPointToWorldRay(mousePosition);
            var currentWorldIntersection = ChiselUVMath.DragPoint(s_WorldDragPlane, s_WorldStartPosition, startRay, mouseRay, Camera.current.transform.forward);
            snapState.SnapCause = SnapSettings.None;
            return SnapIntersection(currentWorldIntersection, s_StartSurfaceReference, out s_PointHasSnapped, ref snapState);
        }

        private static bool GetCurrentWorldClick(Plane plane, Vector2 mousePosition, out Vector3 currentWorldIntersection)
        {
            currentWorldIntersection = default;
            var mouseRay = HandleUtility.GUIPointToWorldRay(mousePosition);
            if (!plane.SignedRaycast(mouseRay, out float enter))
                return false;
            currentWorldIntersection = mouseRay.GetPoint(enter);
            return true;
        }

        static void UpdateDragVector()
        {
            s_WorldIntersection = GetCurrentWorldClick(s_JumpedMousePosition);
            var worldSpaceMovement = s_WorldIntersection - s_WorldStartPosition;

            MathExtensions.CalculateTangents(s_WorldDragPlane.normal, out var tangent, out var binormal);

            var deltaVector = tangent  * Vector3.Dot(tangent,  worldSpaceMovement) +
                              binormal * Vector3.Dot(binormal, worldSpaceMovement);

            s_WorldDragDeltaVector = deltaVector;
        }
        #endregion        
        
        
        #region Selection
        // The surfaces under the mouse, lit up as ChiselSurfaceSelectionManager.SetHovering has it; true when they changed
        internal static bool UpdateSurfaceHover(Rect dragArea, SelectionType selectionType)
        {
            bool repaint = false;

            var evt = Event.current;
            if (evt.type == EventType.MouseMove ||
                evt.type == EventType.MouseDown)
            {
                if (UpdateHoverSurfaces(evt.mousePosition, dragArea, selectionType, true))
                    repaint = true;
                
                if (!InEditCameraMode)
                    return repaint;
            }

            if (InEditCameraMode && !ToolIsDragging)
            {
                if (MouseIsDown) 
                    ChiselOutlineRenderer.VisualizationMode = VisualizationMode.None;
                else
                    ChiselOutlineRenderer.VisualizationMode = VisualizationMode.Surface | VisualizationMode.Outline;
            } else
                ChiselOutlineRenderer.VisualizationMode = VisualizationMode.None;

            return repaint;
        }

        static void ResetSelection()
        {
            s_HoverIntersection = null;
            s_HoverSurfaceReference = null;
            s_SelectedSurfaceReferences = null;
            s_SelectedNodes = null;
            s_SelectedUVMatrices = null;
        }
        #endregion

        #region Hover Surfaces
        static ChiselIntersection? s_HoverIntersection;
        static SurfaceReference s_HoverSurfaceReference;

        readonly static HashSet<SurfaceReference> s_HoverSurfaces = new();
        internal static HashSet<SurfaceReference> HoverSurfaces => s_HoverSurfaces;

        internal static void RenderIntersectionPoint()
        {
            RenderIntersectionPoint(ChiselUVToolCommon.s_WorldIntersection);
        }

        // How far the texture has been dragged along its u and along its v, each measured on the side of its line the
        // other isn't on
        internal static void RenderMovement()
        {
            var index = Array.IndexOf(s_SelectedSurfaceReferences, s_StartSurfaceReference);
            if (index < 0 ||
                !TryGetMovement(s_StartSurfaceReference, s_SelectedHotspots[index].offset, s_WorldDragPlane.normal, s_WorldDragDeltaVector, out var alongU, out var alongV))
                return;
            var corner = s_WorldStartPosition + alongU;
            var showU  = alongU.sqrMagnitude > kDistanceEpsilon * kDistanceEpsilon;
            var showV  = alongV.sqrMagnitude > kDistanceEpsilon * kDistanceEpsilon;
            if (showU)
                Measurements.DrawLength(s_WorldStartPosition, corner, alongU.magnitude, "U", showV ? -alongV : default);
            if (showV)
                Measurements.DrawLength(corner, corner + alongV, alongV.magnitude, "V", showU ? alongU : default);
        }

        // How far a drag moves a surface's texture along its u and its v, in the world (ChiselUVMath.SplitMovement): a
        // hotspot texture as far as it moves, to whole texels when snapping (startOffset: its offset when the drag
        // started); false when the texture can't be moved
        internal static bool TryGetMovement(SurfaceReference surface, float2 startOffset, Vector3 worldNormal, Vector3 movement, out Vector3 alongU, out Vector3 alongV)
        {
            alongU = alongV = default;
            if (surface == null || !surface.node)
                return false;
            if (IsHotspotMapped(surface))
            {
                if (!HotspotRepeatsOf(surface, out var worldToModel, out var right, out var up, out var period, out var pixels))
                    return false;
                var moved = startOffset - DraggedHotspotOffset(startOffset, worldToModel.MultiplyVector(movement), right, up, period, pixels);
                // repeats per unit in the world
                var modelToWorldNormal = worldToModel.transpose;
                var u = modelToWorldNormal.MultiplyVector(right) / period.x;
                var v = modelToWorldNormal.MultiplyVector(up) / period.y;
                return ChiselUVMath.MovementOf(worldNormal, u, v, moved.x, moved.y, out alongU, out alongV);
            }
            var worldToUV = surface.UV0.ToMatrix4x4() * surface.WorldToPlaneSpaceRotation;
            return ChiselUVMath.SplitMovement(movement, worldNormal, worldToUV.GetRow(0), worldToUV.GetRow(1), out alongU, out alongV);
        }

        // What a drag amounts to so far, beside the mouse
        internal static void RenderValue(string text)
        {
            if (s_WorldDragDeltaVector.sqrMagnitude <= kDistanceEpsilon * kDistanceEpsilon)
                return;
            var prevColor = SceneHandles.Color;
            SceneHandles.Color = SceneHandles.StateColor(SceneHandles.MeasureColor);
            Measurements.DrawLabel(s_WorldStartPosition + s_WorldDragDeltaVector, s_WorldDragDeltaVector, 5, text);
            SceneHandles.Color = prevColor;
        }

        static void RenderIntersectionPoint(Vector3 position)
        {
            SceneHandles.RenderBorderedCircle(position, HandleUtility.GetHandleSize(position) * 0.02f);
        }

        internal static void RenderSnapEvent()
        {
            if (snapState.SnapCause == SnapSettings.None)
                return;

            var prevMatrix = Handles.matrix;
            var prevColor = Handles.color;

            Handles.color = Color.white;
            switch (snapState.SnapCause)
            {
                case SnapSettings.UVGeometryEdges:
                {
                    ChiselOutlineRenderer.DrawLine(snapState.StartEdge, snapState.EndEdge, LineMode.NoZTest, 4, 0);
                    break;
                }
                case SnapSettings.UVGeometryVertices:
                {
                    HandleRendering.RenderVertexBox(snapState.SnapPosition);
                    break;
                }
            }
			/*
            if (snapState.SnapGridAxis != SnapAxis.None)
            {
                var grid = Chisel.Editors.Grid.defaultGrid;
                if ((snapState.SnapGridAxis & SnapAxis.X) != SnapAxis.None)
                {
                    var direction = grid.Right * 1000.0f;
                    ChiselOutlineRenderer.DrawLine(snapState.SnapPosition - direction, snapState.SnapPosition + direction, LineMode.NoZTest, 1, 0);
                }
                if ((snapState.SnapGridAxis & SnapAxis.Y) != SnapAxis.None)
                {
                    var direction = grid.Up * 1000.0f;
                    ChiselOutlineRenderer.DrawLine(snapState.SnapPosition - direction, snapState.SnapPosition + direction, LineMode.NoZTest, 1, 0);
                }
                if ((snapState.SnapGridAxis & SnapAxis.Z) != SnapAxis.None)
                {
                    var direction = grid.Forward * 1000.0f;
                    ChiselOutlineRenderer.DrawLine(snapState.SnapPosition - direction, snapState.SnapPosition + direction, LineMode.NoZTest, 1, 0);
                }
            }
            */
			Handles.color = prevColor;
            Handles.matrix = prevMatrix;
        }
        
        static void RenderIntersection()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            if (ToolIsDragging)
                return;

            if (!s_HoverIntersection.HasValue)
                return;

            var position = s_HoverIntersection.Value.worldPlaneIntersection;
            RenderIntersectionPoint(position);
            RenderSnapEvent();
        }


        static bool UpdateHoverSurfaces(Vector2 mousePosition, Rect dragArea, SelectionType selectionType, bool clearHovering)
        {
			var tempSurfaces = ListPool<SurfaceReference>.Get();
			try
            {
                s_HoverIntersection = null;
                s_HoverSurfaceReference = null;

                bool modified = false;
                if (clearHovering || !InEditCameraMode)
                {
                    if (s_HoverSurfaces.Count != 0)
                    {
                        s_HoverSurfaces.Clear();
                        modified = true;
                    }
                }

                if (!dragArea.Contains(mousePosition))
                    return modified;

                if (!InEditCameraMode)
                    return modified;

				if (!ChiselClickSelectionManager.FindSurfaceReferences(mousePosition, false, tempSurfaces, out ChiselIntersection intersection, out SurfaceReference surfaceReference))
                {
                    modified = (s_HoverSurfaces != null) || modified;
                    s_HoverIntersection = null;
                    return modified;
                }

                bool isSurfaceSelected = ChiselSurfaceSelectionManager.IsSelected(surfaceReference);

                if (!float.IsInfinity(intersection.brushIntersection.surfaceIntersection.distance))
                {
                    snapState.SnapCause = SnapSettings.None;
                    if (!isSurfaceSelected && s_ForceVertexSnapping)
                    {
                        if (SelectedSnapIntersection(mousePosition, intersection.worldPlaneIntersection, out surfaceReference, out Vector3 worldIntersectionPoint, ref snapState))
                        {
                            isSurfaceSelected = true;
                            intersection.worldPlane             = surfaceReference.WorldPlane.Value;
                            intersection.worldPlaneIntersection = worldIntersectionPoint;
                            tempSurfaces.Clear();
                            tempSurfaces.Add(surfaceReference);
                        }
                    } else
                        intersection.worldPlaneIntersection = SnapIntersection(intersection.worldPlaneIntersection, surfaceReference, out s_PointHasSnapped, ref snapState);
                }

                if (isSurfaceSelected || !s_ForceVertexSnapping)
                {
                    s_HoverIntersection = intersection;
                    s_HoverSurfaceReference = surfaceReference;

                    if (tempSurfaces.Count == s_HoverSurfaces.Count)
                        modified = !s_HoverSurfaces.ContainsAll(tempSurfaces) || modified;
                    else
                        modified = true;

                    if (tempSurfaces.Count > 0)
                        s_HoverSurfaces.AddRange(tempSurfaces);
                } else
                {
                    modified = true;
                    s_HoverIntersection = null;
                    s_HoverSurfaceReference = null;
                }

                return modified;
            }
            finally
			{
				if (s_ForceVertexSnapping)
                    ChiselSurfaceSelectionManager.SetHovering(selectionType, null);
                else
                    ChiselSurfaceSelectionManager.SetHovering(selectionType, s_HoverSurfaces);
				ListPool<SurfaceReference>.Release(tempSurfaces);
			}
        }
        #endregion
    }
}
