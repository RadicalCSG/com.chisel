using System;
using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The hotspot draw modes, and what the overlay with their options shows: only the legend rows and statistics that apply to what is in view
    [TestFixture]
    public sealed class ChiselHotspotDiagnosticsOverlayTests
    {
        static ChiselHotspotDiagnosticsView.Summary PlainSummary() => new()
        {
            models = 1, surfaces = 6, triangles = 12, uncutTriangles = 12, repeats = 6,
            leastDensity = 1, mostDensity = 1, mostAnisotropy = 1, mostEnergy = 1
        };

        static List<string> Legend(HotspotDiagnosticMode mode, in ChiselHotspotDiagnosticsView.Summary summary,
                                   bool edges = false, bool seams = false, bool groups = false)
        {
            var rows = new List<(Color color, GUIContent content)>();
            ChiselHotspotDiagnosticsOverlay.GetLegend(mode, edges, seams, groups, in summary, rows);
            return rows.Select(row => row.content.text).ToList();
        }

        static Dictionary<string, string> Statistics(in ChiselHotspotDiagnosticsView.Summary summary)
        {
            var rows = new List<(GUIContent label, string value)>();
            ChiselHotspotDiagnosticsOverlay.GetStatistics(in summary, rows);
            return rows.ToDictionary(row => row.label.text, row => row.value);
        }

        [Test]
        public void Legend_IsEmpty_WhileNothingIsShown()
        {
            Assert.That(Legend(HotspotDiagnosticMode.Off, PlainSummary(), edges: true, seams: true, groups: true), Is.Empty);
        }

        [Test]
        public void Legend_ShowsOnlyTheScale_WhenNothingElseIsInView([Values(HotspotDiagnosticMode.Density, HotspotDiagnosticMode.Anisotropy, HotspotDiagnosticMode.Distortion)] HotspotDiagnosticMode mode)
        {
            Assert.That(Legend(mode, PlainSummary(), seams: true, groups: true), Has.Count.EqualTo(3));
        }

        [Test]
        public void Legend_ShowsEachProblem_OnlyWhenItIsInView()
        {
            var mirrored = PlainSummary();  mirrored.mirrored = 1;
            var repeated = PlainSummary();  repeated.lastResort = 1;
            var allBorder = PlainSummary(); allBorder.allBorder = 1;
            var budget = PlainSummary();    budget.budgetLimited = 1;
            Assert.That(Legend(HotspotDiagnosticMode.Density, mirrored).Skip(3),  Is.EqualTo(new[] { "Mirrored" }));
            Assert.That(Legend(HotspotDiagnosticMode.Density, repeated).Skip(3),  Is.EqualTo(new[] { "Repeated" }));
            Assert.That(Legend(HotspotDiagnosticMode.Density, allBorder).Skip(3), Is.EqualTo(new[] { "All Border" }));
            Assert.That(Legend(HotspotDiagnosticMode.Density, budget).Skip(3),    Is.EqualTo(new[] { "Over Budget" }));
        }

        [Test]
        public void Legend_ShowsLines_WhenTheyAreSwitchedOnAndInView()
        {
            var summary = PlainSummary();
            summary.seams = 4;
            summary.groups = 1;
            Assert.That(Legend(HotspotDiagnosticMode.Density, summary), Has.Count.EqualTo(3));
            Assert.That(Legend(HotspotDiagnosticMode.Density, summary, edges: true, seams: true, groups: true).Skip(3),
                        Is.EqualTo(new[] { "Group", "Seam", "Edge" }));
        }

        [Test]
        public void Statistics_LeaveOutWhatThereIsNoneOf()
        {
            var labels = Statistics(PlainSummary()).Keys;
            Assert.That(labels, Is.EqualTo(new[] { "Surfaces", "Triangles", "Density", "Anisotropy", "Energy", "Tile Repeats" }));
        }

        [Test]
        public void Statistics_ShowWhatIsInView()
        {
            var summary = PlainSummary();
            summary.models = 2; summary.triangles = 20; summary.mirrored = 3; summary.lastResort = 4; summary.allBorder = 5;
            summary.budgetLimited = 6; summary.pinned = 7; summary.grouped = 8; summary.groups = 9; summary.seams = 10; summary.slivers = 11;
            var statistics = Statistics(summary);
            Assert.That(statistics["Surfaces"],    Is.EqualTo("6 in 2 models"));
            Assert.That(statistics["Triangles"],   Is.EqualTo("20 (12 uncut)"));
            Assert.That(statistics["Mirrored"],    Is.EqualTo("3"));
            Assert.That(statistics["Repeated"],    Is.EqualTo("4"));
            Assert.That(statistics["All Border"],  Is.EqualTo("5"));
            Assert.That(statistics["Over Budget"], Is.EqualTo("6"));
            Assert.That(statistics["Pinned"],      Is.EqualTo("7"));
            Assert.That(statistics["Grouped"],     Is.EqualTo("8 in 9 groups"));
            Assert.That(statistics["Seam Edges"],  Is.EqualTo("10"));
            Assert.That(statistics["Slivers"],     Is.EqualTo("11"));
        }

        [Test]
        public void Statistics_WithNothingInView_OnlySaySo()
        {
            Assert.That(Statistics(default), Is.EqualTo(new Dictionary<string, string> { { "Surfaces", "0 in 0 models" } }));
        }

        static SceneView.CameraMode CameraModeOf(string name) => new() { drawMode = DrawCameraMode.UserDefined, name = name, section = "Chisel" };

        // each view is a draw mode of the Scene view, and the helper surfaces are none
        [Test]
        public void TheDrawModes_AreTheHotspotDiagnostics()
        {
            Assert.That(ChiselDrawModes.kHotspotModes.Select(drawMode => drawMode.mode),
                        Is.EquivalentTo(Enum.GetValues(typeof(HotspotDiagnosticMode)).Cast<HotspotDiagnosticMode>().Where(mode => mode != HotspotDiagnosticMode.Off)));
            var sceneView = TestSceneView.Open();
            try
            {
                ChiselDrawModes.HandleDrawMode(sceneView);
                Assert.That(ChiselDrawModes.HotspotModeOf(sceneView), Is.EqualTo(HotspotDiagnosticMode.Off));
                foreach (var (name, mode) in ChiselDrawModes.kHotspotModes)
                {
                    // Unity takes only a mode it knows
                    Assert.That(() => sceneView.cameraMode = CameraModeOf(name), Throws.Nothing, name);
                    Assert.That(ChiselDrawModes.HotspotModeOf(sceneView), Is.EqualTo(mode), name);
                }
                Assert.That(() => sceneView.cameraMode = CameraModeOf("Collider Surfaces"), Throws.Exception);
            }
            finally { TestSceneView.Close(sceneView); }
        }

        // The options are only there while there is something they do
        [Test]
        public void TheHotspotOptions_AreShown_WhileTheDrawModeIsOneOfThem()
        {
            var sceneView = TestSceneView.Open();
            try
            {
                ChiselDrawModes.HandleDrawMode(sceneView);
                var overlay = (ChiselHotspotDiagnosticsOverlay)sceneView.overlayCanvas.overlays.Single(shown => shown is ChiselHotspotDiagnosticsOverlay);
                Assert.That(overlay.visible, Is.False);
                sceneView.cameraMode = CameraModeOf("Hotspot Density");
                Assert.That(overlay.visible, Is.True);
                sceneView.cameraMode = SceneView.GetBuiltinCameraMode(DrawCameraMode.Textured);
                Assert.That(overlay.visible, Is.False);
            }
            finally { TestSceneView.Close(sceneView); }
        }

        // A draw mode leaves the helper surfaces that are switched on as they are
        [Test]
        public void HelperSurfaces_AreShown_WithAHotspotDrawMode()
        {
            var flags     = ChiselEditorSettings.HelperSurfaceFlags;
            var sceneView = TestSceneView.Open();
            try
            {
                ChiselEditorSettings.HelperSurfaceFlags = DrawModeFlags.ShowColliders | DrawModeFlags.ShowShadowOnly;
                ChiselDrawModes.HandleDrawMode(sceneView);
                sceneView.cameraMode = CameraModeOf("Hotspot Distortion");
                ChiselDrawModes.HandleDrawMode(sceneView);
                Assert.That(ChiselUnityVisibilityManager.GetCameraDrawMode(sceneView.camera), Is.EqualTo(ChiselEditorSettings.HelperSurfaceFlags));
            }
            finally
            {
                ChiselEditorSettings.HelperSurfaceFlags = flags;
                ChiselDrawModes.HandleDrawMode(sceneView);
                TestSceneView.Close(sceneView);
            }
        }
    }
}
