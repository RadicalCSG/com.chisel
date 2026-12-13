using Chisel.Components;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Chisel.Editors
{
    // The hotspot diagnostic view's controls (ChiselHotspotDiagnosticsView); Tools > Chisel > Hotspot Diagnostics shows it
    [Overlay(typeof(SceneView), kOverlayId, kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "warning" + ChiselNodeComponent.kIconExtension)]
    public class ChiselHotspotDiagnosticsOverlay : IMGUIOverlay
    {
        const string kOverlayId    = "chisel-hotspot-diagnostics";
        const string kOverlayTitle = "Chisel Hotspot Diagnostics";

        readonly static GUIContent kMode  = new("View",  "What the colours show: the texture's density against its tile's, how much more one way than the other, or both");
        readonly static GUIContent kEdges = new("Edges", "The edges of the triangles that are drawn");
        readonly static GUIContent kSeams = new("Seams", "Where the uvs jump between triangles");
        readonly static GUIContent kGroups = new("Groups", "The outline of each group of surfaces mapped as one (connected by themselves or by hand)");
        readonly static GUIContent kLinks  = new("Links", "Surfaces connected, kept apart, or given a border by hand: along the edge they share, dotted between them while they do not touch");

        // Whether a scene view shows this overlay: the view is only drawn where its controls are
        internal static bool IsShownIn(SceneView sceneView)
        {
            return sceneView && sceneView.TryGetOverlay(kOverlayId, out var overlay) && overlay.displayed;
        }

        [MenuItem("Tools/Chisel/Hotspot Diagnostics")]
        static void Show()
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView && sceneView.TryGetOverlay(kOverlayId, out var overlay))
            {
                overlay.displayed = true;
                overlay.collapsed = false;
            }
            if (ChiselHotspotDiagnosticsView.Mode == HotspotDiagnosticMode.Off)
                ChiselHotspotDiagnosticsView.Mode = HotspotDiagnosticMode.Distortion;
        }

        public override void OnGUI()
        {
            ChiselHotspotDiagnosticsView.Mode      = (HotspotDiagnosticMode)EditorGUILayout.EnumPopup(kMode, ChiselHotspotDiagnosticsView.Mode);
            using (new EditorGUI.DisabledScope(ChiselHotspotDiagnosticsView.Mode == HotspotDiagnosticMode.Off))
            {
                ChiselHotspotDiagnosticsView.ShowEdges = EditorGUILayout.ToggleLeft(kEdges, ChiselHotspotDiagnosticsView.ShowEdges);
                ChiselHotspotDiagnosticsView.ShowSeams = EditorGUILayout.ToggleLeft(kSeams, ChiselHotspotDiagnosticsView.ShowSeams);
                ChiselHotspotDiagnosticsView.ShowGroups = EditorGUILayout.ToggleLeft(kGroups, ChiselHotspotDiagnosticsView.ShowGroups);
            }
            ChiselHotspotDiagnosticsView.ShowLinks = EditorGUILayout.ToggleLeft(kLinks, ChiselHotspotDiagnosticsView.ShowLinks);
            if (ChiselHotspotDiagnosticsView.ShowLinks)
            {
                Legend(ChiselHotspotDiagnosticsView.kConnectedColor, "link: connected");
                Legend(ChiselHotspotDiagnosticsView.kApartColor,     "link: kept apart");
                Legend(ChiselHotspotDiagnosticsView.kBorderOnlyColor, "link: only the border set");
            }
            var mode = ChiselHotspotDiagnosticsView.Mode;
            if (mode == HotspotDiagnosticMode.Off)
                return;

            EditorGUILayout.Space();
            switch (mode)
            {
                case HotspotDiagnosticMode.Density:
                    Legend(ChiselHotspotDiagnosticsView.kBadColor,      "stretched: half the tile's pixels or fewer");
                    Legend(ChiselHotspotDiagnosticsView.kGoodColor,     "the tile's own density");
                    Legend(ChiselHotspotDiagnosticsView.kSqueezedColor, "squeezed: twice the tile's pixels or more");
                    break;
                case HotspotDiagnosticMode.Anisotropy:
                    Legend(ChiselHotspotDiagnosticsView.kGoodColor,     "as much one way as the other");
                    Legend(ChiselHotspotDiagnosticsView.kSomeColor,     "1.4 times");
                    Legend(ChiselHotspotDiagnosticsView.kBadColor,      "twice or more");
                    break;
                default:
                    Legend(ChiselHotspotDiagnosticsView.kGoodColor,     "no distortion");
                    Legend(ChiselHotspotDiagnosticsView.kSomeColor,     "some");
                    Legend(ChiselHotspotDiagnosticsView.kBadColor,      "much (energy 4 or more)");
                    break;
            }
            Legend(ChiselHotspotDiagnosticsView.kMirroredColor,   "mirrored against the rest of its surface");
            Legend(ChiselHotspotDiagnosticsView.kLastResortColor, "outline: repeated, no tile large enough");
            Legend(ChiselHotspotDiagnosticsView.kAllBorderColor,  "outline: too small for its border, all border");
            Legend(ChiselHotspotDiagnosticsView.kBudgetColor,     "outline: over its budget, fewer sections drawn");
            if (ChiselHotspotDiagnosticsView.ShowGroups)
                Legend(ChiselHotspotDiagnosticsView.kGroupColor,  "outline: a group of surfaces mapped as one");

            var summary = ChiselHotspotDiagnosticsView.LastSummary;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"{summary.surfaces} surfaces, {summary.triangles} triangles in {summary.models} models", EditorStyles.miniLabel);
            if (summary.triangles > 0)
            {
                EditorGUILayout.LabelField($"density {summary.leastDensity:0.00} .. {summary.mostDensity:0.00}, anisotropy up to {summary.mostAnisotropy:0.00}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"energy up to {summary.mostEnergy:0.00}, {summary.mirrored} mirrored" +
                                           (summary.slivers > 0 ? $" ({summary.slivers} slivers under 0.1 mm left out)" : string.Empty), EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"{summary.lastResort} repeated as a last resort, {summary.allBorder} all border, {summary.pinned} pinned", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"{summary.grouped} in {summary.groups} groups mapped as one", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"{summary.triangles} triangles drawn for {summary.uncutTriangles} uncut, {summary.repeats} repeats, {summary.seams} seam edges", EditorStyles.miniLabel);
                if (summary.budgetLimited > 0)
                    EditorGUILayout.LabelField($"{summary.budgetLimited} over their budget (Max triangles)", EditorStyles.miniLabel);
            }
            if (summary.withoutData > 0 || summary.withoutLookup > 0)
                EditorGUILayout.HelpBox($"{summary.withoutData} drawn surfaces and {summary.withoutLookup} meshes have no data to show: rebuild the models to see them.", MessageType.Info);
        }

        static void Legend(Color color, string text)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var rect = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12), GUILayout.Height(12));
                color.a = 1;
                EditorGUI.DrawRect(rect, color);
                EditorGUILayout.LabelField(text, EditorStyles.miniLabel);
            }
        }
    }
}
