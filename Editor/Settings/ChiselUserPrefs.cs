namespace Chisel.Editors
{
    /// <summary>The EditorPrefs keys of what the user set or picked; tests use keys of their own, so a test that is cut
    /// short can't lose it</summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselUserPrefs
    {
        /// <summary>Put before every key while a test runs, null otherwise</summary>
        internal static string TestPrefix { get; set; }

        internal static string Key(string key) { return TestPrefix == null ? key : TestPrefix + key; }
    }
}
