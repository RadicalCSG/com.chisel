using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A point of a path: where it is, how it's sized and rolled, and how the curve goes through it. Its tangents are
    // shown only when it has its own (Mirrored, Continuous, Broken); a change of mode, or of a tangent, is made on the
    // path it is in, so a point that gets tangents starts with the ones AutoSmooth would make
    [CustomPropertyDrawer(typeof(ChiselPathPoint))]
    public sealed class ChiselPathPointPropertyDrawer : PropertyDrawer
    {
        const string kSegmentsArray = "." + nameof(ChiselPath.segments) + ".Array.data[";

        static readonly GUIContent kTangentInContent  = new("Tangent In",  "From the point towards the one before it: the curve comes in along it");
        static readonly GUIContent kTangentOutContent = new("Tangent Out", "From the point towards the one after it: the curve goes on along it");
        static readonly GUIContent kTangentModeContent = new("Tangent Mode", "How the curve goes through the point: straight (Linear), smooth through its neighbours (Auto Smooth), or along tangents of its own");

        static bool HasOwnTangents(SerializedProperty point)
        {
            var mode = (ChiselPathTangentMode)point.FindPropertyRelative(nameof(ChiselPathPoint.tangentMode)).enumValueIndex;
            return mode != ChiselPathTangentMode.Linear && mode != ChiselPathTangentMode.AutoSmooth;
        }

        static bool Shown(SerializedProperty child, bool hasOwnTangents)
        {
            return hasOwnTangents || (child.name != nameof(ChiselPathPoint.tangentIn) && child.name != nameof(ChiselPathPoint.tangentOut));
        }

        // the path the point is in, and which of its points it is
        static bool TryGetPath(SerializedProperty point, out SerializedProperty pathProperty, out int index)
        {
            pathProperty = null;
            index = -1;
            var propertyPath = point.propertyPath;
            var start = propertyPath.LastIndexOf(kSegmentsArray, System.StringComparison.Ordinal);
            if (start < 0 || !propertyPath.EndsWith("]"))
                return false;
            var number = propertyPath.Substring(start + kSegmentsArray.Length, propertyPath.Length - start - kSegmentsArray.Length - 1);
            if (!int.TryParse(number, out index))
                return false;
            pathProperty = point.serializedObject.FindProperty(propertyPath.Substring(0, start));
            return pathProperty != null && pathProperty.boxedValue is ChiselPath;
        }

        static void CopyTo(SerializedProperty point, in ChiselPathPoint value)
        {
            point.FindPropertyRelative(nameof(ChiselPathPoint.tangentIn)).vector3Value    = value.tangentIn;
            point.FindPropertyRelative(nameof(ChiselPathPoint.tangentOut)).vector3Value   = value.tangentOut;
            point.FindPropertyRelative(nameof(ChiselPathPoint.tangentMode)).enumValueIndex = (int)value.tangentMode;
        }

        static void CopyTo(SerializedProperty pathProperty, ChiselPath path)
        {
            var segments = pathProperty.FindPropertyRelative(nameof(ChiselPath.segments));
            for (int i = 0; i < path.segments.Length; i++)
                CopyTo(segments.GetArrayElementAtIndex(i), path.segments[i]);
        }

        internal static void SetTangentMode(SerializedProperty point, ChiselPathTangentMode mode)
        {
            if (TryGetPath(point, out var pathProperty, out var index))
            {
                var path = new ChiselPath((ChiselPath)pathProperty.boxedValue);
                path.SetTangentMode(index, mode);
                CopyTo(pathProperty, path);
                return;
            }
            var value = (ChiselPathPoint)point.boxedValue;
            value.SetTangentMode(mode);
            CopyTo(point, value);
        }

        internal static void SetTangent(SerializedProperty point, int side, Vector3 tangent)
        {
            if (TryGetPath(point, out var pathProperty, out var index))
            {
                var path = new ChiselPath((ChiselPath)pathProperty.boxedValue);
                path.SetTangent(index, side, tangent);
                CopyTo(pathProperty, path);
                return;
            }
            var value = (ChiselPathPoint)point.boxedValue;
            value.SetTangent(side, tangent);
            CopyTo(point, value);
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var height = EditorGUIUtility.singleLineHeight;
            if (!property.isExpanded)
                return height;
            var hasOwnTangents = HasOwnTangents(property);
            var child = property.Copy();
            var end   = property.GetEndProperty();
            for (var more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
            {
                if (Shown(child, hasOwnTangents))
                    height += EditorGUIUtility.standardVerticalSpacing + EditorGUI.GetPropertyHeight(child, true);
            }
            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            property.isExpanded = EditorGUI.Foldout(line, property.isExpanded, label, true);
            if (property.isExpanded)
            {
                var hasOwnTangents = HasOwnTangents(property);
                EditorGUI.indentLevel++;
                var child = property.Copy();
                var end   = property.GetEndProperty();
                for (var more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
                {
                    if (!Shown(child, hasOwnTangents))
                        continue;
                    line.y     += line.height + EditorGUIUtility.standardVerticalSpacing;
                    line.height = EditorGUI.GetPropertyHeight(child, true);
                    switch (child.name)
                    {
                        case nameof(ChiselPathPoint.tangentMode):
                        {
                            EditorGUI.BeginChangeCheck();
                            EditorGUI.showMixedValue = child.hasMultipleDifferentValues;
                            var mode = (ChiselPathTangentMode)EditorGUI.EnumPopup(line, kTangentModeContent, (ChiselPathTangentMode)child.enumValueIndex);
                            EditorGUI.showMixedValue = false;
                            if (EditorGUI.EndChangeCheck())
                                SetTangentMode(property, mode);
                            break;
                        }
                        case nameof(ChiselPathPoint.tangentIn):
                        case nameof(ChiselPathPoint.tangentOut):
                        {
                            var side = child.name == nameof(ChiselPathPoint.tangentIn) ? 0 : 1;
                            EditorGUI.BeginChangeCheck();
                            EditorGUI.PropertyField(line, child, side == 0 ? kTangentInContent : kTangentOutContent, true);
                            if (EditorGUI.EndChangeCheck())
                                SetTangent(property, side, child.vector3Value);
                            break;
                        }
                        default:
                        {
                            EditorGUI.PropertyField(line, child, true);
                            break;
                        }
                    }
                }
                EditorGUI.indentLevel--;
            }
            EditorGUI.EndProperty();
        }
    }
}
