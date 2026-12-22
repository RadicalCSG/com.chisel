using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // A generator or placement tool keeps what it works with in itself or in its handles' state, never in a static that
    // every generator of its kind shares: one drawn while another is edited would overwrite it
    [TestFixture]
    public class ChiselGeneratorStaticsTests
    {
        static IEnumerable<Type> GeneratorTypes()
        {
            foreach (var type in typeof(IChiselNodeGenerator).Assembly.GetTypes())
            {
                if (type.IsAbstract || type.IsInterface)
                    continue;
                if (typeof(IChiselNodeGenerator).IsAssignableFrom(type) || IsPlacementTool(type))
                    yield return type;
            }
        }

        static bool IsPlacementTool(Type type)
        {
            for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                if (!baseType.IsGenericType)
                    continue;
                var definition = baseType.GetGenericTypeDefinition();
                if (definition == typeof(ChiselBoundsPlacementTool<>) || definition == typeof(ChiselShapePlacementTool<>))
                    return true;
            }
            return false;
        }

        // without the ones the compiler makes, which keep its lambdas
        static IEnumerable<Type> WithNestedTypes(Type type)
        {
            if (type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
                yield break;
            yield return type;
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                foreach (var inner in WithNestedTypes(nested))
                    yield return inner;
        }

        [Test]
        public void GeneratorsAndPlacementTools_ShareNoChangingStatics()
        {
            var found = new List<string>();
            var checkedTypes = 0;
            foreach (var generator in GeneratorTypes())
            {
                checkedTypes++;
                foreach (var type in WithNestedTypes(generator))
                {
                    foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (field.IsLiteral)
                            continue;
                        // a table of names that never changes is read only; a list, set or dictionary is filled while in use
                        var changes = !field.IsInitOnly ||
                                      (!field.FieldType.IsArray && typeof(ICollection).IsAssignableFrom(field.FieldType)) ||
                                      IsGenericCollection(field.FieldType);
                        if (changes)
                            found.Add($"{type.FullName}.{field.Name}");
                    }
                }
            }
            Assert.That(checkedTypes, Is.GreaterThanOrEqualTo(25), "every generator and its placement tool is checked");
            Assert.That(found, Is.Empty);
        }

        static bool IsGenericCollection(Type type)
        {
            if (type.IsArray)
                return false;
            foreach (var implemented in type.GetInterfaces())
                if (implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(ICollection<>))
                    return true;
            return false;
        }
    }
}
