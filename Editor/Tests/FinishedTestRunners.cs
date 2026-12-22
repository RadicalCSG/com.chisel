using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>Lets go of the runners of finished EditMode test runs. Unity's test framework subscribes each run's runner
    /// to EditModeTestCallbacks.RestoringTestContext and AssemblyReloadEvents.beforeAssemblyReload and never unsubscribes
    /// it, so every run's runner, with its test tree and results, stays in memory: about 3 MB a run. The subscriptions of a
    /// runner that is destroyed are removed here.</summary>
    static class FinishedTestRunners
    {
        const string kCallbacks = "UnityEngine.TestRunner.NUnitExtensions.Runner.EditModeTestCallbacks, UnityEngine.TestRunner";
        const string kRunner    = "UnityEditor.TestTools.TestRunner.EditModeRunner, UnityEditor.TestRunner";

        internal static PropertyInfo RestoringTestContext =>
            Type.GetType(kCallbacks)?.GetProperty("RestoringTestContext", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        internal static Type RunnerType => Type.GetType(kRunner);

        internal static MethodInfo OnBeforeAssemblyReload =>
            RunnerType?.GetMethod("OnBeforeAssemblyReload", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Removes both subscriptions of every destroyed runner; how many runners it let go of</summary>
        internal static int Release()
        {
            var restoringTestContext = RestoringTestContext;
            var runnerType           = RunnerType;
            var onBeforeReload       = OnBeforeAssemblyReload;
            if (restoringTestContext == null || runnerType == null || onBeforeReload == null)
                return 0;
            if (restoringTestContext.GetValue(null) is not Action subscribers)
                return 0;

            Action remaining     = null;
            int    released = 0;
            foreach (Action subscriber in subscribers.GetInvocationList())
            {
                // a destroyed runner compares equal to null, while the subscription still holds it
                if (runnerType.IsInstanceOfType(subscriber.Target) && (ScriptableObject)subscriber.Target == null)
                {
                    var reload = (AssemblyReloadEvents.AssemblyReloadCallback)Delegate.CreateDelegate(typeof(AssemblyReloadEvents.AssemblyReloadCallback),
                                                                                                    subscriber.Target, onBeforeReload);
                    AssemblyReloadEvents.beforeAssemblyReload -= reload;
                    released++;
                    continue;
                }
                remaining += subscriber;
            }
            if (released > 0)
                restoringTestContext.SetValue(null, remaining);
            return released;
        }
    }

    // The runners of earlier runs let go of as a run starts and ends: the runner of the run that ends is only destroyed
    // after its end is reported, so it is let go of as the next run starts
    sealed class FinishedTestRunnersRelease : ICallbacks
    {
        [InitializeOnLoadMethod]
        static void Register() => ScriptableObject.CreateInstance<TestRunnerApi>().RegisterCallbacks(new FinishedTestRunnersRelease());

        public void RunStarted(ITestAdaptor testsToRun) => FinishedTestRunners.Release();
        public void RunFinished(ITestResultAdaptor result) => FinishedTestRunners.Release();
        public void TestStarted(ITestAdaptor test) { }
        public void TestFinished(ITestResultAdaptor result) { }
    }
}
