using System;
using System.Collections.Generic;
using System.Reflection;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A group of settings with the ones chosen by their icons first, side by side on as few rows as they fit on, and the
    // others under them. A setting that shares its row has its name in its icons' tooltips; the ones that have the same
    // icons have their names in front of them
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselIconRows
    {
        // the least between the buttons of one setting and the next
        internal const float kGap = 8;
        // an icon with its button's edges
        const float kMinButtonSize = 22;
        // what the rows are made to fit in: an overlay's settings with a scrollbar beside them. It has to be known before
        // there is a layout
        const float kRowWidth = 275;
        // how high the drawer of a setting with icons says it is in a group, as one that is hidden does
        public static float NoHeight => -EditorGUIUtility.standardVerticalSpacing;

        internal struct Choice
        {
            public GUIContent   label;
            public Texture      look;       // the same for settings with the same icons
            public int          count;      // of its buttons
            // draws its buttons, filling this, with its name in their tooltips when there is one
            public Action<Rect, string> draw;
        }

        internal struct Row
        {
            public List<int> choices;
            public bool      labelled;
        }

        static readonly List<Choice> s_Choices = new();

        enum Pass { None, Icons, Others }
        static Pass s_Pass;

        /// <summary>Whether settings are drawn in a group now, so the ones with icons take no row of their own</summary>
        public static bool InGroup => s_Pass != Pass.None;

        /// <summary>Whether this is when a group's settings with icons are added; and when its others are drawn</summary>
        public static bool AddsIcons  => s_Pass == Pass.Icons;
        public static bool SkipsIcons => s_Pass == Pass.Others;

        /// <summary>A group of settings, drawn by this: it is called for the icons, and then for the others, and has to draw
        /// each setting by PropertyField here, or leave out what isn't asked for itself</summary>
        public static void Group(Action settings)
        {
            s_Choices.Clear();
            try
            {
                s_Pass = Pass.Icons;
                settings();
                s_Pass = Pass.None;
                DrawRows();
                s_Pass = Pass.Others;
                settings();
            }
            finally
            {
                s_Pass = Pass.None;
                s_Choices.Clear();
            }
        }

        /// <summary>A setting drawn by its own drawer, in a group or not</summary>
        public static void PropertyField(SerializedProperty property, GUIContent label = null)
        {
            if (InGroup)
            {
                // hidden, or with icons: these are added by their drawer, which needs no place
                var hasNoRow = EditorGUI.GetPropertyHeight(property, label, true) < 0;
                if (hasNoRow && AddsIcons)
                    EditorGUI.PropertyField(default, property, label, true);
                if (hasNoRow || AddsIcons)
                    return;
            }
            EditorGUILayout.PropertyField(property, label, true);
        }

        /// <summary>Whether a field's own drawer takes no row for it now, for one that is drawn by another drawer first</summary>
        public static bool Collects(FieldInfo field, SerializedProperty property)
        {
            if (!InGroup)
                return false;
            return field.IsDefined(typeof(BoolToggleIconsAttribute), true) ||
                   field.IsDefined(typeof(ToggleFlagsAttribute), true) ||
                   (field.IsDefined(typeof(EnumToggleButtonsAttribute), true) && EnumToggleButtonsPropertyDrawer.IsCollected(property, field.FieldType));
        }

        /// <summary>A setting with buttons of these icons (inactive, active)</summary>
        public static void Add(GUIContent label, GUIContent[][] icons, Action<Rect, string> draw)
        {
            Add(label, icons[0][0].image, icons.Length, draw);
        }

        public static void Add(GUIContent label, Texture look, int count, Action<Rect, string> draw)
        {
            // Unity uses the label it gives to a drawer again for the next one
            s_Choices.Add(new Choice { label = new GUIContent(label), look = look, count = count, draw = draw });
        }

        // Which settings go on which row, each row in the order they were added, the rows by their first
        internal static List<Row> RowsOf(List<Choice> choices, float width, Func<string, float> textWidth)
        {
            var rows  = new List<Row>();
            var alike = new List<int>();
            var taken = new bool[choices.Count];
            for (int i = 0; i < choices.Count; i++)
            {
                if (taken[i])
                    continue;
                // the ones with the same icons as this one; or, when it has icons of its own, all others that have
                alike.Clear();
                var labelled = HasSameLook(choices, i);
                for (int j = i; j < choices.Count; j++)
                {
                    if (labelled ? choices[j].look == choices[i].look : !HasSameLook(choices, j))
                    {
                        alike.Add(j);
                        taken[j] = true;
                    }
                }

                var row = new Row { choices = new List<int>(), labelled = labelled };
                foreach (var index in alike)
                {
                    row.choices.Add(index);
                    if (row.choices.Count == 1 || WidthOf(choices, row, textWidth) <= width)
                        continue;
                    row.choices.RemoveAt(row.choices.Count - 1);
                    rows.Add(row);
                    row = new Row { choices = new List<int> { index }, labelled = labelled };
                }
                rows.Add(row);
            }
            // alone on its row there is room for its name
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].choices.Count == 1)
                    rows[i] = new Row { choices = rows[i].choices, labelled = true };
            }
            return rows;
        }

        static bool HasSameLook(List<Choice> choices, int index)
        {
            for (int i = 0; i < choices.Count; i++)
            {
                if (i != index && choices[i].look == choices[index].look)
                    return true;
            }
            return false;
        }

        // the least a row needs
        static float WidthOf(List<Choice> choices, in Row row, Func<string, float> textWidth)
        {
            var width = (row.choices.Count - 1) * kGap + ButtonsIn(choices, row) * kMinButtonSize;
            return row.labelled ? width + textWidth(NamesOf(choices, row)) + kGap : width;
        }

        static int ButtonsIn(List<Choice> choices, in Row row)
        {
            var count = 0;
            foreach (var index in row.choices)
                count += choices[index].count;
            return count;
        }

        static string NamesOf(List<Choice> choices, in Row row)
        {
            return string.Join(" / ", row.choices.ConvertAll(index => choices[index].label.text));
        }

        static void DrawRows()
        {
            if (s_Choices.Count == 0)
                return;
            // drawing one may leave the GUI early
            var choices = new List<Choice>(s_Choices);
            s_Choices.Clear();
            foreach (var row in RowsOf(choices, kRowWidth, text => EditorStyles.label.CalcSize(new GUIContent(text)).x))
                DrawRow(EditorGUILayout.GetControlRect(), choices, row);
        }

        static void DrawRow(Rect position, List<Choice> choices, in Row row)
        {
            if (row.labelled && row.choices.Count == 1)
                position = EditorGUI.PrefixLabel(position, choices[row.choices[0]].label);
            else if (row.labelled)
            {
                var names = new GUIContent(NamesOf(choices, row));
                var label = new Rect(position.x, position.y, EditorStyles.label.CalcSize(names).x, position.height);
                EditorGUI.LabelField(label, names);
                position.xMin = label.xMax + kGap;
            }

            var buttons = ButtonsIn(choices, row);
            var gaps    = row.choices.Count - 1;
            var size    = Mathf.Min((position.width - gaps * kGap) / buttons, ToggleFlagsPropertyDrawer.Styles.kButtonSize);
            // from the left to the right end of the row, the room that is left shared between the settings
            var gap     = gaps > 0 ? (position.width - buttons * size) / gaps : 0;
            var x       = position.x;
            foreach (var index in row.choices)
            {
                var choice = choices[index];
                var rect   = new Rect(x, position.y, choice.count * size, position.height);
                choice.draw(rect, gaps > 0 ? choice.label.text : null);
                x = rect.xMax + gap;
            }
        }
    }
}
