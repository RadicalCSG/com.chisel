using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A 2D shape's outlines put together in groups, as Chisel's composites put brushes together: a group starts out empty,
    // and what its outlines make is applied as one
    [TestFixture]
    public class ChiselShapeGroupsTests
    {
        static CurveControlPoint2D[] Square(float x, float half)
        {
            return new[] { new CurveControlPoint2D(x - half, -half), new CurveControlPoint2D(x + half, -half), new CurveControlPoint2D(x + half, half), new CurveControlPoint2D(x - half, half) };
        }

        static ShapeGroup Group(int firstOutline, int outlineCount, ShapeOperation operation = ShapeOperation.Additive, int parent = -1)
        {
            return new ShapeGroup { parent = parent, firstOutline = firstOutline, outlineCount = outlineCount, operation = operation };
        }

        // a big square, with a group cut out of it: a square with a hole, so the hole is left filled
        static Curve2D Framed()
        {
            var shape = new Curve2D(Square(0, 5)).WithOutline(Square(0, 3), ShapeOperation.Additive).WithOutline(Square(0, 1), ShapeOperation.Subtractive);
            shape.groups = new[] { Group(1, 2, ShapeOperation.Subtractive) };
            // a copy gives the group an id, as a shape's groups have
            return new Curve2D(shape);
        }

        static double Area(Curve2D shape)
        {
            using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
            if (!blob.Value.ConvexPartition(4, out var vertices, out var ends, Allocator.Temp))
                return 0;
            var area = 0.0;
            for (int p = 0, start = 0; p < ends.Length; start = ends[p], p++)
            {
                for (int v = start; v < ends[p]; v++)
                {
                    double2 a = vertices[v].position, b = vertices[v + 1 == ends[p] ? start : v + 1].position;
                    area += (a.x * b.y - b.x * a.y) * 0.5;
                }
            }
            vertices.Dispose();
            ends.Dispose();
            return area;
        }

        static ShapeGroup[] WithoutIDs(ShapeGroup[] groups)
        {
            var copies = (ShapeGroup[])groups.Clone();
            for (int g = 0; g < copies.Length; g++)
                copies[g].id = 0;
            return copies;
        }

        static List<ShapeInstruction> Program(Curve2D shape)
        {
            var program = new List<ShapeInstruction>();
            shape.GetProgram(program);
            return program;
        }

        static string Steps(List<ShapeInstruction> program)
        {
            var steps = new List<string>();
            foreach (var instruction in program)
            {
                var operation = instruction.operation.ToString()[0];
                steps.Add(instruction.step == ShapeStep.Outline ? $"{instruction.outline}{operation}" : instruction.step == ShapeStep.Begin ? $"({operation}" : ")");
            }
            return string.Join(" ", steps);
        }

        [Test]
        public void AGroupCutOut_CutsOutWhatItsOutlinesMake()
        {
            var shape = Framed();

            Assert.That(Area(shape), Is.EqualTo(100 - (36 - 4)).Within(1e-5));
            Assert.That(shape.IsFilledAt(new Vector2(0.5f, 0.2f)), Is.True,  "in the hole of what is cut out");
            Assert.That(shape.IsFilledAt(new Vector2(2, 0.2f)),    Is.False, "cut out");
            Assert.That(shape.IsFilledAt(new Vector2(4, 0.2f)),    Is.True,  "beside what is cut out");
        }

        [Test]
        public void AnIntersectingOutline_KeepsOnlyWhatItGoesRound()
        {
            var shape = new Curve2D(Square(0, 2)).WithOutline(Square(2, 2), ShapeOperation.Intersecting);

            Assert.That(Area(shape), Is.EqualTo(8).Within(1e-5));
            Assert.That(shape.IsFilledAt(new Vector2(1, 0.2f)),  Is.True);
            Assert.That(shape.IsFilledAt(new Vector2(-1, 0.2f)), Is.False);
        }

        [Test]
        public void TheProgram_HasTheGroupsInOrder_AroundTheirOutlines()
        {
            var shape = new Curve2D(Square(0, 9)).WithOutline(Square(0, 1), ShapeOperation.Additive).WithOutline(Square(0, 2), ShapeOperation.Subtractive)
                                                 .WithOutline(Square(0, 3), ShapeOperation.Intersecting);
            shape.groups = new[] { Group(1, 2, ShapeOperation.Subtractive), Group(2, 1, ShapeOperation.Intersecting, parent: 0), Group(3, 0), Group(4, 0) };

            Assert.That(Steps(Program(shape)), Is.EqualTo("0A (S 1A (I 2S ) ) (A ) 3I (A )"));
        }

        [Test]
        public void AnEmptyGroup_InAnother_IsInItAtItsEnd()
        {
            var shape = new Curve2D(Square(0, 9)).WithOutline(Square(0, 1), ShapeOperation.Additive);
            shape.groups = new[] { Group(0, 1, ShapeOperation.Subtractive), Group(1, 0, ShapeOperation.Intersecting, parent: 0) };

            Assert.That(Steps(Program(shape)), Is.EqualTo("(S 0A (I ) ) 1A"));
        }

        [Test]
        public void GroupsThatArentAsTheyShouldBe_AreLeftOut_TheirGroupsInTheirParent()
        {
            var groups = new[]
            {
                Group(0, 3),
                Group(1, 5, parent: 0),              // past the end of its parent
                Group(1, 1, parent: 1),              // in the one left out
                Group(2, 1, parent: 0),
                Group(2, 1, parent: 0),              // where the one before it is
                Group(-1, 1)
            };

            var valid = ShapeProgram.Valid(groups, 4);

            Assert.That(valid, Is.EqualTo(new[] { Group(0, 3), Group(1, 1, parent: 0), Group(2, 1, parent: 0) }));
            Assert.That(ShapeProgram.Valid(valid, 4), Is.SameAs(valid), "valid groups are kept as they are");
        }

        [Test]
        public void Validate_LeavesOutGroupsThatArentAsTheyShouldBe()
        {
            var shape = Framed();
            shape.groups = new[] { shape.groups[0], Group(2, 9) };

            shape.Validate();

            Assert.That(WithoutIDs(shape.groups), Is.EqualTo(new[] { Group(1, 2, ShapeOperation.Subtractive) }));
        }

        [Test]
        public void AnOpenShape_HasNoGroups()
        {
            var shape = Framed();
            shape.closed = false;

            Assert.That(shape.ValidGroups, Is.Empty);
            Assert.That(Steps(Program(shape)), Is.EqualTo("0A 1A 2S"));
        }

        [Test]
        public void TheGroups_ArePartOfItsHash_AndOfACopy()
        {
            var shape = Framed();
            var other = Framed();
            other.groups[0].operation = ShapeOperation.Intersecting;
            Hash128 hash = default, otherHash = default;
            shape.AppendTo(ref hash);
            other.AppendTo(ref otherHash);

            Assert.That(hash, Is.Not.EqualTo(otherHash));
            Assert.That(new Curve2D(shape).groups, Is.EqualTo(shape.groups), "with their ids");
            Assert.That(new Curve2D(shape).groups, Is.Not.SameAs(shape.groups), "a copy has its own");
        }

        [Test]
        public void AnOutlineTakenOut_IsTakenOutOfItsGroup()
        {
            Assert.That(WithoutIDs(Framed().WithoutOutline(1).groups), Is.EqualTo(new[] { Group(1, 1, ShapeOperation.Subtractive) }));
            Assert.That(WithoutIDs(Framed().WithoutOutline(0).groups), Is.EqualTo(new[] { Group(0, 2, ShapeOperation.Subtractive) }), "the ones after it move up");
            Assert.That(WithoutIDs(Framed().WithoutOutline(1).WithoutOutline(1).groups), Is.EqualTo(new[] { Group(1, 0, ShapeOperation.Subtractive) }), "an empty group stays");
        }

        [Test]
        public void AnOutlineSplit_HasBothHalvesInItsGroup()
        {
            var split = Framed().WithOutlineSplit(4, 6);

            Assert.That(split.OutlineCount, Is.EqualTo(4));
            Assert.That(WithoutIDs(split.groups), Is.EqualTo(new[] { Group(1, 3, ShapeOperation.Subtractive) }));
            Assert.That(Area(split), Is.EqualTo(Area(Framed())).Within(1e-5));
        }

        [Test]
        public void SymmetryApplied_PutsTheMirrorImagesInTheOutlinesGroup()
        {
            var shape = new Curve2D(Square(0, 9)).WithOutline(Square(3, 1), ShapeOperation.Additive, ShapeSymmetry.Horizontal)
                                                 .WithOutline(Square(3, 0.5f), ShapeOperation.Additive);
            shape.groups = new[] { Group(1, 1, ShapeOperation.Subtractive), Group(2, 1, ShapeOperation.Subtractive) };
            var before = Area(shape);

            var applied = shape.WithSymmetryApplied(new[] { 1 });

            Assert.That(WithoutIDs(applied.groups), Is.EqualTo(new[] { Group(1, 2, ShapeOperation.Subtractive), Group(3, 1, ShapeOperation.Subtractive) }));
            Assert.That(Area(applied), Is.EqualTo(before).Within(1e-5));
        }

        [Test]
        public void WithOutlinesInOrder_TakesTheGroupsAsTheyAreThen()
        {
            var shape  = Framed();
            var groups = new[] { Group(0, 2, ShapeOperation.Subtractive) };

            var moved = shape.WithOutlinesInOrder(new[] { 1, 2, 0 }, groups);

            Assert.That(WithoutIDs(moved.groups), Is.EqualTo(groups));
            Assert.That(moved.groups, Is.Not.SameAs(groups));
            Assert.That(shape.WithOutlinesInOrder(new[] { 0, 1, 2 }, groups), Is.Not.SameAs(shape), "other groups are a change");
            Assert.That(shape.WithOutlinesInOrder(new[] { 0, 1, 2 }, Framed().groups), Is.SameAs(shape));
            Assert.Throws<System.ArgumentException>(() => shape.WithOutlinesInOrder(new[] { 0, 1, 2 }, new[] { Group(1, 5) }));
        }

        static ShapeHierarchy.Node Outline(ShapeHierarchy hierarchy, Curve2D shape, int outline) => hierarchy.Find(ShapeHierarchy.IDOf(shape, outline));

        [Test]
        public void AHierarchy_IsTheShapesOutlinesInTheirGroups()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);

            Assert.That(hierarchy.Root.children.ConvertAll(node => node.IsGroup ? "group" : $"outline {node.outline}"), Is.EqualTo(new[] { "outline 0", "group" }));
            Assert.That(hierarchy.Root.children[1].children.ConvertAll(node => node.outline), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(hierarchy.Find(ShapeHierarchy.IDOf(shape.groups[0])), Is.SameAs(hierarchy.Root.children[1]));
            Assert.That(hierarchy.ApplyTo(shape), Is.SameAs(shape), "unchanged");
        }

        [Test]
        public void AnOutlineMovedIntoAGroup_IsAppliedInIt()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);
            var group     = hierarchy.Root.children[1];

            Assert.That(hierarchy.Move(new[] { Outline(hierarchy, shape, 0) }, group, 2), Is.True);
            var moved = hierarchy.ApplyTo(shape);

            Assert.That(Steps(Program(moved)), Is.EqualTo("(S 0A 1S 2A )"));
            Assert.That(moved.controlPoints[8].id, Is.EqualTo(shape.controlPoints[0].id), "its points went with it");
            Assert.That(moved.groups[0].id, Is.EqualTo(shape.groups[0].id), "the group is the same one");
        }

        [Test]
        public void MovedAfterItself_ANodeGoesAfterTheOneAfterIt()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);

            Assert.That(hierarchy.Move(new[] { Outline(hierarchy, shape, 0) }, null, 2), Is.True);

            Assert.That(Steps(Program(hierarchy.ApplyTo(shape))), Is.EqualTo("(S 0A 1S ) 2A"));
        }

        [Test]
        public void AGroup_CantBeMovedIntoItself()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);
            var group     = hierarchy.Root.children[1];

            Assert.That(hierarchy.Move(new[] { group }, group, 0), Is.False);
            Assert.That(hierarchy.Move(new[] { group }, group.children[0], 0), Is.False, "nor into an outline");
            Assert.That(hierarchy.ApplyTo(shape), Is.SameAs(shape));
        }

        [Test]
        public void Grouped_NodesGoInANewGroupWhereTheFirstIs()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);

            var group   = hierarchy.Group(new[] { Outline(hierarchy, shape, 2), Outline(hierarchy, shape, 0) }, ShapeOperation.Intersecting);
            var grouped = hierarchy.ApplyTo(shape);

            Assert.That(group.children.ConvertAll(node => node.outline), Is.EqualTo(new[] { 0, 2 }), "in the order they were");
            Assert.That(Steps(Program(grouped)), Is.EqualTo("(I 0A 1S ) (S 2A )"));
            Assert.That(grouped.groups[0].id, Is.GreaterThan(0), "given an id");
            Assert.That(grouped.groups[0].id, Is.Not.EqualTo(grouped.groups[1].id));
        }

        [Test]
        public void NoGroups_AreAllValid_AsTheyAre()
        {
            var none = new ShapeGroup[0];
            Assert.That(ShapeProgram.Valid(none, 3), Is.SameAs(none));
            Assert.That(ShapeProgram.Valid(null, 3), Is.Empty);
        }

        [Test]
        public void Ungrouped_WhatIsInAGroupIsWhereItWas()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);

            hierarchy.Ungroup(hierarchy.Root.children[1]);

            Assert.That(Steps(Program(hierarchy.ApplyTo(shape))), Is.EqualTo("0A 1A 2S"));
        }

        static int[] FirstPointIDs(Curve2D shape)
        {
            var ids = new int[shape.OutlineCount];
            for (int o = 0; o < ids.Length; o++)
                ids[o] = shape.controlPoints[shape.OutlineStart(o)].id;
            return ids;
        }

        [Test]
        public void Ungrouped_BeforeAnOutline_WhatWasInItStaysBeforeIt()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);
            var before    = FirstPointIDs(shape);
            Assert.That(hierarchy.Move(new[] { Outline(hierarchy, shape, 0) }, null, 2), Is.True);

            hierarchy.Ungroup(hierarchy.Root.children[0]);

            Assert.That(FirstPointIDs(hierarchy.ApplyTo(shape)), Is.EqualTo(new[] { before[1], before[2], before[0] }));
        }

        [Test]
        public void AnOutlineRemoved_BeforeOthers_LeavesThemInTheirOrder()
        {
            var shape     = new Curve2D(Square(0, 5)).WithOutline(Square(0, 3), ShapeOperation.Subtractive).WithOutline(Square(0, 1), ShapeOperation.Additive);
            var hierarchy = ShapeHierarchy.Of(shape);
            var before    = FirstPointIDs(shape);

            hierarchy.Remove(new[] { Outline(hierarchy, shape, 1) });
            var removed = hierarchy.ApplyTo(shape);

            Assert.That(FirstPointIDs(removed), Is.EqualTo(new[] { before[0], before[2] }));
            Assert.That(removed.controlPoints.Length, Is.EqualTo(8));
            Assert.That(removed.GetOperation(1), Is.EqualTo(ShapeOperation.Additive), "it kept what it does");
        }

        [Test]
        public void AGroupRemoved_TakesItsOutlinesOut()
        {
            var shape     = Framed();
            var hierarchy = ShapeHierarchy.Of(shape);

            hierarchy.Remove(new[] { hierarchy.Root.children[1] });
            var removed = hierarchy.ApplyTo(shape);

            Assert.That(removed.OutlineCount, Is.EqualTo(1));
            Assert.That(removed.groups, Is.Empty);
            hierarchy.Remove(new[] { hierarchy.Root.children[0] });
            Assert.That(hierarchy.ApplyTo(shape), Is.Null, "a shape has an outline");
        }

        [Test]
        public void TheLibrarysOutlines_GoRoundCounterClockwise_InsideASquareOfTwo([ValueSource(nameof(LibraryNames))] string name)
        {
            var points = System.Array.Find(ShapeLibrary.Entries, entry => entry.name == name).Points();
            var area   = 0.0;
            for (int p = 0; p < points.Length; p++)
            {
                Vector2 a = points[p].position, b = points[(p + 1) % points.Length].position;
                area += a.x * b.y - b.x * a.y;
                Assert.That(Mathf.Abs(a.x) <= 1 + 1e-6f && Mathf.Abs(a.y) <= 1 + 1e-6f, Is.True, $"{a}");
            }
            Assert.That(points.Length, Is.GreaterThanOrEqualTo(3));
            Assert.That(area, Is.GreaterThan(0));
            Assert.That(Area(new Curve2D(points)), Is.GreaterThan(0.5), "fills");
        }

        static IEnumerable<string> LibraryNames() => System.Array.ConvertAll(ShapeLibrary.Entries, entry => entry.name);

        [Test]
        public void AnOutlineFromTheLibrary_IsPutInTheMiddle_AThirdOfTheShapesSize()
        {
            var shape  = new Curve2D(Square(0, 3));
            var circle = shape.WithOutlineInTheMiddle(ShapeLibrary.Circle());

            Assert.That(circle.OutlineCount, Is.EqualTo(2));
            Assert.That(circle.controlPoints[4].position, Is.EqualTo(new Vector2(-1, -1)));
            Assert.That(circle.controlPoints[4].radius, Is.EqualTo(1));
            Assert.That(circle.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive), "a hole where the shape is filled");
        }

        [Test]
        public void WhatAnOutlineStartsOutDoing_GoesByTheGroups()
        {
            var inTheHole = Square(0, 0.5f);

            Assert.That(Framed().OperationFor(inTheHole), Is.EqualTo(ShapeOperation.Subtractive), "the hole left in what is cut out is filled");
        }
    }
}
