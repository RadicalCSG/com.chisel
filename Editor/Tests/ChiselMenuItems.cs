using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The items of a GenericMenu, which the editor keeps in a field of its own, with what each does
    static class ChiselMenuItems
    {
        internal struct Item
        {
            public string                   name;       // empty for a separator
            public bool                     isSet;      // shown with a check mark
            public bool                     separator;
            public GenericMenu.MenuFunction func;       // none: shown, but can't be chosen
            public bool Enabled => func != null;
        }

        internal static Item[] Of(GenericMenu menu)
        {
            var field = typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "the editor no longer keeps a menu's items in m_MenuItems");
            var list   = (IList)field.GetValue(menu);
            var result = new Item[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var type = item.GetType();
                result[i] = new Item
                {
                    name      = ((GUIContent)type.GetField("content").GetValue(item)).text,
                    isSet     = (bool)type.GetField("on").GetValue(item),
                    separator = (bool)type.GetField("separator").GetValue(item),
                    func      = (GenericMenu.MenuFunction)type.GetField("func").GetValue(item),
                };
            }
            return result;
        }

        /// <summary>The item of the menu with this name; fails the test when there is none</summary>
        internal static Item Named(GenericMenu menu, string name)
        {
            foreach (var item in Of(menu))
            {
                if (!item.separator && item.name == name)
                    return item;
            }
            Assert.Fail($"{name} isn't in the menu");
            return default;
        }

        /// <summary>The names of the items, in the groups that the menu's separators make</summary>
        internal static List<List<string>> Groups(GenericMenu menu)
        {
            var groups = new List<List<string>> { new() };
            foreach (var item in Of(menu))
            {
                if (item.separator) groups.Add(new List<string>());
                else                groups[^1].Add(item.name);
            }
            return groups;
        }
    }
}
