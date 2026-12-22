using System;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEngine;
using UnityEditor;
using UnityEditor.EditorTools;
#if !UNITY_2020_2_OR_NEWER
using ToolManager = UnityEditor.EditorTools;
#endif

namespace Chisel.Editors
{
    public abstract partial class ChiselPlacementToolInstanceWithDefinition<PlacementToolDefinitionType, DefinitionType, Generator> 
        : ChiselPlacementToolInstance
        // Placement tool definition needs to be a ScriptableObject so we can create an Editor for it
        where PlacementToolDefinitionType : ScriptableObject 
        // We need the DefinitionType to be able to strongly type the Generator
        where DefinitionType              : IChiselNodeGenerator, new()
        where Generator                   : ChiselNodeGeneratorComponent<DefinitionType>
    {
        public override void OnActivate()   { EnsureInitialized(); base.OnActivate(); generatedComponent = null; forceOperation = null; LoadValues(PlacementToolDefinition); }
        public override void OnDeactivate() { base.OnDeactivate(); generatedComponent = null; SaveValues(PlacementToolDefinition); }


        SerializedObject            serializedObject;
        PlacementToolDefinitionType placementToolDefinitionInternal;
        void EnsureInitialized()
        {
            // We can't just new the PlacementToolDefinitionType, we need to use CreateInstance because it's a ScriptableObject
            if (placementToolDefinitionInternal == null)
            {
                placementToolDefinitionInternal = ScriptableObject.CreateInstance<PlacementToolDefinitionType>();
                placementToolDefinitionInternal.hideFlags = HideFlags.DontSave;
            }
            // We need a serializedObject pointing to our PlacementToolDefinition (ScriptableObject) so we can let Unity show 
            // the contents of the placementToolDefinition, the same way we show things in the inspector
            if (serializedObject == null)
                serializedObject = new SerializedObject(placementToolDefinitionInternal);
        }
        

        protected internal PlacementToolDefinitionType PlacementToolDefinition
        {
            get
            {
                EnsureInitialized();
                return placementToolDefinitionInternal;
            }
        }
        protected CSGOperationType?                             forceOperation  = null;
        protected Type                                          generatorType   = typeof(Generator);
        protected ChiselNodeGeneratorComponent<DefinitionType>  generatedComponent;

        /// <summary>The generator made of what is being drawn; null while nothing is</summary>
        internal ChiselNodeGeneratorComponent<DefinitionType>   DrawnComponent => generatedComponent;

        /// <summary>What the generator being drawn is made of besides the tool's options: what is drawn, in its frame,
        /// over the model beneath it, with the operation chosen. While it and the options stay the same it isn't made again</summary>
        protected struct PreviewKey : IEquatable<PreviewKey>
        {
            public Bounds               bounds;
            public float                height;
            public Matrix4x4            transformation;
            public ChiselModelComponent modelBeneathCursor;
            public CSGOperationType?    forceOperation;

            // exactly the same: a change too small to see still changes what is made
            public bool Equals(PreviewKey other)
            {
                return bounds.Equals(other.bounds) && height.Equals(other.height) && transformation.Equals(other.transformation) &&
                       ReferenceEquals(modelBeneathCursor, other.modelBeneathCursor) && forceOperation == other.forceOperation;
            }
            public override bool Equals(object obj) => obj is PreviewKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(bounds, height, transformation, forceOperation);
        }

        // what the generator being drawn was last made of, and the options it was made with; nothing before it's drawn
        PreviewKey  previewKey;
        object[]    previewOptions;
        bool        hasPreviewKey;

        /// <summary>Whether input or the tool's options differ from what the generator being drawn was last made of; they
        /// are remembered for the next time</summary>
        protected bool PreviewChanged(in PreviewKey input)
        {
            var optionsChanged = OptionsChanged(PlacementToolDefinition, ref previewOptions);
            var changed        = optionsChanged || !hasPreviewKey || !input.Equals(previewKey);
            previewKey    = input;
            hasPreviewKey = true;
            return changed;
        }

        public override void Reset()
        {
            base.Reset();
            hasPreviewKey = false;
            previewOptions  = null;
        }

        // The placementToolDefinition's properties as the inspector draws them, without a "PlacementToolDefinition"
        // foldout, the ones with icons together
        void PropertiesGUI()
        {
            optionFields ??= ChiselPlacementOptions.OptionsOf(typeof(DefinitionType));
            ForEachShownProperty(serializedObject, optionFields, static property => ChiselIconRows.PropertyField(property));
        }

        // the generator's settings marked [PlacementOption], found when they are first shown
        System.Reflection.FieldInfo[] optionFields;

        public override void OnSceneSettingsGUI()
        {
            GUILayout.BeginVertical();
            {
                EnsureInitialized();
                if (serializedObject != null)
                {
                    var prevGUIChanged = GUI.changed;
                    GUI.changed = false;
                    serializedObject.Update();
                    var prevLabelWidth = EditorGUIUtility.labelWidth;
                    try
                    {
                        EditorGUIUtility.labelWidth = 115;
                        // This renders our placementToolDefinition like in the inspector, but excludes the properties named in excludeProperties
                        ChiselIconRows.Group(PropertiesGUI);
                    } catch (Exception ex) 
                    { 
                        Debug.LogException(ex); }
                    if (GUI.changed)
                    {
                        EditorGUIUtility.labelWidth = prevLabelWidth;
                        ChiselEditability.TryApply(serializedObject);
                        prevGUIChanged = true;
                    }
                    GUI.changed = prevGUIChanged;
                }
                optionRows ??= new System.Action<Rect>[]
                {
                    rect => ChiselMatchSurface.ToggleGUI(rect, kMatchSurface),
                    rect => ChiselCompositeGUI.ChooseGeneratorOperation(rect, ref forceOperation)
                };
                ChiselActiveMaterial.RowGUI(ChiselActiveMaterial.ForNewBrushes, GUIContent.none,
                                            material => ChiselSurfaceBrowserPrefs.ActiveMaterial = material, optionRows, ChiselActiveMaterial.OperationColumnWidth);
            }
            GUILayout.EndVertical();
        }

        // beside the material's thumbnail, under its field
        System.Action<Rect>[] optionRows;

        static readonly GUIContent kMatchSurface = new("Match Surface", "Drawn on a surface, a brush takes its material and UV scale; " +
                                                                        "off, or drawn anywhere else, it gets the active material and the default UV scale");
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public abstract class ChiselPlacementToolInstance 
    {
        public abstract string  ToolName        { get; }
        public virtual string   Group           { get; }

        // Its tooltip is its name and its shortcut as currently bound. Without an icon its name is cut off in a button and
        // no tooltip showed: a short name instead
        public GUIContent       Content
        {
            get
            {
                var tooltip = Tooltip;
                var content = ChiselEditorResources.GetIconContent(ChiselIcon.OfGenerator(ToolName), tooltip)[0];
                if (content.image)
                    return content;
                return ContentWithoutIcon;
            }
        }

        internal GUIContent     ContentWithoutIcon
        {
            get
            {
                var tooltip = Tooltip;
                if (m_ShortContent == null || m_ShortContent.tooltip != tooltip)
                    m_ShortContent = new GUIContent(ShortName(ToolName), tooltip);
                return m_ShortContent;
            }
        }
        GUIContent m_ShortContent;

        internal string Tooltip
        {
            get
            {
                var key = ChiselGeneratorShortcuts.KeyOf(ToolName);
                return string.IsNullOrEmpty(key) ? ToolName : $"{ToolName} ({key})";
            }
        }

        // the first letters of its words, or the first two letters of a single word
        internal static string ShortName(string name)
        {
            var words = name.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return string.Empty;
            if (words.Length == 1)
                return words[0].Length <= 2 ? words[0] : words[0].Substring(0, 2);
            var initials = new System.Text.StringBuilder(words.Length);
            foreach (var word in words)
                initials.Append(char.ToUpperInvariant(word[0]));
            return initials.ToString();
        }


        // What a drawn shape is made under: the model beneath it, else the active one, made when there is none. Drawn on a
        // shape outside any model it has no parent either: nothing can be added to the default model
        internal static Transform ParentFor(ChiselModelComponent modelBeneathCursor)
        {
            var model = ChiselModelManager.Instance.GetActiveModelOrCreate(modelBeneathCursor);
            return model && !model.IsDefaultModel ? model.transform : null;
        }

        // The operation of a drawn shape when none is chosen: out of or into the surface of the model beneath it
        // (ChiselModelComponent.OperationOutOfSurface); drawn on the grid, away from any model, it adds
        internal static CSGOperationType DrawnOperation(float height, ChiselModelComponent modelBeneathCursor)
        {
            return modelBeneathCursor ? modelBeneathCursor.OperationOutOfSurface(height) : CSGOperationType.Additive;
        }

        public bool             IsGenerating    { get; private set; }

        public bool             InToolBox 
        {
            get { return ChiselEditorSettings.IsInToolBox(ToolName, true); }
            set { ChiselEditorSettings.SetInToolBox(ToolName, value);  }
        }

        public virtual void     OnActivate()    { IsGenerating = false; Reset(); }

        public virtual void     OnDeactivate()  { IsGenerating = false; Reset(); }

        public virtual void     Reset()
        {
            surfaceBeneath = null;
            RectangleExtrusionHandle.Reset();
            ShapeExtrusionHandle.Reset();
        }

        // the Chisel surface the generator being made was drawn on, whose material and UV scale it takes
        // (ChiselMatchSurface); null when it wasn't drawn on one
        protected ChiselSurface surfaceBeneath;

        public void Commit(ChiselGeneratorComponent generatorComponent, bool createAsBrush)
        {
            var newGameObject = generatorComponent.gameObject;
            if (!newGameObject)
            {
                Cancel();
                return;
            }

            ChiselMatchSurface.ApplyTo(generatorComponent, surfaceBeneath);
            if (createAsBrush)
            {
                ConvertToBrushesButton.ConvertToBrushes(generatorComponent);
                newGameObject.name = ChiselBrushComponent.kNodeTypeName;
            }

            IsGenerating = false;
            ChiselSelectToEdit.Select(newGameObject);
            Undo.IncrementCurrentGroup();
            Reset();
        } 

        /// <summary>Focus has moved to focused (null: away from the editor) while drawing, or not, in drawnIn: away from
        /// it, the drawing stops</summary>
        internal static bool FocusStopsDrawing(bool drawing, EditorWindow drawnIn, EditorWindow focused)
        {
            return drawing && focused != drawnIn;
        }

        // the scene view drawn in: focus leaving it stops the drawing
        EditorWindow drawnIn;

        /// <summary>Focus has moved to focused, null when the editor lost it</summary>
        public void OnFocusChanged(EditorWindow focused)
        {
            if (FocusStopsDrawing(PointDrawing.IsDrawing, drawnIn, focused))
                StopDrawing();
        }

        /// <summary>Stops what is being drawn, in whatever phase it is, and takes back what was made of it; outside of
        /// the scene view's GUI as well</summary>
        internal void StopDrawing()
        {
            IsGenerating = false;
            PointDrawing.Release();
            Reset();
            Undo.RevertAllInCurrentGroup();
            // what was drawn goes away now, not when the mouse next moves
            SceneView.RepaintAll();
        }

        public void Cancel()
        {
            StopDrawing();
            EditorGUIUtility.ExitGUI();
        }

        public void OnSceneSettingsGUI(SceneView sceneView) { OnSceneSettingsGUI(); }
        public virtual void OnSceneSettingsGUI() {}

        public abstract void OnSceneGUI(SceneView sceneView, Rect dragArea);

        public virtual void ShowSceneGUI(SceneView sceneView, Rect dragArea)
        {
            if (Event.current.type == EventType.MouseDown)
            {
                IsGenerating = true;
                drawnIn = sceneView;
            }

            var evt = Event.current;
            switch (evt.type)
            {
                case EventType.KeyDown:
                case EventType.ValidateCommand:
                {
                    if (SceneHandles.InCameraOrbitMode ||
                        (evt.modifiers & (EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command)) != EventModifiers.None ||
                        GUIUtility.hotControl != 0)
                        break;

                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        evt.Use();
                        break;
                    }
                    break;
                }
                case EventType.KeyUp:
                {
                    if (SceneHandles.InCameraOrbitMode ||
                        (evt.modifiers & (EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command)) != EventModifiers.None ||
                        GUIUtility.hotControl != 0)
                        break;

                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        evt.Use();
                        GUIUtility.ExitGUI();
                    }
                    break;
                }
            }

            var prevColor = Handles.color;
            Handles.color = SceneHandles.HandleColor;
            OnSceneGUI(sceneView, dragArea);
            Handles.color = prevColor;
        }


        #region Settings

        readonly static string[] kExcludeProperties = new[] { "m_Script" };
        const string kOptionsName  = nameof(ChiselBoundsPlacementTool<ChiselBoxDefinition>.options);
        const string kSettingsName = nameof(ChiselBoxDefinition.settings);

        /// <summary>The tool's settings as they are shown, in order: its own properties but its script, and of its options
        /// (ChiselBoundsPlacementTool.options, a generator) only the settings in optionFields, those marked [PlacementOption]</summary>
        internal static void ForEachShownProperty(SerializedObject tool, System.Reflection.FieldInfo[] optionFields, Action<SerializedProperty> show)
        {
            var property = tool.GetIterator();
            for (var enterChildren = true; property.NextVisible(enterChildren); enterChildren = false)
            {
                if (Array.IndexOf(kExcludeProperties, property.name) >= 0)
                    continue;
                if (property.name != kOptionsName)
                {
                    show(property);
                    continue;
                }
                var settings = property.FindPropertyRelative(kSettingsName);
                if (settings == null)
                    continue;
                foreach (var field in optionFields)
                {
                    var option = settings.FindPropertyRelative(field.Name);
                    if (option != null)
                        show(option);
                }
            }
        }

        protected void LoadValues<T>(T definition) where T : ScriptableObject
        {
            var reflectedValues = GetReflectedValues<T>();
            foreach (var field in reflectedValues.reflectedFields)
            {
                foreach (var earlier in field.earlierNames)
                    EditorPrefs.DeleteKey(earlier);

                object value;
                switch (field.defaultValue)
                {
                    case Int32  castValue:  value = EditorPrefs.GetInt(field.settingsName, castValue); break;
                    case float  castValue:  value = EditorPrefs.GetFloat(field.settingsName, castValue); break;
                    case bool   castValue:  value = EditorPrefs.GetBool(field.settingsName, castValue); break;
                    case string castValue:  value = EditorPrefs.GetString(field.settingsName, castValue); break;
                    case Enum   _:
                    {
                        var defaultValue = Convert.ToInt32(field.defaultValue as Enum);
                        var intValue     = EditorPrefs.GetInt(field.settingsName, defaultValue);
                        value = Enum.ToObject(field.fieldInfo.FieldType, intValue) as Enum;
                        break;
                    }
                    default:
                    {
                        Debug.LogWarning("Unsupported type");
                        value = field.defaultValue;
                        break;
                    }
                }
                field.SetValue(definition, value);
            }
        }

        protected void SaveValues<T>(T definition) where T : ScriptableObject
        {
            var reflectedValues = GetReflectedValues<T>();
            foreach (var field in reflectedValues.reflectedFields)
            {
                var value = field.GetValue(definition);
                switch (value)
                {
                    case Int32  castValue: EditorPrefs.SetInt(field.settingsName, castValue); break;
                    case float  castValue: EditorPrefs.SetFloat(field.settingsName, castValue); break;
                    case bool   castValue: EditorPrefs.SetBool(field.settingsName, castValue); break;
                    case string castValue: EditorPrefs.SetString(field.settingsName, castValue); break;
                    case Enum _:
                    {
                        var intValue = Convert.ToInt32(value as Enum);
                        EditorPrefs.SetInt(field.settingsName, intValue); break;
                    }
                }
            }
        }

        /// <summary>Whether the tool's options (the values it saves) differ from those in seen, which then holds them: the
        /// first time, with nothing seen, they do</summary>
        protected static bool OptionsChanged<T>(T tool, ref object[] seen) where T : ScriptableObject
        {
            var fields  = GetReflectedValues<T>().reflectedFields;
            var changed = seen == null || seen.Length != fields.Length;
            if (changed)
                seen = new object[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                var value = fields[i].GetValue(tool);
                if (!changed && Equals(value, seen[i]))
                    continue;
                changed = true;
                seen[i] = value;
            }
            return changed;
        }

        // A value the tool saves: one of its own fields, or one of the settings of the generator that holds its options
        // (ChiselBoundsPlacementTool.options) marked [PlacementOption]
        class DefinitionFieldReflection
        {
            public string name;
            public string settingsName;
            // where it was saved before its SettingVersion: not read, and removed when it is loaded
            public string[] earlierNames;
            public GUIContent niceName;

            public object defaultValue;
            // the tool's own field, or the setting
            public System.Reflection.FieldInfo fieldInfo;
            // for a setting: the tool's field with the generator, and the generator's settings
            public System.Reflection.FieldInfo options;
            public System.Reflection.FieldInfo settings;

            public object GetValue(object tool)
            {
                if (options == null)
                    return fieldInfo.GetValue(tool);
                return fieldInfo.GetValue(settings.GetValue(options.GetValue(tool)));
            }

            // the settings are a struct: changed in a boxed copy, which is then put back
            public void SetValue(object tool, object value)
            {
                if (options == null)
                {
                    fieldInfo.SetValue(tool, value);
                    return;
                }
                var definition = options.GetValue(tool);
                var values     = settings.GetValue(definition);
                fieldInfo.SetValue(values, value);
                settings.SetValue(definition, values);
                options.SetValue(tool, definition);
            }
        }

        internal static string SettingsNameOf<T>(string field) where T : ScriptableObject
        {
            foreach (var reflected in GetReflectedValues<T>().reflectedFields)
                if (reflected.name == field)
                    return reflected.settingsName;
            return null;
        }

        class DefinitionReflection
        {
            public Type settingsType;
            public string settingsTypeName;
            public DefinitionFieldReflection[] reflectedFields;
        }

        static Dictionary<Type, DefinitionReflection> DefinitionReflectionLookup = new Dictionary<Type, DefinitionReflection>();

        static DefinitionReflection GetReflectedValues<T>() where T : ScriptableObject
        {
            var settingsType = typeof(T);
            if (!DefinitionReflectionLookup.TryGetValue(settingsType, out DefinitionReflection settings))
            {
                var fieldList           = new List<DefinitionFieldReflection>();
                var settingsTypeName    = settingsType.FullName;
                var defaultSettings     = ScriptableObject.CreateInstance<T>();
                defaultSettings.hideFlags = HideFlags.DontSaveInEditor;

                // saved under the tool's name and its own; under a name with its version when it has a SettingVersion
                void Add(System.Reflection.FieldInfo field, System.Reflection.FieldInfo options, System.Reflection.FieldInfo generatorSettings)
                {
                    var name         = field.Name;
                    var niceName     = EditorGUIUtility.TrTextContent(ObjectNames.NicifyVariableName(name));
                    var settingsName = $"{settingsTypeName}.{name}";
                    var earlierNames = Array.Empty<string>();
                    var version      = (SettingVersionAttribute)Attribute.GetCustomAttribute(field, typeof(SettingVersionAttribute));
                    if (version != null && version.version > 0)
                    {
                        earlierNames = new string[version.version];
                        earlierNames[0] = settingsName;
                        for (int v = 1; v < version.version; v++)
                            earlierNames[v] = $"{settingsTypeName}.{name}.v{v}";
                        settingsName = $"{settingsTypeName}.{name}.v{version.version}";
                    }
                    var reflected = new DefinitionFieldReflection()
                    {
                        name         = name,
                        niceName     = niceName,
                        settingsName = settingsName,
                        earlierNames = earlierNames,
                        fieldInfo    = field,
                        options      = options,
                        settings     = generatorSettings
                    };
                    var defaultValue = reflected.GetValue(defaultSettings);
                    if (defaultValue == null)
                    {
                        if (field.FieldType.IsValueType)
                            defaultValue = Activator.CreateInstance(field.FieldType);
                    }
                    reflected.defaultValue = defaultValue;
                    fieldList.Add(reflected);
                }

                try
                {
                    var fields = settingsType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    foreach (var field in fields)
                    {
                        if (field.IsPublic)
                        {
                            var foundAttributes = field.GetCustomAttributes(typeof(NonSerializedAttribute), true);
                            if (foundAttributes != null && foundAttributes.Length > 0)
                                continue;
                        } else
                        {
                            var foundAttributes = field.GetCustomAttributes(typeof(SerializeField), true);
                            if (foundAttributes == null || foundAttributes.Length == 0)
                                continue;
                        }

                        // the generator holding the tool's options: only its settings that are options are saved
                        if (typeof(IChiselNodeGenerator).IsAssignableFrom(field.FieldType))
                        {
                            var generatorSettings = ChiselPlacementOptions.SettingsOf(field.FieldType);
                            foreach (var option in ChiselPlacementOptions.OptionsOf(field.FieldType))
                                Add(option, field, generatorSettings);
                            continue;
                        }
                        Add(field, null, null);
                    }
                }
                finally
                {
                    defaultSettings.hideFlags = HideFlags.None;
                    UnityEngine.Object.DestroyImmediate(defaultSettings);
                }
                settings = new DefinitionReflection()
                {
                    settingsType        = settingsType,
                    settingsTypeName    = settingsTypeName,
                    reflectedFields     = fieldList.ToArray()
                };
                DefinitionReflectionLookup[settingsType] = settings;
            }
            return settings;
        }
        #endregion
    }
}
