using System;
using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Pool;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public abstract class ChiselNodeEditorBase : ChiselEditorBase
	{
		protected const string kGameObjectMenuPath              = "GameObject/Chisel/";
		protected const int    kGameObjectMenuPriority          = 1;

		// named as Unity's own GameObject menu names what it makes: by what is made, without "Create"
		protected const string kGameObjectMenuModelPath         = kGameObjectMenuPath;
		protected const int    kGameObjectMenuModelPriority     = -5;
		protected const string kGameObjectMenuCompositePath     = kGameObjectMenuPath + "Composite/";
		protected const int    kGameObjectMenuCompositePriority = -4;
		protected const string kGameObjectMenuNodePath          = kGameObjectMenuPath + "Generator/";
		protected const int    kGameObjectMenuNodePriority      = -3;
		internal  const int    kGameObjectMenuDecalPriority     = -2;
		protected const string kGameObjectMenuOperationPath     = kGameObjectMenuPath + "Set Operation/";
		protected const int    kGameObjectMenuOperationPriority = -1;

		const string kDefaultCompositeName = "Composite";

        // Workaround for a Unity issue
        static bool s_DelayedUndoAllChanges = false;
        public static void UndoAllChanges()
        {
            s_DelayedUndoAllChanges = true;
        }

        public static void HandleCancelEvent()
        {
            if (s_DelayedUndoAllChanges)
            {
                s_DelayedUndoAllChanges = false;
                Undo.RevertAllInCurrentGroup();
            }
        }

		internal static void MenuSetOperationTo(MenuCommand menuCommand, CSGOperationType operationType)
        {
            var context     = (menuCommand.context as GameObject);
            var gameObject  = (context == null) ? Selection.activeGameObject : context;
            if (!gameObject)
                return;

            var generator = gameObject.GetComponent<ChiselGeneratorComponent>();
            if (generator && generator.Operation != operationType)
            {
                if (ChiselEditability.TryRecord(generator, "Modified Operation"))
                    generator.Operation = operationType;
            }
            var composite = gameObject.GetComponent<ChiselCompositeComponent>();
            if (composite && composite.Operation != operationType)
            {
                if (ChiselEditability.TryRecord(composite, "Modified Operation"))
                    composite.Operation = operationType;
            }
        }

        static bool MenuValidateSetOperationTo(MenuCommand menuCommand)
        {
            var context     = (menuCommand.context as GameObject);
            var gameObject  = (context == null) ? Selection.activeGameObject : context;
            if (!gameObject)
                return false;

            return gameObject.GetComponent<ChiselGeneratorComponent>() ||
                   gameObject.GetComponent<ChiselCompositeComponent>();
        }


		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Additive), false, kGameObjectMenuOperationPriority)] protected static void SetAdditiveOperation(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Additive); }
		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Additive), true)] protected static bool ValidateAdditiveOperation(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }
		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Subtractive), false, kGameObjectMenuOperationPriority)] protected static void SetSubtractiveOperation(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Subtractive); }
		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Subtractive), true)] protected static bool ValidateSubtractiveOperation(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }
		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Intersecting), false, kGameObjectMenuOperationPriority)] protected static void SetIntersectingOperation(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Intersecting); }
		[MenuItem(kGameObjectMenuOperationPath + nameof(CSGOperationType.Intersecting), true)] protected static bool ValidateIntersectingOperation(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }

		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Additive), false, kGameObjectMenuOperationPriority)] protected static void SetAdditiveOperationContext(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Additive); }
		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Additive), true)] protected static bool ValidateAdditiveOperationContext(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }
		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Subtractive), false, kGameObjectMenuOperationPriority)] protected static void SetSubtractiveOperationContext(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Subtractive); }
		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Subtractive), true)] protected static bool ValidateSubtractiveOperationContext(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }
		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Intersecting), false, kGameObjectMenuOperationPriority)] protected static void SetIntersectingOperationContext(MenuCommand menuCommand) { MenuSetOperationTo(menuCommand, CSGOperationType.Intersecting); }
		[MenuItem("CONTEXT/" + kGameObjectMenuOperationPath + nameof(CSGOperationType.Intersecting), true)] protected static bool ValidateIntersectingOperationContext(MenuCommand menuCommand) { return MenuValidateSetOperationTo(menuCommand); }



        // A node made from the GameObject menu: under the object the menu was used on (a generator's parent, as nothing
        // goes in a generator), else under the active model. A node that ends up outside any model is given a model of its
        // own, which becomes the active one; null when it can't be made
        internal static T MenuCreate<T>(MenuCommand menuCommand, string name) where T : ChiselNodeComponent
        {
            var context         = menuCommand.context as GameObject;
            var typeIsModel     = typeof(T) == typeof(ChiselModelComponent);
            var activeModel     = typeIsModel ? null : ChiselModelManager.Instance.ActiveModel;
            var parentTransform = context ? context.transform : activeModel ? activeModel.transform : null;
            if (parentTransform && parentTransform.GetComponent<ChiselGeneratorComponent>())
                parentTransform = parentTransform.parent;

            var component = parentTransform ? ChiselComponentFactory.Create<T>(name, parentTransform) : ChiselComponentFactory.Create<T>(name);
            if (!component)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(parentTransform));
                return null;
            }

            if (component is ChiselGeneratorComponent generator)
            {
                ChiselActiveMaterial.ApplyTo(generator);
                ChiselDefaultUVScale.ApplyTo(generator);
            }

            var gameObject = component.gameObject;
            GameObjectUtility.SetParentAndAlign(gameObject, parentTransform ? parentTransform.gameObject : null);

            ChiselModelComponent model;
            if (!typeIsModel)
            {
                model = gameObject.GetComponentInParent<ChiselModelComponent>();
                if (!model)
                {
                    // made where the node was just made, so it isn't locked, and in its place
                    var siblingIndex = gameObject.transform.GetSiblingIndex();
                    model = ChiselModelManager.Instance.CreateNewModel(gameObject.transform.parent);
                    if (model)
                    {
                        model.transform.SetSiblingIndex(siblingIndex);
                        MoveTargetsUnderModel(new UnityEngine.Object[] { component }, model);
                    }
                }
            } else
                model = component as ChiselModelComponent;

            // the active model is set before the node is selected, as selecting it would select the model instead
            ChiselModelManager.Instance.ActiveModel = model;
            Selection.activeObject = gameObject;
            return component;
        }

		internal static ChiselCompositeComponent MenuCreateComposite(MenuCommand menuCommand, CSGOperationType operationType)
		{
			var composite = MenuCreate<ChiselCompositeComponent>(menuCommand, $"{operationType} Composite");
			if (composite)
				composite.Operation = operationType;
			return composite;
		}

		[MenuItem(kGameObjectMenuCompositePath + nameof(CSGOperationType.Additive), false, kGameObjectMenuCompositePriority)] protected static void CreateAdditiveComposite(MenuCommand menuCommand) { MenuCreateComposite(menuCommand, CSGOperationType.Additive); }
        [MenuItem(kGameObjectMenuCompositePath + nameof(CSGOperationType.Subtractive), false, kGameObjectMenuCompositePriority)] protected static void CreateSubtractiveComposite(MenuCommand menuCommand) { MenuCreateComposite(menuCommand, CSGOperationType.Subtractive); }
        [MenuItem(kGameObjectMenuCompositePath + nameof(CSGOperationType.Intersecting), false, kGameObjectMenuCompositePriority)] protected static void CreateIntersectingComposite(MenuCommand menuCommand) { MenuCreateComposite(menuCommand, CSGOperationType.Intersecting); }


		protected static bool ValidateEncapsulateInCompositeInternal(GameObject[] gameObjects)
        {
            for (int i = 0; i < gameObjects.Length; i++)
            {
                if (gameObjects[i].GetComponent<ChiselGeneratorComponent>() ||
                    gameObjects[i].GetComponent<ChiselCompositeComponent>())
                    continue;
                return false;
            }
            return true;
        }



        const string kEncapsulateMenuPath = kGameObjectMenuPath + "Encapsulate Selection in Composite";

        [MenuItem(kEncapsulateMenuPath, false, kGameObjectMenuPriority)]
        protected static void EncapsulateInComposite(MenuCommand menuCommand)
        {
            var gameObjects = Selection.gameObjects;

            if (gameObjects == null || gameObjects.Length == 0 ||
                // Workaround for "Unity calls each object in selection individually in menu item"
                menuCommand.context != gameObjects[0])
                return;

            EncapsulateInComposite(gameObjects);
        }

        internal static ChiselCompositeComponent EncapsulateInComposite(GameObject[] gameObjects)
        {
            if (!ValidateEncapsulateInCompositeInternal(gameObjects))
                return null;

            gameObjects = InHierarchyOrder(gameObjects);
            var childTransform      = gameObjects[0].transform;
            var childSiblingIndex   = childTransform.GetSiblingIndex();
            var childParent         = childTransform.parent;

            // what is moved is checked first, so nothing is made when it can't be moved
            var composite = ChiselEditability.TryMakeEditable(gameObjects)
                          ? ChiselComponentFactory.Create<ChiselCompositeComponent>(kDefaultCompositeName, childParent) : null;
            if (!composite)
            {
                ChiselLockGUI.ShowRefused(ChiselLockGUI.LockReason(gameObjects) ?? ChiselEditability.AddLockReason(childParent));
                return null;
            }
            var compositeGameObject = composite.gameObject;
            var compositeTransform  = composite.transform;
            compositeTransform.SetSiblingIndex(childSiblingIndex);

            for (int i = 0; i < gameObjects.Length; i++)
                ChiselEditability.TrySetParent(gameObjects[i].transform, compositeTransform, "Moved GameObject under Composite");

            Selection.activeObject = compositeGameObject;

            // This forces the composite to be opened when we create it
            EditorGUIUtility.PingObject(compositeGameObject);
            for (int i = 0; i < gameObjects.Length; i++)
                EditorGUIUtility.PingObject(gameObjects[i]);
            return composite;
        }

        // The CSG combines nodes in hierarchy order, so objects moved together under a new parent keep that order,
        // whatever order they were selected in
        internal static T[] InHierarchyOrder<T>(T[] objects) where T : UnityEngine.Object
        {
            var sorted = (T[])objects.Clone();
            Array.Sort(sorted, (a, b) => CompareHierarchyOrder(TransformOf(a), TransformOf(b)));
            return sorted;
        }

        static Transform TransformOf(UnityEngine.Object obj)
        {
            if (obj is Component component) return component.transform;
            if (obj is GameObject gameObject) return gameObject.transform;
            return null;
        }

        static int CompareHierarchyOrder(Transform a, Transform b)
        {
            if (a == b) return 0;
            if (!a) return 1;
            if (!b) return -1;
            var sceneOrder = SceneOrder(a.gameObject.scene).CompareTo(SceneOrder(b.gameObject.scene));
            if (sceneOrder != 0)
                return sceneOrder;
            var pathA = SiblingPath(a);
            var pathB = SiblingPath(b);
            for (int i = 0; i < pathA.Count && i < pathB.Count; i++)
            {
                if (pathA[i] != pathB[i])
                    return pathA[i].CompareTo(pathB[i]);
            }
            return pathA.Count.CompareTo(pathB.Count);
        }

        static int SceneOrder(UnityEngine.SceneManagement.Scene scene)
        {
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i) == scene)
                    return i;
            }
            return int.MaxValue;
        }

        // The sibling indices from the root down to the transform
        static List<int> SiblingPath(Transform transform)
        {
            var path = new List<int>();
            for (; transform; transform = transform.parent)
                path.Add(transform.GetSiblingIndex());
            path.Reverse();
            return path;
        }

        internal static ChiselModelComponent CreateModelFor(UnityEngine.Object[] targetObjects)
        {
            targetObjects = InHierarchyOrder(targetObjects);
            var childTransform      = (targetObjects[0] as MonoBehaviour).transform;
            var childSiblingIndex   = childTransform.GetSiblingIndex();
            var childParent         = childTransform.parent;

            // what is moved is checked first, so nothing is made when it can't be moved
            var model = ChiselEditability.TryMakeEditable(targetObjects)
                      ? ChiselModelManager.Instance.CreateNewModel(childParent) : null;
            if (!model)
            {
                ChiselLockGUI.ShowRefused(ChiselLockGUI.LockReason(targetObjects) ?? ChiselEditability.AddLockReason(childParent));
                return null;
            }
            model.transform.SetSiblingIndex(childSiblingIndex);
            MoveTargetsUnderModel(targetObjects, model);
            return model;
        }

        internal static void MoveTargetsUnderModel(UnityEngine.Object[] targetObjects, ChiselModelComponent model)
        {
            targetObjects = InHierarchyOrder(targetObjects);
            var modelTransform  = model.transform;
            var modelGameObject = model.gameObject;
            for (int t = 0; t < targetObjects.Length; t++)
            {
                var targetComponent = (targetObjects[t] as MonoBehaviour);
                var targetTransform = targetComponent.transform;
                ChiselEditability.TrySetParent(targetTransform, modelTransform, "Moved GameObject under Model");
            }

            Selection.activeObject = modelGameObject;
            ChiselModelManager.Instance.ActiveModel = model;

            // This forces the model to be opened when we create it
            EditorGUIUtility.PingObject(modelGameObject);
            for (int t = 0; t < targetObjects.Length; t++)
                EditorGUIUtility.PingObject(targetObjects[t]);
        }

        [MenuItem(kEncapsulateMenuPath, true)]
        protected static bool ValidateEncapsulateInComposite(MenuCommand menuCommand)
        {
            var gameObjects = Selection.gameObjects;
            if (gameObjects == null ||
                gameObjects.Length == 0)
                return false;

            return ValidateEncapsulateInCompositeInternal(gameObjects);
        }

        /// <summary>Whether it has settings to show in the scene view while the Edit Generator tool is in use</summary>
        internal virtual bool HasSceneSettings => false;

        /// <summary>Draws the settings that nothing in the scene view changes, and that what is selected uses as it is now</summary>
        internal virtual void SceneSettingsGUI() { }

        /// <summary>Whether something in the scene view changes a setting: it isn't shown beside it</summary>
        internal virtual bool HasHandle(string setting) => false;

        /// <summary>Whether SceneSettingsGUI shows a setting</summary>
        internal virtual bool ShowsInScene(string setting) => false;
	}

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public abstract class ChiselNodeEditor<T> : ChiselNodeEditorBase
        where T : ChiselNodeComponent
    {
        public virtual Bounds OnGetFrameBounds() { return CalculateBounds(targets); }

        public virtual bool HasFrameBounds()
        {
            if (!target)
                return false;
            return CalculateBounds(targets).size.sqrMagnitude != 0;
        }

        public static Bounds CalculateBounds(UnityEngine.Object[] targets)
        {
            var bounds = new Bounds();
            foreach (var target in targets)
            {
                var node = target as ChiselNodeComponent;
                if (!node)
                    continue;

                node.hierarchyItem.EncapsulateBounds(ref bounds);
            }
            return bounds;
        }

        public static Vector3[] CalculateGridBounds(ChiselNodeComponent[] targetNodes)
        {
            if (targetNodes == null)
                return new[] { Vector3.zero };

            var worldToGridSpace = Grid.ActiveGrid.WorldToGridSpace;
            var gridToWorldSpace = Grid.ActiveGrid.GridToWorldSpace;
            var bounds = new Bounds();
            foreach (var node in targetNodes)
            {
                if (!node)
                    continue;

                node.hierarchyItem.EncapsulateBounds(ref bounds, worldToGridSpace);
            }

            if (bounds.extents.sqrMagnitude == 0)
                return new[] { Vector3.zero };

            var min = bounds.min;
            var max = bounds.max;
            var points = new[]
            {
                Vector3.zero,
                gridToWorldSpace.MultiplyPoint(new Vector3(min.x, min.y, min.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(max.x, min.y, min.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(min.x, max.y, min.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(max.x, max.y, min.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(min.x, min.y, max.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(max.x, min.y, max.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(min.x, max.y, max.z)),
                gridToWorldSpace.MultiplyPoint(new Vector3(max.x, max.y, max.z)),
            };
            
            return points;
        }

        static Vector3[] s_SelectionBoundPoints;
        static bool      s_GridBoundsDirty = true;

        void ResetGridBounds()
        {
            s_GridBoundsDirty = true;
        }

        void UpdateGridBounds()
        {
            if (!s_GridBoundsDirty)
                return;
            s_SelectionBoundPoints = CalculateGridBounds(targetNodes);
            s_GridBoundsDirty = false;
        }

        protected void OnShapeChanged(T generator)
        {
            if (generator != null)
                generator.UpdateGeneratorNodes();
            ResetGridBounds();
        }

        public static void ForceUpdateNodeContents(SerializedObject serializedObject)
        {
            ChiselEditability.TryApply(serializedObject);
            foreach (var target in serializedObject.targetObjects)
            {
                var node = target as ChiselModelComponent;
                if (!node)
                    continue;
#if UNITY_EDITOR
                node.RenderSettings.SetDirty();
#endif
                ChiselNodeHierarchyManager.NotifyContentsModified(node);
                node.SetDirty();
            }
        }

        // This method is used by Component specific classes (e.g. ChiselBoxEditor) 
        // to create a menu Item that creates a gameObject with a specific component (e.g. ChiselBox)
        // Since MenuItems can only be created with attributes, and strings must be constant, 
        // we can only do this from place where we specifically know which component the menu is for.
        protected static void CreateAsGameObjectMenuCommand(MenuCommand menuCommand, string name)
        {
            MenuCreate<T>(menuCommand, name);
        }

        public static bool IsPartOfDefaultModel(UnityEngine.Object[] targetObjects)
        {
            if (targetObjects == null)
                return false;

            for (int i = 0; i < targetObjects.Length; i++)
            {
                ChiselNodeComponent node = targetObjects[i] as ChiselNodeComponent;
                if (Equals(node, null))
                {
                    var gameObject = targetObjects[i] as GameObject;
                    if (gameObject)
                        node = gameObject.GetComponent<ChiselNodeComponent>();
                }
                if (node)
                {
                    if (ChiselModelManager.Instance.IsDefaultModel(node.hierarchyItem.Model))
                        return true;
                }
            }
            return false;
        }


		readonly static string     kDefaultModelContents = "This node is not a child of a model, " +
                                                           "It is recommended that you explicitly add this node to a model.";
		readonly static GUIContent kCreateAndAddToModel  = new("Insert into new model");
		readonly static GUIContent kAddToActiveModel     = new("Move to active model");

        public static void ShowDefaultModelMessage(UnityEngine.Object[] targetObjects)
        {
            if (!IsPartOfDefaultModel(targetObjects))
                return;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.HelpBox(kDefaultModelContents, MessageType.Warning);
            if (GUILayout.Button(kCreateAndAddToModel))
                CreateModelFor(targetObjects);
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            if (activeModel && GUILayout.Button(kAddToActiveModel))
                MoveTargetsUnderModel(targetObjects, activeModel);
            EditorGUILayout.EndVertical();
        }

        public void CheckForTransformationChanges(SerializedObject serializedObject)
        {
            if (Event.current.type == EventType.Layout)
            {
                var modifiedNodes = HashSetPool<ChiselNodeComponent>.Get();
                try
                {
                    modifiedNodes.Clear();
                    foreach (var target in serializedObject.targetObjects)
                    {
                        var node = target as ChiselNodeComponent;
                        if (!node)
                            continue;

                        var transform = node.transform;

                        var curLocalToWorldMatrix = transform.localToWorldMatrix;
                        var oldLocalToWorldMatrix = node.hierarchyItem.LocalToWorldMatrix;
                        if (curLocalToWorldMatrix.m00 != oldLocalToWorldMatrix.m00 ||
                            curLocalToWorldMatrix.m01 != oldLocalToWorldMatrix.m01 ||
                            curLocalToWorldMatrix.m02 != oldLocalToWorldMatrix.m02 ||
                            curLocalToWorldMatrix.m03 != oldLocalToWorldMatrix.m03 ||

                            curLocalToWorldMatrix.m10 != oldLocalToWorldMatrix.m10 ||
                            curLocalToWorldMatrix.m11 != oldLocalToWorldMatrix.m11 ||
                            curLocalToWorldMatrix.m12 != oldLocalToWorldMatrix.m12 ||
                            curLocalToWorldMatrix.m13 != oldLocalToWorldMatrix.m13 ||

                            curLocalToWorldMatrix.m20 != oldLocalToWorldMatrix.m20 ||
                            curLocalToWorldMatrix.m21 != oldLocalToWorldMatrix.m21 ||
                            curLocalToWorldMatrix.m22 != oldLocalToWorldMatrix.m22 ||
                            curLocalToWorldMatrix.m23 != oldLocalToWorldMatrix.m23 //||

                            //curLocalToWorldMatrix.m30 != oldLocalToWorldMatrix.m30 ||
                            //curLocalToWorldMatrix.m31 != oldLocalToWorldMatrix.m31 ||
                            //curLocalToWorldMatrix.m32 != oldLocalToWorldMatrix.m32 ||
                            //curLocalToWorldMatrix.m33 != oldLocalToWorldMatrix.m33
                            )
                        {
                            node.hierarchyItem.LocalToWorldMatrix = curLocalToWorldMatrix;
                            node.hierarchyItem.WorldToLocalMatrix = transform.worldToLocalMatrix;
                            modifiedNodes.Add(node);
                        }
                    }
                    if (modifiedNodes.Count > 0)
                    {
                        ChiselNodeHierarchyManager.NotifyTransformationChanged(modifiedNodes);
                        ResetGridBounds();
                    }
                }
                finally
                {
                    HashSetPool<ChiselNodeComponent>.Release(modifiedNodes);
                }
            }
        }

		// the tooltips start with the button's name, which the button shows where it has room
		const string kConvertToBrushesName    = "Convert to Brushes";
		const string kConvertToBrushName      = "Convert to Brush";
		const string kConvertToBrushesTooltip = kConvertToBrushesName + "\nTurn it into brushes of the same shape, to edit their faces, edges and points. It no longer has its settings then; undo brings them back";
		const string kConvertToBrushTooltip   = kConvertToBrushName + "\nTurn it into a brush of the same shape, to edit its faces, edges and points. It no longer has its settings then; undo brings them back";
		static readonly GUIContent s_ConvertContent = new();

        
        // A button at the start of space, with its name next to its icon when that fits
        internal static void ConvertIntoBrushesButton(Rect space, SerializedObject serializedObject)
        {
            bool singular = false;
            bool multiple = false;
            foreach (var targetObject in serializedObject.targetObjects)
            {
                var node = targetObject as ChiselGeneratorComponent;
                if (!node)
                    continue;
                var topTreeNode = node.TopTreeNode;
                if (!topTreeNode.Valid)
                    continue;
                var count = topTreeNode.Count;
                singular = (count <= 1) || singular;
                multiple = (count > 1) || multiple;
            }
            if (!multiple && !singular)
                return;
            var tooltip = multiple ? kConvertToBrushesTooltip : kConvertToBrushTooltip;
            var image   = ChiselEditorResources.GetIconContent(ChiselIcon.ConvertToBrush, tooltip)[0].image;
            s_ConvertContent.text    = multiple ? kConvertToBrushesName : kConvertToBrushName;
            s_ConvertContent.image   = image;
            s_ConvertContent.tooltip = tooltip;
            using var iconSize = new EditorGUIUtility.IconSizeScope(ToggleFlagsPropertyDrawer.Styles.kIconSize);
            var widthWithName = GUI.skin.button.CalcSize(s_ConvertContent).x;
            if (!ChiselCompositeGUI.TryFitButton(space, widthWithName, out var button, out var withName))
                return;
            if (!withName)
                s_ConvertContent.text = null;
            if (!GUI.Button(button, s_ConvertContent))
                return;

            bool modified = false;
            foreach (var targetObject in serializedObject.targetObjects)
            {
                var node = targetObject as ChiselGeneratorComponent;
                if (!node)
                    continue;

                modified = ConvertToBrushesButton.ConvertToBrushes(node) || modified;
            }

            if (modified)
                EditorGUIUtility.ExitGUI();
        }

        public void ShowInspectorHeader(SerializedProperty operationProp)
        {
            GUILayout.Space(3);
            const float kBottomPadding = 3;
            var rect = EditorGUILayout.GetControlRect(hasLabel: false, height: EditorGUIUtility.singleLineHeight + kBottomPadding);
            rect.yMax -= kBottomPadding;
            ChiselCompositeGUI.ShowOperationChoicesInternal(rect, operationProp, showLabel: true);
            if (typeof(T) != typeof(ChiselBrushComponent))
            {
                // in the field's space after the Operation label, before the operation choices
                const float kGap = 8;
                var space = rect;
                space.xMin += EditorGUIUtility.labelWidth;
                space.xMax -= ChiselCompositeGUI.GetOperationChoicesInternalWidth(showAuto: false) + kGap;
                ConvertIntoBrushesButton(space, serializedObject);
            }
        }

        ChiselNodeComponent[] targetNodes;


        protected virtual void InitInspector()
        {
            targetNodes = new ChiselNodeComponent[targets.Length];
            for (int i = 0; i < targets.Length; i++)
                targetNodes[i] = targets[i] as ChiselNodeComponent;
            ResetGridBounds();

            Grid.GridModified -= OnGridModified;
            Grid.GridModified += OnGridModified;

            ChiselNodeHierarchyManager.NodeHierarchyModified -= OnNodeHierarchyModified;
            ChiselNodeHierarchyManager.NodeHierarchyModified += OnNodeHierarchyModified;
            ChiselNodeHierarchyManager.TransformationChanged -= OnNodeHierarchyModified;
            ChiselNodeHierarchyManager.TransformationChanged += OnNodeHierarchyModified;
        }

        protected virtual void ShutdownInspector()
        {
            Grid.GridModified -= OnGridModified;
            ChiselNodeHierarchyManager.NodeHierarchyModified -= OnNodeHierarchyModified;
            ChiselNodeHierarchyManager.TransformationChanged -= OnNodeHierarchyModified;
        }

        private void OnNodeHierarchyModified()
        {
            ResetGridBounds();
            //Repaint();
        }

        private void OnGridModified()
        {
            ResetGridBounds();
            Repaint();
        }

        protected override void OnChiselInspectorGUI()
        {
            Profiler.BeginSample("OnInspectorGUI");
            CheckForTransformationChanges(serializedObject);
            ShowDefaultModelMessage(serializedObject.targetObjects);
            Profiler.EndSample();
        }

        static SceneHandles.PositionHandleIDs s_HandleIDs = new SceneHandles.PositionHandleIDs();
        static void OnMoveTool()
        {
            // a locked object isn't moved by Chisel, so a selection with one gets no move handle
            if (ChiselLockGUI.LockReason(Selection.transforms) != null)
                return;

            var position = Tools.handlePosition;
            var rotation = Tools.handleRotation;

            EditorGUI.BeginChangeCheck();
            SceneHandles.Initialize(ref s_HandleIDs);
            s_SelectionBoundPoints[0] = position;
            var newPosition = SceneHandles.PositionHandle(ref s_HandleIDs, s_SelectionBoundPoints, position, rotation)[0];
            if (EditorGUI.EndChangeCheck())
            {
                var delta = newPosition - position;
                var transforms = Selection.transforms;
                if (transforms != null && transforms.Length > 0)
                {				
                    MoveTransformsTo(transforms, delta);
                }
            }

            if ((s_HandleIDs.combinedState & ControlState.Hot) == ControlState.Hot)
            {
                var handleSize = UnityEditor.HandleUtility.GetHandleSize(s_HandleIDs.originalPosition);
                SceneHandles.RenderBorderedCircle(s_HandleIDs.originalPosition, handleSize * 0.05f);
                var newHandleSize = UnityEditor.HandleUtility.GetHandleSize(newPosition);
                HandleRendering.DrawCameraAlignedCircle(newPosition, newHandleSize * 0.1f, Color.white, Color.black);
            }
        }

        protected void OnDefaultSceneTools()
        {
            UpdateGridBounds();

            switch (Tools.current)
            {
                case Tool.Move:         Tools.hidden = true; OnMoveTool(); break;
                case Tool.Rotate:       Tools.hidden = false; break;
                case Tool.Scale:        Tools.hidden = false; break;
                case Tool.Rect:         Tools.hidden = false; break;
                case Tool.Transform:    Tools.hidden = false; break;
                default:
                {
                    Tools.hidden = false;
                    break;
                }
            }
        }


        static void MoveTransformsTo(Transform[] transforms, Vector3 delta)
        {
            if (!ChiselEditability.TryRecord(transforms, "Move Transforms"))
                return;
            foreach (var transform in transforms)
                transform.position += delta;
        }

        public virtual void OnSceneGUI()
        {
            if (!target)
                return;

            if (Tools.current != Tool.Custom || !ChiselEditGeneratorTool.IsActive())
            {
                OnDefaultSceneTools();
                return;
            }
        }
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselDefaultGeneratorDetails : IChiselNodeDetails
    {

        public static GUIContent GetHierarchyIcon(CSGOperationType operation, string name)
        {
            return GetIconContent(operation, name)[0];
        }

		internal readonly static ChiselIcon[] kOperationIcons =
            {
                ChiselIcon.Additive,
                ChiselIcon.Subtractive,
                ChiselIcon.Intersecting
            };

		readonly static string[] kOperationStrings =
            {
                nameof(CSGOperationType.Additive),
                nameof(CSGOperationType.Subtractive),
                nameof(CSGOperationType.Intersecting)
            };

		readonly static Dictionary<string, string>[] s_NamesWithOperations =
            {
                new(),// additive
                new(),
                new()
            };

        static string GetOperationName(int typeIndex, string name)
        {
            var namesWithOperation = s_NamesWithOperations[typeIndex];
            if (!namesWithOperation.TryGetValue(name, out var value))
                return $"{kOperationStrings[typeIndex]} {name}";
            return value;
        }

        public static Texture2D[] GetIcons(CSGOperationType operation, string name)
        {
            int typeIndex = (int)operation;
            if (typeIndex < 0 || typeIndex > s_NamesWithOperations.Length)
                typeIndex = 0;
            return ChiselEditorResources.LoadIconImages(kOperationIcons[typeIndex]);
        }

        public static GUIContent[] GetIconContent(CSGOperationType operation, string name)
        {
            int typeIndex = (int)operation;
            if (typeIndex < 0 || typeIndex > s_NamesWithOperations.Length)
                typeIndex = 0;
            return ChiselEditorResources.GetIconContent(kOperationIcons[typeIndex], GetOperationName(typeIndex, name));
        }
        
        public GUIContent GetHierarchyIconForGenericNode(ChiselNodeComponent node)
        {
            var brushGenerator = node as ChiselGeneratorComponent;
            if (brushGenerator != null)
                return GetHierarchyIcon(brushGenerator.Operation, node.ChiselNodeTypeName);

            var generator = node as ChiselGeneratorComponent;
            if (generator == null)
                return GUIContent.none;

            return GetHierarchyIcon(generator.Operation, node.ChiselNodeTypeName);
        }
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public abstract class ChiselGeneratorEditor<T> : ChiselNodeEditor<T>
        where T : ChiselGeneratorComponent
    {
        protected void ResetDefaultInspector()
        {
            definitionSerializedProperty = null;
            children.Clear();
        }

        // Note: name is the same for every generator, but is hidden inside a generic class, hence the use of ChiselBrushDefinition
        const string kDefinitionName = ChiselNodeGeneratorComponent<ChiselBrushDefinition>.kDefinitionName;
        
        readonly ChiselInspectorDrag m_InspectorDrag = new();
        List<SerializedProperty> children = new List<SerializedProperty>();
        SerializedProperty definitionSerializedProperty;
        protected void InitDefaultInspector()
        {
            ResetDefaultInspector();

            var iterator = serializedObject.GetIterator();
            if (iterator.NextVisible(true))
            {
                do
                {
                    if (iterator.name == kDefinitionName)
                        definitionSerializedProperty = iterator.Copy();
                } while (iterator.NextVisible(false));
            }

            if (definitionSerializedProperty == null)
                return;

            iterator = definitionSerializedProperty.Copy();
            if (iterator.NextVisible(true))
            {
                do
                {
                    children.Add(iterator.Copy());
                } while (iterator.NextVisible(false));
            }
        }

        protected void OnDefaultInspector()
        {
            EditorGUI.BeginChangeCheck();
            {
                for (int i = 0; i < children.Count; i++)
                {
                    DefinitionChild(children[i]);
                    if (children[i].name == kSettingsName)
                        AfterSettings();
                }
            }
            if (EditorGUI.EndChangeCheck())
            {
                OnTargetModifiedInInspector();
            }
        }

        // A part of the definition. A shape or path has the shared one it is taken from above it; taken from that, it isn't
        // changed here
        void DefinitionChild(SerializedProperty child)
        {
            if (!SharedField(child.name))
                return;
            using (UnderSharedField(child.name))
                EditorGUILayout.PropertyField(child, true);
        }

        /// <summary>Indents what is drawn in it one level when the part of the definition has its shared field above it,
        /// so it reads as what that field holds</summary>
        protected EditorGUI.IndentLevelScope UnderSharedField(string definitionField) =>
            new(SharedGUI(definitionField) is { } sharedGUI && sharedGUI.CanUse(targets) ? 1 : 0);

        /// <summary>The shared shape or path that a part of the definition is taken from, when it can be. Whether the part
        /// is the generators' own, to be shown</summary>
        protected bool SharedField(string definitionField)
        {
            var sharedGUI = SharedGUI(definitionField);
            if (sharedGUI == null || !sharedGUI.CanUse(targets))
                return true;
            // it changes the generators themselves: what was changed before it in this event goes to them first
            var changed = GUI.changed;
            ChiselEditability.TryApply(serializedObject);
            sharedGUI.Field(targets);
            serializedObject.Update();
            GUI.changed = changed;
            return !sharedGUI.IsShared(targets);
        }

        static ChiselSharedDataGUI SharedGUI(string definitionField) =>
            definitionField == nameof(ChiselExtrudedShapeDefinition.shape) ? ChiselSharedDataGUI.Shape :
            definitionField == nameof(ChiselExtrudedShapeDefinition.path)  ? ChiselSharedDataGUI.Path  : null;

        // Whether a setting ("path.closed") is part of a shape or path that is taken from a shared one
        bool IsTakenFromShared(string setting)
        {
            var dot = setting.IndexOf('.');
            return dot > 0 && SharedGUI(setting.Substring(0, dot)) is { } sharedGUI && sharedGUI.IsShared(targets);
        }

        protected virtual void ResetInspector() { ResetDefaultInspector(); }
        protected override void InitInspector() { base.InitInspector(); InitDefaultInspector(); }


        internal override bool HasSceneSettings => target;

        internal sealed override void SceneSettingsGUI()
        {
            if (!target)
                return;
            using (new ChiselLockGUI.Scope(targets))
            {
                serializedObject.Update();
                m_InspectorDrag.BeginEvent();
                EditorGUI.BeginChangeCheck();
                m_DrawnSettings.Clear();
                OnSceneSettingsGUI();
                if (ShowsContents)
                    ChiselContentsGUI.ShowContentsField(contentsProp);
                ShowInspectorHeader(operationProp);
                if (EditorGUI.EndChangeCheck())
                {
                    OnTargetModifiedInInspector();
                    m_InspectorDrag.Apply(serializedObject, kDefinitionName);
                }
            }
        }

        // The settings, the ones with icons together above the others: an editor lays out the ones it groups first
        protected virtual void OnSceneSettingsGUI() => ChiselIconRows.Group(SceneSettingsLeft);

        // In a group, the settings that aren't laid out yet, in the order they are declared
        protected void SceneSettingsLeft()
        {
            var settings = definitionSerializedProperty?.FindPropertyRelative(kSettingsName);
            if (settings == null)
                return;
            var end = settings.GetEndProperty();
            if (settings.NextVisible(true))
            {
                while (!SerializedProperty.EqualContents(settings, end))
                {
                    if (!m_DrawnSettings.Contains(settings.name) && ShowsInScene(settings.name))
                        ChiselIconRows.PropertyField(settings);
                    if (!settings.NextVisible(false))
                        break;
                }
            }
            AfterSettings();
        }

        // Whether a generator, as it is now, is any different with another value for a setting. The settings their own
        // attributes hide are left out already
        internal virtual bool IsUsed(T generator, string setting) => true;

        internal sealed override bool ShowsInScene(string setting) => !HasHandle(setting) && !IsTakenFromShared(setting) && AnyTarget(generator => IsUsed(generator, setting));

        protected bool AnyTarget(Func<T, bool> predicate)
        {
            foreach (var target in targets)
            {
                if (target is T generator && generator && predicate(generator))
                    return true;
            }
            return false;
        }

        protected void SceneField(string name, GUIContent label = null) => SettingsField(name, label, ShowsInScene(name));

		readonly static ChiselComponentInspectorMessageHandler s_Warnings = new();

        // Settings shown in groups the editor lays out (say each under a picture of what they measure), then the ones left
        // in the order they are declared
        readonly HashSet<string> m_DrawnSettings = new();
        // and the definition's own values beside its settings, shown in a group
        readonly HashSet<string> m_DrawnDefinition = new();
        const string kSettingsName = "settings";

        // What is drawn right after the settings, above the surfaces, that isn't a setting itself
        protected virtual void OnAfterSettingsGUI() { }

        // drawn inside the settings' change check, it changes the generators itself, so it is not counted as their change
        void AfterSettings()
        {
            var changed = GUI.changed;
            OnAfterSettingsGUI();
            GUI.changed = changed;
        }

        // the groups, then the settings not in them
        protected void OnGroupedInspector(Action drawGroups)
        {
            s_Warnings.StartWarnings();
            ChiselMessages.ShowMessages(targets, s_Warnings);
            s_Warnings.EndWarnings();

            m_DrawnSettings.Clear();
            m_DrawnDefinition.Clear();
            EditorGUI.BeginChangeCheck();
            {
                drawGroups();
                for (int i = 0; i < children.Count; i++)
                {
                    if (children[i].name != kSettingsName)
                    {
                        if (!m_DrawnDefinition.Contains(children[i].name))
                            DefinitionChild(children[i]);
                        continue;
                    }
                    var iterator = children[i].Copy();
                    var end      = iterator.GetEndProperty();
                    if (iterator.NextVisible(true))
                    {
                        while (!SerializedProperty.EqualContents(iterator, end))
                        {
                            if (!m_DrawnSettings.Contains(iterator.name))
                                EditorGUILayout.PropertyField(iterator, true);
                            if (!iterator.NextVisible(false))
                                break;
                        }
                    }
                    AfterSettings();
                }
            }
            if (EditorGUI.EndChangeCheck())
                OnTargetModifiedInInspector();
        }

        // one of the settings, in a group; a part of one ("origin.y") is shown with its own label, and the whole is left out
        // of the rest
        protected void SettingsField(string name, GUIContent label = null, bool visible = true)
        {
            // hidden, it's still counted as laid out, so it isn't shown with the ones left
            var dot = name.IndexOf('.');
            m_DrawnSettings.Add(dot < 0 ? name : name.Substring(0, dot));
            var property = SettingsProperty(name);
            if (property == null || !visible)
                return;
            ChiselIconRows.PropertyField(property, label);
        }

        // One of the settings with this label, drawn as a plain value: not by its own drawer, which may hide it or name it
        // for where it's declared rather than where it's shown. choices is the type of an enum whose values have icons, to
        // show those as buttons
        protected void SettingsValueField(string name, GUIContent label, bool visible = true, Type choices = null)
        {
            var dot = name.IndexOf('.');
            m_DrawnSettings.Add(dot < 0 ? name : name.Substring(0, dot));
            var property = SettingsProperty(name);
            if (property == null || !visible)
                return;
            if (ChiselIconRows.AddsIcons && choices == null)
                return;
            EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            switch (property.propertyType)
            {
                case SerializedPropertyType.Float:
                {
                    var value = EditorGUILayout.FloatField(label, property.floatValue);
                    if (EditorGUI.EndChangeCheck())
                        property.floatValue = value;
                    break;
                }
                case SerializedPropertyType.Enum when choices != null:
                    EnumToggleButtonsPropertyDrawer.LayoutField(property, label, choices);
                    EditorGUI.EndChangeCheck();
                    break;
                case SerializedPropertyType.Enum:
                {
                    var names = property.enumDisplayNames;
                    var value = EditorGUILayout.Popup(label, property.enumValueIndex, Array.ConvertAll(names, n => new GUIContent(n)));
                    if (EditorGUI.EndChangeCheck())
                        property.enumValueIndex = value;
                    break;
                }
                default:
                    EditorGUILayout.PropertyField(property, label, true);
                    EditorGUI.EndChangeCheck();
                    break;
            }
            EditorGUI.showMixedValue = false;
        }

        // How big a bounds setting is along one axis, changed by moving its max (or its min, when that's the larger)
        protected void BoundsSizeField(string name, int axis, GUIContent label)
        {
            var dot = name.IndexOf('.');
            m_DrawnSettings.Add(dot < 0 ? name : name.Substring(0, dot));
            var bounds = SettingsProperty(name);
            if (bounds == null)
                return;
            var axisName = axis == 0 ? "x" : axis == 1 ? "y" : "z";
            var min = bounds.FindPropertyRelative("Min." + axisName);
            var max = bounds.FindPropertyRelative("Max." + axisName);
            if (min == null || max == null)
                return;
            EditorGUI.showMixedValue = min.hasMultipleDifferentValues || max.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            var size = EditorGUILayout.FloatField(label, Mathf.Abs(max.floatValue - min.floatValue));
            if (EditorGUI.EndChangeCheck())
            {
                size = Mathf.Max(0, size);
                if (max.floatValue >= min.floatValue) max.floatValue = min.floatValue + size;
                else                                  min.floatValue = max.floatValue + size;
            }
            EditorGUI.showMixedValue = false;
        }

        // A value of the definition itself, beside its settings
        protected void DefinitionField(string name, GUIContent label = null, bool visible = true)
        {
            var dot = name.IndexOf('.');
            m_DrawnDefinition.Add(dot < 0 ? name : name.Substring(0, dot));
            var property = definitionSerializedProperty?.FindPropertyRelative(name);
            if (property == null || !visible)
                return;
            ChiselIconRows.PropertyField(property, label);
        }

        protected SerializedProperty SettingsProperty(string name)
        {
            return definitionSerializedProperty?.FindPropertyRelative(kSettingsName + "." + name);
        }

        // The inspector writes a toggle setting straight into the settings, past the generator's own property, which may
        // do more (and validating it first may undo what that needs): turned off, it is turned off through that property
        // instead. An event changes one setting, so reading the generators back afterwards loses nothing
        protected void TurnOffThroughProperty(string name, Func<T, bool> isOn, Action<T> turnOff)
        {
            var property = SettingsProperty(name);
            if (property == null || property.hasMultipleDifferentValues || property.boolValue)
                return;

            // not applied yet, so the generators still hold what they were
            var turnedOff = false;
            foreach (var target in targets)
            {
                if (target is not T generator || !isOn(generator) ||
                    !ChiselEditability.TryRecord(generator, property.displayName))
                    continue;
                turnOff(generator);
                turnedOff = true;
            }
            if (turnedOff)
                serializedObject.Update();
        }

        const string kSmoothedDescription   = "Smoothed: its faces are shaded as one round surface. Its shape stays the same";
        const string kUnsmoothedDescription = "Unsmoothed: each of its faces is shaded flat, with sharp edges between them. Its shape stays the same";
        static readonly Smoothing[] kSmoothingChoices = { Smoothing.Smoothed, Smoothing.Unsmoothed };
        GUIContent[][] m_SmoothingIcons;

        // Two buttons, Smoothed and Unsmoothed, for how a part's faces meet. They store nothing: what is lit is read from
        // the surfaces' smoothing groups, and neither is lit when those are set by hand (or differ between the selected)
        protected void SmoothingField(GUIContent label, Func<T, Smoothing> get, Action<T, Smoothing> set, bool visible = true)
        {
            if (!visible || ChiselIconRows.SkipsIcons)
                return;
            Smoothing? state = null;
            foreach (var target in targets)
            {
                if (target is not T generator)
                    continue;
                var smoothing = get(generator);
                state = state.HasValue ? SurfaceSmoothing.Combine(state.Value, smoothing) : smoothing;
            }
            if (!state.HasValue)
                return;

            m_SmoothingIcons ??= new[]
            {
                ChiselEditorResources.GetIconContent(ChiselIcon.Smoothed,   kSmoothedDescription),
                ChiselEditorResources.GetIconContent(ChiselIcon.Unsmoothed, kUnsmoothedDescription)
            };
            var chosen = Array.IndexOf(kSmoothingChoices, state.Value);
            if (ChiselIconRows.AddsIcons)
            {
                // it changes the generators itself, so it is not counted as the settings' change
                ChiselIconRows.Add(label, m_SmoothingIcons, (rect, name) =>
                {
                    var changed = GUI.changed;
                    SmoothingButtons(rect, label, chosen, set, name);
                    GUI.changed = changed;
                });
                return;
            }
            SmoothingButtons(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), label), label, chosen, set);
        }

        void SmoothingButtons(Rect rect, GUIContent label, int chosen, Action<T, Smoothing> set, string name = null)
        {
            var clicked = EnumToggleButtonsPropertyDrawer.IconButtons(rect, chosen, m_SmoothingIcons, name);
            if (clicked == chosen || !ChiselLockGUI.TryRecord(targets, label.text))
                return;
            foreach (var target in targets)
            {
                if (target is T generator)
                    set(generator, kSmoothingChoices[clicked]);
            }
            serializedObject.Update();
        }

        // Whether an enum setting is, on all that are selected, one value; or differs between them, so what goes with it
        // is shown too
        protected bool SettingsIs(string name, int value)
        {
            var property = SettingsProperty(name);
            return property != null && (property.hasMultipleDifferentValues || property.enumValueIndex == value);
        }

		protected virtual void OnInspector()
        {
            s_Warnings.StartWarnings();
			ChiselMessages.ShowMessages(targets, s_Warnings);
			s_Warnings.EndWarnings();

			OnDefaultInspector(); 
        }

        protected virtual void OnTargetModifiedInInspector() 
        {
            foreach(var target in targets)
                OnShapeChanged(target as T); 
        }
        protected virtual void OnTargetModifiedInScene(T generator) { OnShapeChanged(generator); }
        protected virtual bool OnGeneratorActive(T generator) { return generator.isActiveAndEnabled; }
        protected virtual void OnGeneratorSelected(T generator) { }
        protected virtual void OnGeneratorDeselected(T generator) { }
        protected abstract void OnScene(IChiselHandles handles, T generator);

        SerializedProperty operationProp;
        SerializedProperty contentsProp;
        void Reset() { operationProp = null; contentsProp = null; ResetInspector(); }
        
        protected virtual void OnUndoRedoPerformed()
        {
            foreach (var target in targets)
            {
                var node = target as T;
                if (node != null)
                    node.UpdateGeneratorNodes();
            }
        }

        private HashSet<UnityEngine.Object> knownTargets = new HashSet<UnityEngine.Object>();
        private HashSet<UnityEngine.Object> validTargets = new HashSet<UnityEngine.Object>();

        void OnDisable()
        {
            UpdateSelection();
            UnityEditor.Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            PreviewTextureManager.CleanUp();
            Reset();
            Tools.hidden = false;

            m_InspectorDrag.End();
            ShutdownInspector();
        }

        void OnEnable()
        {
            if (!target)
            {
                Profiler.BeginSample("Reset");
                Reset();
                Profiler.EndSample();
                return;
            }

            Profiler.BeginSample("Setup");
            UnityEditor.Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            UnityEditor.Undo.undoRedoPerformed += OnUndoRedoPerformed;

            Profiler.BeginSample("FindProperty");
            operationProp = serializedObject.FindProperty(ChiselGeneratorComponent.kOperationFieldName);
            contentsProp  = serializedObject.FindProperty(ChiselGeneratorComponent.kContentsFieldName);
            Profiler.EndSample();
            Profiler.EndSample();

            Profiler.BeginSample("UpdateSelection");
            UpdateSelection();
            Profiler.EndSample();

            Profiler.BeginSample("InitInspector");
            InitInspector();
            Profiler.EndSample();
        }

        void UpdateSelection()
		{
            var foundObjects = HashSetPool<System.Object>.Get();
			var removeTargets = HashSetPool<T>.Get();
			var selectedGameObject = HashSetPool<GameObject>.Get();
			try
            {
                selectedGameObject.Clear();
                foreach (var item in Selection.gameObjects)
                    selectedGameObject.Add(item);
                removeTargets.Clear();
                foundObjects.Clear();
                foreach (var target in targets)
                {
                    if (!target)
                        continue;

                    foundObjects.Add(target);
                    if (!knownTargets.Add(target))
                        continue;

                    var generator = target as T;
                    if (!OnGeneratorActive(generator))
                        continue;

                    OnGeneratorSelected(target as T);
                    validTargets.Add(generator);
                }

                foreach (var knownTarget in knownTargets)
                {
                    if (!foundObjects.Contains(knownTarget))
                    {
                        var removeTarget = target as T;
                        if (validTargets.Contains(removeTarget))
                        {
                            s_Handles.generatorStateLookup.Remove(removeTarget);
                            OnGeneratorDeselected(removeTarget);
                            validTargets.Remove(removeTarget);
                        }
                        removeTargets.Add(removeTarget);
                    }
                    else
                    {
                        var removeTarget = target as T;
                        if (removeTarget == null ||
                            !selectedGameObject.Contains(removeTarget.gameObject))
                        {
                            s_Handles.generatorStateLookup.Remove(removeTarget);
                            OnGeneratorDeselected(removeTarget);
                            validTargets.Remove(removeTarget);
                            removeTargets.Add(removeTarget);
                        }
                    }
                }
                foundObjects.Clear();

                foreach (var removeTarget in removeTargets)
                    knownTargets.Remove(removeTarget);
                selectedGameObject.Clear();
                removeTargets.Clear();
                foundObjects.Clear();
            }
            finally
			{
				HashSetPool<System.Object>.Release(foundObjects);
				HashSetPool<T>.Release(removeTargets);
				HashSetPool<GameObject>.Release(selectedGameObject);

			}
        }

        // whether what the brushes are made of can be picked; things like stairs are always solid
        protected virtual bool ShowsContents => true;

        protected override void OnChiselInspectorGUI()
        {
            if (!target)
                return;
            Profiler.BeginSample("OnInspectorGUI");
            serializedObject.Update();
            m_InspectorDrag.BeginEvent();

            base.OnChiselInspectorGUI();
            try
            {
                EditorGUI.BeginChangeCheck();
                {
                    ShowInspectorHeader(operationProp);
                    if (ShowsContents)
                        ChiselContentsGUI.ShowContentsField(contentsProp);
                    OnInspector();
                }
                if (EditorGUI.EndChangeCheck())
                {
                    m_InspectorDrag.Apply(serializedObject, kDefinitionName);
                }
                ChiselGeneratorMaterialPresets.InspectorGUI(targets);
            }
            catch (ExitGUIException) { }
            catch (Exception ex) { Debug.LogException(ex); }

            if (PreviewTextureManager.Update())
                Repaint();
            Profiler.EndSample();
        }

		readonly static ChiselEditorHandles s_Handles = new();
		readonly static ChiselLockedHandles s_LockedHandles = new(s_Handles);

        // What a locked generator shows in the scene, with handles that show but change nothing: nothing by default
        protected virtual void OnLockedScene(IChiselHandles lockedHandles, T generator) { }

        public override void OnSceneGUI()
        {
            if (!target)
                return;

            var generator = target as T;
            if (Event.current.type == EventType.Repaint && ChiselEditability.IsLocked(generator))
                ChiselLockGUI.SceneLabel(generator.transform.position);

            if (Tools.current != Tool.Custom || !ChiselEditGeneratorTool.IsActive())
            {
                OnDefaultSceneTools();
                return;
            }

            // Skip some events, to prevent scalability issues (when selecting thousands of brushes at the same time)
            // Could happen when doing control-A (select all)
            switch (Event.current.type)
            {
                case EventType.MouseEnterWindow:
                case EventType.MouseLeaveWindow:
                case EventType.Ignore:
                case EventType.Used:
                    return;

                case EventType.MouseDown:
                case EventType.MouseUp:
                case EventType.MouseDrag:
                case EventType.DragExited:
                case EventType.DragPerform:
                case EventType.DragUpdated:
                {
                    // Mouse messages don't make sense when the mouse is not over the current window
                    if (SceneView.currentDrawingSceneView != EditorWindow.mouseOverWindow)
                        return;
                    break;
                }
            }

            var sceneView   = SceneView.currentDrawingSceneView;
            
            // NOTE: allow invalid nodes to be edited to be able to recover from invalid state

            // NOTE: could loop over multiple instances from here, once we support that
            {
                using (new UnityEditor.Handles.DrawingScope(SceneHandles.HandleColor, generator.GlobalTransformation))
                {
                    s_Handles.Start(generator, sceneView);
                    {
                        if (GUIUtility.hotControl == 0)
                        {
                            if (!OnGeneratorActive(generator))
                            {
                                if (validTargets.Contains(generator))
                                {
                                    s_Handles.generatorStateLookup.Remove(generator);
                                    OnGeneratorDeselected(generator);
                                    validTargets.Remove(generator);
                                }
                                return;
                            }
                            if (!validTargets.Contains(generator))
                            {
                                s_Handles.generatorStateLookup.Remove(generator);
                                OnGeneratorDeselected(generator);
                                validTargets.Add(generator);
                            }
                        }

                        if (ChiselEditability.IsLocked(generator))
                        {
                            try { OnLockedScene(s_LockedHandles, generator); }
                            finally { s_Handles.End(); }
                            return;
                        }

                        EditorGUI.BeginChangeCheck();
                        try
                        {
                            OnScene(s_Handles, generator);
                        }
                        finally
                        {
                            if (EditorGUI.EndChangeCheck())
                            {
                                generator.OnValidate();
                                OnTargetModifiedInScene(target as T);
                            }
                            s_Handles.End();
                        }
                    }
                }
            }
        }
    }
}
