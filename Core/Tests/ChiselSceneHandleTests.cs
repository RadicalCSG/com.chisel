using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A setting marked [SceneHandle] is left out of the settings shown beside the scene view, as a handle changes it
    // there: each of them really is changed by one, dragged, turned, clicked or typed in while the generator is edited
    [TestFixture]
    public class ChiselSceneHandleTests
    {
        static Type[] Generators => typeof(ChiselBoxDefinition).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsClass && typeof(IChiselNodeGenerator).IsAssignableFrom(type) &&
                           type.GetConstructor(Type.EmptyTypes) != null && type.GetField(nameof(ChiselBoxDefinition.settings)) != null)
            .OrderBy(type => type.Name).ToArray();

        // the marked settings, by their path in the settings: "stairs.bounds" is bounds in the settings' stairs
        static List<string> Marked(Type settingsType, string prefix = "")
        {
            var marked = new List<string>();
            foreach (var field in settingsType.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.IsDefined(typeof(SceneHandleAttribute), true))
                    marked.Add(prefix + field.Name);
                else if (field.FieldType.IsValueType && !field.FieldType.IsPrimitive && !field.FieldType.IsEnum &&
                         field.FieldType.Assembly == typeof(ChiselBoxDefinition).Assembly)
                    marked.AddRange(Marked(field.FieldType, prefix + field.Name + "."));
            }
            return marked;
        }

        static object ValueAt(object settings, string path)
        {
            var value = settings;
            foreach (var name in path.Split('.'))
                value = value.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance).GetValue(value);
            return value;
        }

        static IChiselNodeGenerator Reset(Type type)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            return definition;
        }

        static object SettingsOf(IChiselNodeGenerator definition) => definition.GetType().GetField(nameof(ChiselBoxDefinition.settings)).GetValue(definition);

        // edited once with the handles, seen from a camera above and in front, as a scene view would
        static void Edit(IChiselNodeGenerator definition, FakeChiselHandles handles)
        {
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(3, 9, -14);
                camera.transform.LookAt(Vector3.zero);
                Camera.SetupCurrent(camera);
                definition.OnEdit(handles);
            }
            finally
            {
                Camera.SetupCurrent(previous);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        // every way the fake handles can change it: dragged along each axis, from either side or by any handle, by each
        // edge, every measurement typed in, every ring turned and slid, every label clicked, its box dragged
        static IEnumerable<Action<FakeChiselHandles>> Interactions(FakeChiselHandles seen)
        {
            var axes = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (var axis in axes)
            {
                yield return handles => { handles.dragAxis = axis; handles.dragAmount = 0.25f; };
                yield return handles => { handles.dragAxis = axis; handles.dragAmount = 0.25f; handles.dragFacing = axis; };
                foreach (var edge in seen.edgeLines)
                {
                    var middle = (edge.from + edge.to) * 0.5f;
                    yield return handles => { handles.dragAxis = axis; handles.dragAmount = 0.25f; handles.edgeToDrag = middle; };
                }
            }
            foreach (var name in seen.measurements.Select(measured => measured.name).Distinct())
                yield return handles => handles.measurementToType = (name, 1.375f);
            foreach (var name in seen.rings.Keys)
            {
                yield return handles => handles.ringToTurn  = (name, 0.5f);
                yield return handles => handles.ringToSlide = (name, 0.5f);
            }
            foreach (var text in seen.labelButtons.Select(label => label.text).Distinct())
                yield return handles => handles.labelButtonToClick = text;
            yield return handles => handles.boundsDraggedTo = new Bounds(new Vector3(0.125f, 0.75f, 0.25f), new Vector3(1.25f, 1.5f, 1.75f));
        }

        // the shapes a generator has a handle in that its defaults don't: a frustum's top circle is dragged apart from its bottom
        static readonly (Type type, Action<IChiselNodeGenerator> shape)[] kShapes =
        {
            (typeof(ChiselCylinderDefinition), definition => ((ChiselCylinderDefinition)definition).settings.type = CylinderShapeType.ConicalFrustum),
        };

        static IEnumerable<IChiselNodeGenerator> Shapes(Type type)
        {
            yield return Reset(type);
            foreach (var (shapeType, shape) in kShapes)
            {
                if (shapeType != type)
                    continue;
                var definition = Reset(type);
                shape(definition);
                definition.Validate();
                yield return definition;
            }
        }

        // a copy to be edited, as the definitions are classes
        static IChiselNodeGenerator Copy(IChiselNodeGenerator definition)
        {
            var copy = (IChiselNodeGenerator)Activator.CreateInstance(definition.GetType());
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(definition), copy);
            return copy;
        }

        // the settings at these paths a handle changes, in any of its shapes
        static HashSet<string> ChangedByHandles(Type type, List<string> paths)
        {
            var changed = new HashSet<string>();
            foreach (var shape in Shapes(type))
            {
                var seen = new FakeChiselHandles();
                Edit(Copy(shape), seen);
                foreach (var interaction in Interactions(seen))
                {
                    var definition = Copy(shape);
                    var before     = SettingsOf(definition);
                    var handles    = new FakeChiselHandles();
                    interaction(handles);
                    Edit(definition, handles);
                    var after = SettingsOf(definition);
                    foreach (var path in paths)
                    {
                        if (!Equals(ValueAt(before, path), ValueAt(after, path)))
                            changed.Add(path);
                    }
                }
            }
            return changed;
        }

        [Test]
        public void EveryMarkedSetting_IsChangedByAHandle([ValueSource(nameof(Generators))] Type type)
        {
            var marked = Marked(type.GetField(nameof(ChiselBoxDefinition.settings)).FieldType);
            if (marked.Count == 0)
                Assert.Pass("nothing marked");
            Assert.That(marked.Except(ChangedByHandles(type, marked)), Is.Empty, "marked, but no handle changes them");
        }
    }
}
