using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Chisel.Core
{
    /// <summary>An object saved in a file that isn't an asset, such as a settings singleton in ProjectSettings; the file
    /// decides whether Chisel may change it (<see cref="ChiselEditability"/>)</summary>
    public interface IChiselSavedInFile
    {
        /// <summary>The file, relative to the project folder</summary>
        string SavedInFile { get; }
    }

    /// <summary>
    /// Whether Chisel may change an object, and the one way Chisel records an edit (<see cref="TryRecord(Object, string)"/>,
    /// <see cref="TryApply"/>) or adds, moves or destroys objects (<see cref="TryCreateGameObject"/>,
    /// <see cref="TryAddComponent"/>, <see cref="TrySetParent"/>, <see cref="TryDestroy"/>), or changes a file without an
    /// object (<see cref="TryMakeFilesEditable"/>).
    /// An object is locked when Unity marks it not editable, or when the file it is saved in can't be checked out:
    /// locked in version control, or in a read-only package. That file is the asset itself (for an imported asset, its
    /// meta file), the prefab open in Prefab Mode, or the scene. A file that isn't checked out yet but can be is checked
    /// out by the first edit; when that fails the edit is refused, and the file counts as locked until
    /// <see cref="ForgetFailedCheckouts"/>.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    // failed checkouts stay failed until forgotten, whether or not play mode is entered
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselEditability
    {
        // file -> why checking it out failed
        static readonly Dictionary<string, string> s_FailedCheckouts = new();
        static int s_LocksVersion;

        /// <summary>Changes when a checkout fails or failed ones are forgotten, so what shows locks can tell when to look
        /// again</summary>
        public static int LocksVersion => s_LocksVersion;

        /// <summary>Whether Chisel may not change obj; null and destroyed objects aren't locked</summary>
        public static bool IsLocked(Object obj) => LockReason(obj) != null;

        /// <summary>Why Chisel may not change obj, null when it may</summary>
        public static string LockReason(Object obj)
        {
#if UNITY_EDITOR
            if (!obj)
                return null;
            // the file first: Unity also marks what is in a read-only package as not editable
            var reason = FileLockReason(FileOf(obj));
            if (reason == null && IsMarkedNotEditable(obj))
                reason = "Unity marks it as not editable";
            return reason;
#else
            return null;
#endif
        }

        /// <summary>The file whose version control state decides whether obj can be changed, null when there is none
        /// (an object in a scene that was never saved, for instance)</summary>
        public static string FileOf(Object obj)
        {
#if UNITY_EDITOR
            if (!obj)
                return null;
            if (obj is IChiselSavedInFile saved)
                return saved.SavedInFile;
            if (EditorUtility.IsPersistent(obj))
            {
                var path = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(path))
                    return null;
                return AssetDatabase.IsForeignAsset(obj) ? AssetDatabase.GetTextMetaFilePathFromAssetPath(path) : path;
            }
            var gameObject = obj is Component component ? component.gameObject : obj as GameObject;
            if (!gameObject)
                return null;
            var prefabStage = PrefabStageUtility.GetPrefabStage(gameObject);
            if (prefabStage != null)
                return prefabStage.assetPath;
            var scenePath = gameObject.scene.path;
            return string.IsNullOrEmpty(scenePath) ? null : scenePath;
#else
            return null;
#endif
        }

        /// <summary>Records objects for undo before Chisel changes them, after checking out the files they are saved in
        /// that aren't checked out yet. False, with nothing recorded or checked out, when one of them is missing or locked
        /// or a checkout fails; the edit must then not be made.</summary>
        public static bool TryRecord(Object[] objects, string undoName)
        {
            if (!TryMakeEditable(objects))
                return false;
#if UNITY_EDITOR
            Undo.RecordObjects(objects, undoName);
#endif
            return true;
        }

        /// <summary>As <see cref="TryRecord(Object[], string)"/>, for one object</summary>
        public static bool TryRecord(Object obj, string undoName)
        {
            return TryRecord(new[] { obj }, undoName);
        }

        /// <summary>Checks out the files objects are saved in that aren't checked out yet. False when one of the objects
        /// is missing or locked (then nothing is checked out), or when a checkout fails.</summary>
        public static bool TryMakeEditable(Object[] objects)
        {
            if (objects == null || objects.Length == 0)
                return false;
#if UNITY_EDITOR
            List<string> notCheckedOut = null;
            foreach (var obj in objects)
            {
                if (!obj || IsMarkedNotEditable(obj))
                    return false;
                if (!CollectCheckout(FileOf(obj), ref notCheckedOut))
                    return false;
            }
            return CheckOut(notCheckedOut);
#else
            return true;
#endif
        }

        /// <summary>Checks out the files (relative to the project folder) that aren't checked out yet, for what Chisel
        /// changes in a file other than through an object (an asset's labels in its meta file, Player Settings). False
        /// when one of them is locked (then nothing is checked out) or a checkout fails.</summary>
        public static bool TryMakeFilesEditable(params string[] files)
        {
            if (files == null || files.Length == 0)
                return false;
#if UNITY_EDITOR
            List<string> notCheckedOut = null;
            foreach (var file in files)
            {
                if (string.IsNullOrEmpty(file) || !CollectCheckout(file, ref notCheckedOut))
                    return false;
            }
            return CheckOut(notCheckedOut);
#else
            return true;
#endif
        }

        /// <summary>The file objects added under parent are saved in: parent's, or without a parent the active scene's
        /// (where Unity puts a new GameObject); null when there is none (an unsaved scene)</summary>
        public static string FileToAddTo(Transform parent)
        {
#if UNITY_EDITOR
            if (parent)
                return FileOf(parent);
            var scenePath = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            return string.IsNullOrEmpty(scenePath) ? null : scenePath;
#else
            return null;
#endif
        }

        /// <summary>Why Chisel may not add objects under parent (without one, to the active scene), null when it may</summary>
        public static string AddLockReason(Transform parent)
        {
#if UNITY_EDITOR
            if (parent && IsMarkedNotEditable(parent))
                return LockReason(parent);
            return FileLockReason(FileToAddTo(parent));
#else
            return null;
#endif
        }

        /// <summary>Checks out the file objects added under parent (without one, to the active scene) are saved in, when
        /// it isn't checked out yet. False when it is locked or the checkout fails; nothing may be added then.</summary>
        public static bool TryMakeEditableToAdd(Transform parent)
        {
#if UNITY_EDITOR
            if (parent && IsMarkedNotEditable(parent))
                return false;
            List<string> notCheckedOut = null;
            return CollectCheckout(FileToAddTo(parent), ref notCheckedOut) && CheckOut(notCheckedOut);
#else
            return true;
#endif
        }

        /// <summary>A new GameObject under parent (without one, in the active scene), its creation recorded for undo;
        /// null, with nothing made, when objects may not be added there (<see cref="TryMakeEditableToAdd"/>)</summary>
        public static GameObject TryCreateGameObject(string name, Transform parent, string undoName)
        {
            if (!TryMakeEditableToAdd(parent))
                return null;
            return CreateGameObject(name, parent, undoName);
        }

        /// <summary>
        /// As <see cref="TryCreateGameObject"/>, whether or not objects may be added there. Only for what Chisel needs to
        /// show what is already in a scene (the default model its root nodes go into), never for what a tool makes.
        /// </summary>
        public static GameObject CreateGameObjectEvenIfLocked(string name, Transform parent, string undoName)
        {
            return CreateGameObject(name, parent, undoName);
        }

        static GameObject CreateGameObject(string name, Transform parent, string undoName)
        {
            var gameObject = new GameObject(name);
#if UNITY_EDITOR
            Undo.RegisterCreatedObjectUndo(gameObject, undoName);
            if (parent)
                Undo.SetTransformParent(gameObject.transform, parent, undoName);
#else
            if (parent)
                gameObject.transform.SetParent(parent, false);
#endif
            return gameObject;
        }

        /// <summary>A copy of source under parent (without one, in the active scene), its creation recorded for undo;
        /// null, with nothing made, when objects may not be added there (<see cref="TryMakeEditableToAdd"/>)</summary>
        public static GameObject TryInstantiate(GameObject source, Transform parent, string undoName)
        {
            if (!source || !TryMakeEditableToAdd(parent))
                return null;
            var copy = Object.Instantiate(source, parent);
#if UNITY_EDITOR
            Undo.RegisterCreatedObjectUndo(copy, undoName);
#endif
            return copy;
        }

        /// <summary>A component of type added to gameObject, recorded for undo; null, with nothing added, when gameObject
        /// is locked or checking it out fails</summary>
        public static Component TryAddComponent(GameObject gameObject, System.Type type)
        {
            if (!gameObject || !TryMakeEditable(new Object[] { gameObject }))
                return null;
            return AddComponent(gameObject, type);
        }

        /// <summary>As <see cref="TryAddComponent"/>, whether or not gameObject is locked; only for an object just made
        /// with <see cref="TryCreateGameObject"/> or <see cref="CreateGameObjectEvenIfLocked"/></summary>
        public static Component AddComponentEvenIfLocked(GameObject gameObject, System.Type type)
        {
            return gameObject ? AddComponent(gameObject, type) : null;
        }

        static Component AddComponent(GameObject gameObject, System.Type type)
        {
#if UNITY_EDITOR
            return Undo.AddComponent(gameObject, type);
#else
            return gameObject.AddComponent(type);
#endif
        }

        /// <summary>Moves transform under parent (without one, to the root of its scene), recorded for undo; false, with
        /// nothing moved, when either is locked or checking them out fails</summary>
        public static bool TrySetParent(Transform transform, Transform parent, string undoName)
        {
            if (!transform || !TryMakeEditable(parent ? new Object[] { transform, parent } : new Object[] { transform }))
                return false;
#if UNITY_EDITOR
            Undo.SetTransformParent(transform, parent, undoName);
#else
            transform.SetParent(parent, true);
#endif
            return true;
        }

        /// <summary>Puts transform at a place among its siblings, recorded for undo; false, with nothing moved, when it or
        /// its parent is locked or checking them out fails</summary>
        public static bool TrySetSiblingIndex(Transform transform, int index, string undoName)
        {
            if (!transform || !TryMakeEditable(transform.parent ? new Object[] { transform, transform.parent } : new Object[] { transform }))
                return false;
#if UNITY_EDITOR
            Undo.SetSiblingIndex(transform, index, undoName);
#else
            transform.SetSiblingIndex(index);
#endif
            return true;
        }

        /// <summary>Destroys obj, recorded for undo; false, with nothing destroyed, when it is locked or checking it out
        /// fails</summary>
        public static bool TryDestroy(Object obj)
        {
            if (!TryMakeEditable(new[] { obj }))
                return false;
#if UNITY_EDITOR
            Undo.DestroyObjectImmediate(obj);
#else
            Object.Destroy(obj);
#endif
            return true;
        }

#if UNITY_EDITOR
        // Adds file to notCheckedOut when it isn't checked out yet; false when it is locked
        static bool CollectCheckout(string file, ref List<string> notCheckedOut)
        {
            if (file == null)
                return true;
            if (FileLockReason(file) != null)
                return false;
            if (AssetDatabase.IsOpenForEdit(file, StatusQueryOptions.UseCachedIfPossible))
                return true;
            notCheckedOut ??= new List<string>();
            if (!notCheckedOut.Contains(file))
                notCheckedOut.Add(file);
            return true;
        }

        // Checks out notCheckedOut; a file that fails counts as locked until ForgetFailedCheckouts
        static bool CheckOut(List<string> notCheckedOut)
        {
            if (notCheckedOut == null)
                return true;
            var failed = new List<string>();
            if (AssetDatabase.MakeEditable(notCheckedOut.ToArray(), null, failed))
                return true;
            if (failed.Count == 0)
                failed.AddRange(notCheckedOut);
            foreach (var file in failed)
                s_FailedCheckouts[file] = $"Checking out {file} failed";
            s_LocksVersion++;
            return false;
        }
#endif

#if UNITY_EDITOR
        /// <summary>Applies what was changed through serializedObject, after checking out the files its objects are saved
        /// in, as <see cref="TryRecord(Object[], string)"/>; when that is refused the changes are thrown away</summary>
        public static bool TryApply(SerializedObject serializedObject)
        {
            if (serializedObject == null || !serializedObject.hasModifiedProperties)
                return false;
            if (!TryMakeEditable(serializedObject.targetObjects))
            {
                serializedObject.Update();
                return false;
            }
            return serializedObject.ApplyModifiedProperties();
        }

        /// <summary>Applies what was changed through serializedObject without recording it, for data Chisel keeps up
        /// to date by itself (nothing a user did); thrown away when one of its objects is locked. Nothing is checked out
        /// for it: the file is checked out when it is saved, as with Unity's own changes.</summary>
        public static bool ApplyUnlessLocked(SerializedObject serializedObject)
        {
            if (serializedObject == null || !serializedObject.hasModifiedProperties)
                return false;
            foreach (var obj in serializedObject.targetObjects)
            {
                if (IsLocked(obj))
                {
                    serializedObject.Update();
                    return false;
                }
            }
            return serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }
#endif

        /// <summary>Lets files whose checkout failed be tried again</summary>
        public static void ForgetFailedCheckouts()
        {
            s_FailedCheckouts.Clear();
            s_LocksVersion++;
        }

        /// <summary>Why Chisel may not change file (relative to the project folder), null when it may</summary>
        public static string FileLockReason(string file)
        {
#if UNITY_EDITOR
            if (file == null)
                return null;
            if (s_FailedCheckouts.TryGetValue(file, out var failure))
                return failure;
            if (AssetDatabase.CanOpenForEdit(file, out var message, StatusQueryOptions.UseCachedIfPossible))
                return null;
            if (file.StartsWith("Packages/", System.StringComparison.OrdinalIgnoreCase))
                return $"{file} is in a read-only package";
            return string.IsNullOrEmpty(message) ? $"{file} is locked in version control"
                                                 : $"{file} can't be checked out: {message}";
#else
            return null;
#endif
        }

#if UNITY_EDITOR
        static bool IsMarkedNotEditable(Object obj)
        {
            if ((obj.hideFlags & HideFlags.NotEditable) != 0)
                return true;
            return obj is Component component && (component.gameObject.hideFlags & HideFlags.NotEditable) != 0;
        }
#endif
    }
}
