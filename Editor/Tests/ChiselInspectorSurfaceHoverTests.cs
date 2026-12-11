using Chisel.Components;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The names in an inspector's list of surfaces highlight their surface in the scene while the mouse is over them
    [TestFixture]
    public sealed class ChiselInspectorSurfaceHoverTests
    {
        static readonly Rect kFirstRow  = new(100, 100, 200, 18);
        static readonly Rect kSecondRow = new(100, 120, 200, 18);

        GameObject gameObject;
        GeneratorSurface first, second;

        [SetUp]
        public void SetUp()
        {
            ChiselInspectorSurfaceHover.PointerLeft();
            ChiselInspectorSurfaceHover.Reset();
            gameObject = new GameObject("Box");
            var box = gameObject.AddComponent<ChiselBoxComponent>();
            first  = new GeneratorSurface(box, 0);
            second = new GeneratorSurface(box, 1);
            Draw();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselInspectorSurfaceHover.PointerLeft();
            ChiselInspectorSurfaceHover.Reset();
            Object.DestroyImmediate(gameObject);
        }

        void Draw()
        {
            ChiselInspectorSurfaceHover.RowDrawn(first,  kFirstRow);
            ChiselInspectorSurfaceHover.RowDrawn(second, kSecondRow);
        }

        // the window is repainted when asked for
        void MoveTo(Vector2 position)
        {
            if (ChiselInspectorSurfaceHover.PointerMoved(position))
                Draw();
        }

        static void AssertHighlighted(params GeneratorSurface[] surfaces) =>
            Assert.That(ChiselOutlineRenderer.HighlightedSurfaces, Is.EquivalentTo(surfaces));

        [Test]
        public void TheSurfaceOfTheNameUnderTheMouse_IsHighlighted()
        {
            MoveTo(kFirstRow.center);
            AssertHighlighted(first);
            MoveTo(kSecondRow.center);
            AssertHighlighted(second);
            MoveTo(new Vector2(kFirstRow.center.x, 500));
            AssertHighlighted();
        }

        [Test]
        public void TheMouseGoneFromTheWindow_NothingIsHighlighted()
        {
            MoveTo(kFirstRow.center);
            ChiselInspectorSurfaceHover.PointerLeft();
            AssertHighlighted();
            // drawn again where the mouse was
            Draw();
            AssertHighlighted();
        }

        // Scrolled, the names move under the mouse
        [Test]
        public void TheNamesDrawnElsewhere_HighlightsTheOneNowUnderTheMouse()
        {
            MoveTo(kFirstRow.center);
            ChiselInspectorSurfaceHover.RowDrawn(first,  new Rect(100, 80, 200, 18));
            ChiselInspectorSurfaceHover.RowDrawn(second, kFirstRow);
            AssertHighlighted(second);
        }

        // Collapsed, the component's inspector isn't drawn any more: what was drawn there before isn't there
        [Test]
        public void ANameNotDrawnAnyMore_IsNotHighlighted()
        {
            Assert.That(ChiselInspectorSurfaceHover.PointerMoved(kFirstRow.center), Is.True, "it may be there: the window is drawn again");
            AssertHighlighted();
            Assert.That(ChiselInspectorSurfaceHover.PointerMoved(kFirstRow.center), Is.False, "it wasn't");
        }

        // No window is drawn again for a mouse moving over the same name, or over none
        [Test]
        public void OnlyReachingAnotherName_DrawsTheWindowAgain()
        {
            MoveTo(kFirstRow.center);
            Assert.That(ChiselInspectorSurfaceHover.PointerMoved(kFirstRow.center + Vector2.right * 10), Is.False);
            Assert.That(ChiselInspectorSurfaceHover.PointerMoved(new Vector2(0, 500)), Is.False);
            Assert.That(ChiselInspectorSurfaceHover.PointerMoved(new Vector2(0, 510)), Is.False);
        }

        // What the Surface Browser highlights isn't its to clear
        [Test]
        public void TheMouseOverNoName_LeavesAnotherWindowsHighlight()
        {
            try
            {
                ChiselOutlineRenderer.HighlightSurfaces(new[] { second });
                MoveTo(new Vector2(0, 500));
                ChiselInspectorSurfaceHover.PointerLeft();
                AssertHighlighted(second);
            }
            finally { ChiselOutlineRenderer.HighlightSurfaces(null); }
        }
    }
}
