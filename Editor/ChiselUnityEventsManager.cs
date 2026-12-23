using System;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Profiling;
using UnityEngine.Pool;
#if !UNITY_2020_2_OR_NEWER
using ToolManager = UnityEditor.EditorTools;
#endif

namespace Chisel.Editors
{

    // Whether scripts compile, and what waits for it, stays the same when play mode is entered without a domain reload
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselUnityEventsManager
    {
        [UnityEditor.InitializeOnLoadMethod]
        [RuntimeInitializeOnLoadMethod]
        public static void Initialize()
        {
            // Note that it's always safer to first unregister an event before 
            // assigning it, since this will avoid double assigning / leaking events 
            // whenever this code is, for whatever reason, run more than once.

            // Update loop
            UnityEditor.EditorApplication.update -= OnEditorApplicationUpdate;
            UnityEditor.EditorApplication.update += OnEditorApplicationUpdate;

            UnityEditor.Compilation.CompilationPipeline.compilationStarted -= OnCompilationStarted;
            UnityEditor.Compilation.CompilationPipeline.compilationStarted += OnCompilationStarted;

            // Called after prefab instances in the scene have been updated.
            UnityEditor.PrefabUtility.prefabInstanceUpdated -= OnPrefabInstanceUpdated;
            UnityEditor.PrefabUtility.prefabInstanceUpdated += OnPrefabInstanceUpdated;

            // Note: the hierarchy window is UI Toolkit based and never raises the hierarchyWindowItem*OnGUI
            // events, so per-row decoration lives in ChiselHierarchyDecorator instead.

            // Triggered when the hierarchy changes
            UnityEditor.EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            UnityEditor.EditorApplication.hierarchyChanged += OnHierarchyChanged;

            // Triggered when currently active/selected item has changed.
            UnityEditor.Selection.selectionChanged -= OnSelectionChanged;
            UnityEditor.Selection.selectionChanged += OnSelectionChanged;

            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;


			// Triggered when changing visibility/picking in hierarchy
			UnityEditor.SceneVisibilityManager.visibilityChanged -= OnVisibilityChanged;
			UnityEditor.SceneVisibilityManager.visibilityChanged += OnVisibilityChanged;

			UnityEditor.SceneVisibilityManager.pickingChanged -= OnPickingChanged;
			UnityEditor.SceneVisibilityManager.pickingChanged += OnPickingChanged;


            // Callback that is triggered after an undo or redo was executed.
            UnityEditor.Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            UnityEditor.Undo.undoRedoPerformed += OnUndoRedoPerformed;

            UnityEditor.Undo.postprocessModifications -= OnPostprocessModifications;
            UnityEditor.Undo.postprocessModifications += OnPostprocessModifications;

            UnityEditor.Undo.willFlushUndoRecord -= OnWillFlushUndoRecord;
            UnityEditor.Undo.willFlushUndoRecord += OnWillFlushUndoRecord;

            // The lightmaps kept for undone edits belong to the bake that made them
            UnityEditor.Lightmapping.bakeCompleted -= ChiselLightmapUVManager.ClearBakedLightmaps;
            UnityEditor.Lightmapping.bakeCompleted += ChiselLightmapUVManager.ClearBakedLightmaps;
            UnityEditor.Lightmapping.lightingDataCleared -= ChiselLightmapUVManager.ClearBakedLightmaps;
            UnityEditor.Lightmapping.lightingDataCleared += ChiselLightmapUVManager.ClearBakedLightmaps;

            UnityEditor.SceneView.beforeSceneGui -= OnBeforeSceneGUI;
            UnityEditor.SceneView.beforeSceneGui += OnBeforeSceneGUI;

            UnityEditor.SceneView.duringSceneGui -= OnDuringSceneGUI;
            UnityEditor.SceneView.duringSceneGui += OnDuringSceneGUI;

			UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
			UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
			
            ToolManager.activeToolChanged -= OnEditModeChanged;
			ToolManager.activeToolChanged += OnEditModeChanged;

			HandleUtility.UnregisterRenderPickingCallback(ChiselSelectionManager.PickingCallback);
			HandleUtility.RegisterRenderPickingCallback(ChiselSelectionManager.PickingCallback);


			// Triggered when currently active/selected item has changed.
			ChiselSurfaceSelectionManager.SelectionChanged -= OnSurfaceSelectionChanged;
            ChiselSurfaceSelectionManager.SelectionChanged += OnSurfaceSelectionChanged;
            ChiselSurfaceSelectionManager.HoverChanged -= OnSurfaceHoverChanged;
            ChiselSurfaceSelectionManager.HoverChanged += OnSurfaceHoverChanged;

            ChiselNodeHierarchyManager.NodeHierarchyModified -= OnNodeHierarchyModified;
            ChiselNodeHierarchyManager.NodeHierarchyModified += OnNodeHierarchyModified;

            ChiselNodeHierarchyManager.TransformationChanged -= OnTransformationChanged;
            ChiselNodeHierarchyManager.TransformationChanged += OnTransformationChanged;

			ChiselModelManager.Instance.PostUpdateModels -= OnPostUpdateModels;
			ChiselModelManager.Instance.PostUpdateModels += OnPostUpdateModels;

			ChiselModelManager.Instance.PostReset -= OnPostResetModels;
			ChiselModelManager.Instance.PostReset += OnPostResetModels;


			//ChiselClickSelectionManager.Instance.OnReset();
			ChiselOutlineRenderer.Instance.OnReset();
        }

		private static void OnHierarchyChanged()
        {
            ChiselNodeHierarchyManager.CheckOrderOfChildNodesModifiedOfNonNodeGameObject();
            ChiselDecalManager.HierarchyChanged();
        }

        private static void OnPickingChanged()
		{
			if (Chisel.Components.ChiselGeneratedObjects.KeepingOutOfPicking)
				return;
			ChiselUnityVisibilityManager.SetDirty();
        }

        private static void OnVisibilityChanged()
		{
			ChiselUnityVisibilityManager.SetDirty();
		}

        private static void OnActiveSceneChanged(Scene prevScene, Scene newScene)
        {
            ChiselModelManager.Instance.OnActiveSceneChanged(prevScene, newScene);
        }

        static void OnTransformationChanged()
        {
            ChiselOutlineRenderer.Instance.OnTransformationChanged();
        }


        static void OnBeforeSceneGUI(SceneView sceneView)
        {
            Profiler.BeginSample("OnBeforeSceneGUI");
            ChiselDrawModes.HandleDrawMode(sceneView);
            // before Unity's rect selection sees the drag
            ChiselBrushMarquee.OnBeforeSceneGUI(sceneView);
            ChiselPointTypeMenu.BeforeSceneGUI(sceneView);
            Profiler.EndSample();
        }

        static void OnDuringSceneGUI(SceneView sceneView)
        {
            Profiler.BeginSample("OnDuringSceneGUI");
            // Workaround where Unity stops redrawing sceneview after a second, which makes hovering over edge visualization stop working
            if (Event.current.type == EventType.MouseMove)
                sceneView.Repaint();

            var prevSkin = GUI.skin;
            GUI.skin = ChiselSceneGUIStyle.GetSceneSkin();
            try
            {
                ChiselSceneGUIStyle.Update();
                ChiselGridSettings.GridOnSceneGUI(sceneView);
                ChiselOutlineRenderer.Instance.OnSceneGUI(sceneView);
                ChiselBrushMarquee.OnDuringSceneGUI(sceneView);

                if (EditorWindow.mouseOverWindow == sceneView || // This helps prevent weird issues with overlapping sceneviews + avoid some performance issues with multiple sceneviews open
                    (Event.current.type != EventType.MouseMove && Event.current.type != EventType.Layout))
                {
                    ChiselDragAndDropManager.Instance.OnSceneGUI(sceneView);
					ChiselRectSelectionManager.OnSceneGUI(sceneView);
                }
            }
            finally
            {
                GUI.skin = prevSkin;
            }
            // after the handles above, which can be nearer the mouse than a point
            ChiselPointTypeMenu.DuringSceneGUI(sceneView);
            Profiler.EndSample();
        }

        private static void OnEditModeChanged()//IChiselToolMode prevEditMode, IChiselToolMode newEditMode)
        {
            ChiselOutlineRenderer.Instance.OnEditModeChanged();
            if (Tools.current != Tool.Custom)
            {
                ChiselGeneratorManager.ActivateTool(null);
            }
            ChiselGeneratorManager.ActivateTool(ChiselGeneratorManager.GeneratorMode);
        }

        private static void OnSelectionChanged()
        {
            //ChiselClickSelectionManager.Instance.OnSelectionChanged();
            ChiselOutlineRenderer.Instance.OnSelectionChanged();
            ChiselEditableOutline.OnSelectionChanged();
        }

        private static void OnSurfaceSelectionChanged()
        {
            ChiselOutlineRenderer.Instance.OnSurfaceSelectionChanged();
        }

        private static void OnSurfaceHoverChanged()
        {
            ChiselOutlineRenderer.Instance.OnSurfaceHoverChanged();
        }


        private static void OnPostUpdateModels()
        {
            ChiselOutlineRenderer.Instance.OnGeneratedMeshesChanged();
            HotspotTilePreviews.OnGeneratedMeshesChanged();
        }

        private static void OnPostResetModels()
        {
            ChiselOutlineRenderer.Instance.OnReset();
        }

        private static void OnNodeHierarchyModified()
        {
            ChiselOutlineRenderer.Instance.OnReset();
        }

        private static void OnPrefabInstanceUpdated(GameObject instance)
        {
            ChiselNodeHierarchyManager.OnPrefabInstanceUpdated(instance);
        }

        // From the start of a script compilation until it is done Burst refuses to compile the jobs of an update, and logs an
        // error for each. The editor's updates wait until then; what changes meanwhile stays queued for the first one after it
        static bool s_ScriptsCompile;
        // an update was skipped since the last one that ran
        static bool s_UpdateWaits;

        internal static void OnCompilationStarted(object context)
        {
            s_ScriptsCompile = true;
            // called after Burst's own, which lets it compile again
            UnityEditor.Compilation.CompilationPipeline.compilationFinished -= OnCompilationFinished;
            UnityEditor.Compilation.CompilationPipeline.compilationFinished += OnCompilationFinished;
        }

        // What waited is built now, before the new scripts are loaded: a model changed back to how it was saved looks like it
        // has the meshes it was saved with after that (ChiselModelManager.HasUpToDateSavedMeshes), also when it has others
        internal static void OnCompilationFinished(object context)
        {
            s_ScriptsCompile = false;
            UpdateWaitingModels();
        }

        static void UpdateWaitingModels()
        {
            if (!s_UpdateWaits)
                return;
            try { UpdateModels(); }
            catch (Exception ex) { Debug.LogException(ex); }
        }

        static void UpdateModels()
        {
            s_UpdateWaits = false;
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
        }

        internal static void OnEditorApplicationUpdate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            try
            {
                var interacting = GUIUtility.hotControl != 0;
                ChiselColliderObjects.DeferBaking = interacting;

                if (s_ScriptsCompile)
                    s_UpdateWaits = true;
                else
                    UpdateModels();
                ChiselNodeEditorBase.HandleCancelEvent();

                if (!interacting && !s_ScriptsCompile)
                    ChiselColliderObjects.FlushDeferredBakes();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        internal static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // the editor's updates stop in play mode, which starts with the meshes as they are now
            if (state == PlayModeStateChange.ExitingEditMode)
                UpdateWaitingModels();

            ChiselNodeHierarchyManager.firstStart = false;

            // OnEditorApplicationUpdate stops running once play mode is entered, so a bake deferred
            // during a drag would never be flushed. Physics has to be correct before play starts.
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                ChiselColliderObjects.DeferBaking = false;
                ChiselColliderObjects.FlushDeferredBakes();
            }
        }



        private static void OnUndoRedoPerformed()
        {
            //ProfileFrame("myLog2");

            //ChiselNodeHierarchyManager.firstStart = false;
            ChiselNodeHierarchyManager.UpdateAllTransformations();
            ChiselModelManager.BuildModelsThatNoLongerMatchTheirMeshes();
            if (ChiselHotspotStore.CheckSettings())
                ChiselProjectSettings.instance.Save();
            ChiselOutlineRenderer.Instance.OnTransformationChanged();
            ChiselOutlineRenderer.OnUndoRedoPerformed();
            // a material's decal settings can be what changed
            ChiselDecalManager.SetDirty();
        }

		private static void OnWillFlushUndoRecord()
        {
            ChiselModelManager.Instance.OnWillFlushUndoRecord();
        }

        private static UnityEditor.UndoPropertyModification[] OnPostprocessModifications(UnityEditor.UndoPropertyModification[] modifications)
        {
            // Note: this is not always properly called 
            //			- when? can't remember? maybe prefab related?

            var modifiedNodes = HashSetPool<ChiselNodeComponent>.Get();
			var processedTransforms = HashSetPool<Transform>.Get();
            var childNodes = ListPool<ChiselNodeComponent>.Get();
			try
            {
                for (int i = 0; i < modifications.Length; i++)
                {
                    var currentValue = modifications[i].currentValue;
                    var transform = currentValue.target as Transform;
                    if (object.Equals(null, transform))
                        continue;

                    if (processedTransforms.Contains(transform))
                        continue;

                    var propertyPath = currentValue.propertyPath;
                    if (!propertyPath.StartsWith("m_Local"))
                        continue;

                    processedTransforms.Add(transform);

                    childNodes.Clear();
                    transform.GetComponentsInChildren<ChiselNodeComponent>(false, childNodes);
                    if (childNodes.Count == 0)
                        continue;
                    if (childNodes[0] is ChiselModelComponent)
                        continue;
                    for (int n = 0; n < childNodes.Count; n++)
                        modifiedNodes.Add(childNodes[n]);
                }
                if (modifiedNodes.Count > 0)
                {
                    ChiselNodeHierarchyManager.NotifyTransformationChanged(modifiedNodes);
                }
                return modifications;
            }
            finally
			{
				HashSetPool<ChiselNodeComponent>.Release(modifiedNodes);
				HashSetPool<Transform>.Release(processedTransforms);
				ListPool<ChiselNodeComponent>.Release(childNodes);
			}
        }
    }

}