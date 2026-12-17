using System;
using System.Collections.Generic;
using System.Linq;

using Chisel.Components;
using Chisel.Core;
using Chisel.Core.Tests;

using NUnit.Framework;

using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // Every generator that is drawn as a box is built in that box, where its outline shows it while it is drawn: drawn up or
    // down, wider than deep or deeper than wide
    public sealed class ChiselDrawnBoxTests
    {
        static readonly Dictionary<string, Action<float, Vector3>> kGenerators = new()
        {
            ["Box"]            = AssertIsBuiltInTheBoxDrawn<ChiselBoxPlacementTool,           ChiselBoxDefinition,           ChiselBoxComponent>,
            ["Cylinder"]       = AssertIsBuiltInTheBoxDrawn<ChiselCylinderPlacementTool,      ChiselCylinderDefinition,      ChiselCylinderComponent>,
            ["Capsule"]        = AssertIsBuiltInTheBoxDrawn<ChiselCapsulePlacementTool,       ChiselCapsuleDefinition,       ChiselCapsuleComponent>,
            ["Sphere"]         = AssertIsBuiltInTheBoxDrawn<ChiselSpherePlacementTool,        ChiselSphereDefinition,        ChiselSphereComponent>,
            ["Hemisphere"]     = AssertIsBuiltInTheBoxDrawn<ChiselHemispherePlacementTool,    ChiselHemisphereDefinition,    ChiselHemisphereComponent>,
            ["Torus"]          = AssertIsBuiltInTheBoxDrawn<ChiselTorusPlacementTool,         ChiselTorusDefinition,         ChiselTorusComponent>,
            ["Stadium"]        = AssertIsBuiltInTheBoxDrawn<ChiselStadiumPlacementTool,       ChiselStadiumDefinition,       ChiselStadiumComponent>,
            ["Revolved Shape"] = AssertIsBuiltInTheBoxDrawn<ChiselRevolvedShapePlacementTool, ChiselRevolvedShapeDefinition, ChiselRevolvedShapeComponent>,
            ["Linear Stairs"]  = AssertIsBuiltInTheBoxDrawn<ChiselLinearStairsPlacementTool,  ChiselLinearStairsDefinition,  ChiselLinearStairsComponent>,
            ["Spiral Stairs"]  = AssertIsBuiltInTheBoxDrawn<ChiselSpiralStairsPlacementTool,  ChiselSpiralStairsDefinition,  ChiselSpiralStairsComponent>,
        };
        static IEnumerable<string> Generators => kGenerators.Keys;

        [Test]
        public void AGenerator_IsBuiltInTheBoxDrawn([ValueSource(nameof(Generators))] string generator, [Values(3f, -3f)] float height, [Values] bool wide)
        {
            kGenerators[generator](height, wide ? new Vector3(8, 0, 4) : new Vector3(4, 0, 8));
        }

        static void AssertIsBuiltInTheBoxDrawn<ToolDefinition, Definition, Component>(float height, Vector3 drawn)
            where ToolDefinition : ChiselBoundsPlacementTool<Definition>
            where Definition     : IChiselNodeGenerator, new()
            where Component      : ChiselNodeGeneratorComponent<Definition>
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ToolDefinition, Definition, Component>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "its create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = new GameObject("drawn box test").AddComponent<ChiselModelComponent>();
            var defaults    = ScriptableObject.CreateInstance<ToolDefinition>();
            Undo.IncrementCurrentGroup();
            try
            {
                // the frame on a floor, in the middle of the base drawn, and the box up or down from it
                var at    = new Vector3(5, 2, -3);
                var flags = defaults.PlacementFlags;
                var box   = RectangleExtrusionHandle.GetBounds(new List<Vector3> { Vector3.zero, drawn, drawn + Vector3.up * height }, flags, Axis.Y, heightFromBase: false, lastSign: 1);
                var frame = Matrix4x4.Translate(at + new Vector3(box.center.x, 0, box.center.z));
                var inBox = box;
                ChiselPlacementTurn.FromBottomMiddle(ref frame, ref inBox, Vector3.up, height);
                tool.FitToGenerator(ref frame, ref inBox, drawn);

                var shown = new FakeChiselHandles { matrix = frame };
                defaults.OnPaint(shown, inBox);
                var made = tool.Create(frame, inBox, height, model, flags);
                for (int i = 0; i < 2; i++)
                {
                    ChiselNodeHierarchyManager.Update();
                    ChiselModelManager.Instance.UpdateModels();
                }

                var size     = new Vector3(Mathf.Abs(box.size.x), Mathf.Abs(box.size.y), Mathf.Abs(box.size.z));
                var expected = new Bounds(at + box.center, size);
                AssertAt(expected, Around(ShownPoints(shown)), "shown");
                AssertAt(expected, Around(BrushVertices(made)), "built");
            }
            finally
            {
                Object.DestroyImmediate(defaults);
                tool.StopDrawing();
                Object.DestroyImmediate(model.gameObject);
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // As high as drawn. To its sides a round shape is made of flat pieces, which can stay a little inside the box, and
        // the treads of stairs can stick out of it
        static void AssertAt(Bounds expected, Bounds actual, string what)
        {
            const float kEpsilon  = 1e-3f;
            const float kSideways = 0.05f;
            var message = $"{what}: from {actual.min} to {actual.max}, drawn from {expected.min} to {expected.max}";
            foreach (var (built, drawn) in new[] { (actual.min, expected.min), (actual.max, expected.max) })
            {
                Assert.That(built.y, Is.EqualTo(drawn.y).Within(kEpsilon), message);
                Assert.That(built.x, Is.EqualTo(drawn.x).Within(expected.size.x * kSideways), message);
                Assert.That(built.z, Is.EqualTo(drawn.z).Within(expected.size.z * kSideways), message);
            }
        }

        static Bounds Around(IEnumerable<Vector3> points)
        {
            Assert.That(points, Is.Not.Empty);
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            foreach (var point in points)
            {
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return bounds;
        }

        // the ends of its outline's lines, and the corners of the box a box is drawn as
        static List<Vector3> ShownPoints(FakeChiselHandles shown)
        {
            var points = new List<Vector3>();
            foreach (var (from, to) in shown.outlines)
            {
                points.Add(from);
                points.Add(to);
            }
            foreach (var box in shown.boxes)
                for (int c = 0; c < 8; c++)
                    points.Add(shown.matrix.MultiplyPoint(box.center + Vector3.Scale(box.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1))));
            return points;
        }

        // the vertices of the brushes it is built of, in the world (its model is at the origin)
        static IEnumerable<Vector3> BrushVertices(ChiselGeneratorComponent generator)
        {
            var brushes = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            Assert.That(brushes, Is.Not.Empty, "no brushes");
            var vertices = new List<Vector3>();
            foreach (var brush in brushes)
            {
                ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
                for (int v = 0; v < mesh.localVertices.Length; v++)
                    vertices.Add(math.transform(brush.NodeToTreeSpaceMatrix, mesh.localVertices[v]));
            }
            return vertices;
        }
    }
}
