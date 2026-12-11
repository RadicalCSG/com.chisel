using System;
using System.Reflection;
using NUnit.Framework;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public class GeneratorInspectorFieldTests
    {
        // A generator's smoothing is stored in its surfaces' smoothing groups only: its settings have none of their own,
        // which would override what is set on a surface
        [TestCase(typeof(ChiselCylinder))]
        [TestCase(typeof(ChiselCapsule))]
        [TestCase(typeof(ChiselSphere))]
        [TestCase(typeof(ChiselHemisphere))]
        [TestCase(typeof(ChiselTorus))]
        [TestCase(typeof(ChiselSpiralStairs))]
        public void Smoothing_IsNotASetting(Type generator)
        {
            foreach (var field in generator.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                Assert.That(field.Name.IndexOf("smoothing", StringComparison.OrdinalIgnoreCase), Is.LessThan(0),
                            $"{generator.Name}.{field.Name}");
            }
        }
    }
}
