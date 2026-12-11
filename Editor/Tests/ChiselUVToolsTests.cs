using System;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The UV tools on the surfaces of a box of 1 x 1 x 1 in a model
    public sealed class ChiselUVToolsTests
    {
        readonly List<GameObject> made = new();
        readonly List<SurfaceReference> previous = new();
        Vector3 previousMove;
        float   previousRotate, previousScale;
        ChiselBoxComponent box;

        [SetUp]
        public void SetUp()
        {
            previousMove   = Snapping.MoveSnappingSteps;
            previousRotate = Snapping.RotateSnappingStep;
            previousScale  = Snapping.ScaleSnappingStep;
            previous.AddRange(ChiselSurfaceSelectionManager.Selection);
            Snapping.MoveSnappingSteps  = Vector3.one * 0.25f;
            Snapping.RotateSnappingStep = 15;
            Snapping.ScaleSnappingStep  = 0.25f;

            var model = new GameObject("Model");
            made.Add(model);
            model.AddComponent<ChiselModelComponent>();
            var go = new GameObject("Box");
            made.Add(go);
            box = go.AddComponent<ChiselBoxComponent>();
            go.transform.SetParent(model.transform, false);
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            ChiselSurfaceSelectionManager.DeselectAll();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselSurfaceSelectionManager.DeselectAll();
            ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference>(previous));
            previous.Clear();
            Snapping.MoveSnappingSteps  = previousMove;
            Snapping.RotateSnappingStep = previousRotate;
            Snapping.ScaleSnappingStep  = previousScale;
            foreach (var go in made)
                if (go) UnityEngine.Object.DestroyImmediate(go);
            made.Clear();
        }

        SurfaceReference Select(Vector3 normal)
        {
            var brush = (CSGTreeBrush)box.TopTreeNode;
            ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (Vector3.Dot(((Unity.Mathematics.float4)mesh.localPlanes[p]).xyz, normal) < 0.99f)
                    continue;
                var surface = new SurfaceReference(box, mesh.polygons[p].descriptionIndex, brush, p);
                ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference> { surface });
                return surface;
            }
            throw new Exception("the box has no such side");
        }

        static Vector2 At(SurfaceReference surface, Vector3 point)
        {
            var at = surface.WorldToPlaneSpaceRotation.MultiplyPoint3x4(point);
            var uv = surface.UV0;
            return new Vector2(Vector4.Dot(uv.U, new Vector4(at.x, at.y, at.z, 1)), Vector4.Dot(uv.V, new Vector4(at.x, at.y, at.z, 1)));
        }

        static void AreClose(Vector2 actual, Vector2 expected) => Assert.That(Vector2.Distance(actual, expected), Is.LessThan(1e-3f), $"{actual} instead of {expected}");

        // what was at a point of the texture is at another
        [Test]
        public void AnArrowKey_MovesTheTextureAStepOfTheGrid()
        {
            var camera = new GameObject("Camera");
            made.Add(camera);
            camera.transform.SetPositionAndRotation(new Vector3(0, 10, -0.1f), Quaternion.Euler(89, 0, 0));
            var top   = Select(Vector3.up);
            var point = top.WorldPlane.Value.ClosestPointOnPlane(new Vector3(0.1f, 0, 0.2f));
            var was   = At(top, point);

            ChiselUVShortcuts.Move(new Vector2Int(1, 0), camera.transform, false);

            AreClose(At(top, point + Vector3.right * 0.25f), was);
            Assert.That(Vector2.Distance(At(top, point), was), Is.GreaterThan(0.01f));
        }

        [Test]
        public void AnArrowKey_RotatesTheTextureAStep()
        {
            var top    = Select(Vector3.up);
            Assert.That(ChiselUVShortcuts.TryGetSelectedBounds(out var bounds), Is.True);
            var arm = new Vector3(0.3f, 0, 0.1f);
            var was = At(top, bounds.center + arm);

            ChiselUVShortcuts.Rotate(new Vector2Int(-1, 0));

            // counter-clockwise from above is a negative turn around up
            AreClose(At(top, bounds.center + Quaternion.AngleAxis(-15, Vector3.up) * arm), was);
        }

        [Test]
        public void AnArrowKey_ScalesTheTextureAStep_AndTheOppositeOneBack()
        {
            var top = Select(Vector3.up);
            ChiselUVShortcuts.TryGetSelectedBounds(out var bounds);
            var arm    = new Vector3(0.2f, 0, 0.1f);
            var was    = At(top, bounds.center + arm);
            var before = top.UV0;

            ChiselUVShortcuts.Scale(new Vector2Int(0, 1));
            AreClose(At(top, bounds.center + arm * 1.25f), was);

            ChiselUVShortcuts.Scale(new Vector2Int(0, -1));
            AreClose(top.UV0.U, before.U);
            AreClose(top.UV0.V, before.V);
        }

        // the top, and what the sides around it become, stay as large as they were
        [Test]
        public void RotatingSurfacesThatDontLineUp_KeepsEveryTexturesSize()
        {
            var sides = new[] { Select(Vector3.up), Select(Vector3.right), Select(Vector3.back), Select(Vector3.left) };
            var was   = Array.ConvertAll(sides, s => s.UV0);

            ChiselUVToolCommon.ChangeSelectedSurfaces(() => ChiselUVRotateTool.RotateSurfacesInWorldSpace(new Vector3(0.2f, 1, 0.1f), Vector3.up, 60));

            for (int i = 0; i < sides.Length; i++)
            {
                Assert.That(((Vector3)sides[i].UV0.U).magnitude, Is.EqualTo(((Vector3)was[i].U).magnitude).Within(1e-3f));
                Assert.That(((Vector3)sides[i].UV0.V).magnitude, Is.EqualTo(((Vector3)was[i].V).magnitude).Within(1e-3f));
                // the sides are only moved
                if (i > 0)
                    Assert.That(Vector3.Angle(sides[i].UV0.U, was[i].U), Is.LessThan(0.1f));
            }
        }

        [Test]
        public void ScalingSurfacesThatDontLineUp_ScalesThemAllAsMuch()
        {
            var sides = new[] { Select(Vector3.up), Select(Vector3.right), Select(Vector3.back) };
            var was   = Array.ConvertAll(sides, s => s.UV0);

            ChiselUVToolCommon.ChangeSelectedSurfaces(() => ChiselUVScaleTool.ScaleSurfacesInWorldSpace(new Vector3(0.2f, 1, 0.1f), Vector3.up, 2));

            for (int i = 0; i < sides.Length; i++)
            {
                Assert.That(((Vector3)sides[i].UV0.U).magnitude, Is.EqualTo(((Vector3)was[i].U).magnitude * 2).Within(1e-3f));
                Assert.That(((Vector3)sides[i].UV0.V).magnitude, Is.EqualTo(((Vector3)was[i].V).magnitude * 2).Within(1e-3f));
            }
        }

        [Test]
        public void Fit_FitsEverySelectedSurface_AndNoOther()
        {
            var sides = new[] { Select(Vector3.up), Select(Vector3.right) };
            var other = Select(Vector3.back);
            ChiselSurfaceSelectionManager.Deselect(new HashSet<SurfaceReference> { other });
            foreach (var side in sides)
                side.UV0 = UVMatrix.TRS(new Vector2(0.3f, 0.1f), Vector3.forward, 20, new Vector2(0.7f, 1.3f));
            var otherWas = other.UV0;
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }

            ChiselUVToolCommon.FitSelectedSurfaces(TextureFitAxes.UV);

            foreach (var side in sides)
            {
                // a corner of the side is a corner of the texture, which is there once
                var scale = (Vector2)ChiselTextureScale.Of(side.RenderMaterial);
                var uv    = At(side, Vector3.one) * scale;
                AreClose(uv, new Vector2(Mathf.Round(uv.x), Mathf.Round(uv.y)));
                Assert.That(((Vector3)side.UV0.U).magnitude * scale.x, Is.EqualTo(1).Within(1e-3f));
                Assert.That(((Vector3)side.UV0.V).magnitude * scale.y, Is.EqualTo(1).Within(1e-3f));
            }
            Assert.That(other.UV0, Is.EqualTo(otherWas));
        }

        [Test]
        public void Fit_IsOneUndo()
        {
            var top = Select(Vector3.up);
            top.UV0 = UVMatrix.TRS(new Vector2(0.3f, 0.1f), Vector3.forward, 20, new Vector2(0.7f, 1.3f));
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            var was = top.UV0;
            Undo.IncrementCurrentGroup();

            ChiselUVToolCommon.FitSelectedSurfaces(TextureFitAxes.UV);
            Assert.That(Vector4.Distance(top.UV0.U, was.U), Is.GreaterThan(0.1f));
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();

            Assert.That(Vector4.Distance(top.UV0.U, was.U) + Vector4.Distance(top.UV0.V, was.V), Is.LessThan(1e-4f));
        }

        // not the whole box
        [Test]
        public void FramingASurface_FramesOnlyTheSurface()
        {
            Select(Vector3.up);
            Assert.That(ChiselUVShortcuts.TryGetSelectedBounds(out var bounds), Is.True);
            Assert.That(bounds.size.y, Is.EqualTo(0).Within(1e-4f));
            Assert.That(bounds.size.x, Is.EqualTo(1).Within(1e-3f));
            Assert.That(bounds.size.z, Is.EqualTo(1).Within(1e-3f));
        }

        [Test]
        public void WithNothingSelected_TheKeysDoNothing()
        {
            Assert.That(ChiselUVShortcuts.TryGetSelectedBounds(out _), Is.False);
            Assert.That(ChiselUVToolCommon.ChangeSelectedSurfaces(() => Assert.Fail()), Is.False);
        }

        [TestCase(ChiselUVShortcuts.kLeftId,  KeyCode.LeftArrow)]
        [TestCase(ChiselUVShortcuts.kRightId, KeyCode.RightArrow)]
        [TestCase(ChiselUVShortcuts.kUpId,    KeyCode.UpArrow)]
        [TestCase(ChiselUVShortcuts.kDownId,  KeyCode.DownArrow)]
        [TestCase(ChiselUVShortcuts.kFrameId, KeyCode.F)]
        public void TheKeys_AreTheArrowsAndF(string id, KeyCode key)
        {
            Assert.That(ShortcutManager.instance.GetShortcutBinding(id), Is.EqualTo(new ShortcutBinding(new KeyCombination(key))));
        }

        [TestCase(0.5f,  "50%")]
        [TestCase(1.25f, "125%")]
        public void AScale_IsShownAsAPercentage(float scale, string expected)
        {
            Assert.That(Units.ToScaleString(scale), Is.EqualTo(expected));
        }
    }
}
