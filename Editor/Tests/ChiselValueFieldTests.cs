using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Inspector fields marked with Chisel's value attributes show their unit, and UV values can be reset one at a time
    [TestFixture]
    public sealed class ChiselValueFieldTests
    {
        DistanceUnit previousUnit;

        [SetUp]
        public void SetUp()
        {
            previousUnit = Units.ActiveDistanceUnit;
        }

        [TearDown]
        public void TearDown()
        {
            Units.ActiveDistanceUnit = previousUnit;
        }

        [Test]
        public void ADistance_IsShownInTheActiveUnit()
        {
            Units.ActiveDistanceUnit = DistanceUnit.Centimeters;
            Assert.That(ChiselValueFieldGUI.Suffix(ChiselValueKind.Distance), Is.EqualTo("cm"));
            Assert.That(ChiselValueFieldGUI.ToShown(ChiselValueKind.Distance, 1.5f), Is.EqualTo(150f).Within(1e-4f));
            Assert.That(ChiselValueFieldGUI.FromShown(ChiselValueKind.Distance, 150f), Is.EqualTo(1.5f).Within(1e-6f));
        }

        [Test]
        public void AnAngle_IsShownInDegrees()
        {
            Assert.That(ChiselValueFieldGUI.Suffix(ChiselValueKind.Angle), Is.EqualTo("\u00B0"));
            Assert.That(ChiselValueFieldGUI.ToShown(ChiselValueKind.Angle, 45f), Is.EqualTo(45f));
            Assert.That(ChiselValueFieldGUI.FromShown(ChiselValueKind.Angle, 45f), Is.EqualTo(45f));
        }

        // as a transform's scale is: the factor itself, 1 unchanged
        [Test]
        public void AScale_IsShownAsItsFactor()
        {
            Assert.That(ChiselValueFieldGUI.Suffix(ChiselValueKind.Scale), Is.Empty);
            Assert.That(ChiselValueFieldGUI.ToShown(ChiselValueKind.Scale, 0.5f), Is.EqualTo(0.5f));
            Assert.That(ChiselValueFieldGUI.FromShown(ChiselValueKind.Scale, 0.5f), Is.EqualTo(0.5f));
        }

        // Changing one component writes only that one back: the others keep their exact values, whatever the unit's rounding
        [Test]
        public void ChangingOneComponent_KeepsTheOthersExactly()
        {
            Units.ActiveDistanceUnit = DistanceUnit.Inches;
            var value  = new Vector3(0.1234567f, 1.7654321f, 2.2222222f);
            var shown  = ChiselValueFieldGUI.ToShown(ChiselValueKind.Distance, value);
            var edited = shown;
            edited.y = 10;

            var result = ChiselValueFieldGUI.Edited(ChiselValueKind.Distance, value, shown, edited);
            Assert.That(result.x, Is.EqualTo(value.x));
            Assert.That(result.z, Is.EqualTo(value.z));
            Assert.That(result.y, Is.EqualTo(10 / 39.37007874f).Within(1e-6f));
        }

        static readonly Type[] kNumberTypes   = { typeof(float), typeof(float2), typeof(float3), typeof(Vector2), typeof(Vector3) };
        static readonly Type[] kUnitAttributes = { typeof(DistanceValueAttribute), typeof(AngleValueAttribute), typeof(ScaleValueAttribute),
                                                   typeof(PositionValueAttribute), typeof(EulerValueAttribute), typeof(RingPartAttribute) };

        // texture coordinates, and the trim tool's slope (x per unit of y, not shown)
        static readonly string[] kDecalNumbersWithoutUnit = { nameof(ChiselDecalSettings.uvScale), nameof(ChiselDecalSettings.uvOffset),
                                                              nameof(ChiselDecalSettings.endSlant) };

        // The settings shown in an inspector: each generator's, and a decal's
        static IEnumerable<Type> SettingsTypes()
        {
            var generators = typeof(IBrushGenerator).Assembly.GetTypes()
                .Where(type => type.IsValueType && (typeof(IBrushGenerator).IsAssignableFrom(type) || typeof(IBranchGenerator).IsAssignableFrom(type)));
            return generators.Append(typeof(ChiselDecalSettings));
        }

        // Every number an inspector shows says what it is in: a distance, an angle, a scale or a part of the way round
        [Test]
        public void EveryShownNumber_HasAUnit()
        {
            var withoutUnit = new List<string>();
            foreach (var type in SettingsTypes())
            {
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!kNumberTypes.Contains(field.FieldType) || field.IsDefined(typeof(NonSerializedAttribute)) || field.IsDefined(typeof(HideInInspector)))
                        continue;
                    if (type == typeof(ChiselDecalSettings) && kDecalNumbersWithoutUnit.Contains(field.Name))
                        continue;
                    if (!kUnitAttributes.Any(attribute => field.IsDefined(attribute)))
                        withoutUnit.Add($"{type.Name}.{field.Name}");
                }
            }
            Assert.That(withoutUnit, Is.Empty);
        }

        // A size along z is shown on the row of the one along x, as its Z, and not on a row of its own: an elliptical
        // shape's depth while it is elliptical, a torus's straight lengths always
        [TestCase(typeof(ChiselCapsule),  nameof(ChiselCapsule.diameterX),        nameof(ChiselCapsule.diameterZ),        "isElliptical")]
        [TestCase(typeof(ChiselCylinder), nameof(ChiselCylinder.topDiameterX),    nameof(ChiselCylinder.topDiameterZ),    "isElliptical")]
        [TestCase(typeof(ChiselCylinder), nameof(ChiselCylinder.bottomDiameterX), nameof(ChiselCylinder.bottomDiameterZ), "isElliptical")]
        [TestCase(typeof(ChiselTorus),    nameof(ChiselTorus.outerDiameter),      nameof(ChiselTorus.outerDiameterZ),     "isElliptical")]
        [TestCase(typeof(ChiselTorus),    nameof(ChiselTorus.tubeWidth),          nameof(ChiselTorus.tubeWidthZ),         "isElliptical")]
        [TestCase(typeof(ChiselTorus),    nameof(ChiselTorus.straightLengthX),    nameof(ChiselTorus.straightLengthZ),    null)]
        public void ASizeAlongZ_IsShownOnTheRowOfTheOneAlongX(Type type, string alongX, string alongZ, string condition)
        {
            var pair = type.GetField(alongX).GetCustomAttribute<ConditionalPairAttribute>();
            Assert.That(pair, Is.Not.Null);
            Assert.That(pair.Other, Is.EqualTo(alongZ));
            Assert.That(pair.Condition.FieldToCheck, Is.EqualTo(condition));
            Assert.That(type.GetField(alongZ).IsDefined(typeof(HideInInspector)), Is.True);
        }

        static UVMatrix Matrix(Vector2 translation, float rotation, Vector2 scale)
        {
            return UVMatrix.TRS(translation, Vector3.up, rotation, scale);
        }

        static void AssertDecomposes(UVMatrix matrix, Vector2 translation, float rotation, Vector2 scale)
        {
            matrix.Decompose(out var t, out var r, out var s);
            Assert.That(t.x, Is.EqualTo(translation.x).Within(1e-4f), "translation x");
            Assert.That(t.y, Is.EqualTo(translation.y).Within(1e-4f), "translation y");
            Assert.That(r,   Is.EqualTo(rotation).Within(1e-3f), "rotation");
            Assert.That(s.x, Is.EqualTo(scale.x).Within(1e-4f), "scale x");
            Assert.That(s.y, Is.EqualTo(scale.y).Within(1e-4f), "scale y");
        }

        [Test]
        public void ResettingAUVValue_KeepsTheOtherTwo()
        {
            var matrix = Matrix(new Vector2(2, 3), 30, new Vector2(2, 4));
            AssertDecomposes(UVMatrixPropertyDrawer.Reset(matrix, UVMatrixPropertyDrawer.UVPart.Translation), Vector2.zero,        30, new Vector2(2, 4));
            AssertDecomposes(UVMatrixPropertyDrawer.Reset(matrix, UVMatrixPropertyDrawer.UVPart.Rotation),    new Vector2(2, 3),  0, new Vector2(2, 4));
            AssertDecomposes(UVMatrixPropertyDrawer.Reset(matrix, UVMatrixPropertyDrawer.UVPart.Scale),       new Vector2(2, 3), 30, Vector2.one);
            AssertDecomposes(UVMatrixPropertyDrawer.Reset(matrix, UVMatrixPropertyDrawer.UVPart.All),         Vector2.zero,        0, Vector2.one);
        }
    }
}
