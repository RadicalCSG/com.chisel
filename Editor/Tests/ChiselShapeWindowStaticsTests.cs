using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace Chisel.Editors.Tests
{
    // A class's static fields are set up the first time it is used, which can be while Unity constructs a window. Unity
    // refuses much of its API then, and a class whose static fields fail to set up stays broken until the next domain
    // reload. Running that setup again to test it would replace static readonly objects that compiled code still uses,
    // so its code is read instead
    public sealed class ChiselShapeWindowStaticsTests
    {
        // Unity's naming, which Unity refuses while it constructs a ScriptableObject
        static bool IsRefused(MethodBase method) => method.DeclaringType == typeof(UnityEditor.ObjectNames);

        // what a method calls or makes a delegate of, by the tokens after those instructions; bytes that only look like
        // one of them give a token that doesn't resolve, or a method that isn't refused
        static IEnumerable<MethodBase> Called(MethodBase method)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null)
                yield break;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                var call = il[i] == 0x28 || il[i] == 0x6F || il[i] == 0x73 || (il[i] == 0x06 && i > 0 && il[i - 1] == 0xFE);
                if (!call)
                    continue;
                var token = BitConverter.ToInt32(il, i + 1);
                MethodBase called = null;
                try { called = method.Module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(), null); }
                catch (ArgumentException) { }
                catch (BadImageFormatException) { }
                if (called != null)
                    yield return called;
            }
        }

        // the refused methods a class's static setup calls, in it or in the methods of its own assembly it calls
        static List<string> RefusedCallsOf(Type type)
        {
            var refused = new List<string>();
            var seen    = new HashSet<MethodBase>();
            var pending = new Stack<MethodBase>();
            pending.Push(type.TypeInitializer);
            while (pending.Count > 0)
            {
                var method = pending.Pop();
                if (method == null || !seen.Add(method))
                    continue;
                foreach (var called in Called(method))
                {
                    if (IsRefused(called))
                        refused.Add($"{type.Name}: {called.DeclaringType.Name}.{called.Name}");
                    else if (called.Module == type.Module)
                        pending.Push(called);
                }
            }
            return refused;
        }

        [Test]
        public void TheStaticSetup_OfChiselsEditorClasses_UsesNothingUnityRefusesWhileAWindowIsConstructed()
        {
            var refused = new List<string>();
            foreach (var type in typeof(ChiselShapeWindow).Assembly.GetTypes())
            {
                if (type.TypeInitializer != null)
                    refused.AddRange(RefusedCallsOf(type));
            }
            Assert.That(refused, Is.Empty);
        }

        [Test]
        public void TheCheck_FindsUnitysNamingInAStaticSetup()
        {
            Assert.That(RefusedCallsOf(typeof(NamedInItsSetup)), Is.Not.Empty);
        }

        static class NamedInItsSetup
        {
            internal static readonly string[] names = Array.ConvertAll(new[] { "aName" }, name => UnityEditor.ObjectNames.NicifyVariableName(name));
        }

        // Unity's icons are found by name, and a name it doesn't have is only a warning and an empty button
        [Test]
        public void TheUnityIconsTheShapeWindowUses_AreThere([ValueSource(typeof(ChiselShapeWindow), nameof(ChiselShapeWindow.kUnityIcons))] string name)
        {
            Assert.That(UnityEditor.EditorGUIUtility.IconContent(name).image, Is.Not.Null);
        }
    }
}
