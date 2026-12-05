using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Drawing a box in the create tool, its base then its height: Shift squares the base, then makes the height the
    // base's longest side; Shift and Control place the last box again, or give the box its height; a click always finishes
    // it. A height set by the base goes the way the last box went.
    public sealed class ChiselBoxDrawingTests
    {
        //        phase                         shift  control -> square  longest  last height  place last
        [TestCase(BoxDrawingPhase.BeforeDrawing, true,  false,    false,  false,   false,       false)]
        [TestCase(BoxDrawingPhase.BeforeDrawing, true,  true,     false,  false,   false,       true)]
        [TestCase(BoxDrawingPhase.Base,          false, false,    false,  false,   false,       false)]
        [TestCase(BoxDrawingPhase.Base,          true,  false,    true,   false,   false,       false)]
        [TestCase(BoxDrawingPhase.Base,          true,  true,     true,   false,   false,       false)]
        [TestCase(BoxDrawingPhase.Height,        false, true,     false,  false,   false,       false)]
        [TestCase(BoxDrawingPhase.Height,        true,  false,    false,  true,    false,       false)]
        [TestCase(BoxDrawingPhase.Height,        true,  true,     false,  false,   true,        false)]
        public void TheKeys_DoWhatTheirPhaseSays(BoxDrawingPhase phase, bool shift, bool control,
                                                 bool square, bool longestSide, bool lastHeight, bool placeLast)
        {
            var keys = RectangleExtrusionHandle.KeysFor(phase, shift, control);

            Assert.That(keys.squareBase,          Is.EqualTo(square),      "a square base");
            Assert.That(keys.heightIsLongestSide, Is.EqualTo(longestSide), "the height the base's longest side");
            Assert.That(keys.lastHeight,          Is.EqualTo(lastHeight),  "the last box's height");
            Assert.That(keys.placeLast,           Is.EqualTo(placeLast),   "the last box placed again");
        }

        // start, the base's other corner, the height dragged to
        static List<Vector3> Points(Vector3 corner, float? dragged = null)
        {
            var points = new List<Vector3> { Vector3.zero, corner };
            if (dragged.HasValue)
                points.Add(corner + Vector3.up * dragged.Value);
            return points;
        }

        [Test]
        public void AsDragged_TheHeightIsWhereItIsDraggedTo()
        {
            Assert.AreEqual(1.5f, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3), 1.5f), PlacementFlags.None, Axis.Y, false, 1), 1e-5f);
            Assert.AreEqual(0, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3)), PlacementFlags.None, Axis.Y, false, 1), "while the base is drawn");
        }

        // Shift held while the height is drawn: the base's longest side, out of or into the surface as it is dragged
        [TestCase( 0.3f,  3)]
        [TestCase(-0.3f, -3)]
        public void ShiftHeld_TheHeightIsTheBasesLongestSide(float dragged, float expected)
        {
            Assert.AreEqual(expected, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3), dragged), PlacementFlags.None, Axis.Y, true, 1), 1e-5f);
        }

        // not dragged yet, it goes the way the last box went
        [TestCase( 1,  3)]
        [TestCase(-1, -3)]
        public void ShiftHeld_NotDraggedYet_TheHeightGoesTheWayTheLastBoxWent(float lastSign, float expected)
        {
            Assert.AreEqual(expected, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3), 0), PlacementFlags.None, Axis.Y, true, lastSign), 1e-5f);
        }

        // a base drawn from its middle: the points give half its sides
        [Test]
        public void ShiftHeld_ABaseDrawnFromItsMiddle_IsAsHighAsItsLongestSide()
        {
            Assert.AreEqual(4, RectangleExtrusionHandle.HeightOf(Points(new Vector3(1, 0, 2), 0.5f), PlacementFlags.GenerateFromCenterXZ, Axis.Y, true, 1), 1e-5f);
        }

        // a generator that is round with a height of part of its base's longest side (a hemisphere: half) gets that part
        [Test]
        public void ShiftHeld_AGeneratorRoundAtPartOfItsLongestSide_IsThatHigh()
        {
            Assert.AreEqual(2, RectangleExtrusionHandle.HeightOf(Points(new Vector3(1, 0, 2), 0.5f), PlacementFlags.GenerateFromCenterXZ, Axis.Y, true, 1, null, 0.5f), 1e-5f);
        }

        // a sphere's height is set by its base: into the surface when the last box went into it
        [TestCase( 1,  2)]
        [TestCase(-1, -2)]
        public void AHeightSetByTheBase_GoesTheWayTheLastBoxWent(float lastSign, float expected)
        {
            Assert.AreEqual(expected, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3)), PlacementFlags.HeightEqualsXZ, Axis.Y, false, lastSign), 1e-5f);
        }

        // Shift and Control held while the height is drawn: the last box's height, out of or into the surface as it went,
        // whatever is dragged
        [TestCase( 1.5f)]
        [TestCase(-1.5f)]
        public void WithTheLastHeight_TheHeightIsTheLastBoxs(float lastHeight)
        {
            Assert.AreEqual(lastHeight, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3), 0.4f), PlacementFlags.None, Axis.Y, false, 1, lastHeight), 1e-5f);
        }

        // a height set by the base stays set by the base
        [Test]
        public void WithTheLastHeight_AHeightSetByTheBase_StaysSetByTheBase()
        {
            Assert.AreEqual(2, RectangleExtrusionHandle.HeightOf(Points(new Vector3(2, 0, 3)), PlacementFlags.HeightEqualsXZ, Axis.Y, false, 1, 5), 1e-5f);
        }

        // Shift let go of while the base is drawn: the base is as drawn again, without the mouse moving
        [Test]
        public void ASquaredBase_LetGoOf_IsAsDrawnAgain()
        {
            var points = Points(new Vector3(2, 0, 3));

            var squared = RectangleExtrusionHandle.GetBounds(points, PlacementFlags.SameLengthXZ, Axis.Y, false, 1);
            var drawn   = RectangleExtrusionHandle.GetBounds(points, PlacementFlags.None, Axis.Y, false, 1);

            Assert.That(Vector3.Distance(squared.size, new Vector3(3, 0, 3)), Is.LessThan(1e-5f), "squared");
            Assert.That(Vector3.Distance(drawn.size,   new Vector3(2, 0, 3)), Is.LessThan(1e-5f), "as drawn");
        }

        [Test]
        public void ASquaredCorner_IsAsFarAlongBothSidesAsTheLongest()
        {
            Assert.That(RectangleExtrusionHandle.SquaredCorner(Vector3.zero, new Vector3(2, 0, -3)), Is.EqualTo(new Vector3(3, 0, -3)));
            Assert.That(RectangleExtrusionHandle.SquaredCorner(Vector3.zero, new Vector3(-4, 0, 1)), Is.EqualTo(new Vector3(-4, 0, 4)));
        }

        // a base with no area, or thinner than the generator can be, stops the box: it has no height to be drawn
        //        corner x  corner z  flags                              flat
        [TestCase(4f,       0f,       PlacementFlags.None,                 true)]
        [TestCase(0f,       3f,       PlacementFlags.None,                 true)]
        [TestCase(0f,       0f,       PlacementFlags.None,                 true)]
        [TestCase(4f,       0.005f,   PlacementFlags.None,                 true)]
        [TestCase(4f,       0f,       PlacementFlags.GenerateFromCenterXZ, true)]
        [TestCase(2f,       3f,       PlacementFlags.None,                 false)]
        [TestCase(-2f,      -3f,      PlacementFlags.GenerateFromCenterXZ, false)]
        // squared, a line is a square
        [TestCase(4f,       0f,       PlacementFlags.SameLengthXZ,         false)]
        public void ABaseWithoutArea_IsFlat(float x, float z, PlacementFlags flags, bool flat)
        {
            var points = Points(new Vector3(x, 0, z), 0);

            Assert.That(RectangleExtrusionHandle.BaseIsFlat(points, flags, Axis.Y, ChiselGeneratorLimits.kMinSize), Is.EqualTo(flat));
        }

        // the base's other corner placed where the mouse is: the base is finished there and then, not when the mouse
        // next moves
        [Test]
        public void ACornerPlacedUnderTheMouse_IsFollowedByThePointFollowingTheMouse()
        {
            var corner = new Vector3(4, 0, 0);
            var points = new List<Vector3> { Vector3.zero, corner };

            PointDrawing.FollowMouse(points, 2, corner);

            Assert.That(points, Is.EqualTo(new[] { Vector3.zero, corner, corner }));
        }

        [Test]
        public void TheLastBox_PlacedElsewhere_IsTheSameBoxThere()
        {
            var start  = new Vector3(1, 0, 2);
            var corner = new Vector3(3, 0, -2);
            var drawn  = new List<Vector3> { start, start + corner, start + corner + Vector3.up * 1.5f };
            var at     = new Vector3(-4, 0, 7);
            var again  = new List<Vector3>();

            RectangleExtrusionHandle.Repeat(at, corner, 1.5f, Axis.Y, again);

            var before = RectangleExtrusionHandle.GetBounds(drawn, PlacementFlags.None, Axis.Y, false, 1);
            var after  = RectangleExtrusionHandle.GetBounds(again, PlacementFlags.None, Axis.Y, false, 1);
            Assert.That(Vector3.Distance(after.center, before.center + (at - start)), Is.LessThan(1e-5f), "where");
            Assert.That(Vector3.Distance(after.size, before.size), Is.LessThan(1e-5f), "its size");
        }
    }
}
