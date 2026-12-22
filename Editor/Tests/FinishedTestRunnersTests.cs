using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    public sealed class FinishedTestRunnersTests
    {
        // What it reaches into is still there in the test framework
        [Test]
        public void TheTestFrameworksMembers_AreFound()
        {
            Assert.That(FinishedTestRunners.RestoringTestContext, Is.Not.Null, "EditModeTestCallbacks.RestoringTestContext");
            Assert.That(FinishedTestRunners.RunnerType, Is.Not.Null, "EditModeRunner");
            Assert.That(FinishedTestRunners.OnBeforeAssemblyReload, Is.Not.Null, "EditModeRunner.OnBeforeAssemblyReload");
            Assert.That(FinishedTestRunners.RunnerType?.GetMethod("OnRestoringTest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic),
                        Is.Not.Null, "EditModeRunner.OnRestoringTest, which the tests subscribe as a run does");
        }

        // A destroyed runner, subscribed as a run subscribes it, is no longer kept in memory
        [Test]
        public void ADestroyedRunner_IsLetGo()
        {
            var runner = DestroyedRunner();
            Assert.That(FinishedTestRunners.Release(), Is.GreaterThanOrEqualTo(1));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(runner.IsAlive, Is.False);
        }

        // The runner of the run in progress is left alone
        [Test]
        public void ARunnerNotDestroyed_StaysSubscribed()
        {
            var restoringTestContext = FinishedTestRunners.RestoringTestContext;
            var runner = ScriptableObject.CreateInstance(FinishedTestRunners.RunnerType);
            var restoring = Subscribe(runner, out var reload);
            try
            {
                FinishedTestRunners.Release();
                Assert.That(((Action)restoringTestContext.GetValue(null)).GetInvocationList(), Does.Contain(restoring));
            }
            finally
            {
                restoringTestContext.SetValue(null, (Action)restoringTestContext.GetValue(null) - restoring);
                AssemblyReloadEvents.beforeAssemblyReload -= reload;
                Object.DestroyImmediate(runner);
            }
        }

        // Out of line, so nothing on the test's own stack holds the runner
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference DestroyedRunner()
        {
            var runner = ScriptableObject.CreateInstance(FinishedTestRunners.RunnerType);
            Subscribe(runner, out _);
            Object.DestroyImmediate(runner);
            return new WeakReference(runner);
        }

        // Subscribed to both events as EditModeRunner.Run subscribes it
        static Action Subscribe(ScriptableObject runner, out AssemblyReloadEvents.AssemblyReloadCallback reload)
        {
            var restoringTestContext = FinishedTestRunners.RestoringTestContext;
            var onRestoringTest = FinishedTestRunners.RunnerType.GetMethod("OnRestoringTest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var restoring = (Action)Delegate.CreateDelegate(typeof(Action), runner, onRestoringTest);
            restoringTestContext.SetValue(null, (Action)restoringTestContext.GetValue(null) + restoring);
            reload = (AssemblyReloadEvents.AssemblyReloadCallback)Delegate.CreateDelegate(typeof(AssemblyReloadEvents.AssemblyReloadCallback), runner,
                                                                                          FinishedTestRunners.OnBeforeAssemblyReload);
            AssemblyReloadEvents.beforeAssemblyReload += reload;
            return restoring;
        }
    }
}
