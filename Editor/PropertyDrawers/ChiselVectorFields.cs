using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// Vectors drawn as Unity draws its own, so they look like the Transform's in each Unity version (Unity 7 draws
    /// vectors differently from Unity 6, but not Unity.Mathematics ones), with the names of their numbers given (U and V
    /// for a texture's) and, for a value with a unit, the unit at the right of each number.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselVectorFields
    {
        internal static readonly GUIContent[] kXY  = { new("X"), new("Y") };
        internal static readonly GUIContent[] kXYZ = { new("X"), new("Y"), new("Z") };
        internal static readonly GUIContent[] kUV  = { new("U"), new("V") };
        internal static readonly GUIContent[] kXZ  = { new("X"), new("Z") };

        // the space Unity leaves between the numbers of a vector field
        const float kSpacing = 4;
        static readonly int kFieldHash = "ChiselVectorField".GetHashCode();

        // the numbers being edited, reused so drawing allocates nothing
        static readonly float[] s_Values2 = new float[2];
        static readonly float[] s_Values3 = new float[3];
        static readonly float[] s_Before  = new float[3];
        static readonly SerializedProperty[] s_Parts = new SerializedProperty[3];

        /// <summary>A vector property with x, y and maybe z (float2, float3, Vector2 or Vector3), on its own line(s),
        /// its numbers named by names (X, Y and Z when null), shown in kind's unit when given.
        /// Of the objects edited, only the numbers changed are set, so editing one keeps the others each object has.</summary>
        internal static void Layout(SerializedProperty property, GUIContent label, GUIContent[] names = null, ChiselValueKind? kind = null)
        {
            var type = property.FindPropertyRelative("z") != null ? SerializedPropertyType.Vector3 : SerializedPropertyType.Vector2;
            Field(EditorGUILayout.GetControlRect(true, EditorGUI.GetPropertyHeight(type, label)), property, label, names, kind);
        }

        /// <summary>A vector property in position, as <see cref="Layout(SerializedProperty, GUIContent, GUIContent[], ChiselValueKind?)"/> draws it</summary>
        internal static void Field(Rect position, SerializedProperty property, GUIContent label, GUIContent[] names = null, ChiselValueKind? kind = null)
        {
            var parts = s_Parts;
            parts[0] = property.FindPropertyRelative("x");
            parts[1] = property.FindPropertyRelative("y");
            parts[2] = property.FindPropertyRelative("z");
            using (var scope = new EditorGUI.PropertyScope(position, label, property))
                Parts(position, scope.content, parts[2] != null ? 3 : 2, names, kind);
        }

        /// <summary>Two float properties on one row, as the numbers of one vector, named X and Z when names is null</summary>
        internal static void Pair(Rect position, SerializedProperty first, SerializedProperty second, GUIContent label, GUIContent[] names = null, ChiselValueKind? kind = null)
        {
            var parts = s_Parts;
            parts[0] = first;
            parts[1] = second;
            parts[2] = null;
            using (new EditorGUI.PropertyScope(position, GUIContent.none, second))
            using (var scope = new EditorGUI.PropertyScope(position, label, first))
                Parts(position, scope.content, 2, names ?? kXZ, kind);
        }

        // The first count of s_Parts as one vector; of the objects edited, only the numbers changed are set
        static void Parts(Rect position, GUIContent label, int count, GUIContent[] names, ChiselValueKind? kind)
        {
            var parts  = s_Parts;
            var values = count == 3 ? s_Values3 : s_Values2;
            var mixedValue = false;
            for (int i = 0; i < count; i++)
            {
                values[i]   = kind.HasValue ? ChiselValueFieldGUI.ToShown(kind.Value, parts[i].floatValue) : parts[i].floatValue;
                s_Before[i] = values[i];
                mixedValue |= parts[i].hasMultipleDifferentValues;
            }

            if (Numbers(position, label, names, values, kind, mixedValue))
            {
                // a number converted back from its unit only when it was changed, so the others keep their exact values
                for (int i = 0; i < count; i++)
                {
                    if (values[i] != s_Before[i])
                        parts[i].floatValue = kind.HasValue ? ChiselValueFieldGUI.FromShown(kind.Value, values[i]) : values[i];
                }
            }
            System.Array.Clear(parts, 0, parts.Length);
        }

        /// <summary>The numbers in values (2 or 3) after label, named by names (X, Y and Z when null), with kind's unit
        /// at the right of each when given; true when one was changed</summary>
        internal static bool Numbers(Rect position, GUIContent label, GUIContent[] names, float[] values, ChiselValueKind? kind, bool mixed)
        {
            var count = values.Length;
            names ??= count == 3 ? kXYZ : kXY;
            var numbers = NumbersRect(position, label);
            var wasMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            EditorGUI.MultiFloatField(numbers, names, values);
            var changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = wasMixed;
            if (kind.HasValue)
            {
                var width = (numbers.width - (count - 1) * kSpacing) / count;
                for (int i = 0; i < count; i++)
                    ChiselValueFieldGUI.DrawSuffix(new Rect(numbers.x + i * (width + kSpacing), numbers.y, width, numbers.height), kind.Value);
            }
            return changed;
        }

        /// <summary>The numbers in values after label, as <see cref="Numbers(Rect, GUIContent, GUIContent[], float[], ChiselValueKind?, bool)"/>
        /// draws them, each shown mixed by itself when mixed says so, as Unity shows a vector of several objects; changed
        /// tells which were edited, true when one was</summary>
        internal static bool Numbers(Rect position, GUIContent label, GUIContent[] names, float[] values, ChiselValueKind? kind, bool[] mixed, bool[] changed)
        {
            var count   = values.Length;
            var numbers = NumbersRect(position, label);
            var width   = (numbers.width - (count - 1) * kSpacing) / count;
            var any     = false;
            // numbers has the indent already
            var indent  = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            for (int i = 0; i < count; i++)
            {
                s_OneName[0]  = (names ?? (count == 3 ? kXYZ : kXY))[i];
                s_OneValue[0] = values[i];
                changed[i]    = Numbers(new Rect(numbers.x + i * (width + kSpacing), numbers.y, width, numbers.height), GUIContent.none, s_OneName, s_OneValue, kind, mixed[i]);
                if (!changed[i])
                    continue;
                values[i] = s_OneValue[0];
                any       = true;
            }
            EditorGUI.indentLevel = indent;
            return any;
        }

        static readonly GUIContent[] s_OneName  = new GUIContent[1];
        static readonly float[]      s_OneValue = new float[1];

        // Where the numbers go, laid out as Unity lays out its own vector fields: after the label in wide mode, otherwise
        // on the line below it, indented. Two numbers fill the row as three do, with no empty space after them
        static Rect NumbersRect(Rect position, GUIContent label)
        {
            Rect numbers;
            if (!ChiselGUIUtility.LabelHasContent(label))
            {
                numbers = EditorGUI.IndentedRect(position);
            } else
            {
                var id = GUIUtility.GetControlID(kFieldHash, FocusType.Keyboard, position);
                if (EditorGUIUtility.wideMode)
                {
                    numbers = EditorGUI.PrefixLabel(position, id, label);
                } else
                {
                    var labelRect = EditorGUI.IndentedRect(new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight));
                    EditorGUI.HandlePrefixLabel(position, labelRect, label, id);
                    numbers = position;
                    numbers.yMin += EditorGUIUtility.singleLineHeight;
                    EditorGUI.indentLevel++;
                    numbers = EditorGUI.IndentedRect(numbers);
                    EditorGUI.indentLevel--;
                }
            }
            numbers.height = EditorGUIUtility.singleLineHeight;
            return numbers;
        }
    }
}
