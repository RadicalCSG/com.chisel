using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// How a decal stacks among the decals it overlaps, in its inspector: which of them it is, counted from the lowest, and
    /// buttons that put it under or over the next one. Decals stack in hierarchy order, the last on top, so a decal is
    /// moved among its siblings; never to another parent, and never anything but the decal, as the order of brushes
    /// changes the geometry.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalStacking
    {
        const string kRaiseUndoName = "Raise Decal";
        const string kLowerUndoName = "Lower Decal";
        const string kTooltip       = "Which decal is drawn over which follows the Hierarchy: the one further down is on top. Counted from the bottom, among the decals whose boxes overlap this one's.";

        static readonly GUIContent kLabel = new("Stacking Order", kTooltip);
        static readonly GUIContent kLower = new("Lower");
        static readonly GUIContent kRaise = new("Raise");
        // the decals the one last shown overlaps, looked for again when the decals of any model changed
        static readonly List<ChiselDecalBaseComponent> s_Overlapping = new();
        static ChiselDecalBaseComponent s_OverlappingOf;
        static int s_DecalsVersion;

        static void Refresh(ChiselDecalBaseComponent decal)
        {
            // not at every step of a drag: it goes through every decal
            if (s_OverlappingOf == decal && (s_DecalsVersion == ChiselDecalStore.Version || GUIUtility.hotControl != 0) &&
                s_Overlapping.TrueForAll(overlapping => overlapping != null))
                return;
            s_OverlappingOf = decal;
            s_DecalsVersion = ChiselDecalStore.Version;
            ChiselDecalManager.FindOverlapping(decal, s_Overlapping);
        }

        /// <summary>The sibling that is, or holds, the first decal above (or below) a decal it can be moved past: one
        /// somewhere under the decal's own parent. Null, and why, when there is none.</summary>
        internal static Transform SiblingToPass(ChiselDecalBaseComponent decal, List<ChiselDecalBaseComponent> overlapping, bool up, out string reason)
        {
            reason = null;
            var own  = overlapping.IndexOf(decal);
            var step = up ? 1 : -1;
            if (own < 0 || own + step < 0 || own + step >= overlapping.Count)
            {
                reason = up ? "Already on top of every decal it overlaps." : "Already under every decal it overlaps.";
                return null;
            }
            // a prefab's own objects keep their order in its instances
            var gameObject = decal.gameObject;
            if (PrefabUtility.IsPartOfNonAssetPrefabInstance(gameObject) && !PrefabUtility.IsOutermostPrefabInstanceRoot(gameObject) &&
                !PrefabUtility.IsAddedGameObjectOverride(gameObject))
            {
                reason = "Part of a prefab: its order is changed in the prefab.";
                return null;
            }
            for (int i = own + step; i >= 0 && i < overlapping.Count; i += step)
            {
                var sibling = SiblingHolding(decal.transform, overlapping[i].transform);
                if (sibling != null)
                    return sibling;
            }
            var next = overlapping[own + step];
            reason = $"The next one, '{next.name}', isn't under the same parent: move one of them in the Hierarchy.";
            return null;
        }

        // The object beside transform that is other, or that other is somewhere under
        static Transform SiblingHolding(Transform transform, Transform other)
        {
            if (transform.gameObject.scene != other.gameObject.scene)
                return null;
            while (other != null && other.parent != transform.parent)
                other = other.parent;
            return other == transform ? null : other;
        }

        /// <summary>Puts a decal over the next decal it overlaps, or under the one before it; false when it can't be, or is
        /// locked</summary>
        internal static bool Move(ChiselDecalBaseComponent decal, bool up)
        {
            ChiselDecalManager.FindOverlapping(decal, s_Overlapping);
            var sibling = SiblingToPass(decal, s_Overlapping, up, out _);
            if (sibling == null)
                return false;
            // taken out from before the sibling it goes past, the decal lands after it, and the other way round
            if (!ChiselEditability.TrySetSiblingIndex(decal.transform, sibling.GetSiblingIndex(), up ? kRaiseUndoName : kLowerUndoName))
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(decal) ?? ChiselEditability.LockReason(decal.transform.parent));
                return false;
            }
            ChiselDecalManager.HierarchyChanged();
            s_OverlappingOf = null;
            return true;
        }

        /// <summary>Where a decal is among those it overlaps, counted from the lowest</summary>
        internal static string Describe(int place, int count)
        {
            if (count < 2)
                return "Overlaps no other decal";
            return place == count - 1 ? $"On top of {count - 1}" : place == 0 ? $"Under {count - 1}" : $"On top of {place}, under {count - 1 - place}";
        }

        internal static void Field(ChiselDecalBaseComponent decal)
        {
            Refresh(decal);
            var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), GUIUtility.GetControlID(FocusType.Passive), kLabel);
            var place = s_Overlapping.IndexOf(decal);
            var buttonWidth = Mathf.Min(50, rect.width * 0.25f);
            var text = new Rect(rect.x, rect.y, rect.width - buttonWidth * 2 - 2, rect.height);
            GUI.Label(text, new GUIContent(Describe(place, s_Overlapping.Count), NamesOf(s_Overlapping, place)));
            MoveButton(new Rect(text.xMax + 2, rect.y, buttonWidth, rect.height), decal, up: false, kLower, EditorStyles.miniButtonLeft);
            MoveButton(new Rect(text.xMax + 2 + buttonWidth, rect.y, buttonWidth, rect.height), decal, up: true, kRaise, EditorStyles.miniButtonRight);
        }

        static void MoveButton(Rect rect, ChiselDecalBaseComponent decal, bool up, GUIContent content, GUIStyle style)
        {
            var sibling = SiblingToPass(decal, s_Overlapping, up, out var reason);
            content.tooltip = sibling != null ? (up ? "Draws the decal over the next one it overlaps, by moving it down in the Hierarchy." :
                                                      "Draws the decal under the one before it that it overlaps, by moving it up in the Hierarchy.") : reason;
            using (new EditorGUI.DisabledScope(sibling == null))
            {
                if (!GUI.Button(rect, content, style))
                    return;
            }
            Move(decal, up);
        }

        // every decal it overlaps, from the top down
        static string NamesOf(List<ChiselDecalBaseComponent> overlapping, int place)
        {
            if (overlapping.Count < 2)
                return kTooltip;
            const int kMost = 20;
            var names = new System.Text.StringBuilder();
            for (int i = overlapping.Count - 1; i >= 0 && overlapping.Count - i <= kMost; i--)
                names.Append(names.Length > 0 ? "\n" : string.Empty).Append(i == place ? "> " : "   ").Append(overlapping[i].name);
            if (overlapping.Count > kMost)
                names.Append("\n   ...");
            return names.ToString();
        }
    }
}
