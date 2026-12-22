using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselCompositeGUI
    {
        const int       kOperationToggleWidth   = 32;
        const string    kAdditiveTooltip        = "Additive: adds its shape";
        const string    kSubtractiveTooltip     = "Subtractive: cuts its shape out of what comes before it in the hierarchy";
        const string    kIntersectingTooltip    = "Intersecting: of what comes before it in the hierarchy, keeps only what is inside its shape";
        const string    kAutomaticTooltip       = "Automatic: pulled out of a surface it adds, pushed into it it cuts (the other way round in the subtractive workflow); drawn away from any model it adds";

        class Styles
        {
            public GUIStyle   leftButton;
            public GUIStyle   midButton;
            public GUIStyle   rightButton;
            
            public Styles()
            {
                leftButton  = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandLeft"));
                midButton   = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
                rightButton = ToggleFlagsPropertyDrawer.Styles.OneLine(new GUIStyle("AppCommandMid"));
            }
        };

        static Styles s_Styles;

        readonly static int kToggleHashCode = $"{nameof(ChiselCompositeGUI)}.Toggle".GetHashCode();

        static bool Toggle(ref Rect toggleRect, bool selected, GUIContent[] content, GUIStyle style)
        {
            var selectedContent = selected ? content[1] : content[0];

            EditorGUI.BeginChangeCheck();
            var toggleID = EditorGUIUtility.GetControlID(kToggleHashCode, FocusType.Keyboard, toggleRect);
            var result = GUI.Toggle(toggleRect, toggleID, selected, selectedContent, style);
            toggleRect.x += toggleRect.width;

            return EditorGUI.EndChangeCheck() && result;
        }

        readonly static int kOperationHashCode = $"{nameof(ChiselCompositeGUI)}.Operation".GetHashCode();
        /// <summary>The Operation label and the operation choices, in one line's rect</summary>
        public static void ChooseGeneratorOperation(Rect rect, ref CSGOperationType? operation)
        {
            if (s_Styles == null)
                s_Styles = new Styles();

            EditorGUI.BeginChangeCheck();
            rect.yMin+=2;
            var toggleFlagsLabelID = EditorGUIUtility.GetControlID(kOperationHashCode, FocusType.Keyboard, rect);
            EditorGUI.PrefixLabel(rect, toggleFlagsLabelID, EditorGUIUtility.TrTextContent("Operation"));
            rect.yMin-=2;
            var result = ChiselCompositeGUI.ShowOperationChoicesInternal(rect, operation);
            if (EditorGUI.EndChangeCheck()) { operation = result; }
        }

        public static void ShowOperationChoicesInternal(Rect rect, SerializedProperty operationProp, bool showLabel = false)
        {
            if (operationProp == null)
                return;

            EditorGUI.BeginChangeCheck();
            if (showLabel)
            {
                rect.yMin += 2;
                EditorGUI.PrefixLabel(rect, EditorGUIUtility.TrTextContent(operationProp.displayName));
                rect.yMin -= 2;
            }
            var result  = ShowOperationChoicesInternal(rect, operationProp.hasMultipleDifferentValues ? (CSGOperationType?)null : (CSGOperationType)operationProp.enumValueIndex, false);
            if (EditorGUI.EndChangeCheck() && result.HasValue)
            {
                operationProp.enumValueIndex = (int)result.Value;
                ChiselEditability.TryApply(operationProp.serializedObject);
                GUI.changed = true;
            }
        }

        /// <summary>Where a button goes at the start of the space it has: as wide as it is with its name when that fits,
        /// else its icon alone, as wide as an operation choice; false when not even that fits</summary>
        internal static bool TryFitButton(Rect space, float widthWithName, out Rect button, out bool withName)
        {
            button   = space;
            withName = widthWithName <= space.width;
            if (withName)
            {
                button.width = widthWithName;
                return true;
            }
            button.width = kOperationToggleWidth;
            return kOperationToggleWidth <= space.width;
        }

        const int kLeftStylePadding = 0;
        public static int GetOperationChoicesInternalWidth(bool showAuto = true)
        {
            var width = (kOperationToggleWidth * 3);
            if (showAuto)
                width += kOperationToggleWidth;
            else
                width += kLeftStylePadding;
            return width;
        }

        public static CSGOperationType? ShowOperationChoicesInternal(Rect rect, CSGOperationType? operation, bool showAuto = true)
        {
            if (s_Styles == null)
                s_Styles = new Styles();

            var additiveIcon        = ChiselEditorResources.GetIconContent(ChiselIcon.Additive,     kAdditiveTooltip);
            var subtractiveIcon     = ChiselEditorResources.GetIconContent(ChiselIcon.Subtractive,  kSubtractiveTooltip);
            var intersectingIcon    = ChiselEditorResources.GetIconContent(ChiselIcon.Intersecting, kIntersectingTooltip);

            using (new EditorGUIUtility.IconSizeScope(new Vector2(16, 16)))     // This ensures that the icons will be the same size on regular displays and HDPI displays
                                                                                // Note that the loaded images are different sizes on different displays
            {
                Rect toggleRect = rect;
                toggleRect.xMin = toggleRect.xMax - GetOperationChoicesInternalWidth(showAuto);

                if (showAuto)
                {
                    toggleRect.width = kOperationToggleWidth;
                    if (Toggle(ref toggleRect, !operation.HasValue, ChiselEditorResources.GetIconContent(ChiselIcon.Automatic, kAutomaticTooltip), s_Styles.leftButton))
                        return null;
                } else
                    toggleRect.width = kOperationToggleWidth + kLeftStylePadding;

                var operationType = !operation.HasValue ? ((CSGOperationType)255) : (operation.Value);
                if (Toggle(ref toggleRect, (operationType == CSGOperationType.Additive), additiveIcon, showAuto ? s_Styles.midButton : s_Styles.leftButton))
                    return CSGOperationType.Additive;
                if (!showAuto)
                    toggleRect.width -= kLeftStylePadding;
                if (Toggle(ref toggleRect, (operationType == CSGOperationType.Subtractive), subtractiveIcon, s_Styles.midButton))
                    return CSGOperationType.Subtractive;
                if (Toggle(ref toggleRect, (operationType == CSGOperationType.Intersecting), intersectingIcon, s_Styles.rightButton))
                    return CSGOperationType.Intersecting;
                return operationType;
            }
        }
    }
}
