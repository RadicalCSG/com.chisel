using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Some of a tree's decals replaced (ChiselDecalStore.UpdateDecals) leave it with what giving all of them again does
    [TestFixture]
    public class ChiselDecalStoreUpdateTests
    {
        static readonly float2[] kSquare = { new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f) };
        // concave: more than one convex part
        static readonly float2[] kArrow  = { new(-0.5f, -0.5f), new(0, 0), new(0.5f, -0.5f), new(0, 0.5f) };

        sealed class Given
        {
            public ChiselDecalInstance[] decals;
            public ChiselDecalTarget[]   targets;
            public float2[]              outlines;

            public Given Copy() => new()
            {
                decals   = (ChiselDecalInstance[])decals.Clone(),
                targets  = (ChiselDecalTarget[])targets.Clone(),
                outlines = (float2[])outlines.Clone()
            };
        }

        const int kPlain = 0, kTargeted = 1, kSquareDecal = 2, kArrowDecal = 3, kFlat = 4, kKeepsCut = 5;

        // The ids neither rise nor fall along the list: the store keeps the decals both by id and as they stack
        static Given Scene()
        {
            var ids      = new ulong[] { 50, 10, 40, 20, 60, 30 };
            var decals   = new ChiselDecalInstance[ids.Length];
            var settings = ChiselDecalSettings.Default;
            for (int i = 0; i < decals.Length; i++)
                decals[i] = new ChiselDecalInstance { entityID = ids[i], settings = settings, renderMaterial = 900 + ids[i],
                                                      decalToTree = float4x4.Translate(new float3(i * 3, 0, 0)), destinationFlags = SurfaceDestinationFlags.Default };
            decals[kTargeted].targetStart = 0;
            decals[kTargeted].targetCount = 2;
            decals[kKeepsCut].targetStart = 2;
            decals[kKeepsCut].targetCount = 1;
            decals[kSquareDecal].settings.projection = ChiselDecalProjection.Polygon;
            decals[kSquareDecal].outlineCount        = kSquare.Length;
            decals[kArrowDecal].settings.projection  = ChiselDecalProjection.Polygon;
            decals[kArrowDecal].outlineStart         = kSquare.Length;
            decals[kArrowDecal].outlineCount         = kArrow.Length;
            decals[kFlat].settings.size              = float3.zero;
            decals[kKeepsCut].settings.transparent   = true;
            decals[kKeepsCut].settings.cutsSurface   = true;
            var outlines = new List<float2>(kSquare);
            outlines.AddRange(kArrow);
            return new Given
            {
                decals   = decals,
                targets  = new[] { new ChiselDecalTarget { brushEntityID = 7, surfaceIndex = 1 }, new ChiselDecalTarget { brushEntityID = 8, surfaceIndex = 2 },
                                   new ChiselDecalTarget { brushEntityID = 9, surfaceIndex = 3 } },
                outlines = outlines.ToArray()
            };
        }

        static void SetAll(CSGTree tree, Given given)
        {
            using var decals   = new NativeArray<ChiselDecalInstance>(given.decals, Allocator.Temp);
            using var targets  = new NativeArray<ChiselDecalTarget>(given.targets, Allocator.Temp);
            using var outlines = new NativeArray<float2>(given.outlines, Allocator.Temp);
            tree.SetDecals(decals, targets, outlines);
        }

        static bool UpdateSome(CSGTree tree, Given given, params int[] changed)
        {
            using var decals    = new NativeArray<ChiselDecalInstance>(Array.ConvertAll(changed, index => given.decals[index]), Allocator.Temp);
            using var sequences = new NativeArray<int>(changed, Allocator.Temp);
            using var outlines  = new NativeArray<float2>(given.outlines, Allocator.Temp);
            return ChiselDecalStore.UpdateDecals(tree, sequences, decals, outlines);
        }

        static List<string> ChangedBounds(CSGTree tree)
        {
            var found = new List<string>();
            foreach (var bounds in ChiselTreeLookup.Value[tree].changedDecalBounds)
                found.Add($"{bounds.Min} {bounds.Max}");
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        static void WithTwoTrees(Action<CSGTree, CSGTree, Given> test)
        {
            var some = CSGTree.Create(default(UnityEngine.EntityId));
            var all  = CSGTree.Create(default(UnityEngine.EntityId));
            try
            {
                var given = Scene();
                SetAll(some, given);
                SetAll(all, given);
                ChiselTreeLookup.Value[some].changedDecalBounds.Clear();
                ChiselTreeLookup.Value[all].changedDecalBounds.Clear();
                test(some, all, given);
            }
            finally
            {
                some.Destroy();
                all.Destroy();
            }
        }

        static readonly Dictionary<string, (int[] changed, Action<Given> change)> kChanges = new()
        {
            ["moved"]            = (new[] { kPlain }, given => given.decals[kPlain].decalToTree.c3.y += 2),
            ["all moved"]        = (new[] { 5, 4, 3, 2, 1, 0 }, given => { for (int i = 0; i < given.decals.Length; i++) given.decals[i].decalToTree.c3.z += 1; }),
            ["nothing"]          = (new[] { kPlain, kArrowDecal }, _ => { }),
            ["resized"]          = (new[] { kTargeted }, given => given.decals[kTargeted].settings.size = new float3(2, 3, 1)),
            ["other material"]   = (new[] { kSquareDecal }, given => given.decals[kSquareDecal].renderMaterial = 123),
            ["outline"]          = (new[] { kSquareDecal }, given => given.outlines[2] = new float2(0.7f, 0.6f)),
            ["concave moved"]    = (new[] { kArrowDecal }, given => given.decals[kArrowDecal].decalToTree.c3.y -= 1),
            ["concave outline"]  = (new[] { kArrowDecal }, given => given.outlines[kSquare.Length + 1] = new float2(0.1f, -0.1f)),
            ["still flat"]       = (new[] { kFlat }, given => given.decals[kFlat].decalToTree.c3.y += 1),
            ["cuts no more"]     = (new[] { kKeepsCut }, given => given.decals[kKeepsCut].settings.cutsSurface = false),
            ["cuts too"]         = (new[] { kPlain }, given => given.decals[kPlain].settings.cutsSurface = given.decals[kPlain].settings.transparent = true)
        };

        static IEnumerable<string> Changes => kChanges.Keys;

        [Test]
        public void SomeDecalsUpdated_IsTheSameAsAllGivenAgain([ValueSource(nameof(Changes))] string name)
        {
            var (changed, change) = kChanges[name];
            WithTwoTrees((some, all, given) =>
            {
                change(given);
                var version = ChiselDecalStore.Version;
                Assert.That(UpdateSome(some, given, changed), Is.True, "updated");
                Assert.That(ChiselDecalStore.Version, Is.Not.EqualTo(version), "the store says decals changed");
                SetAll(all, given);
                Assert.That(ChiselDecalStoreState.Of(some), Is.EqualTo(ChiselDecalStoreState.Of(all)));
                Assert.That(ChangedBounds(some), Is.EqualTo(ChangedBounds(all)), "where brushes are made again");
                Assert.That(some.Dirty, Is.EqualTo(all.Dirty));
            });
        }

        static readonly Dictionary<string, (int[] changed, Action<Given> change)> kNeedAll = new()
        {
            ["unknown"]             = (new[] { kPlain }, given => given.decals[kPlain].entityID = 51),
            ["stacks elsewhere"]    = (new[] { kPlain, kTargeted }, given => (given.decals[kPlain], given.decals[kTargeted]) = (given.decals[kTargeted], given.decals[kPlain])),
            ["no longer targeted"]  = (new[] { kPlain, kTargeted }, given => { given.decals[kPlain].decalToTree.c3.y = 4; given.decals[kTargeted].targetCount = 0; }),
            ["fewer points"]        = (new[] { kSquareDecal }, given => given.decals[kSquareDecal].outlineCount = 3),
            ["more convex parts"]   = (new[] { kSquareDecal }, given => given.outlines[1] = new float2(-0.2f, 0.1f)),
            ["flat now"]            = (new[] { kPlain }, given => given.decals[kPlain].settings.size = float3.zero),
            ["no longer flat"]      = (new[] { kPlain, kFlat }, given => { given.decals[kPlain].decalToTree.c3.y = 4; given.decals[kFlat].settings.size = new float3(1); })
        };

        static IEnumerable<string> ChangesThatNeedAll => kNeedAll.Keys;

        // What can't be updated alone is refused, and giving all decals after that still notes all that changed, also
        // what was updated before it was refused
        [Test]
        public void ADecalThatCannotBeUpdatedAlone_NeedsAllGivenAgain([ValueSource(nameof(ChangesThatNeedAll))] string name)
        {
            var (changed, change) = kNeedAll[name];
            WithTwoTrees((some, all, given) =>
            {
                change(given);
                Assert.That(UpdateSome(some, given, changed), Is.False, "refused");
                SetAll(some, given);
                SetAll(all, given);
                Assert.That(ChiselDecalStoreState.Of(some), Is.EqualTo(ChiselDecalStoreState.Of(all)));
                Assert.That(ChangedBounds(some), Is.SupersetOf(ChangedBounds(all)), "where brushes are made again");
            });
        }
    }
}
