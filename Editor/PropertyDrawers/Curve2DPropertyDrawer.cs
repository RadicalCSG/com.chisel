using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A 2D shape: whether it goes round, and its outlines' points. With one outline they are a list; with more, each
    // outline has its own points under it, and after the first whether it adds to the shape or cuts out of it
    [CustomPropertyDrawer(typeof(Curve2D))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class Curve2DPropertyDrawer : PropertyDrawer
    {
        static readonly GUIContent kClosedContent        = new("Closed Loop", "Whether the shape goes round back to where it starts. Extruded and revolved shapes always go round");
        static readonly GUIContent kAddOutlineContent    = new("Add Outline", "Adds an outline from the library in the middle: a hole when the shape is filled there");
        static readonly GUIContent kRemoveOutlineContent = new("Remove",      "Removes this outline and its points");
        const string kOperationTooltip = "Whether this outline adds to the shape, or cuts out of what the outlines before it made";
        const float  kRemoveWidth      = 64;

        static float Line    => EditorGUIUtility.singleLineHeight;
        static float Spacing => EditorGUIUtility.standardVerticalSpacing;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => Height(property, label, showsClosed: true);

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) => Draw(position, property, label, showsClosed: true);

        static int OutlineStart(SerializedProperty more, int outline) =>
            outline == 0 ? 0 : more.GetArrayElementAtIndex(outline - 1).FindPropertyRelative(nameof(ShapeOutline.firstPoint)).intValue;

        static int OutlineEnd(SerializedProperty more, SerializedProperty points, int outline) =>
            Mathf.Min(outline < more.arraySize ? OutlineStart(more, outline + 1) : points.arraySize, points.arraySize);

        // The outlines folded up, by the object they are of and their first point's id: kept while the outlines are reordered
        static readonly HashSet<(EntityId, int)> s_Collapsed = new();

        internal static float Height(SerializedProperty property, GUIContent label, bool showsClosed)
        {
            var points = property.FindPropertyRelative(nameof(Curve2D.controlPoints));
            var more   = property.FindPropertyRelative(nameof(Curve2D.moreOutlines));
            if (points == null || more == null)
                return EditorGUI.GetPropertyHeight(property, label, true);

            var height = showsClosed ? Line + Spacing : 0;
            if (more.arraySize == 0)
                return height + EditorGUI.GetPropertyHeight(points, label, true) + (points.isExpanded ? Spacing + Line : 0);

            height += Line;
            if (!points.isExpanded)
                return height;
            for (int o = 0; o <= more.arraySize; o++)
            {
                height += Spacing + Line;
                if (s_Collapsed.Contains(FoldKey(property, points, more, o)))
                    continue;
                for (int p = OutlineStart(more, o); p < OutlineEnd(more, points, o); p++)
                    height += Spacing + EditorGUI.GetPropertyHeight(points.GetArrayElementAtIndex(p), true);
            }
            return height + Spacing + Line;
        }

        // what an outline is folded up by: its object, and its first point's id (0 for one without points)
        static (EntityId, int) FoldKey(SerializedProperty property, SerializedProperty points, SerializedProperty more, int outline)
        {
            var start = OutlineStart(more, outline);
            var id    = start < OutlineEnd(more, points, outline) ? points.GetArrayElementAtIndex(start).FindPropertyRelative(nameof(CurveControlPoint2D.id)).intValue : 0;
            return (property.serializedObject.targetObject.GetEntityId(), id);
        }

        /// <summary>Whether an outline of the shape a property holds is folded up</summary>
        internal static bool IsExpanded(SerializedProperty property, int outline)
        {
            var points = property.FindPropertyRelative(nameof(Curve2D.controlPoints));
            var more   = property.FindPropertyRelative(nameof(Curve2D.moreOutlines));
            return !s_Collapsed.Contains(FoldKey(property, points, more, outline));
        }

        /// <summary>Folds an outline of the shape a property holds up, or out</summary>
        internal static void SetExpanded(SerializedProperty property, int outline, bool expanded)
        {
            var points = property.FindPropertyRelative(nameof(Curve2D.controlPoints));
            var more   = property.FindPropertyRelative(nameof(Curve2D.moreOutlines));
            var key    = FoldKey(property, points, more, outline);
            if (expanded) s_Collapsed.Remove(key);
            else          s_Collapsed.Add(key);
        }

        internal static void Draw(Rect position, SerializedProperty property, GUIContent label, bool showsClosed)
        {
            var points = property.FindPropertyRelative(nameof(Curve2D.controlPoints));
            var more   = property.FindPropertyRelative(nameof(Curve2D.moreOutlines));
            if (points == null || more == null)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            // the buttons change the whole shape, after everything is drawn: the properties drawn are of what it was
            System.Func<Curve2D, Curve2D> change = null;
            var line = new Rect(position.x, position.y, position.width, Line);
            if (showsClosed)
            {
                EditorGUI.PropertyField(line, property.FindPropertyRelative(nameof(Curve2D.closed)), kClosedContent);
                line.y += Line + Spacing;
            }

            if (more.arraySize == 0)
            {
                line.height = EditorGUI.GetPropertyHeight(points, label, true);
                EditorGUI.PropertyField(line, points, label, true);
            } else
            {
                points.isExpanded = EditorGUI.Foldout(line, points.isExpanded, label, true);
                if (points.isExpanded)
                {
                    EditorGUI.indentLevel++;
                    for (int o = 0; o <= more.arraySize; o++)
                    {
                        line = new Rect(line.x, line.yMax + Spacing, line.width, Line);
                        var operation = o == 0 ? null : more.GetArrayElementAtIndex(o - 1).FindPropertyRelative(nameof(ShapeOutline.operation));
                        var key      = FoldKey(property, points, more, o);
                        var expanded = !s_Collapsed.Contains(key);
                        if (OutlineHeader(line, o, operation, ref expanded, property.serializedObject.isEditingMultipleObjects))
                        {
                            var removed = o;
                            change = shape => shape.WithoutOutline(removed);
                        }
                        if (expanded) s_Collapsed.Remove(key);
                        else          s_Collapsed.Add(key);
                        if (!expanded)
                            continue;
                        EditorGUI.indentLevel++;
                        var start = OutlineStart(more, o);
                        for (int p = start; p < OutlineEnd(more, points, o); p++)
                        {
                            var point = points.GetArrayElementAtIndex(p);
                            line = new Rect(line.x, line.yMax + Spacing, line.width, EditorGUI.GetPropertyHeight(point, true));
                            EditorGUI.PropertyField(line, point, new GUIContent(PointName(p - start)), true);
                        }
                        EditorGUI.indentLevel--;
                    }
                    EditorGUI.indentLevel--;
                }
            }

            if (points.isExpanded)
            {
                // written to every selected shape, one shape's outlines would replace the others'
                line = new Rect(line.x, line.yMax + Spacing, line.width, Line);
                using (new EditorGUI.DisabledScope(property.serializedObject.isEditingMultipleObjects))
                {
                    var button = EditorGUI.IndentedRect(line);
                    if (EditorGUI.DropdownButton(button, kAddOutlineContent, FocusType.Passive, EditorStyles.miniPullDown))
                    {
                        // chosen once this GUI pass is over: the shape is changed then
                        var menu   = new GenericMenu();
                        var target = property.Copy();
                        foreach (var entry in ShapeLibrary.Entries)
                        {
                            var chosen = entry;
                            menu.AddItem(new GUIContent(entry.name), false, () =>
                            {
                                target.serializedObject.Update();
                                Change(target, shape => shape.WithOutlineInTheMiddle(chosen.Points()));
                                ChiselEditability.TryApply(target.serializedObject);
                            });
                        }
                        menu.DropDown(button);
                    }
                }
            }

            if (change != null)
                Change(property, change);
        }

        /// <summary>Changes the shape a property holds, when change gives one</summary>
        internal static void Change(SerializedProperty property, System.Func<Curve2D, Curve2D> change)
        {
            if (property.boxedValue is not Curve2D shape)
                return;
            shape.Validate();
            var changed = change(shape);
            if (changed == null)
                return;
            property.boxedValue = changed;
            GUI.changed = true;
        }

        // the names, made once each
        static readonly List<string> s_OutlineNames = new(), s_PointNames = new();

        // as the 2D shape window's hierarchy names it
        internal static string OutlineName(int outline)
        {
            while (s_OutlineNames.Count <= outline)
                s_OutlineNames.Add($"Outline {s_OutlineNames.Count + 1}");
            return s_OutlineNames[outline];
        }

        /// <summary>The name of a point, by which one of its outline it is</summary>
        internal static string PointName(int point)
        {
            while (s_PointNames.Count <= point)
                s_PointNames.Add($"Point {s_PointNames.Count + 1}");
            return s_PointNames[point];
        }

        static readonly GUIContent kOutlineContent  = new();
        static readonly GUIContent kOutlineNameOnly = new();
        const float kFoldoutArrowWidth = 14;
        const float kOperationIconSize = 16;
        static readonly GUIContent kAdditiveContent = new(nameof(ShapeOperation.Additive), "The first outline adds to the shape: there is nothing before it to cut");

        // An outline's name with the icon of its CSG operation, folding it up or out, then the operation and a
        // button to remove it: true when that is pressed
        static bool OutlineHeader(Rect line, int outline, SerializedProperty operation, ref bool expanded, bool several)
        {
            var shown = operation == null ? ShapeOperation.Additive : (ShapeOperation)operation.intValue;
            kOutlineContent.text    = OutlineName(outline);
            kOutlineContent.image   = ChiselShapeOutlineTreeView.LookOf(shown).image;
            kOutlineContent.tooltip = kOperationTooltip;
            // only the name folds: a click on the operation opens its menu. Where labels are narrow (the 2D shape
            // window's panel) the operation starts after the name, not over it
            kOutlineNameOnly.text = kOutlineContent.text;
            var named = EditorGUI.IndentedRect(line).x - line.x + kFoldoutArrowWidth + kOperationIconSize + Spacing +
                        EditorStyles.label.CalcSize(kOutlineNameOnly).x;
            var name  = new Rect(line.x, line.y, Mathf.Max(EditorGUIUtility.labelWidth, named), line.height);
            var field = new Rect(name.xMax, line.y, line.xMax - name.xMax - kRemoveWidth - Spacing, line.height);
            using (new EditorGUIUtility.IconSizeScope(new Vector2(kOperationIconSize, kOperationIconSize)))
                expanded = EditorGUI.Foldout(name, expanded, kOutlineContent, true);
            // the field rect starts after the label, wherever the indent is
            var indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            if (operation == null) EditorGUI.LabelField(field, kAdditiveContent);
            else                   EnumToggleButtonsPropertyDrawer.Buttons(field, operation, GUIContent.none, typeof(ShapeOperation));
            EditorGUI.indentLevel = indent;
            using (new EditorGUI.DisabledScope(several))
                return GUI.Button(new Rect(field.xMax + Spacing, line.y, kRemoveWidth, line.height), kRemoveOutlineContent, EditorStyles.miniButton);
        }
    }
}
