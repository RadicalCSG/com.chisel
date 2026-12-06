using System.Linq;

using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    /// <summary>
    /// Tests that count or rebuild models need a scene without any. A test run starts in an empty scene,
    /// so a model that is loaded was left by an earlier test.
    /// </summary>
    public static class LoadedModels
    {
        /// <summary>Fails the test if a model is loaded: first thing in a test or SetUp.</summary>
        public static void AssertNone()
        {
            var message = Describe();
            if (message != null)
                Assert.Fail(message);
        }

        /// <summary>Which models are loaded, inactive ones too; null when none are</summary>
        internal static string Describe()
        {
            var models = Object.FindObjectsByType<ChiselModelComponent>(FindObjectsInactive.Include);
            if (models.Length == 0)
                return null;
            return "A Chisel model is loaded, left by an earlier test: " + string.Join(", ", models.Select(model => $"'{model.name}'"));
        }
    }
}
