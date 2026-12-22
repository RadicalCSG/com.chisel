using System;
using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A generator's outline is cached as the lines it drew, drawn again at once while its settings and color stay the same,
    // the same as drawing it line by line
    public sealed class ChiselCachedOutlineTests
    {
        static T New<T>(Action<T> change = null) where T : IChiselNodeGenerator, new()
        {
            var definition = new T();
            definition.Reset();
            change?.Invoke(definition);
            definition.Validate();
            return definition;
        }

        // with loops (rings), lines only drawn where a flat part faces the camera (torus, revolved shape), lines drawn in a
        // space of their own (the spiral stairs' circles) and what can't be cached as lines (the box)
        static readonly Dictionary<string, Func<IChiselNodeGenerator>> kGenerators = new()
        {
            ["Box"]                 = () => New<ChiselBoxDefinition>(),
            ["Capsule"]             = () => New<ChiselCapsuleDefinition>(),
            ["Cylinder"]            = () => New<ChiselCylinderDefinition>(),
            ["Frustum elliptical"]  = () => New<ChiselCylinderDefinition>(d => { d.settings.type = CylinderShapeType.ConicalFrustum; d.settings.isElliptical = true; d.settings.bottomDiameterZ = 2; d.settings.topDiameterX = 0.5f; d.settings.topDiameterZ = 0.75f; }),
            ["Hemisphere"]          = () => New<ChiselHemisphereDefinition>(),
            ["Sphere"]              = () => New<ChiselSphereDefinition>(),
            ["Sphere cube"]         = () => New<ChiselSphereDefinition>(d => d.settings.shape = SphereShape.CubeSphere),
            ["Torus"]               = () => New<ChiselTorusDefinition>(),
            ["Torus elliptical"]    = () => New<ChiselTorusDefinition>(d => { d.settings.isElliptical = true; d.settings.outerDiameterZ = 2; }),
            ["Stadium"]             = () => New<ChiselStadiumDefinition>(),
            ["Revolved Shape"]      = () => New<ChiselRevolvedShapeDefinition>(),
            ["Extruded Shape"]      = () => New<ChiselExtrudedShapeDefinition>(),
            ["Linear Stairs"]       = () => New<ChiselLinearStairsDefinition>(),
            ["Pathed Stairs"]       = () => New<ChiselPathedStairsDefinition>(),
            ["Spiral Stairs"]       = () => New<ChiselSpiralStairsDefinition>(),
        };
        static IEnumerable<string> Generators => kGenerators.Keys;

        // turned, moved and stretched unevenly
        static readonly Matrix4x4 kMatrix = Matrix4x4.TRS(new Vector3(1, 2, 3), Quaternion.Euler(10, 20, 30), new Vector3(1, 1.5f, 0.75f));
        static readonly Color     kColor  = new(0.2f, 0.6f, 0.9f, 0.8f);

        // the corners of the lines draw put in the scene view's line lists, taken out of them again
        static (LineVertex[] zTest, LineVertex[] noZTest) Drawn(Action draw)
        {
            var renderer = ChiselOutlineRenderer.CurrentHandleRenderer;
            var zTest    = renderer.LineVertices(LineMode.ZTest);
            var noZTest  = renderer.LineVertices(LineMode.NoZTest);
            int zTestBefore = zTest.Length, noZTestBefore = noZTest.Length;
            draw();
            var drawn = (zTest.AsArray().GetSubArray(zTestBefore, zTest.Length - zTestBefore).ToArray(),
                         noZTest.AsArray().GetSubArray(noZTestBefore, noZTest.Length - noZTestBefore).ToArray());
            zTest.ResizeUninitialized(zTestBefore);
            noZTest.ResizeUninitialized(noZTestBefore);
            return drawn;
        }

        // Runs draw in the test scene view's repaint, with the handles started and in kMatrix and kColor
        static void InRepaint(ChiselEditorHandles handles, Action draw)
        {
            TestSceneView.Paint(() =>
            {
                if (Event.current.type != EventType.Repaint)
                    return;
                handles.Start(null, SceneView.currentDrawingSceneView);
                var matrix = Handles.matrix;
                var color  = Handles.color;
                Handles.matrix = kMatrix;
                Handles.color  = kColor;
                try
                {
                    draw();
                }
                finally
                {
                    Handles.matrix = matrix;
                    Handles.color  = color;
                    handles.End();
                }
            });
        }

        static void AssertSame(LineVertex[] expected, LineVertex[] actual, string what)
        {
            Assert.That(actual.Length, Is.EqualTo(expected.Length), $"{what}: corners");
            for (int i = 0; i < expected.Length; i++)
            {
                var message = $"{what}: corner {i}";
                Assert.That(Vector3.Distance(actual[i].position, expected[i].position), Is.LessThan(1e-5f), message + " position");
                Assert.That(Vector3.Distance(actual[i].other,    expected[i].other),    Is.LessThan(1e-5f), message + " other end");
                Assert.That(actual[i].color,  Is.EqualTo(expected[i].color),  message + " color");
                Assert.That(actual[i].side.x, Is.EqualTo(expected[i].side.x), message + " thickness");
                Assert.That(actual[i].side.y, Is.EqualTo(expected[i].side.y), message + " dash size");
                Assert.That(actual[i].side.z, Is.EqualTo(expected[i].side.z).Within(1e-4f), message + " dash offset");
                Assert.That(actual[i].side.w, Is.EqualTo(expected[i].side.w), message);
            }
        }

        [Test]
        public void ACachedOutline_DrawsTheLinesDrawnOneByOne([ValueSource(nameof(Generators))] string generator)
        {
            var definition = kGenerators[generator]();
            var handles    = new ChiselEditorHandles();
            (LineVertex[] zTest, LineVertex[] noZTest) oneByOne = default, recorded = default, cached = default;
            InRepaint(handles, () =>
            {
                oneByOne = Drawn(() => definition.DrawOutline(handles));
                recorded = Drawn(() => handles.DrawGeneratorOutline(definition));
                cached   = Drawn(() => handles.DrawGeneratorOutline(definition));
            });

            Assert.That(oneByOne.zTest, Is.Not.Empty, "drawn");
            AssertSame(oneByOne.zTest,   recorded.zTest,   "recorded, with depth test");
            AssertSame(oneByOne.noZTest, recorded.noZTest, "recorded, without depth test");
            AssertSame(oneByOne.zTest,   cached.zTest,     "cached, with depth test");
            AssertSame(oneByOne.noZTest, cached.noZTest,   "cached, without depth test");
        }

        // Edited, a generator draws its outline as cached lines, which aren't drawn again while nothing changes; the box's
        // outline is not lines alone
        [Test]
        public void AnEditedGenerator_CachesItsOutline([ValueSource(nameof(Generators))] string generator)
        {
            var definition = kGenerators[generator]();
            var handles    = new ChiselEditorHandles();
            int afterFirst = 0, afterSecond = 0;
            InRepaint(handles, () =>
            {
                Drawn(() => definition.OnEdit(handles));
                afterFirst = handles.cacheMisses;
                Drawn(() => definition.OnEdit(handles));
                afterSecond = handles.cacheMisses;
            });

            if (generator == "Box")
            {
                Assert.That(handles.CachedLineOutlines(definition), Is.Zero, "cached as lines");
                return;
            }
            Assert.That(handles.CachedLineOutlines(definition), Is.EqualTo(1), "cached as lines");
            Assert.That(afterFirst, Is.EqualTo(1), "drawn to be cached");
            Assert.That(afterSecond, Is.EqualTo(afterFirst), "drawn again while nothing changed");
        }

        [Test]
        public void ACachedOutline_IsOnlyDrawnAgainWhenItsSettingsOrColorChange()
        {
            var definition = New<ChiselTorusDefinition>();
            var handles    = new ChiselEditorHandles();
            var drawn      = 0;
            Action<IChiselHandleRenderer, ChiselTorusDefinition> draw = (renderer, torus) => { drawn++; torus.DrawOutline(renderer); };
            var counts = new List<int>();
            InRepaint(handles, () =>
            {
                for (int i = 0; i < 3; i++)
                    Drawn(() => handles.DrawCachedOutline(definition, draw));
                counts.Add(drawn);

                // on an event that draws no lines, nothing is drawn
                var repaint = Event.current;
                Event.current = new Event { type = EventType.MouseMove };
                try { handles.DrawCachedOutline(definition, draw); }
                finally { Event.current = repaint; }
                counts.Add(drawn);

                definition.settings.tubeHeight *= 0.5f;
                Drawn(() => handles.DrawCachedOutline(definition, draw));
                Drawn(() => handles.DrawCachedOutline(definition, draw));
                counts.Add(drawn);

                Handles.color = Color.red;
                Drawn(() => handles.DrawCachedOutline(definition, draw));
                Drawn(() => handles.DrawCachedOutline(definition, draw));
                counts.Add(drawn);

                // another outline of the same generator is cached apart from it
                Drawn(() => handles.DrawGeneratorOutline(definition));
                Drawn(() => handles.DrawCachedOutline(definition, draw));
                counts.Add(drawn);
            });
            Assert.That(counts, Is.EqualTo(new[] { 1, 1, 2, 3, 3 }));
        }
    }
}
