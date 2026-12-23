using System;
using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Components.Tests
{
    // A change to one decal only has that one described again, and its tree then has what looking at every decal again gives it
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselChangedDecalTests
    {
        readonly List<Object> created = new();
        Material decalMaterial, sheetMaterial, overMaterial;

        ChiselModelComponent        model, otherModel;
        ChiselBoxComponent          floor, step;
        ChiselCompositeComponent    group;
        ChiselLinearStairsComponent stairs;
        ChiselDecalComponent        box, targeted, tiled, trim, onEveryStep, outside;
        ChiselPolygonDecalComponent polygon;

        // its first side bulging out by a tangent
        static Curve2D Curved(Curve2D shape, float tangent)
        {
            var points = (CurveControlPoint2D[])shape.controlPoints.Clone();
            points[0].constraint2 = ControlPointConstraint.Broken;
            points[0].tangent2    = new Vector2(0, tangent);
            return shape.WithPoints(points);
        }

        static readonly Vector2[] kTriangle = { new(-0.4f, -0.4f), new(0.4f, -0.4f), new(0, 0.4f) };

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            decalMaterial = ChiselDecalComponentTests.ReplacingMaterial();
            sheetMaterial = ChiselDecalComponentTests.SheetMaterial(decalMaterial);
            overMaterial  = new Material(Shader.Find("Standard")) { name = "Over" };
            created.Add(overMaterial);

            model      = Model("Model");
            otherModel = Model("Other");
            otherModel.transform.position = new Vector3(0, 0, 50);
            floor = Box(Vector3.zero);
            group = new GameObject("Group").AddComponent<ChiselCompositeComponent>();
            group.transform.SetParent(model.transform, false);
            floor.transform.SetParent(group.transform, false);
            step  = Box(new Vector3(1, 0.5f, 0));
            stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            stairs.transform.localPosition = new Vector3(10, 0, 0);
            Update();

            box      = Decal<ChiselDecalComponent>(decalMaterial, new Vector3(0, 1, 0));
            targeted = Decal<ChiselDecalComponent>(overMaterial, new Vector3(0.5f, 1, 0.5f));
            targeted.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = floor, surfaceIndex = 0 } });
            tiled    = Decal<ChiselDecalComponent>(sheetMaterial, new Vector3(0.5f, 1, 0));
            tiled.ImageTile = 1;
            tiled.UVScale   = new Vector2(2, 1);
            polygon  = Decal<ChiselPolygonDecalComponent>(decalMaterial, new Vector3(0, 1, 0.5f));
            polygon.SetPolygon(kTriangle);

            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(stairs, brushes);
            var front = ChiselGeneratorParts.TargetOf(stairs, brushes[1], (int)StairsSurface.RiserFront);
            var side  = ChiselGeneratorParts.TargetOf(stairs, brushes[1], (int)StairsSurface.StepSides);
            trim = Decal<ChiselDecalComponent>(decalMaterial, Vector3.zero);
            trim.Shape = ChiselDecalShape.Trim;
            trim.Size  = new Vector3(1, 0.1f, 1);
            trim.SetTargets(new[] { front, side });
            onEveryStep = Decal<ChiselDecalComponent>(decalMaterial, stairs.transform.localPosition);
            onEveryStep.SetTargets(new[] { front });
            onEveryStep.OnEveryPart = true;

            // outside any model it is drawn on all of its scene
            outside = Decal<ChiselDecalComponent>(decalMaterial, new Vector3(0, 1, 0));
            outside.transform.SetParent(null, true);
            created.Add(outside.gameObject);
            ChiselDecalManager.HierarchyChanged();
            Update();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
            {
                if (item)
                    Object.DestroyImmediate(item);
            }
            created.Clear();
            Update();
            ChiselDecalComponentTests.DeleteSheets();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // moved as in the Scene view, where the editor says so
        static void Move(ChiselNodeComponent node, Vector3 by)
        {
            node.transform.localPosition += by;
            ChiselNodeHierarchyManager.NotifyTransformationChanged(new HashSet<ChiselNodeComponent>(node.GetComponentsInChildren<ChiselNodeComponent>()));
        }

        ChiselModelComponent Model(string name)
        {
            var root = new GameObject(name);
            created.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        ChiselBoxComponent Box(Vector3 position)
        {
            var gameObject = new GameObject("Box");
            gameObject.transform.SetParent(model.transform, false);
            gameObject.transform.localPosition = position;
            return gameObject.AddComponent<ChiselBoxComponent>();
        }

        T Decal<T>(Material material, Vector3 position) where T : ChiselDecalBaseComponent
        {
            var gameObject = new GameObject(typeof(T).Name);
            gameObject.transform.SetParent(model.transform, false);
            gameObject.transform.localPosition = position;
            gameObject.transform.rotation      = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            var decal = gameObject.AddComponent<T>();
            decal.Material = material;
            decal.Size     = new Vector3(1, 1, 0.5f);
            return decal;
        }

        static (ChiselDecalInstance[] decals, int[] sequences, ChiselDecalTarget[] targets, float2x2[] shapeEdges) DecalsOf(ChiselModelComponent model)
        {
            var data = ChiselTreeLookup.Value[model.Node];
            data.lastJobHandle.Complete();
            return (data.decalInstances.AsArray().ToArray(), data.decalSequences.AsArray().ToArray(), data.decalTargets.AsArray().ToArray(),
                    data.decalShapeEdges.AsArray().ToArray());
        }

        void AssertAsLookedAtAgain(string what)
        {
            var models = new[] { model, otherModel };
            var decalsBefore  = Array.ConvertAll(models, DecalsOf);
            ChiselDecalManager.SetDirty();
            ChiselDecalManager.Update();
            for (int i = 0; i < models.Length; i++)
            {
                var again = DecalsOf(models[i]);
                Assert.That(decalsBefore[i].decals, Is.EqualTo(again.decals), $"{what}: the decals of {models[i].name}");
                Assert.That(decalsBefore[i].sequences, Is.EqualTo(again.sequences), $"{what}: how they stack");
                Assert.That(decalsBefore[i].targets, Is.EqualTo(again.targets), $"{what}: what they are limited to");
                Assert.That(decalsBefore[i].shapeEdges, Is.EqualTo(again.shapeEdges), $"{what}: their shapes");
            }
        }

        // each with how many times a decal is described: once for every model that has it
        static readonly Dictionary<string, (int described, Action<ChiselChangedDecalTests> change)> kOneDecal = new()
        {
            ["box moved"]            = (1, t => t.box.transform.position += new Vector3(0.1f, 0, 0)),
            ["box resized"]          = (1, t => t.box.Size = new Vector3(2, 1, 0.5f)),
            ["box's image moved"]    = (1, t => t.box.UVOffset = new Vector2(0.25f, 0)),
            ["box moved, resized"]   = (2, t => { t.box.transform.position += new Vector3(0.1f, 0, 0); t.box.Size = new Vector3(2, 1, 0.5f); }),
            ["box's material"]       = (1, t => t.box.Material = t.overMaterial),
            ["targeted one moved"]   = (1, t => t.targeted.transform.position += new Vector3(0.1f, 0, 0)),
            ["hotspot tile moved"]   = (1, t => t.tiled.transform.position += new Vector3(0.1f, 0, 0)),
            ["polygon moved"]        = (1, t => t.polygon.transform.position += new Vector3(0.1f, 0, 0)),
            ["polygon's corner"]     = (2, t => t.polygon.SetPolygon(new[] { kTriangle[0], kTriangle[1], new Vector2(0.2f, 0.4f) })),
            ["trim resized"]         = (2, t => t.trim.Size = new Vector3(1, 0.2f, 1)),
            ["one on every step"]    = (1, t => t.onEveryStep.transform.position += new Vector3(0.1f, 0, 0)),
            ["outside a model"]      = (2, t => t.outside.transform.position += new Vector3(0.1f, 0, 0)),
            ["asked to look again"]  = (1, t => ChiselDecalManager.SetDirty(t.box)),
            ["nothing"]              = (0, _ => { })
        };

        static IEnumerable<string> OneDecalChanges => kOneDecal.Keys;

        [Test]
        public void AChangedDecal_IsTheOnlyOneDescribedAgain([ValueSource(nameof(OneDecalChanges))] string name)
        {
            var (described, change) = kOneDecal[name];
            // twice: the second time what the first left is what is updated
            for (int i = 0; i < 2; i++)
            {
                change(this);
                ChiselDecalManager.Update();
                Assert.That(ChiselDecalManager.DescribedCount, i == 0 ? Is.EqualTo(described) : Is.LessThanOrEqualTo(described), "decals described");
                AssertAsLookedAtAgain(name);
            }
        }

        static readonly Dictionary<string, Action<ChiselChangedDecalTests>> kOtherChanges = new()
        {
            ["more pieces"]          = t => t.tiled.UVScale = new Vector2(3, 1),
            ["fewer pieces"]         = t => t.tiled.UVScale = new Vector2(1, 1),
            ["box now a trim"]       = t => t.box.Shape = ChiselDecalShape.Trim,
            ["trim now a box"]       = t => t.trim.Shape = ChiselDecalShape.Box,
            ["trim without an edge"] = t => t.trim.SetTargets(null),
            ["on one step"]          = t => t.onEveryStep.OnEveryPart = false,
            ["more steps"]           = t => t.stairs.transform.localScale = new Vector3(1, 2, 1),
            ["no material"]          = t => t.box.Material = null,
            ["no size"]              = t => t.box.Size = Vector3.zero,
            ["limited"]              = t => t.box.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = t.step, surfaceIndex = 0 } }),
            ["limited no more"]      = t => t.targeted.SetTargets(null),
            ["limited elsewhere"]    = t => t.targeted.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = t.step, surfaceIndex = 1 } }),
            ["more corners"]         = t => t.polygon.SetPolygon(new[] { kTriangle[0], kTriangle[1], new Vector2(0.4f, 0.4f), kTriangle[2] }),
            ["with a hole"]          = t => t.polygon.Shape = t.polygon.Shape.WithOutline(new CurveControlPoint2D[] { new(-0.1f, -0.2f), new(0.1f, -0.2f), new(0, 0) }, ShapeOperation.Subtractive),
            ["curved"]               = t => t.polygon.Shape = Curved(t.polygon.Shape, 0.2f),
            ["finer curves"]         = t => { t.polygon.Shape = Curved(t.polygon.Shape, 0.2f); t.polygon.CurveSegments = 16; },
            ["disabled"]             = t => t.targeted.enabled = false,
            ["hidden"]               = t => t.polygon.gameObject.SetActive(false),
            ["removed"]              = t => Object.DestroyImmediate(t.tiled.gameObject),
            ["added"]                = t => t.Decal<ChiselDecalComponent>(t.decalMaterial, new Vector3(0.2f, 1, 0)),
            ["in another model"]     = t => t.box.transform.SetParent(t.otherModel.transform, true),
            ["model moved"]          = t => t.otherModel.transform.position += new Vector3(1, 0, 0),
            ["model removed"]        = t => { Object.DestroyImmediate(t.otherModel.gameObject); t.otherModel = t.model; },
            ["brush moved"]          = t => Move(t.floor, new Vector3(0, 0.1f, 0))
        };

        static IEnumerable<string> OtherChanges => kOtherChanges.Keys;

        // With another decal moved at the same time, and one after it: what isn't a change of one decal alone still leaves
        // every decal as it is now
        [Test]
        public void AnyChange_LeavesTheDecalsAsTheyAreNow([ValueSource(nameof(OtherChanges))] string name)
        {
            outside.transform.position += new Vector3(0.1f, 0, 0);
            kOtherChanges[name](this);
            Update();
            AssertAsLookedAtAgain(name);

            outside.transform.position += new Vector3(0.1f, 0, 0);
            Update();
            AssertAsLookedAtAgain(name + ", then one moved");
        }

        // what trims, polygon decals and decals on every brush of a part are worked out from, each with how many of them it
        // can change
        static readonly Dictionary<string, (int lookedAt, Action<ChiselChangedDecalTests> change)> kSurfaceChanges = new()
        {
            ["another brush moved"]     = (0, t => Move(t.step, new Vector3(0, 0.1f, 0))),
            ["another decal moved"]     = (0, t => t.box.transform.position += new Vector3(0.1f, 0, 0)),
            ["its brush moved"]         = (1, t => Move(t.floor, new Vector3(0, 0.1f, 0))),
            ["its brush resized"]       = (1, t => t.floor.Size = new Vector3(2, 1.5f, 2)),
            ["its brush's group moved"] = (1, t => Move(t.group, new Vector3(0, 0.1f, 0))),
            ["its brush disabled"]      = (3, t => t.floor.enabled = false),
            ["its brush enabled again"] = (3, t => { t.floor.enabled = false; Update(); t.floor.enabled = true; }),
            ["its brush displaced"]     = (3, t => t.floor.SetSurfaceDisplacement(ChiselDisplacedBoxTests.Top(0.5f))),
            ["its brush in another model"] = (3, t => t.floor.transform.SetParent(t.otherModel.transform, true)),
            ["stairs moved"]            = (2, t => Move(t.stairs, new Vector3(0, 0.1f, 0))),
            ["stairs with more steps"]  = (3, t => t.stairs.Height *= 2),
            ["stairs with other steps"] = (3, t => t.stairs.StepHeight *= 0.5f),
            ["model moved"]             = (3, t => t.model.transform.position += new Vector3(0, 0.1f, 0))
        };

        static IEnumerable<string> SurfaceChanges => kSurfaceChanges.Keys;

        // Nothing announces that the surfaces a decal follows changed. Decals on other surfaces aren't worked out again
        [Test]
        public void AChangedSurface_IsFollowed_ByTheDecalsOnItOnly([ValueSource(nameof(SurfaceChanges))] string name)
        {
            polygon.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = floor, surfaceIndex = 0 } });
            Update();
            var (lookedAt, change) = kSurfaceChanges[name];
            var before = DecalsOf(model).decals;
            change(this);
            var most = 0;
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
                most = Math.Max(most, ChiselDecalManager.FollowedCount);
            }
            Assert.That(most, Is.LessThanOrEqualTo(lookedAt), "decals worked out again");
            Update();
            AssertAsLookedAtAgain(name);
            // the change is one the decals show; a disabled brush leaves them where they are, and the model's own space stays
            if (name.Contains("moved") && name != "another brush moved" && name != "model moved")
                Assert.That(DecalsOf(model).decals, Is.Not.EqualTo(before), "the decals moved");
        }

        // a trim on every step leaves out the steps whose faces aren't drawn, which another brush decides
        [Test]
        public void ATrimOnEveryStep_FollowsWhatIsDrawnOfThem()
        {
            var targets = new List<ChiselDecalSurfaceTarget>(trim.Targets);
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                target.part.all = true;
                targets[i] = target;
            }
            trim.SetTargets(targets);
            Update();
            AssertAsLookedAtAgain("on every step");
            int Pieces() => Array.FindAll(DecalsOf(model).decals, d => ChiselTrimDecals.DecalEntityID(d.entityID) == EntityId.ToULong(trim.GetEntityId())).Length;
            var pieces = Pieces();
            // over the upper half of the stairs, whose origin is in their middle
            Move(step, stairs.transform.localPosition - step.transform.localPosition);
            step.Max = new Vector3(20, 20, 20);
            step.Min = new Vector3(-20, 0, -20);
            Update();
            Assert.That(Pieces(), Is.LessThan(pieces), "the steps inside the box");
            AssertAsLookedAtAgain("a box over the upper steps");
            Move(step, new Vector3(0, 40, 0));
            Update();
            Assert.That(Pieces(), Is.EqualTo(pieces), "the box taken away");
        }

        [Test]
        public void WithNothingChanged_NoDecalIsWorkedOutAgain()
        {
            polygon.SetTargets(new[] { new ChiselDecalSurfaceTarget { brush = floor, surfaceIndex = 0 } });
            Update();
            ChiselDecalManager.Update();
            Assert.That(ChiselDecalManager.FollowedCount, Is.Zero);
        }

        // The problems list follows a decal that is looked at alone
        [Test]
        public void ADecalWithoutSize_IsListedAsDrawingNothing_UntilItHasOne()
        {
            box.Size = Vector3.zero;
            ChiselDecalManager.Update();
            Assert.That(ChiselDecalManager.DecalsDrawingNothing, Has.Member(box));
            box.Size = Vector3.one;
            ChiselDecalManager.Update();
            Assert.That(ChiselDecalManager.DecalsDrawingNothing, Has.No.Member(box));
        }

        // A material's decal settings are read again when the material is said to have changed, also for decals that didn't
        [Test]
        public void AMaterialsDecalSettingsChanged_IsSeen_ByEveryDecalUsingIt()
        {
            Assume.That(box.ReplacesSurface, Is.True);
            decalMaterial.GetMetadataOfType<ChiselSurfaceMetadata>().replaceSurface = false;
            ChiselDecalManager.RefreshMaterials();
            ChiselDecalManager.Update();
            foreach (var decal in DecalsOf(model).decals)
            {
                if (decal.entityID == EntityId.ToULong(box.GetEntityId()) || decal.entityID == EntityId.ToULong(outside.GetEntityId()))
                    Assert.That(decal.settings.transparent, Is.True);
            }
        }
    }
}
