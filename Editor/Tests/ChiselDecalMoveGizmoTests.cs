using NUnit.Framework;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    // A decal has a move gizmo as a generator does: always with the Move tool, and while editing (the Edit Generator
    // tool) as the Chisel View Options move gizmo toggle says
    [TestFixture]
    public sealed class ChiselDecalMoveGizmoTests
    {
        bool showMoveGizmo;
        bool toolsHidden;

        [SetUp]
        public void SetUp()
        {
            showMoveGizmo = ChiselEditorSettings.ShowMoveGizmo;
            toolsHidden   = Tools.hidden;
            Tools.hidden  = false;
        }

        [TearDown]
        public void TearDown()
        {
            ChiselDecalMoveGizmo.RestoreUnityHandle();
            ChiselEditorSettings.ShowMoveGizmo = showMoveGizmo;
            Tools.hidden = toolsHidden;
        }

        [Test]
        public void WithTheMoveTool_ADecalHasAMoveGizmo_WhateverTheToggle()
        {
            ChiselEditorSettings.ShowMoveGizmo = false;
            Assert.That(ChiselDecalMoveGizmo.Shown(Tool.Move, editing: false), Is.True);
            ChiselEditorSettings.ShowMoveGizmo = true;
            Assert.That(ChiselDecalMoveGizmo.Shown(Tool.Move, editing: false), Is.True);
        }

        [Test]
        public void WhileEditing_ADecalHasAMoveGizmo_AsTheToggleSays()
        {
            ChiselEditorSettings.ShowMoveGizmo = false;
            Assert.That(ChiselDecalMoveGizmo.Shown(Tool.Custom, editing: true), Is.False);
            ChiselEditorSettings.ShowMoveGizmo = true;
            Assert.That(ChiselDecalMoveGizmo.Shown(Tool.Custom, editing: true), Is.True);
        }

        [Test]
        public void WithOtherTools_ADecalHasNoMoveGizmo()
        {
            ChiselEditorSettings.ShowMoveGizmo = true;
            Assert.That(ChiselDecalMoveGizmo.Shown(Tool.Rotate, editing: false), Is.False);
        }

        // a polygon decal draws its own move handles in place of Unity's
        [Test]
        public void UnitysHiddenHandle_IsShownAgain()
        {
            ChiselDecalMoveGizmo.HideUnityHandle(true);
            Assert.That(Tools.hidden, Is.True);
            ChiselDecalMoveGizmo.HideUnityHandle(false);
            Assert.That(Tools.hidden, Is.False);
        }

        [Test]
        public void RestoringUnitysHandle_GivesBackOnlyWhatWasHiddenHere()
        {
            Tools.hidden = true;
            ChiselDecalMoveGizmo.HideUnityHandle(true);
            ChiselDecalMoveGizmo.RestoreUnityHandle();
            Assert.That(Tools.hidden, Is.True, "hidden by something else, so it stays hidden");
        }
    }
}
