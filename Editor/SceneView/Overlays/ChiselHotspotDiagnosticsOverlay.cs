using System.Collections.Generic;
using Chisel.Components;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Chisel.Editors
{
    // The options of the hotspot diagnostic views (ChiselHotspotDiagnosticsView), in a Scene view whose draw mode is one of
    // them: what to show, a legend of the colors in view, and what was measured
    [Overlay(typeof(SceneView), kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "hotspot_diagnostics" + ChiselNodeComponent.kIconExtension)]
    public sealed class ChiselHotspotDiagnosticsOverlay : IMGUIOverlay, ITransientOverlay
    {
        const string kOverlayTitle  = "Hotspot Diagnostics";
        const string kStatisticsKey = "Chisel.HotspotDiagnostics.Statistics";
        const float  kLabelWidth    = 90;

        public bool visible => ChiselDrawModes.HotspotModeOf(containerWindow as SceneView) != HotspotDiagnosticMode.Off;

        readonly static GUIContent kEdges      = new("Edges",           "Show triangle edges");
        readonly static GUIContent kSeams      = new("Seams",           "Show UV seams");
        readonly static GUIContent kGroups     = new("Groups",          "Outline surfaces that are mapped together");
        readonly static GUIContent kStatistics = new("Statistics");

        readonly static GUIContent kStretched   = new("Stretched",       "Half the tile density or less");
        readonly static GUIContent kTileDensity = new("Tile Density");
        readonly static GUIContent kSqueezed    = new("Squeezed",        "Twice the tile density or more");
        readonly static GUIContent kEven        = new("Even",            "Same density in both directions");
        readonly static GUIContent kUneven      = new("1.4 Times",       "1.4 times the density in one direction");
        readonly static GUIContent kVeryUneven  = new("Twice or More",   "At least twice the density in one direction");
        readonly static GUIContent kUndistorted = new("Undistorted");
        readonly static GUIContent kDistorted   = new("Some",            "Energy 2");
        readonly static GUIContent kVeryDistorted = new("Much",            "Energy 4 or more");

        readonly static GUIContent kMirrored    = new("Mirrored",        "Mirrored compared to the rest of the surface");
        readonly static GUIContent kRepeated    = new("Repeated",        "No tile is large enough");
        readonly static GUIContent kAllBorder   = new("All Border",      "No room for the tile's interior");
        readonly static GUIContent kOverBudget  = new("Over Budget",     "Over Max triangles, simplified");
        readonly static GUIContent kGroup       = new("Group");
        readonly static GUIContent kSeam        = new("Seam");
        readonly static GUIContent kEdge        = new("Edge");

        readonly static GUIContent kSurfaces    = new("Surfaces");
        readonly static GUIContent kTriangles   = new("Triangles",       "Uncut: without hotspot cuts");
        readonly static GUIContent kDensity     = new("Density",         "1 is the tile's density times the surface's Scale");
        readonly static GUIContent kAnisotropy  = new("Anisotropy",      "Density ratio between the two directions, 1 is even");
        readonly static GUIContent kEnergy      = new("Energy",          "Distortion, 1 is none");
        readonly static GUIContent kTileRepeats = new("Tile Repeats");
        readonly static GUIContent kSeamEdges   = new("Seam Edges");
        readonly static GUIContent kPinned      = new("Pinned",          "Tile picked manually");
        readonly static GUIContent kGrouped     = new("Grouped",         "Mapped together with other surfaces");
        readonly static GUIContent kSlivers     = new("Slivers",         "Triangles under 0.1 mm high, left out of the ranges above");

        // What is laid out, taken when the layout starts: the view measures again while the scene is drawn, and IMGUI needs
        // the same controls in every event until the next layout
        readonly List<(Color color, GUIContent content)> legend     = new();
        readonly List<(GUIContent label, string value)>  statistics = new();
        int withoutData, withoutLookup;

        public override void OnGUI()
        {
            if (Event.current.type == EventType.Layout)
                TakeWhatIsShown();

            EditorGUILayout.GetControlRect(false, 0, ChiselPlacementOptionsOverlay.kMinWidthLayout);
            ChiselHotspotDiagnosticsView.ShowEdges  = EditorGUILayout.ToggleLeft(kEdges,  ChiselHotspotDiagnosticsView.ShowEdges);
            ChiselHotspotDiagnosticsView.ShowSeams  = EditorGUILayout.ToggleLeft(kSeams,  ChiselHotspotDiagnosticsView.ShowSeams);
            ChiselHotspotDiagnosticsView.ShowGroups = EditorGUILayout.ToggleLeft(kGroups, ChiselHotspotDiagnosticsView.ShowGroups);
            foreach (var (color, content) in legend)
                LegendRow(color, content);

            if (withoutData > 0 || withoutLookup > 0)
                EditorGUILayout.HelpBox("Some surfaces have no hotspot data. Rebuild the models to see them.", MessageType.Info);

            EditorGUILayout.Space();
            var showStatistics = SessionState.GetBool(kStatisticsKey, false);
            EditorGUI.BeginChangeCheck();
            showStatistics = EditorGUILayout.Foldout(showStatistics, kStatistics, true);
            if (EditorGUI.EndChangeCheck())
                SessionState.SetBool(kStatisticsKey, showStatistics);
            if (!showStatistics)
                return;
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = kLabelWidth;
            using (new EditorGUI.IndentLevelScope())
            {
                foreach (var (label, value) in statistics)
                    EditorGUILayout.LabelField(label, new GUIContent(value), EditorStyles.miniLabel);
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        void TakeWhatIsShown()
        {
            var mode    = ChiselDrawModes.HotspotModeOf(containerWindow as SceneView);
            var summary = ChiselHotspotDiagnosticsView.SummaryOf(mode);
            withoutData   = summary.withoutData;
            withoutLookup = summary.withoutLookup;
            GetLegend(mode, ChiselHotspotDiagnosticsView.ShowEdges, ChiselHotspotDiagnosticsView.ShowSeams,
                      ChiselHotspotDiagnosticsView.ShowGroups, in summary, legend);
            if (SessionState.GetBool(kStatisticsKey, false))
                GetStatistics(in summary, statistics);
            else
                statistics.Clear();
        }

        // The colors in view: the mode's scale, and each of the others only when something has it
        internal static void GetLegend(HotspotDiagnosticMode mode, bool showEdges, bool showSeams, bool showGroups,
                                       in ChiselHotspotDiagnosticsView.Summary summary, List<(Color color, GUIContent content)> rows)
        {
            rows.Clear();
            switch (mode)
            {
                case HotspotDiagnosticMode.Off:
                    return;
                case HotspotDiagnosticMode.Density:
                    rows.Add((ChiselHotspotDiagnosticsView.kBadColor,      kStretched));
                    rows.Add((ChiselHotspotDiagnosticsView.kGoodColor,     kTileDensity));
                    rows.Add((ChiselHotspotDiagnosticsView.kSqueezedColor, kSqueezed));
                    break;
                case HotspotDiagnosticMode.Anisotropy:
                    rows.Add((ChiselHotspotDiagnosticsView.kGoodColor,     kEven));
                    rows.Add((ChiselHotspotDiagnosticsView.kSomeColor,     kUneven));
                    rows.Add((ChiselHotspotDiagnosticsView.kBadColor,      kVeryUneven));
                    break;
                default:
                    rows.Add((ChiselHotspotDiagnosticsView.kGoodColor,     kUndistorted));
                    rows.Add((ChiselHotspotDiagnosticsView.kSomeColor,     kDistorted));
                    rows.Add((ChiselHotspotDiagnosticsView.kBadColor,      kVeryDistorted));
                    break;
            }
            if (summary.mirrored > 0)               rows.Add((ChiselHotspotDiagnosticsView.kMirroredColor,   kMirrored));
            if (summary.lastResort > 0)             rows.Add((ChiselHotspotDiagnosticsView.kLastResortColor, kRepeated));
            if (summary.allBorder > 0)              rows.Add((ChiselHotspotDiagnosticsView.kAllBorderColor,  kAllBorder));
            if (summary.budgetLimited > 0)          rows.Add((ChiselHotspotDiagnosticsView.kBudgetColor,     kOverBudget));
            if (showGroups && summary.groups > 0)   rows.Add((ChiselHotspotDiagnosticsView.kGroupColor,      kGroup));
            if (showSeams && summary.seams > 0)     rows.Add((ChiselHotspotDiagnosticsView.kSeamColor,       kSeam));
            if (showEdges && summary.triangles > 0) rows.Add((ChiselHotspotDiagnosticsView.kEdgeColor,       kEdge));
        }

        // What was measured, without what there is none of
        internal static void GetStatistics(in ChiselHotspotDiagnosticsView.Summary summary, List<(GUIContent label, string value)> rows)
        {
            rows.Clear();
            rows.Add((kSurfaces, $"{summary.surfaces} in {Count(summary.models, "model")}"));
            if (summary.triangles == 0)
                return;
            rows.Add((kTriangles,   $"{summary.triangles} ({summary.uncutTriangles} uncut)"));
            rows.Add((kDensity,     $"{summary.leastDensity:0.00} to {summary.mostDensity:0.00}"));
            rows.Add((kAnisotropy,  $"up to {summary.mostAnisotropy:0.00}"));
            rows.Add((kEnergy,      $"up to {summary.mostEnergy:0.00}"));
            AddCount(kTileRepeats, summary.repeats);
            AddCount(kSeamEdges,   summary.seams);
            AddCount(kMirrored,    summary.mirrored);
            AddCount(kRepeated,    summary.lastResort);
            AddCount(kAllBorder,   summary.allBorder);
            AddCount(kOverBudget,  summary.budgetLimited);
            AddCount(kPinned,      summary.pinned);
            if (summary.grouped > 0)
                rows.Add((kGrouped, $"{summary.grouped} in {Count(summary.groups, "group")}"));
            AddCount(kSlivers,     summary.slivers);

            void AddCount(GUIContent label, int count)
            {
                if (count > 0)
                    rows.Add((label, count.ToString()));
            }
        }

        static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

        static void LegendRow(Color color, GUIContent content)
        {
            // under the names of the toggles above it
            const float kIndent     = 18;
            const float kSwatchSize = 12;
            var row = EditorGUILayout.GetControlRect();
            row.xMin += kIndent;
            var swatch = new Rect(row.x, row.y + (row.height - kSwatchSize) * 0.5f, kSwatchSize, kSwatchSize);
            color.a = 1;
            EditorGUI.DrawRect(swatch, color);
            row.xMin = swatch.xMax + EditorGUIUtility.standardVerticalSpacing * 2;
            GUI.Label(row, content, EditorStyles.miniLabel);
        }
    }
}
