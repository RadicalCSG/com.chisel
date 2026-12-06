using System.Collections;
using Chisel.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    /// <summary>
    /// What a play mode test changes outside its own objects. It is kept in SessionState, as entering play mode
    /// can reload the domain, and is put back from a UnityTearDown, which also runs when the test fails.
    /// </summary>
    static class PlayModeTestState
    {
        const string kKey            = "Chisel.PlayModeTestState.";
        const string kStored         = kKey + "stored";
        const string kRootName       = kKey + "rootName";
        const string kOptionsEnabled = kKey + "optionsEnabled";
        const string kOptions        = kKey + "options";
        const string kVisualizations = kKey + "visualizations";

        /// <summary>Call before changing anything; <paramref name="rootName"/> is the scene object the test makes</summary>
        public static void Store(string rootName)
        {
            SessionState.SetString(kRootName, rootName);
            SessionState.SetBool(kOptionsEnabled, EditorSettings.enterPlayModeOptionsEnabled);
            SessionState.SetInt(kOptions, (int)EditorSettings.enterPlayModeOptions);
            SessionState.SetInt(kVisualizations, CompactHierarchyManager.DebugVisualizations);
            SessionState.SetBool(kStored, true);
        }

        /// <summary>Leaves play mode if the test is still in it, then restores: for a UnityTearDown</summary>
        public static IEnumerator LeavePlayModeAndRestore()
        {
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();
            Restore();
        }

        /// <summary>Puts back what <see cref="Store"/> saw and destroys the test's object; does nothing when nothing was stored</summary>
        internal static void Restore()
        {
            if (!SessionState.GetBool(kStored, false))
                return;
            SessionState.EraseBool(kStored);
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(kOptionsEnabled, false);
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(kOptions, 0);
            CompactHierarchyManager.DebugVisualizations = SessionState.GetInt(kVisualizations, 0);
            var leftover = GameObject.Find(SessionState.GetString(kRootName, string.Empty));
            if (leftover)
                Object.DestroyImmediate(leftover);
        }
    }
}
