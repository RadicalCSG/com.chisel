using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A rebuild (ChiselNodeHierarchyManager.Rebuild) uses nothing that was worked out before it
    [TestFixture]
    public class ChiselRebuildTests
    {
        readonly List<Object> created = new();
        GameObject root;
        ChiselModelComponent model;
        ChiselBoxComponent box;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            root  = new GameObject("rebuild test");
            model = root.AddComponent<ChiselModelComponent>();
            box   = new GameObject("box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(root.transform, false);
            box.Min = new float3(0, 0, 0);
            box.Max = new float3(2, 2, 2);
            Update();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Update();
            foreach (var item in created)
                Object.DestroyImmediate(item);
            created.Clear();
            ChiselTextureScale.Refresh(null);
            ChiselMaterialLightmaps.Refresh(null);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselRenderObjects Drawn()
        {
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable != null && renderable.HasGeometry)
                    return renderable;
            }
            Assert.Fail("the model has no geometry");
            return null;
        }

        Material NewMaterial()
        {
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            created.Add(material);
            return material;
        }

        Texture2D Texture(int width, int height)
        {
            var texture = new Texture2D(width, height);
            created.Add(texture);
            return texture;
        }

        // Its renderer is registered with the render pipeline again, also when the same mesh comes out
        [Test]
        public void ARebuild_DrawsNewMeshes()
        {
            var before   = Drawn().sharedMesh;
            var vertices = before.vertices;
            ChiselNodeHierarchyManager.Rebuild();

            var after = Drawn().sharedMesh;
            Assert.That(after, Is.Not.SameAs(before), "a mesh of its own");
            Assert.That(Drawn().meshFilter.sharedMesh, Is.SameAs(after), "which its renderer draws");
            Assert.That(after.vertices, Is.EqualTo(vertices), "with the same geometry");

            box.Max = new float3(2, 3, 2);
            Update();
            Assert.That(Drawn().sharedMesh.bounds.max.y, Is.EqualTo(3).Within(0.001f));
            Assert.That(Drawn().sharedMesh, Is.SameAs(after), "only the rebuild makes new ones");
        }

        [Test]
        public void ARebuild_SetsTheRenderersObjectsAgain()
        {
            var container = Drawn().container;
            container.layer = 5;
            container.transform.localPosition = new Vector3(100, 0, 0);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(Drawn().container.layer, Is.EqualTo(root.layer), "on the model's layer");
            Assert.That(Drawn().container.transform.localPosition, Is.EqualTo(Vector3.zero), "in the model's place");
        }

        [Test]
        public void ARebuild_TakesTheModelsSettingsAgain()
        {
            model.renderSettings.subtractiveWorkflow = true;
            var id = EntityId.ToULong(model.GetEntityId());
            ModelSettingsStore.Remove(id);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(ModelSettingsStore.TryGet(id, out var settings), Is.True, "the CSG has the model's settings");
            Assert.That(settings.SubtractiveWorkflow, Is.True);
        }

        [Test]
        public void ARebuild_MeasuresTheMaterialsAgain()
        {
            var material = NewMaterial();
            material.mainTexture = Texture(256, 64);
            Assume.That(ChiselTextureScale.Of(material), Is.EqualTo(new float2(1, 4)));
            Assume.That(ChiselMaterialLightmaps.GetsLightmap(material), Is.True);
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            Assume.That(unlit, Is.Not.Null);

            material.shader      = unlit;
            material.mainTexture = Texture(64, 64);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(ChiselTextureScale.Of(material), Is.EqualTo(new float2(1, 1)), "the new texture's scale");
            Assert.That(ChiselMaterialLightmaps.GetsLightmap(material), Is.False, "the new shader samples no lightmap");
        }

        [Test]
        public void ARebuild_LooksForThePaintProfilesAgain()
        {
            var version = ChiselPaintProfiles.Version;
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(ChiselPaintProfiles.Version, Is.Not.EqualTo(version));
        }

        [Test]
        public void ARebuild_MakesTheLightmappedMaterialsAgain()
        {
            var material = NewMaterial();
            var clone    = ChiselRenderObjects.LightmappedMaterialOf(material, directional: false);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(clone == null, Is.True, "the old one is destroyed");
            Assert.That(ChiselRenderObjects.LightmappedMaterialOf(material, directional: false) != null, Is.True);
        }

        // A material saved as an asset after it was drawn is known by its asset
        [Test]
        public void ARebuild_IdentifiesTheMaterialsAgain()
        {
            const string kPath = "Assets/ChiselRebuildTests.mat";
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            var id       = EntityId.ToULong(material.GetEntityId());
            var before   = ChiselModelManager.SurfaceParameterIdentityMethod(id);
            UnityEditor.AssetDatabase.CreateAsset(material, kPath);
            try
            {
                Assume.That(EntityId.ToULong(material.GetEntityId()), Is.EqualTo(id));
                ChiselNodeHierarchyManager.Rebuild();
                Assert.That(ChiselModelManager.SurfaceParameterIdentityMethod(id), Is.Not.EqualTo(before));
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(kPath);
            }
        }

        [Test]
        public void ARebuild_ForgetsTheFadingDecalsThatAreGone()
        {
            var settings = ChiselDecalSettings.Default;
            settings.transparent  = true;
            settings.fadeDistance = new float2(5, 10);
            Assume.That(settings.Fades, Is.True);
            var gone = new ChiselDecalInstance { entityID = 12345, settings = settings };
            ChiselDecalFades.Register(gone);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(ChiselDecalFades.TryGetDistances(ChiselDecalMeshes.FadeChunkOf(gone.entityID), out _), Is.False);
        }

        // A lightmap belongs to the layout it was baked for, which a rebuild makes again
        [Test]
        public void ARebuild_KeepsTheBakedLightmap()
        {
            UnityEditor.GameObjectUtility.SetStaticEditorFlags(root, UnityEditor.StaticEditorFlags.ContributeGI);
            Update();
            var renderer = Drawn().meshRenderer;
            renderer.lightmapIndex       = 3;
            renderer.lightmapScaleOffset = new Vector4(0.5f, 0.5f, 0.25f, 0.25f);
            ChiselNodeHierarchyManager.Rebuild();
            Assert.That(Drawn().meshRenderer, Is.SameAs(renderer));
            Assert.That(renderer.lightmapIndex, Is.EqualTo(3));
            Assert.That(renderer.lightmapScaleOffset, Is.EqualTo(new Vector4(0.5f, 0.5f, 0.25f, 0.25f)));
        }

        [Test]
        public void ARebuild_ReadsWhatADecalsMaterialSaysAgain()
        {
            const string kPath = "Assets/ChiselRebuildTests.mat";
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            UnityEditor.AssetDatabase.CreateAsset(material, kPath);
            try
            {
                var metadata = material.AddMetadataOfType<ChiselSurfaceMetadata>();
                metadata.destinationFlags = SurfaceDestinationFlags.Default;
                var decal = new GameObject("decal").AddComponent<ChiselDecalComponent>();
                decal.transform.SetParent(root.transform, false);
                decal.Material = material;
                Update();
                Assume.That(DecalFlags(), Is.EqualTo(ChiselSurface.Create(material).DestinationFlags));

                metadata.destinationFlags = SurfaceDestinationFlags.RenderShadowsCasting;
                ChiselNodeHierarchyManager.Rebuild();
                Assert.That(DecalFlags(), Is.EqualTo(ChiselSurface.Create(material).DestinationFlags));
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(kPath);
            }
        }

        SurfaceDestinationFlags DecalFlags() => ChiselTreeLookup.Value[model.Node].decalInstances[0].destinationFlags;
    }
}
