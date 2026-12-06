using System.Collections.Generic;
using UnityEditor;

namespace Chisel.Core.Tests
{
    // Plays version control for tests: Unity asks every AssetModificationProcessor whether a file is checked out
    // (IsOpenForEdit), can be checked out (CanOpenForEdit) and to check it out (MakeEditable), with or without a
    // version control system. Files it wasn't told about are left to the real answer.
#if UNITY_6000_7_OR_NEWER
    // the tests that lock files clear them again themselves
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class TestLocks : AssetModificationProcessor
    {
        static readonly Dictionary<string, string> s_LockedBy       = new();   // file -> why it can't be checked out
        static readonly HashSet<string>            s_CheckoutFails  = new();
        static readonly HashSet<string>            s_NotCheckedOut  = new();
        static readonly List<string>               s_CheckedOut     = new();

        /// <summary>The files checked out through MakeEditable, in order</summary>
        public static IReadOnlyList<string> CheckedOut => s_CheckedOut;

        /// <summary>file can't be checked out, for reason</summary>
        public static void Lock(string file, string reason = "locked by someone else") { s_LockedBy[file] = reason; Changed(); }

        /// <summary>file isn't checked out, but can be</summary>
        public static void NotCheckedOut(string file) { s_NotCheckedOut.Add(file); Changed(); }

        /// <summary>file isn't checked out and looks like it can be, but checking it out fails</summary>
        public static void CheckoutFails(string file)
        {
            s_NotCheckedOut.Add(file);
            s_CheckoutFails.Add(file);
            Changed();
        }

        public static void Clear()
        {
            s_LockedBy.Clear();
            s_CheckoutFails.Clear();
            s_NotCheckedOut.Clear();
            s_CheckedOut.Clear();
            Changed();
        }

        static void Changed() => ChiselEditability.ForgetFailedCheckouts();

        static bool IsOpenForEdit(string assetPath, out string message)
        {
            if (s_LockedBy.TryGetValue(assetPath, out message))
                return false;
            message = s_NotCheckedOut.Contains(assetPath) ? "not checked out" : null;
            return message == null;
        }

        static bool CanOpenForEdit(string assetPath, out string message)
        {
            return !s_LockedBy.TryGetValue(assetPath, out message);
        }

        static bool MakeEditable(string[] paths, string prompt, List<string> outNotEditablePaths)
        {
            var result = true;
            foreach (var path in paths)
            {
                if (s_LockedBy.ContainsKey(path) || s_CheckoutFails.Contains(path))
                {
                    outNotEditablePaths.Add(path);
                    result = false;
                    continue;
                }
                if (s_NotCheckedOut.Remove(path))
                    s_CheckedOut.Add(path);
            }
            return result;
        }
    }
}
