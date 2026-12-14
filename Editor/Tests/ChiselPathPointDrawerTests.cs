using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A point of a path in the inspector: its tangents shown only when it has its own, and a mode or tangent changed on
    // the path it's in
    [TestFixture]
    public sealed class ChiselPathPointDrawerTests
    {
        readonly List<Object> created = new();
        int undoGroup;

        // the test runner reverts a run's undo steps when the run ends: a test's own are reverted before what it made goes
        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.RevertAllDownToGroup(undoGroup);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        // an extruded shape whose path bends at its middle point
        ChiselExtrudedShapeComponent Bent()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var generator = new GameObject("Extruded Shape").AddComponent<ChiselExtrudedShapeComponent>();
            generator.transform.SetParent(model.transform, false);
            generator.Path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(1, 1, 0)), new ChiselPathPoint(new Vector3(2, 0, 0)) });
            return generator;
        }

        static SerializedProperty Point(SerializedObject serializedObject, int index)
        {
            var point = serializedObject.FindProperty($"definition.path.segments.Array.data[{index}]");
            Assert.That(point, Is.Not.Null);
            point.isExpanded = true;
            return point;
        }

        [Test]
        public void APointsTangents_AreShownOnlyWhenItHasItsOwn()
        {
            var serializedObject = new SerializedObject(Bent());
            var point = Point(serializedObject, 1);
            var straight = EditorGUI.GetPropertyHeight(point, true);

            ChiselPathPointPropertyDrawer.SetTangentMode(point, ChiselPathTangentMode.Broken);
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
            serializedObject.Update();
            point = Point(serializedObject, 1);
            Assert.That(EditorGUI.GetPropertyHeight(point, true), Is.GreaterThan(straight + EditorGUIUtility.singleLineHeight));
        }

        // set on the path: a straight point made Mirrored curves as AutoSmooth would through its neighbours
        [Test]
        public void APointsModeChangedInTheInspector_GivesItTheTangentsOfItsPath()
        {
            var generator = Bent();
            var serializedObject = new SerializedObject(generator);
            ChiselPathPointPropertyDrawer.SetTangentMode(Point(serializedObject, 1), ChiselPathTangentMode.Mirrored);
            serializedObject.ApplyModifiedPropertiesWithoutUndo();

            var point = generator.Path.segments[1];
            Assert.That(point.tangentMode, Is.EqualTo(ChiselPathTangentMode.Mirrored));
            Assert.That(Vector3.Distance(point.tangentOut, new Vector3(2, 0, 0) / 6), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(point.tangentIn, -point.tangentOut), Is.LessThan(1e-4f));
        }

        // what the path was saved as is for upgrading it, not for editing
        [Test]
        public void APathsVersion_IsNotShownInTheInspector()
        {
            var serializedObject = new SerializedObject(Bent());
            var path  = serializedObject.FindProperty("definition.path");
            var child = path.Copy();
            var end   = path.GetEndProperty();
            var shown = new List<string>();
            for (var more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
                shown.Add(child.name);
            Assert.That(shown, Does.Contain(nameof(ChiselPath.segments)), "a field of the path");
            Assert.That(shown, Does.Not.Contain("version"));
        }

        [Test]
        public void AMirroredTangentChangedInTheInspector_MovesTheOtherOne()
        {
            var generator = Bent();
            var serializedObject = new SerializedObject(generator);
            ChiselPathPointPropertyDrawer.SetTangentMode(Point(serializedObject, 1), ChiselPathTangentMode.Mirrored);
            ChiselPathPointPropertyDrawer.SetTangent(Point(serializedObject, 1), 1, new Vector3(1, 1, 0));
            serializedObject.ApplyModifiedPropertiesWithoutUndo();

            var point = generator.Path.segments[1];
            Assert.That(point.tangentOut, Is.EqualTo(new Vector3(1, 1, 0)));
            Assert.That(point.tangentIn,  Is.EqualTo(new Vector3(-1, -1, 0)));
        }
    }
}
