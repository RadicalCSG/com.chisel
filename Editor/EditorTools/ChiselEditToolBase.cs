using System;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
 
namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    abstract class ChiselEditToolBase : EditorTool, IChiselToolMode
    {
        // Serialize this value to set a default value in the Inspector.
        [SerializeField] internal Texture2D m_ToolIcon = null;
        [SerializeField] internal Texture2D m_ToolIconActive = null;
        [SerializeField] internal Texture2D m_ToolIconDark = null;
        [SerializeField] internal Texture2D m_ToolIconDarkActive = null;

        public abstract string ToolName { get; }

        // What the tool does, after its name in its tooltip
        protected abstract string Description { get; }
        
        public abstract SnapSettings ToolUsedSnappingModes { get; }

        public Texture2D Icon
        {
            get
            {
                var icon = m_ToolIcon;
                if (EditorGUIUtility.isProSkin)
                    icon = m_ToolIconDark;
                return ChiselEditorResources.ForScreen(icon);
            }
        }

        public Texture2D ActiveIcon
        {
            get
            {
                var icon = m_ToolIconActive;
                if (EditorGUIUtility.isProSkin)
                    icon = m_ToolIconDarkActive;
                return ChiselEditorResources.ForScreen(icon);
            }
        }

        // Unity's own handles snap to its grid in these tools too, as Chisel's do
        public override bool gridSnapEnabled => true;

        public override GUIContent toolbarIcon => cachedToolbarContent;

        protected GUIContent cachedToolbarContent = new();
        public virtual GUIContent Content
        {
            get 
            {
                return new GUIContent()
                {
                    image   = Icon,
                    text    = $"Chisel {ToolName} Tool",
                    tooltip = $"Chisel {ToolName} Tool: {Description}"
                };
            }
        }

        public GUIContent IconContent { get; private set; } = new GUIContent();
        public GUIContent ActiveIconContent { get; private set; } = new GUIContent();

        public void OnEnable()
        {
            EditorApplication.delayCall -= OnDelayedEnable;
            EditorApplication.delayCall += OnDelayedEnable;
        }

        void OnDisable()
        {
            EditorApplication.delayCall -= OnDelayedEnable;
        }

        public void Awake()
        {
            UpdateIcon();
        }

        void OnDelayedEnable()
        {
            EditorApplication.delayCall -= OnDelayedEnable;

            UpdateIcon();
            SceneView.RepaintAll();
        }

        public void UpdateIcon()
        {
            var newContent = Content;
            cachedToolbarContent.image     = newContent.image;
            cachedToolbarContent.text      = newContent.text;
            cachedToolbarContent.tooltip   = newContent.tooltip;

            {
                var iconContent = IconContent;
                iconContent.image       = Icon;
                iconContent.tooltip     = ToolName;
            }

            {
                var activeIconContent = ActiveIconContent;
                activeIconContent.image     = ActiveIcon;
                activeIconContent.tooltip   = ToolName;
            }
        }


        // Unity calls these when this becomes the active tool, and before any other tool, of any context, takes its place;
        // around a domain reload it deactivates the active tool and activates it again afterwards
        public sealed override void OnActivated()         { OnActivate(); }
        public sealed override void OnWillBeDeactivated() { OnDeactivate(); }

        public override void OnToolGUI(EditorWindow window)
        {
            var matrix = Handles.matrix;
            var sceneView = window as SceneView;
            var dragArea = sceneView.position;
            dragArea.position = Vector2.zero;

            OnSceneGUI(sceneView, dragArea);

            Handles.matrix = matrix;
        }

        public virtual void OnActivate()
        {
            UpdateSnapMask();
        }

        protected void UpdateSnapMask()
        {
            Chisel.Editors.Snapping.SnapMask = ToolUsedSnappingModes;
            SnapSettingChanged?.Invoke();
        }

        public virtual void OnDeactivate()
        {
			Chisel.Editors.Snapping.SnapMask = Chisel.Editors.SnapSettings.All;
            SnapSettingChanged?.Invoke();
        }

        public static event Action SnapSettingChanged;

        public abstract void OnSceneGUI(SceneView sceneView, Rect dragArea);
    }
}
