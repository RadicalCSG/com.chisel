using System.Collections.Generic;
using System.Text;
using Chisel.Components;
using Chisel.Core;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Chisel.Editors
{
    [InitializeOnLoad]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselHierarchyDecorator
    {
        const string kWarningBadgeName = "chisel-warning-badge";
        const string kLockBadgeName    = "chisel-lock-badge";

        // Unity's own warning icon, as its Console shows it; the editor picks the skin's file
        const string kWarningIconName  = "console.warnicon.sml";

        /// <summary>The badge a row with a warning is shown with</summary>
        internal static Texture WarningIcon => EditorGUIUtility.IconContent(kWarningIconName).image;

        // OverlayIcon covers the full 16x16 icon; a warning and a lock sit in its corners as sub-icons.
        const float kBadgeSize = 10;


        // The alpha used to fade disabled nodes.
        const float kInactiveOpacity = 0.25f;

        // The rows are refreshed at most this often: edits (NodeHierarchyModified) only mark the messages to be checked
        // again, and state that changes without it, such as the active model or a node being enabled/disabled, is
        // read by every poll.
        const double kPollInterval = 0.1;

        static Texture2D s_WarningImage;
        static Texture2D s_LockImage;
        static double    s_NextPollTime;

        // A node's messages (GetMessages, the row's warning and icon) change only with the hierarchy, a model update
        // or a reset; asking every row for them costs a handful of node lookups each, so the poll asks only after one
        // of those
        internal static bool MessagesMayHaveChanged { get; set; } = true;

        internal static bool TakeMessagesMayHaveChanged()
        {
            var changed = MessagesMayHaveChanged;
            MessagesMayHaveChanged = false;
            return changed;
        }

        static void OnMessagesMayHaveChanged() => MessagesMayHaveChanged = true;

        // a node, or a decal
        internal sealed class RowState
        {
            public MonoBehaviour       node;
            public Texture             icon;
            public bool                hasWarning;
            public bool                isActiveModel;
            public Color               activeModelColor;
            public bool                isEnabled;
            public bool                isLocked;
        }

        static readonly Dictionary<HierarchyViewItem, RowState> s_BoundRows = new();
        static readonly List<HierarchyViewItem> s_Dropped = new();

        static ChiselHierarchyDecorator()
        {
            HierarchyWindow.BindViewItem   -= OnBindViewItem;
            HierarchyWindow.BindViewItem   += OnBindViewItem;
            HierarchyWindow.UnbindViewItem -= OnUnbindViewItem;
            HierarchyWindow.UnbindViewItem += OnUnbindViewItem;
            HierarchyWindow.GetTooltip     -= OnGetTooltip;
            HierarchyWindow.GetTooltip     += OnGetTooltip;

            // fired after every update with queued work, so on every frame of a drag: the next poll refreshes the rows
            ChiselNodeHierarchyManager.NodeHierarchyModified -= OnMessagesMayHaveChanged;
            ChiselNodeHierarchyManager.NodeHierarchyModified += OnMessagesMayHaveChanged;
            ChiselModelManager.Instance.PostUpdateModels -= OnMessagesMayHaveChanged;
            ChiselModelManager.Instance.PostUpdateModels += OnMessagesMayHaveChanged;
            ChiselModelManager.Instance.PostReset -= OnMessagesMayHaveChanged;
            ChiselModelManager.Instance.PostReset += OnMessagesMayHaveChanged;
            EditorApplication.hierarchyChanged -= OnMessagesMayHaveChanged;
            EditorApplication.hierarchyChanged += OnMessagesMayHaveChanged;
            Undo.undoRedoPerformed -= OnMessagesMayHaveChanged;
            Undo.undoRedoPerformed += OnMessagesMayHaveChanged;

            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
        }

        static bool TryGetChiselNode(HierarchyViewItem item, out MonoBehaviour node)
        {
            node = null;
            if (item.Handler is not HierarchyGameObjectHandler handler)
                return false;

            var gameObject = handler.GetGameObject(item.Node);
            if (!gameObject)
                return false;

            if (gameObject.TryGetComponent(out ChiselNodeComponent chiselNode))
                node = chiselNode;
            else if (gameObject.TryGetComponent(out ChiselDecalBaseComponent decal))
                node = decal;
            return node;
        }

        // A node's icon shows its operation; a decal's is its type's own
        internal static Texture IconOf(MonoBehaviour node)
        {
            if (node is ChiselNodeComponent chiselNode)
                return ChiselNodeDetailsManager.GetHierarchyIcon(chiselNode)?.image;
            return AssetPreview.GetMiniTypeThumbnail(node.GetType());
        }

        static bool IsActiveModel(MonoBehaviour node)
        {
            var model = node as ChiselModelComponent;
            // the default model never is, and without any other model the whole scene would be searched for one
            if (ReferenceEquals(model, null) || model.IsDefaultModel)
                return false;
            return model == ChiselModelManager.Instance.ActiveModel;
        }

        // Returns true when anything the row draws has changed since it was last written. checkMessages: the node's
        // messages are asked for again; otherwise its icon and warning stay as they were found.
        internal static bool Evaluate(RowState state, bool checkMessages)
        {
            var image      = state.icon;
            var hasWarning = state.hasWarning;
            if (checkMessages)
            {
                image      = IconOf(state.node);
                hasWarning = ChiselNodeDetailsManager.HasHierarchyWarning((IChiselMessageProvider)state.node);
            }
            var isActiveModel = IsActiveModel(state.node);
            // the color set in the preferences, so a change to it is shown too
            var activeColor   = isActiveModel ? ChiselColors.ActiveModel.Value : default;
            var isEnabled     = state.node.isActiveAndEnabled;
            var isLocked      = ChiselEditability.IsLocked(state.node);

            if (ReferenceEquals(image, state.icon) &&
                hasWarning    == state.hasWarning &&
                isActiveModel == state.isActiveModel &&
                activeColor   == state.activeModelColor &&
                isEnabled     == state.isEnabled &&
                isLocked      == state.isLocked)
                return false;

            state.icon             = image;
            state.hasWarning       = hasWarning;
            state.isActiveModel    = isActiveModel;
            state.activeModelColor = activeColor;
            state.isEnabled        = isEnabled;
            state.isLocked         = isLocked;
            return true;
        }

        static void ClearDecorations(HierarchyViewItem item)
        {
            if (item.Icon != null)
            {
                item.Icon.style.backgroundImage = StyleKeyword.Null;
                item.Icon.style.opacity         = StyleKeyword.Null;
            }

            item.OverlayIcon?.Q<VisualElement>(kWarningBadgeName)?.RemoveFromHierarchy();
            item.OverlayIcon?.Q<VisualElement>(kLockBadgeName)?.RemoveFromHierarchy();

            if (item.Name == null)
                return;
            item.Name.style.unityFontStyleAndWeight = StyleKeyword.Null;
            item.Name.style.color                   = StyleKeyword.Null;
        }

        // a sub-icon in a bottom corner of the row's icon
        static void AddSubIcon(HierarchyViewItem item, string name, Texture2D image, bool left, float opacity)
        {
            if (item.OverlayIcon == null || image == null)
                return;

            var badge = new VisualElement { name = name };
            badge.style.position        = Position.Absolute;
            if (left) badge.style.left  = 0;
            else      badge.style.right = 0;
            badge.style.bottom          = 0;
            badge.style.width           = kBadgeSize;
            badge.style.height          = kBadgeSize;
            badge.style.opacity         = opacity;
            badge.style.backgroundImage = new StyleBackground(image);
            badge.pickingMode           = PickingMode.Ignore;
            item.OverlayIcon.Add(badge);
        }

        static void Apply(HierarchyViewItem item, RowState state)
        {
            ClearDecorations(item);

            if (state.isActiveModel && item.Name != null)
            {
                item.Name.style.unityFontStyleAndWeight = FontStyle.Bold;
                item.Name.style.color                   = ChiselColors.ActiveModel.Value;
            }

            var opacity = state.isEnabled ? 1.0f : kInactiveOpacity;

            // The boolean operation is the node's identity in the hierarchy, so it takes the main icon
            // slot; the per-component [Icon] shape icon still identifies the type everywhere else.
            if (item.Icon != null && state.icon != null)
            {
                item.Icon.style.backgroundImage = new StyleBackground(state.icon as Texture2D);
                item.Icon.style.opacity         = opacity;
            }

            if (state.hasWarning)
            {
                s_WarningImage ??= WarningIcon as Texture2D;
                AddSubIcon(item, kWarningBadgeName, s_WarningImage, left: false, opacity);
            }
            if (state.isLocked)
            {
                s_LockImage ??= ChiselLockGUI.LockIcon as Texture2D;
                AddSubIcon(item, kLockBadgeName, s_LockImage, left: true, opacity);
            }
        }

        static void OnBindViewItem(HierarchyWindow window, HierarchyView view, HierarchyViewItem item)
        {
            ClearDecorations(item);
            s_BoundRows.Remove(item);

            if (!TryGetChiselNode(item, out var node))
                return;

            var state = new RowState { node = node };
            Evaluate(state, checkMessages: true);
            Apply(item, state);
            s_BoundRows[item] = state;
        }

        static void OnUnbindViewItem(HierarchyWindow window, HierarchyView view, HierarchyViewItem item)
        {
            ClearDecorations(item);
            s_BoundRows.Remove(item);
        }

        static void OnEditorUpdate()
        {
            if (EditorApplication.timeSinceStartup < s_NextPollTime)
                return;
            s_NextPollTime = EditorApplication.timeSinceStartup + kPollInterval;
            RefreshBoundRows(TakeMessagesMayHaveChanged());
        }

        // Only walks rows that are currently bound, which is the handful actually on screen.
        static void RefreshBoundRows(bool checkMessages)
        {
            if (s_BoundRows.Count == 0)
                return;

            foreach (var (item, state) in s_BoundRows)
            {
                // A row that lost its panel was recycled without an unbind; a destroyed node leaves a
                // state behind. Either way it is no longer ours to draw.
                if (item.panel == null || !state.node)
                {
                    s_Dropped.Add(item);
                    continue;
                }

                if (Evaluate(state, checkMessages))
                    Apply(item, state);
            }

            foreach (var item in s_Dropped)
                s_BoundRows.Remove(item);
            s_Dropped.Clear();
        }

        static void OnGetTooltip(HierarchyWindow window, HierarchyView view, HierarchyViewItem item, StringBuilder tooltip, bool filtering)
        {
            if (!TryGetChiselNode(item, out var node))
                return;

            if (IsActiveModel(node))
                AppendLine(tooltip, "Active model");

            var warning = ChiselNodeDetailsManager.HierarchyWarning((IChiselMessageProvider)node);
            if (warning.Length > 0)
                AppendLine(tooltip, warning);

            var lockReason = ChiselEditability.LockReason(node);
            if (lockReason != null)
                AppendLine(tooltip, ChiselLockGUI.LockedText(lockReason));
        }

        static void AppendLine(StringBuilder tooltip, string text)
        {
            if (tooltip.Length > 0)
                tooltip.AppendLine();
            tooltip.Append(text);
        }
    }
}
