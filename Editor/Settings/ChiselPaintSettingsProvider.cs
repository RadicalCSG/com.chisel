using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
	// The project's paint profiles: a list of the shaders that can be painted, and the modes of the one chosen
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	static class ChiselPaintSettingsGUI
	{
		static readonly GUIContent kExplanation = EditorGUIUtility.TrTextContent(
			"Surfaces drawn with one of these shaders can be painted with the Chisel Paint tool, in its modes. " +
			"The shader shows the paint; Chisel writes it to the vertex attributes the modes name.");
		static readonly GUIContent kAddContent    = EditorGUIUtility.TrTextContent("Add Shader", "Makes surfaces drawn with this shader paintable");
		static readonly GUIContent kRemoveContent = EditorGUIUtility.TrTextContent("Remove", "Surfaces drawn with this shader can't be painted any more (their paint is kept)");
		static readonly GUIContent kModesContent  = EditorGUIUtility.TrTextContent("Modes", "What a surface drawn with the shader can be painted with");

		internal static int s_Selected;
		static UnityEditorInternal.ReorderableList s_ModesList;

		// The modes of the chosen profile: a list with a header, not a foldout
		static UnityEditorInternal.ReorderableList ModesList(SerializedProperty modesProp)
		{
			if (s_ModesList != null && s_ModesList.serializedProperty.propertyPath == modesProp.propertyPath &&
				s_ModesList.serializedProperty.serializedObject == modesProp.serializedObject)
				return s_ModesList;
			s_ModesList = new UnityEditorInternal.ReorderableList(modesProp.serializedObject, modesProp, true, true, true, true)
			{
				drawHeaderCallback    = rect => EditorGUI.LabelField(rect, kModesContent),
				elementHeightCallback = index => EditorGUI.GetPropertyHeight(modesProp.GetArrayElementAtIndex(index), true) + EditorGUIUtility.standardVerticalSpacing,
				drawElementCallback   = (rect, index, active, focused) =>
				{
					rect.xMin  += 10;
					rect.height = EditorGUI.GetPropertyHeight(modesProp.GetArrayElementAtIndex(index), true);
					EditorGUI.PropertyField(rect, modesProp.GetArrayElementAtIndex(index), true);
				}
			};
			return s_ModesList;
		}
		static SerializedObject s_Serialized;

		public static void OnGUI(ChiselPaintSettings settings)
		{
			EditorGUILayout.LabelField(kExplanation, EditorStyles.wordWrappedMiniLabel);
			EditorGUILayout.Space();

			if (s_Serialized == null || s_Serialized.targetObject != settings)
				s_Serialized = new SerializedObject(settings);
			s_Serialized.Update();
			var profilesProp = s_Serialized.FindProperty(nameof(ChiselPaintSettings.profiles));

			var added = (Shader)EditorGUILayout.ObjectField(kAddContent, null, typeof(Shader), false);
			if (added)
			{
				var index = ChiselPaintSettingsProvider.Add(settings, added);
				if (index >= 0)
					s_Selected = index;
				s_Serialized.Update();
			}
			for (int i = 0; i < profilesProp.arraySize; i++)
			{
				var shader = profilesProp.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(ChiselPaintProfile.shader)).objectReferenceValue as Shader;
				using (new EditorGUILayout.HorizontalScope())
				{
					if (GUILayout.Toggle(i == s_Selected, shader ? shader.name : "(no shader)", EditorStyles.toolbarButton))
						s_Selected = i;
					if (GUILayout.Button(kRemoveContent, EditorStyles.miniButton, GUILayout.Width(60)))
					{
						profilesProp.DeleteArrayElementAtIndex(i);
						s_Selected = Mathf.Min(s_Selected, profilesProp.arraySize - 1);
						ChiselEditability.TryApply(s_Serialized);
						ChiselPaintSettings.Changed();
						GUIUtility.ExitGUI();
					}
				}
			}

			EditorGUI.BeginChangeCheck();
			if (s_Selected >= 0 && s_Selected < profilesProp.arraySize)
			{
				EditorGUILayout.Space();
				ModesList(profilesProp.GetArrayElementAtIndex(s_Selected).FindPropertyRelative(nameof(ChiselPaintProfile.modes))).DoLayoutList();
			}
			if (EditorGUI.EndChangeCheck())
			{
				ChiselEditability.TryApply(s_Serialized);
				ChiselPaintSettings.Changed();
			}

			if (s_Selected >= 0 && s_Selected < settings.profiles.Count)
			{
				var profile = settings.profiles[s_Selected];
				if (profile.shader != null && settings.Find(profile.shader) != profile)
					EditorGUILayout.HelpBox("Another profile is for this shader too; only the first one is used.", MessageType.Warning);
				if (profile.FindOverlap(out var first, out var second))
					EditorGUILayout.HelpBox($"Modes {first} and {second} both write a component of {profile.modes[first].attribute}: one of them overwrites the other.", MessageType.Warning);
			}

			NotPaintableGUI(settings);
		}

		static readonly GUIContent kNotPaintableContent    = EditorGUIUtility.TrTextContent("Not Paintable", "Shaders that are never painted: materials using them don't ask to be set up as paintable");
		static readonly GUIContent kAddNotPaintableContent = EditorGUIUtility.TrTextContent("Add Shader", "Says this shader is never painted");
		static readonly GUIContent kMaybePaintableContent  = EditorGUIUtility.TrTextContent("Remove", "Materials using this shader ask to be set up as paintable again");

		static void NotPaintableGUI(ChiselPaintSettings settings)
		{
			EditorGUILayout.Space();
			EditorGUILayout.LabelField(kNotPaintableContent, EditorStyles.boldLabel);
			var added = (Shader)EditorGUILayout.ObjectField(kAddNotPaintableContent, null, typeof(Shader), false);
			if (added)
				ChiselPaintSettingsProvider.SetNotPaintable(settings, added, true);
			if (settings.notPaintable == null)
				return;
			for (int i = 0; i < settings.notPaintable.Count; i++)
			{
				var shader = settings.notPaintable[i];
				using (new EditorGUILayout.HorizontalScope())
				{
					EditorGUILayout.LabelField(shader ? shader.name : "(no shader)");
					if (GUILayout.Button(kMaybePaintableContent, EditorStyles.miniButton, GUILayout.Width(60)))
					{
						ChiselPaintSettingsProvider.SetNotPaintable(settings, shader, false);
						GUIUtility.ExitGUI();
					}
				}
			}
		}
	}

	// Project Settings > Chisel > Paint
	class ChiselPaintSettingsProvider : SettingsProvider
	{
		public const string kPath = "Project/Chisel/Paint";

		ChiselPaintSettingsProvider(string path, SettingsScope scope) : base(path, scope) { }

		[SettingsProvider]
		public static SettingsProvider CreatePaintSettingsProvider()
		{
			return new ChiselPaintSettingsProvider(kPath, SettingsScope.Project)
			{
				label    = "Paint",
				keywords = new HashSet<string>(new[] { "chisel", "paint", "vertex", "color", "shader", "profile" })
			};
		}

		// The project's settings, with the package's test shaders in them
		public static ChiselPaintSettings CreateProjectAsset()
		{
			var folder = System.IO.Path.GetDirectoryName(ChiselPaintSettings.kAssetPath).Replace('\\', '/');
			if (!AssetDatabase.IsValidFolder(folder))
				AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
			var settings = ScriptableObject.CreateInstance<ChiselPaintSettings>();
			var color = Shader.Find("Chisel/Test/Paint Color");
			if (color)
				settings.profiles.Add(new ChiselPaintProfile { shader = color, modes = { ChiselPaintMode.Color("Color") } });
			var value = Shader.Find("Chisel/Test/Paint Value");
			if (value)
				settings.profiles.Add(new ChiselPaintProfile { shader = value, modes = { ChiselPaintMode.Value("Value", ChiselPaintAttribute.TexCoord2, ChiselPaintComponents.X) } });
			AssetDatabase.CreateAsset(settings, AssetDatabase.GenerateUniqueAssetPath(ChiselPaintSettings.kAssetPath));
			AssetDatabase.SaveAssetIfDirty(settings);
			ChiselPaintSettings.Project = settings;
			EnsurePreloaded(settings);
			return settings;
		}

		[InitializeOnLoadMethod]
		static void Initialize()
		{
			EditorApplication.delayCall += () => EnsureProjectSettings();
		}

		// A project without paint settings gets them, with the package's paint shaders in them, so those can be
		// painted right away and a player built from the project has the profiles too
		public static ChiselPaintSettings EnsureProjectSettings()
		{
			if (EditorApplication.isPlayingOrWillChangePlaymode)
				return ChiselPaintSettings.Project;
			var settings = ChiselPaintSettings.Project;
			if (!settings)
				settings = CreateProjectAsset();
			if (AddDefaultNotPaintable(settings))
				AssetDatabase.SaveAssetIfDirty(settings);
			EnsurePreloaded(settings);
			return settings;
		}

		public static bool IsPreloaded(ChiselPaintSettings settings) => ChiselPreloadedAssets.Contains(settings);

		/// <summary>Preloads settings, so a player has them; false when Player Settings are locked</summary>
		public static bool EnsurePreloaded(ChiselPaintSettings settings) => ChiselPreloadedAssets.TryAdd(settings);

		// The index of the shader's profile, added when it has none; -1 when the settings are locked
		public static int Add(ChiselPaintSettings settings, Shader shader)
		{
			var index = settings.profiles.FindIndex(profile => profile != null && profile.shader == shader);
			if (index >= 0)
				return index;
			if (!ChiselLockGUI.TryRecord(settings, "Make Shader Paintable"))
				return -1;
			settings.profiles.Add(new ChiselPaintProfile { shader = shader });
			EditorUtility.SetDirty(settings);
			ChiselPaintSettings.Changed();
			return settings.profiles.Count - 1;
		}

		// shaders that are never painted unless said otherwise
		static readonly string[] kDefaultNotPaintable = { "Universal Render Pipeline/Lit" };

		/// <summary>Adds the shaders never painted by default, once for the settings; false when that was done before,
		/// or the settings are locked</summary>
		public static bool AddDefaultNotPaintable(ChiselPaintSettings settings)
		{
			if (!settings || settings.defaultNotPaintableAdded || !ChiselEditability.TryMakeEditable(new Object[] { settings }))
				return false;
			settings.notPaintable ??= new List<Shader>();
			foreach (var name in kDefaultNotPaintable)
			{
				var shader = Shader.Find(name);
				if (shader && !settings.notPaintable.Contains(shader))
					settings.notPaintable.Add(shader);
			}
			settings.defaultNotPaintableAdded = true;
			EditorUtility.SetDirty(settings);
			ChiselPaintSettings.Changed();
			return true;
		}

		/// <summary>Says a shader is never painted, or (notPaintable false) takes that back, undoably</summary>
		public static void SetNotPaintable(ChiselPaintSettings settings, Shader shader, bool notPaintable)
		{
			if (!settings || !shader)
				return;
			settings.notPaintable ??= new List<Shader>();
			if (settings.notPaintable.Contains(shader) == notPaintable ||
				!ChiselLockGUI.TryRecord(settings, notPaintable ? "Shader Not Paintable" : "Shader Maybe Paintable"))
				return;
			if (notPaintable) settings.notPaintable.Add(shader);
			else              settings.notPaintable.Remove(shader);
			EditorUtility.SetDirty(settings);
			ChiselPaintSettings.Changed();
		}

		// Opens the page on the shader's profile, adding one when it has none
		public static void Configure(Shader shader)
		{
			var settings = ChiselPaintSettings.Project;
			if (!settings)
				settings = CreateProjectAsset();
			var index = shader ? Add(settings, shader) : -1;
			if (index >= 0)
				ChiselPaintSettingsGUI.s_Selected = index;
			SettingsService.OpenProjectSettings(kPath);
		}

		public override void OnGUI(string searchContext)
		{
			EditorGUIUtility.labelWidth = 120;
			EditorGUILayout.Space();
			var settings = ChiselPaintSettings.Project;
			if (!settings)
			{
				EditorGUILayout.HelpBox("This project has no paint settings, so no surface can be painted.", MessageType.Info);
				if (GUILayout.Button("Create Paint Settings", GUILayout.Width(200)))
					CreateProjectAsset();
				return;
			}
			using (new ChiselLockGUI.Scope(new Object[] { settings }))
				ChiselPaintSettingsGUI.OnGUI(settings);
		}
	}

	// A build has to carry the profiles, or the player draws no paint
	class ChiselPaintSettingsBuildPreprocess : UnityEditor.Build.IPreprocessBuildWithReport
	{
		public int callbackOrder => 0;

		public void OnPreprocessBuild(UnityEditor.Build.Reporting.BuildReport report)
		{
			var settings = ChiselPaintSettings.Project;
			if (settings && !ChiselPaintSettingsProvider.IsPreloaded(settings))
			{
				if (ChiselPaintSettingsProvider.EnsurePreloaded(settings))
					Debug.LogWarning($"Added the paint settings {AssetDatabase.GetAssetPath(settings)} to the preloaded assets, so the player draws paint", settings);
				else
					Debug.LogWarning($"The paint settings {AssetDatabase.GetAssetPath(settings)} aren't in the preloaded assets and can't be added: {ChiselEditability.FileLockReason(ChiselPreloadedAssets.kPlayerSettingsFile)}. The player draws no paint.", settings);
			}
		}
	}

	[CustomEditor(typeof(ChiselPaintSettings))]
	class ChiselPaintSettingsEditor : ChiselEditorBase
	{
		protected override void OnChiselInspectorGUI()
		{
			var settings = (ChiselPaintSettings)target;
			if (settings != ChiselPaintSettings.Project)
				EditorGUILayout.HelpBox("These aren't the project's paint settings, so nothing uses them.", MessageType.Info);
			if (GUILayout.Button("Open In Project Settings"))
				SettingsService.OpenProjectSettings(ChiselPaintSettingsProvider.kPath);
			ChiselPaintSettingsGUI.OnGUI(settings);
		}
	}
}
