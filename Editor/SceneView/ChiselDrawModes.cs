using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Chisel.Components;

using UnityEditor;
using UnityEditor.Build;
#if UNITY_6000_7_OR_NEWER
using UnityEditor.Build.Content;
#else
using UnityEditor.Build.Reporting;
#endif
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	public sealed class ChiselDrawModes
	{
		const string kChiselSection	= "Chisel";

		// The hotspot diagnostic views (ChiselHotspotDiagnosticsView). The helper surfaces are no draw modes: any number of
		// them can be shown at once, in the Chisel View Options toolbar
		internal readonly static (string name, HotspotDiagnosticMode mode)[] kHotspotModes = new[]
		{
			("Hotspot Density",    HotspotDiagnosticMode.Density),
			("Hotspot Anisotropy", HotspotDiagnosticMode.Anisotropy),
			("Hotspot Distortion", HotspotDiagnosticMode.Distortion)
		};
		readonly static HashSet<Camera> s_KnownCameras = new();


		static bool s_Initialized = false;
		static void Initialize()
		{
			if (s_Initialized)
				return;
			s_Initialized = true;
#if !UNITY_7000_0_OR_NEWER
			// the built-in render pipeline; Unity 7 has only scriptable ones
			Camera.onPreCull -= DrawWithCamera;
			Camera.onPreCull += DrawWithCamera;
#endif
			RenderPipelineManager.beginCameraRendering -= CustomOnPostRender;
			RenderPipelineManager.beginCameraRendering += CustomOnPostRender;
		}


		static bool s_DrawModesInitialized = false;
		static void SetupDrawModes()
		{
			if (s_DrawModesInitialized)
				return;

			SceneView.ClearUserDefinedCameraModes();
			foreach (var (name, _) in kHotspotModes)
				SceneView.AddCameraMode(name, kChiselSection);

			s_DrawModesInitialized = true;
		}
		private static void CustomOnPostRender(ScriptableRenderContext context, Camera camera) { DrawWithCamera(camera); }

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void DrawWithCamera(Camera camera)
		{
            if (!camera)
                return;
			Profiler.BeginSample("DrawWithCamera");
			if (s_KnownCameras.Contains(camera))
			{
				Profiler.BeginSample("BeginDrawModeForCamera");
				var drawModeFlags = ChiselUnityVisibilityManager.BeginDrawModeForCamera(camera);
				Profiler.EndSample();
				Profiler.BeginSample("OnRenderModels<drawModeFlags>");
				ChiselModelManager.Instance.OnRenderModels(camera, drawModeFlags);
				Profiler.EndSample();
				Profiler.BeginSample("EndDrawModeForCamera");
				ChiselUnityVisibilityManager.EndDrawModeForCamera();
				Profiler.EndSample();
			} else
			{
				Profiler.BeginSample("OnRenderModels<None>");
				ChiselModelManager.Instance.OnRenderModels(camera, DrawModeFlags.None);
				Profiler.EndSample();
			}
			Profiler.EndSample();
		}

		[InitializeOnLoadMethod]
		static void OnProjectLoadedInEditor()
		{
			SceneManager.sceneLoaded -= OnSceneLoaded;
			SceneManager.sceneLoaded += OnSceneLoaded;
			ChiselModelManager.Instance.PostUpdateModels -= OnPostUpdateModels;
			ChiselModelManager.Instance.PostUpdateModels += OnPostUpdateModels;

			Initialize();
		}

		private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
		{
			ChiselModelManager.Instance.InitializeOnLoad(scene); // <- ensures selection works (rendering partial meshes hides regular meshes)
		}

		private static void OnPostUpdateModels()
		{
			ChiselUnityVisibilityManager.Update(); // <- ensures selection works (rendering partial meshes hides regular meshes)
		}

		/// <summary>The hotspot diagnostic view a Scene view's draw mode shows, Off with any other draw mode</summary>
		internal static HotspotDiagnosticMode HotspotModeOf(SceneView sceneView)
		{
			if (!sceneView)
				return HotspotDiagnosticMode.Off;
			var cameraMode = sceneView.cameraMode;
			if (cameraMode.drawMode != DrawCameraMode.UserDefined || cameraMode.section != kChiselSection)
				return HotspotDiagnosticMode.Off;
			foreach (var (name, mode) in kHotspotModes)
			{
				if (name == cameraMode.name)
					return mode;
			}
			return HotspotDiagnosticMode.Off;
		}

		public static void HandleDrawMode(SceneView sceneView)
		{
			ChiselDrawModes.SetupDrawModes();

			Initialize();

			var camera = sceneView.camera;
			if (camera == null)
				return;

			s_KnownCameras.Add(camera);

			var desiredDrawModeFlags = ChiselEditorSettings.HelperSurfaceFlags;
			var prevDrawMode = ChiselUnityVisibilityManager.GetCameraDrawMode(camera);
			if (prevDrawMode != desiredDrawModeFlags)
			{
				ChiselUnityVisibilityManager.SetCameraDrawMode(camera, desiredDrawModeFlags);
			}
		}
	}

#if UNITY_6000_7_OR_NEWER
	class ChiselDrawModesProcessScene : AssetPostprocessor
	{
		public override uint GetVersion() => 1;

		void OnProcessScene(Scene scene, SceneImportContext context)
		{
			ChiselModelManager.Instance.HideDebugVisualizationSurfaces(scene);
		}
	}
#else
	class ChiselDrawModesProcessScene : IProcessSceneWithReport
	{
		public int callbackOrder => 1;

		public void OnProcessScene(Scene scene, BuildReport report)
		{
			ChiselModelManager.Instance.HideDebugVisualizationSurfaces(scene);
		}
	}
#endif
}