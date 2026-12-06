using System;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// How objects Chisel may not change (<see cref="ChiselEditability"/>) look in Chisel's windows: the reason they are
    /// locked, a padlock, and nothing that could change them.
    /// </summary>
    public static class ChiselLockGUI
    {
        const string kLockIconName = "InspectorLock";

        /// <summary>Why the first locked one of objects can't be changed, null when none is locked</summary>
        public static string LockReason(UnityEngine.Object[] objects)
        {
            if (objects == null)
                return null;
            foreach (var obj in objects)
            {
                var reason = ChiselEditability.LockReason(obj);
                if (reason != null)
                    return reason;
            }
            return null;
        }

        /// <summary>The padlock locked objects are shown with</summary>
        public static Texture LockIcon => EditorGUIUtility.IconContent(kLockIconName).image;

        /// <summary>The text that says an object is locked, and why</summary>
        public static string LockedText(string reason) => $"Locked: {reason}";

        /// <summary>When one of objects is locked: a message saying why, with a button to check again (a lock may be
        /// gone, a checkout that failed may work now). Returns whether one is locked.</summary>
        public static bool Banner(UnityEngine.Object[] objects)
        {
            var reason = LockReason(objects);
            if (reason == null)
                return false;
            using (new EditorGUI.DisabledScope(false))
            {
                EditorGUILayout.HelpBox(new GUIContent(LockedText(reason), LockIcon));
                if (GUILayout.Button("Check Again"))
                    ChiselEditability.ForgetFailedCheckouts();
            }
            return true;
        }

        /// <summary>Says, in the window in use (else the last scene view), that something wasn't done because of a lock</summary>
        public static void ShowRefused(string reason)
        {
            var window = EditorWindow.focusedWindow ? EditorWindow.focusedWindow : SceneView.lastActiveSceneView;
            if (!window)
                return;
            window.ShowNotification(new GUIContent(reason != null ? LockedText(reason) : "Locked"));
        }

        /// <summary>As <see cref="ChiselEditability.TryRecord(UnityEngine.Object[], string)"/>; when it is refused
        /// because of a lock, says so in the window in use (<see cref="ShowRefused"/>)</summary>
        public static bool TryRecord(UnityEngine.Object[] objects, string undoName)
        {
            if (ChiselEditability.TryRecord(objects, undoName))
                return true;
            var reason = LockReason(objects);
            if (reason != null)
                ShowRefused(reason);
            return false;
        }

        /// <summary>As <see cref="TryRecord(UnityEngine.Object[], string)"/>, for one object</summary>
        public static bool TryRecord(UnityEngine.Object obj, string undoName)
        {
            return TryRecord(new[] { obj }, undoName);
        }

        /// <summary>The padlock shown in the scene view at a locked object's position (in world space)</summary>
        public static void SceneLabel(Vector3 position)
        {
            // Unity caches the content
            var content = EditorGUIUtility.TrTextContentWithIcon(" Locked", kLockIconName);
            using (new Handles.DrawingScope(Matrix4x4.identity))
                Handles.Label(position, content, EditorStyles.miniLabel);
        }

        /// <summary>
        /// What is drawn inside it is read-only when one of the objects is locked, under a <see cref="Banner"/> that
        /// says why
        /// </summary>
        public readonly struct Scope : IDisposable
        {
            /// <summary>Whether one of the objects is locked</summary>
            public readonly bool locked;

            public Scope(UnityEngine.Object[] objects)
            {
                locked = Banner(objects);
                EditorGUI.BeginDisabledGroup(locked);
            }

            public void Dispose()
            {
                EditorGUI.EndDisabledGroup();
            }
        }
    }
}
