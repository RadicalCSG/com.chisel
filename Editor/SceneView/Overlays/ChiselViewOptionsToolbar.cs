using System;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;

namespace Chisel.Editors
{
    // A setting of what the Scene views show can change in one Scene view's toolbar, or with a shortcut, while others show it
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselViewOptions
    {
        internal static event Action Changed;

        // Saves the settings and shows them, in the Scene views and in their toolbars
        internal static void OnChanged()
        {
            ChiselEditorSettings.Save();
            // the helper surfaces' flags are only picked up when a Scene view refreshes its camera's draw mode
            SceneView.RepaintAll();
            Changed?.Invoke();
        }
    }

    abstract class ChiselViewOptionToggle : EditorToolbarToggle
    {
        protected ChiselViewOptionToggle(ChiselIcon icon, string tooltip) : this()
        {
            ChiselToolbarUtility.SetupToolbarElement(this, icon, tooltip);
        }

        protected ChiselViewOptionToggle(Texture2D on, Texture2D off, string tooltip) : this()
        {
            text         = string.Empty;
            onIcon       = on;
            offIcon      = off;
            this.tooltip = tooltip;
        }

        ChiselViewOptionToggle()
        {
            this.RegisterValueChangedCallback(evt => { IsOn = evt.newValue; ChiselViewOptions.OnChanged(); });
            ChiselToolbarUtility.ListenWhileShown(this,
                () => { ChiselViewOptions.Changed += UpdateValue; UpdateValue(); },
                () => ChiselViewOptions.Changed -= UpdateValue);
        }

        // The setting it shows and switches
        protected abstract bool IsOn { get; set; }

        void UpdateValue() { SetValueWithoutNotify(IsOn); }
    }

    // Shows one kind of surface that is normally not visible, or what surfaces are used for
    abstract class HelperSurfaceToggle : ChiselViewOptionToggle
    {
        internal readonly DrawModeFlags flag;

        protected HelperSurfaceToggle(ChiselIcon icon, string tooltip, DrawModeFlags flag) : base(icon, tooltip) { this.flag = flag; }

        protected override bool IsOn
        {
            get => (ChiselEditorSettings.HelperSurfaceFlags & flag) != DrawModeFlags.None;
            set
            {
                if (value) ChiselEditorSettings.HelperSurfaceFlags |=  flag;
                else       ChiselEditorSettings.HelperSurfaceFlags &= ~flag;
            }
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class CollisionToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(CollisionToggle);
        public CollisionToggle() : base(ChiselIcon.HelperCollision, "Collision: show collider surfaces", DrawModeFlags.ShowColliders) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class DiscardedToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(DiscardedToggle);
        public DiscardedToggle() : base(ChiselIcon.HelperDiscarded, "Discarded: show surfaces removed by CSG", DrawModeFlags.ShowDiscarded) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class UserHiddenToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(UserHiddenToggle);
        public UserHiddenToggle() : base(ChiselIcon.HelperUserHidden, "User Hidden: show surfaces that aren't visible", DrawModeFlags.ShowUserHidden) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ShadowOnlyToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(ShadowOnlyToggle);
        public ShadowOnlyToggle() : base(ChiselIcon.HelperShadowOnly, "Shadow Only: show surfaces that only cast shadows", DrawModeFlags.ShowShadowOnly) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ShadowCastingToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(ShadowCastingToggle);
        public ShadowCastingToggle() : base(ChiselIcon.HelperShadowCasting, "Shadow Casting: show visible surfaces that cast shadows", DrawModeFlags.ShowShadowCasters) { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class ShadowReceivingToggle : HelperSurfaceToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(ShadowReceivingToggle);
        public ShadowReceivingToggle() : base(ChiselIcon.HelperShadowReceiving, "Shadow Receiving: show surfaces that receive shadows", DrawModeFlags.ShowShadowReceivers) { }
    }

    // Outlines the brushes that carve the model, whether they are selected or not (ChiselCarvingOutlines)
    abstract class CarvingOutlinesToggle : ChiselViewOptionToggle
    {
        readonly CSGOperationType operation;

        protected CarvingOutlinesToggle(ChiselIcon icon, CSGOperationType operation, string shortcutId, string name, string what)
            : base(icon, ChiselShapeWindowShortcuts.Tooltip(shortcutId, name, what))
        {
            this.operation = operation;
            // with the key it has by then
            RegisterCallback<PointerEnterEvent>(_ => tooltip = ChiselShapeWindowShortcuts.Tooltip(shortcutId, name, what));
        }

        protected override bool IsOn
        {
            get => ChiselCarvingOutlines.Shows(operation);
            set => ChiselCarvingOutlines.Show(operation, value);
        }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class SubtractiveOutlinesToggle : CarvingOutlinesToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(SubtractiveOutlinesToggle);
        public SubtractiveOutlinesToggle() : base(ChiselIcon.OutlinesSubtractive, CSGOperationType.Subtractive, ChiselCarvingOutlines.kSubtractiveOutlinesId,
            "Subtractive Outlines", "always outline subtractive brushes") { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class IntersectingOutlinesToggle : CarvingOutlinesToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(IntersectingOutlinesToggle);
        public IntersectingOutlinesToggle() : base(ChiselIcon.OutlinesIntersecting, CSGOperationType.Intersecting, ChiselCarvingOutlines.kIntersectingOutlinesId,
            "Intersecting Outlines", "always outline intersecting brushes") { }
    }

    [EditorToolbarElement(id, typeof(SceneView))]
    class SelectBackFacesToggle : ChiselViewOptionToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(SelectBackFacesToggle);
        public SelectBackFacesToggle() : base(ChiselIcon.SelectBackFaces,
            "Select Back Faces: make the back faces of a brush selectable") { }
        protected override bool IsOn { get => ChiselEditorSettings.SelectBackFaces; set => ChiselEditorSettings.SelectBackFaces = value; }
    }

    // on, a generator or decal being edited shows no move gizmo
    [EditorToolbarElement(id, typeof(SceneView))]
    class MoveGizmoToggle : ChiselViewOptionToggle
    {
        public const string id = nameof(ChiselViewOptionsToolbar) + "/" + nameof(MoveGizmoToggle);
        // Unity's own move tool icon, for the move gizmo it hides
        public MoveGizmoToggle() : base(EditorGUIUtility.IconContent("MoveTool On").image as Texture2D, EditorGUIUtility.IconContent("MoveTool").image as Texture2D,
            "Hide Move Gizmo: hide the move gizmo while editing") { }
        protected override bool IsOn { get => !ChiselEditorSettings.ShowMoveGizmo; set => ChiselEditorSettings.ShowMoveGizmo = !value; }
    }

    // What the Scene views show of Chisel: helper surfaces, outlines, and what there is to edit with.
    // defaultDisplay: an overlay that doesn't ask for it starts hidden, and has to be found in the Scene view's Overlays menu
    [Overlay(typeof(SceneView), kOverlayId, kOverlayTitle, defaultDisplay: true)]
    [Icon(ChiselNodeComponent.kIconBasePath + "view_options" + ChiselNodeComponent.kIconExtension)]
    public class ChiselViewOptionsToolbar : ToolbarOverlay
    {
        internal const string kOverlayId    = "chisel-view-options";
        const string          kOverlayTitle = "Chisel View Options";

        ChiselViewOptionsToolbar() : base(
            CollisionToggle.id,
            DiscardedToggle.id,
            UserHiddenToggle.id,
            ShadowOnlyToggle.id,
            ShadowCastingToggle.id,
            ShadowReceivingToggle.id,
            SubtractiveOutlinesToggle.id,
            IntersectingOutlinesToggle.id,
            SelectBackFacesToggle.id,
            MoveGizmoToggle.id)
        {
        }
    }
}
