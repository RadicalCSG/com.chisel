using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Chisel.Core
{
    /// <summary>
    /// Whether Chisel may change an object, and the one way Chisel records an edit (<see cref="TryRecord(Object, string)"/>).
    /// An object is locked when Unity marks it not editable, or when the file it is saved in can't be checked out:
    /// locked in version control, or in a read-only package. That file is the asset itself (for an imported asset, its
    /// meta file), the prefab open in Prefab Mode, or the scene. A file that isn't checked out yet but can be is checked
    /// out by the first edit; when that fails the edit is refused, and the file counts as locked until
    /// <see cref="ForgetFailedCheckouts"/>.
    /// </summary>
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
                var file = FileOf(obj);
                if (file == null)
                    continue;
                if (FileLockReason(file) != null)
                    return false;
                if (AssetDatabase.IsOpenForEdit(file, StatusQueryOptions.UseCachedIfPossible))
                    continue;
                notCheckedOut ??= new List<string>();
                if (!notCheckedOut.Contains(file))
                    notCheckedOut.Add(file);
            }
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
#else
            return true;
#endif
        }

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
#endif

        /// <summary>Lets files whose checkout failed be tried again</summary>
        public static void ForgetFailedCheckouts()
        {
            s_FailedCheckouts.Clear();
            s_LocksVersion++;
        }

#if UNITY_EDITOR
        static bool IsMarkedNotEditable(Object obj)
        {
            if ((obj.hideFlags & HideFlags.NotEditable) != 0)
                return true;
            return obj is Component component && (component.gameObject.hideFlags & HideFlags.NotEditable) != 0;
        }

        static string FileLockReason(string file)
        {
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
        }
#endif
    }
}
