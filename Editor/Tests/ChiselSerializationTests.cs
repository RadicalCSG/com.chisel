using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Chisel.Editors.Tests
{
    // Unity doesn't save sets, dictionaries, queues, stacks or linked lists: in a type Unity saves, a field of one is
    // marked as not saved, and kept some other way
    public sealed class ChiselSerializationTests
    {
        static bool SavedByUnity(Type type)
        {
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
                return true;
            var serializable = type.IsDefined(typeof(SerializableAttribute), false);
            return serializable && !type.IsEnum && !typeof(Delegate).IsAssignableFrom(type);
        }

        static bool SavedByUnity(FieldInfo field)
        {
            var notSerialized = field.IsDefined(typeof(NonSerializedAttribute), false);
            if (field.IsStatic || field.IsInitOnly || notSerialized)
                return false;
            return field.IsPublic ||
                   field.IsDefined(typeof(UnityEngine.SerializeField), false) ||
                   field.IsDefined(typeof(UnityEngine.SerializeReference), false);
        }

        [Test]
        public void FieldsUnityCannotSave_AreMarkedAsNotSaved()
        {
            const BindingFlags kDeclaredFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var notSavedByUnity = new[]
            {
                typeof(HashSet<>), typeof(SortedSet<>), typeof(Dictionary<,>), typeof(SortedDictionary<,>),
                typeof(Queue<>), typeof(Stack<>), typeof(LinkedList<>)
            };
            var unsaved = new List<string>();
            foreach (var assembly in ChiselAssemblies.All())
            {
                foreach (var type in assembly.GetTypes())
                {
                    if (type.IsDefined(typeof(CompilerGeneratedAttribute), false) || !SavedByUnity(type))
                        continue;
                    foreach (var field in type.GetFields(kDeclaredFields))
                    {
                        if (!SavedByUnity(field) || !field.FieldType.IsGenericType)
                            continue;
                        if (notSavedByUnity.Contains(field.FieldType.GetGenericTypeDefinition()))
                            unsaved.Add($"{type.FullName}.{field.Name}");
                    }
                }
            }
            Assert.That(unsaved, Is.Empty);
        }
    }
}
