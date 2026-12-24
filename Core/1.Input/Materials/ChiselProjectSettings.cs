using System;

using UnityEngine;

namespace Chisel.Core
{
#if UNITY_EDITOR
	[Serializable]
	[UnityEditor.FilePath(kSettingsFilePath, UnityEditor.FilePathAttribute.Location.ProjectFolder)]
#endif
	public sealed class ChiselProjectSettings
#if UNITY_EDITOR
		: UnityEditor.ScriptableSingleton<ChiselProjectSettings>, IChiselSavedInFile
#else
		: ScriptableObject
#endif
	{
		public const string kMaterialsName    = nameof(materials);
		public const string kContentsListName = nameof(contentsList);

		[SerializeField] private ChiselPipelineMaterialsSet materials;

		// The project's contents list asset. This settings object only exists in the editor; a player gets the
		// list from its preloaded assets instead (see ChiselContentsList.Instance).
		[SerializeField] private ChiselContentsList contentsList;

		// Hotspot mapping's budgets for one surface, where its layout has none of its own (ChiselHotspotLayout.maxRepeats,
		// maxTriangles). A player has no project settings: it takes these defaults.
		public const int kDefaultHotspotMaxRepeats   = 4096;
		public const int kDefaultHotspotMaxTriangles = 65536;
		[SerializeField] private int hotspotMaxRepeats   = kDefaultHotspotMaxRepeats;
		[SerializeField] private int hotspotMaxTriangles = kDefaultHotspotMaxTriangles;
		public static int HotspotMaxRepeats
		{
			get { return instance.hotspotMaxRepeats > 0 ? instance.hotspotMaxRepeats : kDefaultHotspotMaxRepeats; }
			set { instance.hotspotMaxRepeats = Math.Max(1, value); }
		}
		public static int HotspotMaxTriangles
		{
			get { return instance.hotspotMaxTriangles > 0 ? instance.hotspotMaxTriangles : kDefaultHotspotMaxTriangles; }
			set { instance.hotspotMaxTriangles = Math.Max(1, value); }
		}
		// Folders whose materials and decals the surface tools leave out (models, characters, particles), and everything
		// under them; shared by everyone on the project. Paths as the asset database has them, without a trailing slash
		[SerializeField] private System.Collections.Generic.List<string> hiddenFolders = new();
		public static System.Collections.Generic.IReadOnlyList<string> HiddenFolders => instance.hiddenFolders ??= new();

		// A folder path, without a trailing slash and with forward slashes
		static string FolderKey(string path)
		{
			if (string.IsNullOrEmpty(path))
				return string.Empty;
			return path.Replace('\\', '/').TrimEnd('/');
		}

		static bool IsUnder(string path, string folder)
		{
			return path.Length > folder.Length ? path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
											   : string.Equals(path, folder, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Whether a folder or asset is in a hidden folder, or is one</summary>
		public static bool IsHidden(string path)
		{
			var key = FolderKey(path);
			if (key.Length == 0)
				return false;
			foreach (var folder in HiddenFolders)
			{
				if (IsUnder(key, folder))
					return true;
			}
			return false;
		}

		/// <summary>Hides a folder and everything under it; folders hidden under it are then hidden through it. False
		/// when it isn't hidden by this: it was already, or the settings are locked.</summary>
		public static bool HideFolder(string path)
		{
			var key = FolderKey(path);
			if (key.Length == 0 || IsHidden(key) || !RecordChange("Hide Folder"))
				return false;
			var folders = instance.hiddenFolders ??= new();
			folders.RemoveAll(folder => IsUnder(folder, key));
			folders.Add(key);
			folders.Sort(StringComparer.OrdinalIgnoreCase);
			SaveChange();
			return true;
		}

		/// <summary>Shows a hidden folder again; a folder hidden through its parent is shown through its parent. False when
		/// it isn't shown by this: it wasn't hidden itself, or the settings are locked.</summary>
		public static bool UnhideFolder(string path)
		{
			var key = FolderKey(path);
			var folders = instance.hiddenFolders ??= new();
			var index = folders.FindIndex(folder => string.Equals(folder, key, StringComparison.OrdinalIgnoreCase));
			if (index < 0 || !RecordChange("Unhide Folder"))
				return false;
			folders.RemoveAt(index);
			SaveChange();
			return true;
		}

		// the folders hidden by default (Unity's packages, Chisel's debug materials) were added once; after that only the
		// user changes what is hidden
		[SerializeField] private bool defaultHiddenFoldersAdded;

		/// <summary>Hides the folders, once for the project; false when that was done before, or the settings are
		/// locked</summary>
		public static bool AddDefaultHiddenFolders(System.Collections.Generic.IEnumerable<string> paths)
		{
			if (instance.defaultHiddenFoldersAdded ||
				!ChiselEditability.TryMakeEditable(new UnityEngine.Object[] { instance }))
				return false;
			var folders = instance.hiddenFolders ??= new();
			foreach (var path in paths)
			{
				var key = FolderKey(path);
				if (key.Length == 0 || IsHidden(key))
					continue;
				folders.RemoveAll(folder => IsUnder(folder, key));
				folders.Add(key);
			}
			folders.Sort(StringComparer.OrdinalIgnoreCase);
			instance.defaultHiddenFoldersAdded = true;
			SaveChange();
			return true;
		}

		static bool RecordChange(string name) => ChiselEditability.TryRecord(instance, name);

		static void SaveChange()
		{
#if UNITY_EDITOR
			UnityEditor.EditorUtility.SetDirty(instance);
			instance.Save();
#endif
		}

		public static ChiselContentsList ContentsList
		{
			get { return instance.contentsList; }
			set
			{
				if (instance.contentsList == value)
					return;
				instance.contentsList = value;
#if UNITY_EDITOR
				instance.Save();
#endif
			}
		}
		public static ChiselPipelineMaterialsSet Materials
		{
			get
			{
				instance.materials ??= ChiselDefaultMaterials.Defaults?.Copy();
				return instance.materials;
			}
			set { instance.materials = value; }
		}


		public static Material DefaultMaterial                 { get { return DefaultWallMaterial; } }

		public static Material DefaultFloorMaterial		       { get { return Materials.defaultFloorMaterial; } set { Materials.defaultFloorMaterial = value; } }
        public static Material DefaultRiserMaterial		       { get { return Materials.defaultRiserMaterial; } set { Materials.defaultRiserMaterial = value; } }
		public static Material DefaultTreadMaterial		       { get { return Materials.defaultTreadMaterial; } set { Materials.defaultTreadMaterial = value; } }
		// a project's settings saved before these existed have none: they take the package's own
		public static Material DefaultStepNoseMaterial	       { get { return Materials.defaultStepNoseMaterial ? Materials.defaultStepNoseMaterial : ChiselDefaultMaterials.Defaults?.defaultStepNoseMaterial; } set { Materials.defaultStepNoseMaterial = value; } }
		public static Material DefaultStepSidesMaterial	       { get { return Materials.defaultStepSidesMaterial ? Materials.defaultStepSidesMaterial : ChiselDefaultMaterials.Defaults?.defaultStepSidesMaterial; } set { Materials.defaultStepSidesMaterial = value; } }
		public static Material DefaultColumnMaterial	       { get { return Materials.defaultColumnMaterial ? Materials.defaultColumnMaterial : ChiselDefaultMaterials.Defaults?.defaultColumnMaterial; } set { Materials.defaultColumnMaterial = value; } }
		public static Material DefaultTreadBottomMaterial      { get { return Materials.defaultTreadBottomMaterial ? Materials.defaultTreadBottomMaterial : ChiselDefaultMaterials.Defaults?.defaultTreadBottomMaterial; } set { Materials.defaultTreadBottomMaterial = value; } }
		public static Material DefaultWallMaterial		       { get { return Materials.defaultWallMaterial; } set { Materials.defaultWallMaterial = value; } }
		public static PhysicsMaterial DefaultPhysicsMaterial   { get { return Materials.defaultPhysicsMaterial; } set { Materials.defaultPhysicsMaterial = value; } }

		public static Material UserHiddenSurfacesMaterial      { get { return Materials.userHiddenSurfacesMaterial; } set { Materials.userHiddenSurfacesMaterial = value; } }
		public static Material DiscardedSurfacesMaterial	   { get { return Materials.discardedSurfacesMaterial; } set { Materials.discardedSurfacesMaterial = value; } }
		public static Material ShadowCastingSurfacesMaterial   { get { return Materials.shadowCastingSurfacesMaterial; } set { Materials.shadowCastingSurfacesMaterial = value; } }
		public static Material ShadowOnlySurfacesMaterial      { get { return Materials.shadowOnlySurfacesMaterial; } set { Materials.shadowOnlySurfacesMaterial = value; } }
		public static Material ForceShadowOnlySurfacesMaterial { get { return Materials.forceShadowOnlySurfacesMaterial; } set { Materials.forceShadowOnlySurfacesMaterial = value; } }
		public static Material ShadowReceivingSurfacesMaterial { get { return Materials.shadowReceivingSurfacesMaterial; } set { Materials.shadowReceivingSurfacesMaterial = value; } }
		public static Material CollisionSurfacesMaterial       { get { return Materials.collisionSurfacesMaterial; } set { Materials.collisionSurfacesMaterial = value; } }
		public static Material[] DebugVisualizationMaterials   { get { return Materials.DebugVisualizationMaterials; } }

		public void ResetMaterials() 
		{ 
			materials = ChiselDefaultMaterials.Defaults?.Copy();
#if UNITY_EDITOR
			UnityEditor.EditorUtility.SetDirty(this);
#endif
		}

#if UNITY_EDITOR
		/// <summary>Gives each material the settings have none for the package's own: settings saved before a material was
		/// added have none for it. False when there was nothing to fill in, or the settings are locked.</summary>
		public static bool FillEmptyMaterials()
		{
			// not there yet while the package is being imported
			var defaultSet = ChiselDefaultMaterials.DefaultSet;
			if (!defaultSet)
				return false;
			using var settings = new UnityEditor.SerializedObject(instance);
			using var defaults = new UnityEditor.SerializedObject(defaultSet);
			using var material = settings.FindProperty(kMaterialsName);
			using var end      = material.GetEndProperty();
			var filled = false;
			for (var enter = true; material.NextVisible(enter) && !UnityEditor.SerializedProperty.EqualContents(material, end); enter = false)
			{
				// one that was chosen but can't be found, as while it still has to be imported, has an id
				if (material.propertyType != UnityEditor.SerializedPropertyType.ObjectReference || material.objectReferenceEntityIdValue != EntityId.None)
					continue;
				using var own = defaults.FindProperty(nameof(ChiselPipelineMaterialsSetObject.Set) + "." + material.name);
				if (own == null || !own.objectReferenceValue)
					continue;
				material.objectReferenceValue = own.objectReferenceValue;
				filled = true;
			}
			// checked out here: saving writes the settings' file itself, which checks nothing out
			if (!filled || !ChiselEditability.TryMakeEditable(new UnityEngine.Object[] { instance }) ||
				!ChiselEditability.ApplyUnlessLocked(settings))
				return false;
			SaveChange();
			return true;
		}

		public const string kSettingsFilePath = "ProjectSettings/Packages/com.chisel/ChiselSettings.asset";
		string IChiselSavedInFile.SavedInFile => kSettingsFilePath;
		public void Reset() { ResetMaterials(); }
		public void OnValidate() { if (materials == null) { Reset(); } }
		// set while a test changes the settings: the project's file stays as it is
		[NonSerialized] internal bool keepUnsaved;
		// how often it would have been saved meanwhile
		[NonSerialized] internal int  savesHeldBack;
		public void Save()
		{
			if (keepUnsaved)
				savesHeldBack++;
			else
				Save(true);
		}
#else
		private static ChiselProjectSettings s_Instance;

		public static ChiselProjectSettings instance
		{
			get
			{
				if ((UnityEngine.Object)s_Instance == (UnityEngine.Object)null)
				{
					s_Instance = ScriptableObject.CreateInstance<ChiselProjectSettings>();
					s_Instance.hideFlags = HideFlags.DontSave | HideFlags.HideInHierarchy;
					s_Instance.materials ??= ChiselDefaultMaterials.Defaults?.Copy();
				}

				return s_Instance;
			}
		}
#endif
	}
}
