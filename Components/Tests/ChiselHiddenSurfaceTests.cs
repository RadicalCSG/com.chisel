using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // Surfaces that are never output: those the user hid, and the faces a generator's brushes have against each other
    [TestFixture]
    public class ChiselHiddenSurfaceTests
    {
        const int kUserHidden = AssignMeshesJob.kUserHiddenVisualization;

        const string kFolder  = "Assets/ChiselHiddenSurfaceTests";

        readonly List<Object> created = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;
        int debugVisualizations;

        [SetUp]
        public void SetUp()
        {
            remembered = SceneLeftClean.Remember();
            debugVisualizations = CompactHierarchyManager.DebugVisualizations;
            CompactHierarchyManager.DebugVisualizations = debugVisualizations & ~(1 << kUserHidden);
        }

        [TearDown]
        public void TearDown()
        {
            CompactHierarchyManager.DebugVisualizations = debugVisualizations;
            for (int i = created.Count - 1; i >= 0; i--)
                if (created[i]) Object.DestroyImmediate(created[i]);
            created.Clear();
            Update();
            AssetDatabase.DeleteAsset(kFolder);
            SceneLeftClean.Restore(remembered);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselModelComponent Model()
        {
            var model = new GameObject("Hidden Surfaces Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            return model;
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, Vector3 min, Vector3 max, CSGOperationType operation = CSGOperationType.Additive)
        {
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.Max = max;
            box.Min = min;
            box.Operation = operation;
            return box;
        }

        // A 2 m wide square, extruded 1 m up and then another
        static ChiselExtrudedShapeComponent Extruded(ChiselModelComponent model)
        {
            var extruded = new GameObject("Extruded").AddComponent<ChiselExtrudedShapeComponent>();
            extruded.transform.SetParent(model.transform, false);
            extruded.definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1) });
            extruded.definition.path  = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(Vector3.up), new ChiselPathPoint(Vector3.up * 2) });
            extruded.OnValidate();
            return extruded;
        }

        Material Hiding(SurfaceDestinationFlags flags)
        {
            var material = new Material(ChiselProjectSettings.DefaultMaterial);
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            AssetDatabase.CreateAsset(material, kFolder + "/hiding.mat");
            material.AddMetadataOfType<ChiselSurfaceMetadata>().destinationFlags = flags;
            return material;
        }

        static double Area(Mesh mesh)
        {
            var area = 0.0;
            var vertices  = mesh.vertices;
            var triangles = mesh.triangles;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
                area += Vector3.Cross(vertices[triangles[t + 1]] - vertices[triangles[t]], vertices[triangles[t + 2]] - vertices[triangles[t]]).magnitude * 0.5;
            return area;
        }

        static double DrawnArea(ChiselModelComponent model)
        {
            var area = 0.0;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable != null && renderable.Valid && renderable.sharedMesh && (renderable.query & SurfaceDestinationFlags.Renderable) != 0)
                    area += Area(renderable.sharedMesh);
            }
            return area;
        }

        static double HiddenArea(ChiselModelComponent model)
        {
            var area = 0.0;
            foreach (var renderable in model.generated.debugVisualizationRenderables)
            {
                if (renderable != null && renderable.debugMode == kUserHidden && renderable.sharedMesh)
                    area += Area(renderable.sharedMesh);
            }
            return area;
        }

        static int BuiltFaces => CompactHierarchyManager.TreeUpdate.s_LastExactCSGStats[(int)ExactCSGStat.Faces];

        static void Show(bool hidden)
        {
            if (hidden)
                CompactHierarchyManager.DebugVisualizations |= 1 << kUserHidden;
            else
                CompactHierarchyManager.DebugVisualizations &= ~(1 << kUserHidden);
            Update();
        }

        // One with nothing but shadows falling on it and left out of the baked lighting is as hidden as one with nothing
        static readonly SurfaceDestinationFlags[] kHiding =
        {
            SurfaceDestinationFlags.None,
            SurfaceDestinationFlags.ShadowReceiving,
            SurfaceDestinationFlags.ExcludedFromGlobalIllumination
        };

        [Test]
        public void ASurfaceTheUserHid_IsOnlyBuiltWhileItIsShown([ValueSource(nameof(kHiding))] SurfaceDestinationFlags flags)
        {
            var model = Model();
            var box   = Box(model, Vector3.zero, Vector3.one);
            box.surfaceArray.surfaces[0].SetMaterial(Hiding(flags));
            box.OnValidate();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            Assert.That(BuiltFaces, Is.EqualTo(5), "the CSG builds the others");
            Update();
            Assert.That(DrawnArea(model), Is.EqualTo(5).Within(1e-4));

            Show(true);
            Assert.That(HiddenArea(model), Is.EqualTo(1).Within(1e-4), "shown");
            Assert.That(DrawnArea(model), Is.EqualTo(5).Within(1e-4));

            Show(false);
            Assert.That(HiddenArea(model), Is.EqualTo(0), "not shown again");
            Assert.That(DrawnArea(model), Is.EqualTo(5).Within(1e-4));
        }

        // one that isn't drawn but casts a shadow or collides is output
        [Test]
        public void ASurfaceThatIsNotDrawn_IsStillBuilt([Values(SurfaceDestinationFlags.ShadowCasting, SurfaceDestinationFlags.Collidable)] SurfaceDestinationFlags flags)
        {
            var model = Model();
            var box   = Box(model, Vector3.zero, Vector3.one);
            box.surfaceArray.surfaces[0].SetMaterial(Hiding(flags));
            box.OnValidate();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            Assert.That(BuiltFaces, Is.EqualTo(6));
        }

        [Test]
        public void TheFacesBetweenAGeneratorsBrushes_AreNeitherBuiltNorShownAsHidden()
        {
            var model = Model();
            Extruded(model);
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            Assert.That(BuiltFaces, Is.EqualTo(10), "two boxes without the faces they share");
            Update();
            Assert.That(DrawnArea(model), Is.EqualTo(24).Within(1e-4), "a 2 x 2 x 2 box");

            CompactHierarchyManager.DebugVisualizations |= 1 << kUserHidden;
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            Assert.That(BuiltFaces, Is.EqualTo(10));
            Update();
            Assert.That(HiddenArea(model), Is.EqualTo(0));
        }

        // A brush that takes away exactly one of two brushes, or keeps only one of them, draws its own face where the other
        // brush's face to it is hidden
        [Test]
        public void ABrushThatCutsAlongAHiddenFace_LeavesNoHole([Values(CSGOperationType.Subtractive, CSGOperationType.Intersecting)] CSGOperationType operation,
                                                                [Values(0, 1)] int from)
        {
            var model = Model();
            Extruded(model);
            Box(model, new Vector3(-1, from, -1), new Vector3(1, from + 1, 1), operation);
            Update();
            Assert.That(DrawnArea(model), Is.EqualTo(16).Within(1e-4), "a 2 x 1 x 2 box");
        }

        [Test]
        public void ABrushThatCutsPartOfAHiddenFace_LeavesNoHole()
        {
            var model = Model();
            Extruded(model);
            Box(model, new Vector3(0, 1, -2), new Vector3(2, 3, 2), CSGOperationType.Subtractive);
            Update();
            // the two steps, the lowered and the high half of the top, and the bottom; front and back; left, the two on the right
            Assert.That(DrawnArea(model), Is.EqualTo(4 + 4 + 2 * 3 + 4 + 2 + 2).Within(1e-4));
        }

        // At a corner of a path the two brushes meet at 45 degrees to their sides: smoothed over 50, the sides stay flat, as
        // the sides next to each other are at 90
        [Test]
        public void AHiddenFace_IsNotSmoothedWithTheOnesNextToIt()
        {
            var model = Model();
            model.renderSettings.normalSmoothing = true;
            model.renderSettings.normalSmoothingAngle = 50;
            model.SyncModelSettingsStore();
            var extruded = Extruded(model);
            extruded.definition.path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 4, 0)), new ChiselPathPoint(new Vector3(4, 4, 0)) });
            extruded.OnValidate();
            Update();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || !renderable.sharedMesh)
                    continue;
                foreach (var normal in renderable.sharedMesh.normals)
                    Assert.That(Mathf.Max(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z)), Is.EqualTo(1).Within(1e-3), $"{normal}");
            }
        }
    }
}
