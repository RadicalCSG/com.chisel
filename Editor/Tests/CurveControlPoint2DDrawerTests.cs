using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A point of a 2D shape shows whether the side from it is smooth only where that does something: on the extruded
    // and the revolved shape, not on the pathed stairs' path
    [TestFixture]
    public sealed class CurveControlPoint2DDrawerTests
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

        SerializedObject Generator<T>() where T : Component
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var generator = new GameObject(typeof(T).Name).AddComponent<T>();
            generator.transform.SetParent(model.transform, false);
            return new SerializedObject(generator);
        }

        // a type is called the same in the inspector as in the menus that set it
        [Test]
        public void APointsTypes_AreNamedAsInTheMenus()
        {
            var type = Generator<ChiselExtrudedShapeComponent>().FindProperty("definition.shape.controlPoints.Array.data[0]")
                                                                .FindPropertyRelative(nameof(CurveControlPoint2D.constraint1));
            foreach (var (constraint, name, _) in ChiselPointTypeMenu.kShapeTypes)
                Assert.That(type.enumDisplayNames[(int)constraint], Is.EqualTo(name));
        }

        // the height of the first point of the component's shape, unfolded
        float PointHeight<T>(bool rounded = false) where T : Component
        {
            var serializedObject = Generator<T>();
            var point = serializedObject.FindProperty("definition.shape.controlPoints.Array.data[0]");
            Assert.That(point, Is.Not.Null, typeof(T).Name);
            point.isExpanded = true;
            if (rounded)
            {
                point.FindPropertyRelative(nameof(CurveControlPoint2D.constraint1)).intValue = (int)ControlPointConstraint.Rounded;
                point.FindPropertyRelative(nameof(CurveControlPoint2D.constraint2)).intValue = (int)ControlPointConstraint.Rounded;
            }
            return EditorGUI.GetPropertyHeight(point, true);
        }

        [Test]
        public void ShapesWithSides_ShowWhetherASideIsSmooth_APathDoesNot()
        {
            var path     = PointHeight<ChiselPathedStairsComponent>();
            var oneMore  = path + EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            Assert.That(PointHeight<ChiselExtrudedShapeComponent>(), Is.EqualTo(oneMore).Within(1e-3f), "extruded shape");
            Assert.That(PointHeight<ChiselRevolvedShapeComponent>(), Is.EqualTo(oneMore).Within(1e-3f), "revolved shape");
        }

        // a point's radius does something only where it is rounded
        [Test]
        public void ARoundedPoint_ShowsItsRadius_OthersDoNot()
        {
            var straight = PointHeight<ChiselExtrudedShapeComponent>();
            var oneMore  = straight + EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            Assert.That(PointHeight<ChiselExtrudedShapeComponent>(rounded: true), Is.EqualTo(oneMore).Within(1e-3f));
        }

        // whether the component's shape, unfolded, is shown as its points alone
        bool ShowsOnlyItsPoints<T>() where T : Component
        {
            var shape = Generator<T>().FindProperty("definition.shape");
            Assert.That(shape, Is.Not.Null, typeof(T).Name);
            shape.isExpanded = true;
            var points = shape.FindPropertyRelative("controlPoints");
            // unfolded, the points have the button that adds an outline under them
            points.isExpanded = false;
            return Mathf.Abs(EditorGUI.GetPropertyHeight(shape, true) - EditorGUI.GetPropertyHeight(points, true)) < 1e-3f;
        }

        // always closed, so there is nothing to choose: only its points are shown
        [Test]
        public void AShapeThatIsAlwaysClosed_DoesNotShowClosed()
        {
            Assert.That(ShowsOnlyItsPoints<ChiselExtrudedShapeComponent>(), Is.True, "extruded shape");
            Assert.That(ShowsOnlyItsPoints<ChiselRevolvedShapeComponent>(), Is.True, "revolved shape");
        }
    }
}
