using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    // Chisel's items in the GameObject menu are found together, under its own submenu
    [TestFixture]
    public sealed class ChiselMenuTests
    {
        const string kGameObjectMenu       = "GameObject/";
        const string kChiselGameObjectMenu = "GameObject/Chisel/";

        [Test]
        public void EveryGameObjectMenuItem_IsUnderTheChiselSubmenu()
        {
            var checkedAny = false;
            var outside = new List<string>();
            foreach (var method in TypeCache.GetMethodsWithAttribute<MenuItem>())
            {
                var assembly = method.DeclaringType.Assembly.GetName().Name;
                if (!assembly.StartsWith("com.chisel", StringComparison.Ordinal) || assembly.Contains("tests"))
                    continue;
                foreach (var item in method.GetCustomAttributes<MenuItem>(inherit: false))
                {
                    if (!item.menuItem.StartsWith(kGameObjectMenu, StringComparison.Ordinal))
                        continue;
                    checkedAny = true;
                    if (!item.menuItem.StartsWith(kChiselGameObjectMenu, StringComparison.Ordinal))
                        outside.Add(item.menuItem);
                }
            }
            Assert.That(checkedAny, Is.True, "no Chisel item in the GameObject menu");
            Assert.That(outside, Is.Empty);
        }
    }
}
