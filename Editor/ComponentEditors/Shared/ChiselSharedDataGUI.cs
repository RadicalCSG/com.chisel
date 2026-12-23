using System;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors
{
    /// <summary>In a generator's inspector: the shared shape or path it uses, and making its own a shared one or a shared
    /// one its own again</summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselSharedDataGUI
    {
        public static readonly ChiselSharedDataGUI Shape = new()
        {
            name          = "Shape",
            sharedType    = typeof(IChiselSharedShape),
            assetType     = typeof(ChiselShapeAsset),
            componentType = typeof(ChiselShapeComponent),
            canUse        = generator => generator is IChiselUsesShape,
            getShared     = generator => ((IChiselUsesShape)generator).SharedShape,
            setShared     = (generator, shared) => ((IChiselUsesShape)generator).SharedShape = shared,
            copyTo        = (generator, shared) => ((IChiselSharedShape)shared).Shape = new Curve2D(((IChiselUsesShape)generator).Shape),
            sharedContent = new("Shared Shape", "The asset or component this shape is taken from. Changing it changes every generator that uses it. None: the shape is this generator's own"),
        };

        public static readonly ChiselSharedDataGUI Path = new()
        {
            name          = "Path",
            sharedType    = typeof(IChiselSharedPath),
            assetType     = typeof(ChiselPathAsset),
            componentType = typeof(ChiselPathComponent),
            canUse        = generator => generator is IChiselUsesPath,
            getShared     = generator => ((IChiselUsesPath)generator).SharedPath,
            setShared     = (generator, shared) => ((IChiselUsesPath)generator).SharedPath = shared,
            copyTo        = (generator, shared) => ((IChiselSharedPath)shared).Path = new ChiselPath(((IChiselUsesPath)generator).Path),
            sharedContent = new("Shared Path", "The asset or component this path is taken from. Changing it changes every generator that uses it. None: the path is this generator's own"),
        };

        static readonly GUIContent kShareContent  = new("Share",  "Share: make a shared one of it, that other generators can use too");
        static readonly GUIContent kUnlinkContent = new("Unlink", "Unlink: give this generator its own copy, that changes by itself");
        static readonly GUIContent kEditContent   = new("Edit in 2D", "Edit in 2D: open the 2D Shape window");
        static readonly GUIContent kAsAsset       = new("As an Asset...");
        static readonly GUIContent kInScene       = new("In the Scene");
        const float kButtonWidth = 60;

        string                 name;
        Type                   sharedType, assetType, componentType;
        Func<Object, bool>     canUse;
        Func<Object, Object>   getShared;
        Action<Object, Object> setShared, copyTo;
        GUIContent             sharedContent;

        /// <summary>Whether these are all generators that can use a shared one</summary>
        public bool CanUse(Object[] generators) => Array.TrueForAll(generators, generator => generator && canUse(generator));

        /// <summary>Whether any of the generators uses a shared one</summary>
        public bool IsShared(Object[] generators) => CanUse(generators) && Array.Exists(generators, generator => getShared(generator));

        /// <summary>The shared one of the generators, with a button to share their own or to unlink them. It changes the
        /// generators itself, with undo</summary>
        public void Field(Object[] generators)
        {
            var shared = getShared(generators[0]);
            var rect   = EditorGUILayout.GetControlRect();
            var button = new Rect(rect.xMax - kButtonWidth, rect.y, kButtonWidth, rect.height);
            rect.width -= kButtonWidth + EditorGUIUtility.standardVerticalSpacing;

            EditorGUI.showMixedValue = Array.Exists(generators, generator => getShared(generator) != shared);
            EditorGUI.BeginChangeCheck();
            var chosen = SharedField(rect, shared, !EditorUtility.IsPersistent(generators[0]));
            if (EditorGUI.EndChangeCheck())
                Use(generators, chosen);
            EditorGUI.showMixedValue = false;

            if (this == Shape)
                EditIn2D(generators);

            if (IsShared(generators))
            {
                if (GUI.Button(button, kUnlinkContent, EditorStyles.miniButton))
                    Use(generators, null);
                return;
            }
            using (new EditorGUI.DisabledScope(generators.Length > 1))
            {
                if (!EditorGUI.DropdownButton(button, kShareContent, FocusType.Passive, EditorStyles.miniPullDown))
                    return;
                var generator = (ChiselGeneratorComponent)generators[0];
                var menu      = new GenericMenu();
                menu.AddItem(kAsAsset, false, () => EditorApplication.delayCall += () => AskAndShareAsAsset(generator));
                if (!EditorUtility.IsPersistent(generator))
                    menu.AddItem(kInScene, false, () => ShareInScene(generator));
                menu.DropDown(button);
            }
        }

        /// <summary>The field itself: what is chosen or dropped in it, shared when nothing is</summary>
        internal Object SharedField(Rect rect, Object shared, bool allowSceneObjects) =>
            EditorGUI.ObjectField(rect, sharedContent, shared, sharedType, allowSceneObjects);

        /// <summary>A button that opens what an object has for a shape in the 2D shape window</summary>
        public static void EditIn2D(Object[] objects)
        {
            var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), GUIContent.none);
            rect.xMin += EditorGUIUtility.labelWidth;
            using (new EditorGUI.DisabledScope(objects.Length > 1))
            {
                if (GUI.Button(rect, kEditContent, EditorStyles.miniButton))
                    ChiselShapeWindow.Open(ChiselShapeWindow.ShapeOf(objects[0]));
            }
        }

        /// <summary>Has generators use a shared one (its GameObject will do), or their own again when shared is null: they
        /// keep what they had of it. False when it is something else, or a generator is locked</summary>
        public bool Use(Object[] generators, Object shared)
        {
            if (shared is GameObject gameObject)
                shared = gameObject.GetComponent(sharedType);
            if (shared && !sharedType.IsInstanceOfType(shared))
                return false;
            if (!ChiselLockGUI.TryRecord(generators, shared ? $"Use Shared {name}" : $"Unlink {name}"))
                return false;
            foreach (var generator in generators)
                setShared(generator, shared);
            return true;
        }

        void AskAndShareAsAsset(ChiselGeneratorComponent generator)
        {
            if (!generator)
                return;
            var path = EditorUtility.SaveFilePanelInProject($"Share {name}", $"{generator.name} {name}", "asset", $"Where to save the shared {name.ToLowerInvariant()}");
            if (!string.IsNullOrEmpty(path))
                ShareAsAsset(generator, path);
        }

        /// <summary>Saves a generator's own as an asset at path, and has the generator use that. Null, with nothing saved,
        /// when the generator is locked</summary>
        public Object ShareAsAsset(ChiselGeneratorComponent generator, string path)
        {
            if (RefusedWhenLocked(generator))
                return null;
            var asset = ScriptableObject.CreateInstance(assetType);
            copyTo(generator, asset);
            AssetDatabase.CreateAsset(asset, path);
            Use(new Object[] { generator }, asset);
            return asset;
        }

        /// <summary>Puts a generator's own in a component on a new GameObject beside it, and has the generator use that.
        /// Null when the generator is locked or nothing can be added there</summary>
        public Object ShareInScene(ChiselGeneratorComponent generator)
        {
            if (!generator || RefusedWhenLocked(generator))
                return null;
            var undoName   = $"Share {name}";
            var transform  = generator.transform;
            var gameObject = ChiselEditability.TryCreateGameObject($"{generator.name} {name}", transform.parent, undoName);
            if (!gameObject)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(transform.parent));
                return null;
            }
            if (!transform.parent && gameObject.scene != generator.gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(gameObject, generator.gameObject.scene);
            gameObject.transform.SetLocalPositionAndRotation(transform.localPosition, transform.localRotation);
            gameObject.transform.localScale = transform.localScale;
            var shared = ChiselEditability.TryAddComponent(gameObject, componentType);
            copyTo(generator, shared);
            Use(new Object[] { generator }, shared);
            Undo.SetCurrentGroupName(undoName);
            return shared;
        }

        static bool RefusedWhenLocked(ChiselGeneratorComponent generator)
        {
            var reason = ChiselEditability.LockReason(generator);
            if (reason == null)
                return false;
            ChiselLockGUI.ShowRefused(reason);
            return true;
        }
    }
}
