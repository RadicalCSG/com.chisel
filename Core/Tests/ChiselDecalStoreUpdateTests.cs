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
        static readonly float2x2[] kSquare = DecalShapes.Edges(new float2(-0.5f, -0.5f), new float2(0.5f, -0.5f), new float2(0.5f, 0.5f), new float2(-0.5f, 0.5f));
        static readonly float2x2[] kArrow  = DecalShapes.Edges(new float2(-0.5f, -0.5f), new float2(0, 0), new float2(0.5f, -0.5f), new float2(0, 0.5f));

        sealed class DecalLists
        {
            public ChiselDecalInstance[] decals;
            public ChiselDecalTarget[]   targets;
            public float2x2[]            edges;

            public DecalLists Copy() => new()
            {
                decals   = (ChiselDecalInstance[])decals.Clone(),
                targets  = (ChiselDecalTarget[])targets.Clone(),
                edges    = (float2x2[])edges.Clone()
            };
        }

        const int kPlain = 0, kTargeted = 1, kSquareDecal = 2, kArrowDecal = 3, kFlat = 4, kTransparentCut = 5;

        // The ids neither rise nor fall along the list: the store keeps the decals both by id and as they stack
        static DecalLists Scene()
        {
            var ids      = new ulong[] { 50, 10, 40, 20, 60, 30 };
            var decals   = new ChiselDecalInstance[ids.Length];
            var settings = ChiselDecalSettings.Default;
            for (int i = 0; i < decals.Length; i++)
                decals[i] = new ChiselDecalInstance { entityID = ids[i], settings = settings, renderMaterial = 900 + ids[i],
                                                      decalToTree = float4x4.Translate(new float3(i * 3, 0, 0)), destinationFlags = SurfaceDestinationFlags.Default };
            decals[kTargeted].targetStart = 0;
            decals[kTargeted].targetCount = 2;
            decals[kTransparentCut].targetStart = 2;
            decals[kTransparentCut].targetCount = 1;
            decals[kSquareDecal].settings.projection = ChiselDecalProjection.Polygon;
            decals[kSquareDecal].edgeCount        = kSquare.Length;
            decals[kArrowDecal].settings.projection  = ChiselDecalProjection.Polygon;
            decals[kArrowDecal].edgeStart         = kSquare.Length;
            decals[kArrowDecal].edgeCount         = kArrow.Length;
            decals[kFlat].settings.size              = float3.zero;
            decals[kTransparentCut].settings.transparent   = true;
            decals[kTransparentCut].settings.cutsSurface   = true;
            var edges = new List<float2x2>(kSquare);
            edges.AddRange(kArrow);
            return new DecalLists
            {
                decals   = decals,
                targets  = new[] { new ChiselDecalTarget { brushEntityID = 7, surfaceIndex = 1 }, new ChiselDecalTarget { brushEntityID = 8, surfaceIndex = 2 },
                                   new ChiselDecalTarget { brushEntityID = 9, surfaceIndex = 3 } },
                edges    = edges.ToArray()
            };
        }

        static void SetAll(CSGTree tree, DecalLists lists)
        {
            using var decals   = new NativeArray<ChiselDecalInstance>(lists.decals, Allocator.Temp);
            using var targets  = new NativeArray<ChiselDecalTarget>(lists.targets, Allocator.Temp);
            using var edges    = new NativeArray<float2x2>(lists.edges, Allocator.Temp);
            tree.SetDecals(decals, targets, edges);
        }

        static bool UpdateSome(CSGTree tree, DecalLists lists, params int[] changed)
        {
            using var decals    = new NativeArray<ChiselDecalInstance>(Array.ConvertAll(changed, index => lists.decals[index]), Allocator.Temp);
            using var sequences = new NativeArray<int>(changed, Allocator.Temp);
            using var edges     = new NativeArray<float2x2>(lists.edges, Allocator.Temp);
            return ChiselDecalStore.UpdateDecals(tree, sequences, decals, edges);
        }

        static List<string> ChangedBounds(CSGTree tree)
        {
            var found = new List<string>();
            foreach (var bounds in ChiselTreeLookup.Value[tree].changedDecalBounds)
                found.Add($"{bounds.Min} {bounds.Max}");
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        static void WithTwoTrees(Action<CSGTree, CSGTree, DecalLists> test)
        {
            var some = CSGTree.Create(default(UnityEngine.EntityId));
            var all  = CSGTree.Create(default(UnityEngine.EntityId));
            try
            {
                var lists = Scene();
                SetAll(some, lists);
                SetAll(all, lists);
                ChiselTreeLookup.Value[some].changedDecalBounds.Clear();
                ChiselTreeLookup.Value[all].changedDecalBounds.Clear();
                test(some, all, lists);
            }
            finally
            {
                some.Destroy();
                all.Destroy();
            }
        }

        static readonly Dictionary<string, (int[] changed, Action<DecalLists> change)> kChanges = new()
        {
            ["moved"]            = (new[] { kPlain }, lists => lists.decals[kPlain].decalToTree.c3.y += 2),
            ["all moved"]        = (new[] { 5, 4, 3, 2, 1, 0 }, lists => { for (int i = 0; i < lists.decals.Length; i++) lists.decals[i].decalToTree.c3.z += 1; }),
            ["nothing"]          = (new[] { kPlain, kArrowDecal }, _ => { }),
            ["resized"]          = (new[] { kTargeted }, lists => lists.decals[kTargeted].settings.size = new float3(2, 3, 1)),
            ["other material"]   = (new[] { kSquareDecal }, lists => lists.decals[kSquareDecal].renderMaterial = 123),
            ["shape"]            = (new[] { kSquareDecal }, lists => { for (int e = 0; e < kSquare.Length; e++) lists.edges[e] *= 1.2f; }),
            ["concave moved"]    = (new[] { kArrowDecal }, lists => lists.decals[kArrowDecal].decalToTree.c3.y -= 1),
            ["concave shape"]    = (new[] { kArrowDecal }, lists => { for (int e = 0; e < kArrow.Length; e++) lists.edges[kSquare.Length + e] *= 0.9f; }),
            ["still flat"]       = (new[] { kFlat }, lists => lists.decals[kFlat].decalToTree.c3.y += 1),
            ["cuts no more"]     = (new[] { kTransparentCut }, lists => lists.decals[kTransparentCut].settings.cutsSurface = false),
            ["cuts too"]         = (new[] { kPlain }, lists => lists.decals[kPlain].settings.cutsSurface = lists.decals[kPlain].settings.transparent = true)
        };

        static IEnumerable<string> Changes => kChanges.Keys;

        [Test]
        public void SomeDecalsUpdated_IsTheSameAsAllSetAgain([ValueSource(nameof(Changes))] string name)
        {
            var (changed, change) = kChanges[name];
            WithTwoTrees((some, all, lists) =>
            {
                change(lists);
                var version = ChiselDecalStore.Version;
                Assert.That(UpdateSome(some, lists, changed), Is.True, "updated");
                Assert.That(ChiselDecalStore.Version, Is.Not.EqualTo(version), "the store says decals changed");
                SetAll(all, lists);
                Assert.That(ChiselDecalStoreState.Of(some), Is.EqualTo(ChiselDecalStoreState.Of(all)));
                Assert.That(ChangedBounds(some), Is.EqualTo(ChangedBounds(all)), "where brushes are made again");
                Assert.That(some.Dirty, Is.EqualTo(all.Dirty));
            });
        }

        static readonly Dictionary<string, (int[] changed, Action<DecalLists> change)> kNeedAll = new()
        {
            ["unknown"]             = (new[] { kPlain }, lists => lists.decals[kPlain].entityID = 51),
            ["stacks elsewhere"]    = (new[] { kPlain, kTargeted }, lists => (lists.decals[kPlain], lists.decals[kTargeted]) = (lists.decals[kTargeted], lists.decals[kPlain])),
            ["no longer targeted"]  = (new[] { kPlain, kTargeted }, lists => { lists.decals[kPlain].decalToTree.c3.y = 4; lists.decals[kTargeted].targetCount = 0; }),
            ["fewer edges"]         = (new[] { kArrowDecal }, lists => lists.decals[kArrowDecal].edgeCount = 3),
            ["more edges"]          = (new[] { kSquareDecal }, lists => { lists.decals[kSquareDecal].edgeStart = 0; lists.decals[kSquareDecal].edgeCount = kSquare.Length + 1; }),
            ["flat now"]            = (new[] { kPlain }, lists => lists.decals[kPlain].settings.size = float3.zero),
            ["no longer flat"]      = (new[] { kPlain, kFlat }, lists => { lists.decals[kPlain].decalToTree.c3.y = 4; lists.decals[kFlat].settings.size = new float3(1); })
        };

        static IEnumerable<string> ChangesThatNeedAll => kNeedAll.Keys;

        // What can't be updated alone is refused, and giving all decals after that still notes all that changed, also
        // what was updated before it was refused
        [Test]
        public void ADecalThatCannotBeUpdatedAlone_NeedsAllSetAgain([ValueSource(nameof(ChangesThatNeedAll))] string name)
        {
            var (changed, change) = kNeedAll[name];
            WithTwoTrees((some, all, lists) =>
            {
                change(lists);
                Assert.That(UpdateSome(some, lists, changed), Is.False, "refused");
                SetAll(some, lists);
                SetAll(all, lists);
                Assert.That(ChiselDecalStoreState.Of(some), Is.EqualTo(ChiselDecalStoreState.Of(all)));
                Assert.That(ChangedBounds(some), Is.SupersetOf(ChangedBounds(all)), "where brushes are made again");
            });
        }
    }
}
