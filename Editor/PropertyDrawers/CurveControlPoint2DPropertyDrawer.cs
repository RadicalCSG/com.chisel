using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A point of a 2D shape as its fields are, but whether the side from it is smooth only where the shape has sides
    // that can be (the extruded and the revolved shape, and a shared one), and its radius only where it is rounded
    [CustomPropertyDrawer(typeof(CurveControlPoint2D))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class CurveControlPoint2DPropertyDrawer : PropertyDrawer
    {
        internal static readonly GUIContent kSmoothSideContent = new("Smooth Side", "Whether the side from this point to the next shades smooth, as one surface with the smooth sides next to it");

        internal static bool ShowsSmoothSide(SerializedObject serializedObject)
        {
            foreach (var target in serializedObject.targetObjects)
            {
                if (!ShowsSmoothSide(target))
                    return false;
            }
            return true;
        }

        /// <summary>Whether the sides of an object's shape can be smooth</summary>
        internal static bool ShowsSmoothSide(Object target) => target is IChiselShapeSides or IChiselSharedShape;

        static bool IsRounded(SerializedProperty point)
        {
            return MayBeRounded(point.FindPropertyRelative(nameof(CurveControlPoint2D.constraint1))) ||
                   MayBeRounded(point.FindPropertyRelative(nameof(CurveControlPoint2D.constraint2)));
        }

        // rounded, or one of several selected points' may be
        static bool MayBeRounded(SerializedProperty constraint)
        {
            return constraint != null && (constraint.hasMultipleDifferentValues || constraint.intValue == (int)ControlPointConstraint.Rounded);
        }

        static bool Shown(SerializedProperty child, bool showsSmoothSide, bool isRounded)
        {
            if (child.name == nameof(CurveControlPoint2D.smoothSide))
                return showsSmoothSide;
            if (child.name == nameof(CurveControlPoint2D.radius))
                return isRounded;
            return true;
        }

        // every field of a point is on one line: narrow, its numbers get narrower, not moved under their label
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var height = EditorGUIUtility.singleLineHeight;
            if (!property.isExpanded)
                return height;
            var wideMode = EditorGUIUtility.wideMode;
            EditorGUIUtility.wideMode = true;
            var showsSmoothSide = ShowsSmoothSide(property.serializedObject);
            var isRounded = IsRounded(property);
            var child = property.Copy();
            var end   = property.GetEndProperty();
            for (var more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
            {
                if (Shown(child, showsSmoothSide, isRounded))
                    height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(child, true);
            }
            EditorGUIUtility.wideMode = wideMode;
            return height;
        }

        internal static readonly GUIContent kPositionContent = new("Position");
        internal static readonly GUIContent kTangent1Content = new("Tangent 1");
        internal static readonly GUIContent kTangent2Content = new("Tangent 2");
        // named as the menus name a point's type
        internal static readonly GUIContent kType1Content    = new("Type 1", "How the side before the point meets it");
        internal static readonly GUIContent kType2Content    = new("Type 2", "How the side after the point meets it");
        internal static readonly GUIContent kRadiusContent   = new("Radius");

        // every label a point's fields have, the widest giving the room labels need so none is cut off
        static readonly GUIContent[] kLabels =
        {
            kPositionContent, kTangent1Content, kTangent2Content, kType1Content, kType2Content, kSmoothSideContent, kRadiusContent
        };
        static float s_LabelsWidth;

        /// <summary>How wide the widest label of a point's fields is</summary>
        internal static float LabelsWidth()
        {
            if (s_LabelsWidth > 0)
                return s_LabelsWidth;
            var width = 0f;
            foreach (var content in kLabels)
                width = Mathf.Max(width, EditorStyles.label.CalcSize(content).x);
            return s_LabelsWidth = width;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            property.isExpanded = EditorGUI.Foldout(line, property.isExpanded, label, true);
            if (property.isExpanded)
            {
                var showsSmoothSide = ShowsSmoothSide(property.serializedObject);
                var isRounded  = IsRounded(property);
                var wideMode   = EditorGUIUtility.wideMode;
                var labelWidth = EditorGUIUtility.labelWidth;
                EditorGUI.indentLevel++;
                EditorGUIUtility.wideMode   = true;
                EditorGUIUtility.labelWidth = Mathf.Max(labelWidth, EditorGUI.IndentedRect(line).x - line.x + LabelsWidth());
                var child = property.Copy();
                var end   = property.GetEndProperty();
                for (var more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
                {
                    if (!Shown(child, showsSmoothSide, isRounded))
                        continue;
                    line.y     += line.height + EditorGUIUtility.standardVerticalSpacing;
                    line.height = EditorGUI.GetPropertyHeight(child, true);
                    if (child.name == nameof(CurveControlPoint2D.smoothSide))
                        EditorGUI.PropertyField(line, child, kSmoothSideContent, true);
                    else if (child.propertyType == SerializedPropertyType.Vector2)
                        ChiselVectorFields.Field(line, child, LabelOf(child), null, ChiselValueKind.Distance);
                    else
                        EditorGUI.PropertyField(line, child, LabelOf(child), true);
                }
                EditorGUIUtility.wideMode   = wideMode;
                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUI.indentLevel--;
            }
            EditorGUI.EndProperty();
        }

        static GUIContent LabelOf(SerializedProperty child) => child.name switch
        {
            nameof(CurveControlPoint2D.position)    => kPositionContent,
            nameof(CurveControlPoint2D.tangent1)    => kTangent1Content,
            nameof(CurveControlPoint2D.tangent2)    => kTangent2Content,
            nameof(CurveControlPoint2D.constraint1) => kType1Content,
            nameof(CurveControlPoint2D.constraint2) => kType2Content,
            nameof(CurveControlPoint2D.radius)      => kRadiusContent,
            _                                       => new GUIContent(child.displayName),
        };
    }
}
