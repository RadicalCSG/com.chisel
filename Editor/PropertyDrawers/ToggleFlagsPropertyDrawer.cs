using System;
using System.Reflection;
using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    [CustomPropertyDrawer(typeof(ToggleFlagsAttribute))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ToggleFlagsPropertyDrawer : PropertyDrawer
    {
        readonly static int kToggleFlagsHashCode = nameof(ToggleFlagsPropertyDrawer).GetHashCode();

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return ChiselIconRows.InGroup && property.propertyType == SerializedPropertyType.Enum ? ChiselIconRows.NoHeight : EditorGUIUtility.singleLineHeight;
        }
        
	    static Type GetBaseProperty(SerializedProperty prop)
	    {
		    // Separate the steps it takes to get to this property
		    var separatedPaths      = prop.propertyPath.Split('.');
 
		    // Go down to the root of this serialized property
		    var reflectionTarget    = prop.serializedObject.targetObject as object;
		    // Walk down the path to get the target object
		    foreach (var path in separatedPaths)
		    {
			    var fieldInfo = reflectionTarget.GetType().GetField(path);
			    reflectionTarget = fieldInfo.GetValue(reflectionTarget);
		    }
		    return reflectionTarget.GetType();
	    }

        struct ToggleIcons
        {
            public ToggleFlagAttribute  attribute;
            public MemberInfo           memberInfo;
            public int                  value;
            public GUIContent[]         iconsOn;
            public GUIContent[]         iconsOff;
            public string               name;
        }

        class ObjectTypeLookup
        {
            public Dictionary<string, Type>         propertyTypeLookup  = new Dictionary<string, Type>();
            public Dictionary<Type, ToggleIcons[]>  toggleIconLookup    = new Dictionary<Type, ToggleIcons[]>();
        }

        // one line high, as wide as the operation choices' buttons, their icons the same size
        internal sealed class Styles
        {
            public const int kButtonSize = 32;
            public static readonly Vector2 kIconSize = new(16, 16);

            public GUIStyle toggleStyleLeft;
            public GUIStyle toggleStyleMid;
            public GUIStyle toggleStyleRight;

            public Styles()
            {
                toggleStyleLeft  = OneLine(new GUIStyle("AppCommandLeft"));
                toggleStyleMid   = OneLine(new GUIStyle("AppCommandMid"));
                toggleStyleRight = OneLine(new GUIStyle("AppCommandMid"));
            }

            // a button of one line that fits its icon whole: the style's own padding is taller than a line leaves room for
            internal static GUIStyle OneLine(GUIStyle style)
            {
                style.fixedWidth  = 0;
                style.fixedHeight = 0;
                style.padding     = new RectOffset(style.padding.left, style.padding.right, 1, 1);
                return style;
            }
        }
        static Styles s_StylesInstance;
        static Styles styles => s_StylesInstance ??= new Styles();

		
        readonly static Dictionary<Type, ObjectTypeLookup> s_ObjectTypeLookup = new();

		static ToggleIcons[] GetIconsForProperty(SerializedProperty property)
        {
            var serializedObjectType = property.serializedObject.targetObject.GetType();
            if (!s_ObjectTypeLookup.TryGetValue(serializedObjectType, out var lookup))
                s_ObjectTypeLookup[serializedObjectType] = lookup = new ObjectTypeLookup();

            var propertyPath = property.propertyPath;
            if (!lookup.propertyTypeLookup.TryGetValue(propertyPath, out var type))
                lookup.propertyTypeLookup[propertyPath] = type = GetBaseProperty(property);

            if (!lookup.toggleIconLookup.TryGetValue(type, out var toggleIcons))
                lookup.toggleIconLookup[type] = toggleIcons = GetIconsForProperty(type);

            return toggleIcons;
        }

        // The icons the toggle of a member of a flags enum shows, inactive and active: those its ToggleFlagAttribute
        // names, or its own name. False for a member the attribute leaves out
        internal static bool ToggleIconsOf(MemberInfo member, out ToggleFlagAttribute attribute, out ChiselIcon inactive, out ChiselIcon active)
        {
            attribute = member.GetCustomAttribute<ToggleFlagAttribute>();
            if (attribute != null && attribute.Ignore)
            {
                inactive = active = default;
                return false;
            }
            inactive = ChiselIcon.OfToggleFlag(attribute == null ? member.Name : attribute.InactiveIcon);
            active   = ChiselIcon.OfToggleFlag(attribute == null ? member.Name : attribute.ActiveIcon);
            return true;
        }

        static ToggleIcons[] GetIconsForProperty(Type type)
        {
            var members         = type.GetMembers(BindingFlags.Public | BindingFlags.Static);
            var toggleItems     = new List<ToggleIcons>();
            foreach (var member in members)
            {
                if (!ToggleIconsOf(member, out var attribute, out var inactive, out var active))
                    continue;
                var value       = (int)Enum.Parse(type, member.Name);

                var iconsOn  = ChiselEditorResources.GetIconContent(active,   attribute?.ActiveDescription ?? string.Empty);
                var iconsOff = ChiselEditorResources.GetIconContent(inactive, attribute?.InactiveDescription ?? string.Empty);

                toggleItems.Add(new ToggleIcons
                {
                    attribute   = attribute,
                    memberInfo  = member,
                    iconsOn     = iconsOn,
                    iconsOff    = iconsOff,
                    value       = value,
                    name        = ObjectNames.NicifyVariableName(member.Name)
                });
            }
            return toggleItems.ToArray();
        }

        readonly static int kToggleButtonHashCode = $"{nameof(ToggleFlagsPropertyDrawer)}.ToggleButton".GetHashCode();
        public static int ToggleButton(Rect position, int current, int flag, GUIContent[] iconsOn, GUIContent[] iconsOff, GUIStyle style)
        {
            if (iconsOn == null)
                return current;
            var enabled = (current & flag) == flag;
            var toggleID = EditorGUIUtility.GetControlID(kToggleButtonHashCode, FocusType.Keyboard, position);
            EditorGUI.BeginChangeCheck();
            GUI.Toggle(position, toggleID, false, enabled ? iconsOn[0] : iconsOff[0], style);
            if (EditorGUI.EndChangeCheck())
            //if (GUI.Button(position, toggleID, enabled ? iconsOn[0] : iconsOff[0], style))
            {
                if (!enabled)
                    current |= flag;
                else
                    current &= ~flag;
            }
            return current;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.Enum)
            {
                EditorGUI.BeginProperty(position, label, property);
                EditorGUI.EndProperty();
                Debug.Assert(false, "ToggleFlagsAttribute needs to be used on an enum");
                return;
            }

            var toggleFlags = attribute as ToggleFlagsAttribute;
            if (ChiselIconRows.InGroup)
            {
                // the property given may be moved on to the next one
                var own   = property.Copy();
                var shown = ShownCount(GetIconsForProperty(property), toggleFlags, out var look);
                if (shown > 0)
                    // what they do is in their own tooltips, without what they set
                    ChiselIconRows.Add(label, look, shown, (rect, _) =>
                    {
                        using (new EditorGUI.PropertyScope(rect, GUIContent.none, own))
                            Buttons(rect, own, toggleFlags);
                    });
                return;
            }

            EditorGUI.BeginProperty(position, label, property);
            EditorGUILayout.BeginHorizontal();
            if (toggleFlags.ShowPrefix)
            {
                var toggleFlagsLabelID = EditorGUIUtility.GetControlID(kToggleFlagsHashCode, FocusType.Keyboard, position);
                position = EditorGUI.PrefixLabel(position, toggleFlagsLabelID, label);
            }

            Buttons(position, property, toggleFlags);
            EditorGUILayout.EndHorizontal();
            EditorGUI.EndProperty();
        }

        // how many toggles there are, and the first one's icon
        static int ShownCount(ToggleIcons[] icons, ToggleFlagsAttribute toggleFlags, out Texture look)
        {
            look = null;
            var shown = 0;
            foreach (var icon in icons)
            {
                if ((icon.value & toggleFlags.IncludeFlags) != icon.value || (icon.value & toggleFlags.ExcludeFlags) == icon.value)
                    continue;
                if (shown++ == 0)
                    look = icon.iconsOff[0].image;
            }
            return shown;
        }

        static void Buttons(Rect position, SerializedProperty property, ToggleFlagsAttribute toggleFlags)
        {
            var includeFlags = toggleFlags.IncludeFlags;
            var excludeFlags = toggleFlags.ExcludeFlags;

            var icons = GetIconsForProperty(property);
            var enumValue = property.intValue;
            // right aligned, as the operation choices are: the rows end at the same place
            var shown = ShownCount(icons, toggleFlags, out _);
            position = EnumToggleButtonsPropertyDrawer.IconButton(position, 0, Mathf.Max(1, shown));

            int lastIndex = icons.Length - 1;
            for (int i = lastIndex; i >= 0; i--)
            {
                var icon = icons[i];
                if ((icon.value & includeFlags) == icon.value &&
                    (icon.value & excludeFlags) != icon.value)
                    break;
                lastIndex--;
            }


            using var iconSize = new EditorGUIUtility.IconSizeScope(Styles.kIconSize);
            bool first = true;
            for (int i = 0; i < icons.Length; i++)
            {
                var icon = icons[i];
                if ((icon.value & includeFlags) != icon.value ||
                    (icon.value & excludeFlags) == icon.value)
                    continue;

                var last = (i == lastIndex);
                enumValue = ToggleButton(position, enumValue, icon.value, icon.iconsOn, icon.iconsOff,
                    first ? styles.toggleStyleLeft :
                    last ? styles.toggleStyleRight : 
                    styles.toggleStyleMid);
                first = false;
                position.x += position.width;
            }
            property.intValue = enumValue;
        }
    }
}
