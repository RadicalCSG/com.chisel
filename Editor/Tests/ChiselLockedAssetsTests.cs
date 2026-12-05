using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Chisel.Core.Tests;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // Chisel's settings, layouts, presets and materials, and what the Surface Browser puts on generators, are left as
    // they are when they are locked in version control (ChiselEditability)
    [TestFixture]
    public sealed class ChiselLockedAssetsTests
    {
        const string kFolder = "Assets/__ChiselLockedAssetsTests";

        readonly List<Object> made = new();

        [SetUp]
        public void SetUp()
        {
            TestLocks.Clear();
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
        }

        [TearDown]
        public void TearDown()
        {
            TestLocks.Clear();
            foreach (var obj in made)
            {
                if (obj)
                    Object.DestroyImmediate(obj);
            }
            made.Clear();
            AssetDatabase.DeleteAsset(kFolder);
        }

        // An asset in the test folder, whose file is locked
        T LockedAsset<T>(T asset, string name) where T : Object
        {
            asset.hideFlags = HideFlags.None;
            var path = $"{kFolder}/{name}";
            AssetDatabase.CreateAsset(asset, path);
            TestLocks.Lock(path, "locked by Pat");
            return asset;
        }

        static Material NewMaterial() => new(Shader.Find("Hidden/InternalErrorShader"));

        // A box whose GameObject Unity marks not editable, as an object in a locked scene is
        ChiselBoxComponent LockedBox()
        {
            var box = new GameObject("Locked").AddComponent<ChiselBoxComponent>();
            made.Add(box.gameObject);
            box.gameObject.hideFlags = HideFlags.NotEditable;
            return box;
        }

        [Test]
        public void ALockedContentsList_IsNotRenamedAddedToOrShortened()
        {
            var list = LockedAsset(ChiselContentsList.Create(ChiselContentsList.kSolidName, "Water", "Glass"), "Contents.asset");

            Assert.That(ChiselContentsListGUI.Rename(list, 1, "Lava"), Is.False);
            Assert.That(ChiselContentsListGUI.Append(list, "Lava"), Is.False);
            Assert.That(ChiselContentsListGUI.RemoveLast(list), Is.False);

            Assert.That(list.Count, Is.EqualTo(3));
            Assert.That(list.NameOf(1), Is.EqualTo("Water"));
        }

        [Test]
        public void ALockedContentsList_GetsNoTypeFromAnImport()
        {
            var list = LockedAsset(ChiselContentsList.Create(ChiselContentsList.kSolidName), "Contents.asset");

            Assert.That(ChiselContentsList.FindOrAppend(list, "Water"), Is.EqualTo(-1));
            Assert.That(list.Count, Is.EqualTo(1));
        }

        [Test]
        public void LockedPaintSettings_MakeNoShaderPaintableOrNotPaintable()
        {
            var settings = LockedAsset(ScriptableObject.CreateInstance<ChiselPaintSettings>(), "Paint.asset");
            var shader   = Shader.Find("Hidden/InternalErrorShader");

            Assert.That(ChiselPaintSettingsProvider.Add(settings, shader), Is.EqualTo(-1));
            ChiselPaintSettingsProvider.SetNotPaintable(settings, shader, true);
            Assert.That(ChiselPaintSettingsProvider.AddDefaultNotPaintable(settings), Is.False);

            Assert.That(settings.profiles, Is.Empty);
            Assert.That(settings.notPaintable, Is.Empty);
        }

        [Test]
        public void ALockedHotspotLayout_IsNotEdited_OrDragged()
        {
            var layout = LockedAsset(ScriptableObject.CreateInstance<ChiselHotspotLayout>(), "Layout.asset");
            var edited = false;

            Assert.That(ChiselHotspotLayoutWindow.EditLayout(layout, "Change", () => edited = true), Is.False);
            var drag = ChiselHotspotLayoutWindow.LayoutDrag.Begin(layout);
            Assert.That(drag.Move("Move", () => edited = true), Is.False);
            drag.End();

            Assert.That(edited, Is.False);
        }

        [Test]
        public void AnAssetWhoseMetaFileIsLocked_KeepsItsLabels()
        {
            var material = NewMaterial();
            AssetDatabase.CreateAsset(material, kFolder + "/Labels.mat");
            TestLocks.Lock(kFolder + "/Labels.mat.meta", "locked by Pat");

            ChiselAssetLabels.Add(material, "Wood");

            Assert.That(ChiselAssetLabels.Get(material), Is.Empty);
        }

        [Test]
        public void ALockedMaterialPreset_KeepsItsMaterials()
        {
            var preset = ScriptableObject.CreateInstance<ChiselGeneratorMaterialPreset>();
            preset.parts.Add(new ChiselGeneratorMaterialPreset.Part());
            LockedAsset(preset, "Preset.asset");
            var material = NewMaterial();
            made.Add(material);

            ChiselGeneratorMaterialPresets.SetMaterial(preset, 0, material);

            Assert.That(preset.parts[0].material, Is.Null);
        }

        [Test]
        public void ALockedMaterial_IsNotSetUpOrRenamed_AndTheBrowserSaysWhy()
        {
            var material = LockedAsset(NewMaterial(), "Locked.mat");
            var path     = AssetDatabase.GetAssetPath(material);

            Assert.That(ChiselSurfaceBrowserWindow.ReadOnlyReason(path), Does.Contain("locked by Pat"));
            Assert.That(ChiselSurfaceBrowserWindow.AddSurfaceParameters(material), Is.False);
            Assert.That(ChiselSurfaceBrowserWindow.Rename(path, "Renamed"), Is.Not.Null);

            Assert.That(material.GetMetadataOfType<ChiselSurfaceMetadata>(), Is.Null);
            Assert.That(AssetDatabase.GetAssetPath(material), Is.EqualTo(path));
        }

        [Test]
        public void AMaterialThatIsntCheckedOut_IsSetUpInTheBrowser_AfterCheckingItOut()
        {
            var material = NewMaterial();
            AssetDatabase.CreateAsset(material, kFolder + "/NotCheckedOut.mat");
            var path = AssetDatabase.GetAssetPath(material);
            TestLocks.NotCheckedOut(path);

            Assert.That(ChiselSurfaceBrowserWindow.ReadOnlyReason(path), Is.Null);
            Assert.That(ChiselSurfaceBrowserWindow.AddSurfaceParameters(material), Is.True);
            Assert.That(TestLocks.CheckedOut, Is.EqualTo(new[] { path }));
        }

        [Test]
        public void AMaterialWhoseCheckoutFails_IsNotSetUpInTheBrowser()
        {
            var material = NewMaterial();
            AssetDatabase.CreateAsset(material, kFolder + "/CheckoutFails.mat");
            TestLocks.CheckoutFails(AssetDatabase.GetAssetPath(material));

            Assert.That(ChiselSurfaceBrowserWindow.AddSurfaceParameters(material), Is.False);
            Assert.That(material.GetMetadataOfType<ChiselSurfaceMetadata>(), Is.Null);
        }

        [Test]
        public void AMaterialThatIsntCheckedOut_IsRenamedInTheBrowser_AfterCheckingOutItAndItsMetaFile()
        {
            var material = NewMaterial();
            AssetDatabase.CreateAsset(material, kFolder + "/NotCheckedOut.mat");
            var path = AssetDatabase.GetAssetPath(material);
            TestLocks.NotCheckedOut(path);
            TestLocks.NotCheckedOut(path + ".meta");

            Assert.That(ChiselSurfaceBrowserWindow.Rename(path, "Renamed"), Is.Null);
            Assert.That(TestLocks.CheckedOut, Is.EquivalentTo(new[] { path, path + ".meta" }));
            Assert.That(AssetDatabase.GetAssetPath(material), Is.EqualTo(kFolder + "/Renamed.mat"));
        }

        [Test]
        public void ALockedGenerator_GetsNoMaterial_FromTheSurfaceBrowser()
        {
            var box      = LockedBox();
            var material = NewMaterial();
            made.Add(material);
            var before   = box.SurfaceDefinition.surfaces[0].RenderMaterial;
            var preset   = ScriptableObject.CreateInstance<ChiselGeneratorMaterialPreset>();
            made.Add(preset);
            preset.CopyFrom(box);
            var part = preset.parts[0];
            part.material = material;
            preset.parts[0] = part;
            Assume.That(preset.ChangesFor(box), Is.Not.Empty);

            ChiselSurfaceBrowserWindow.ApplyToAllParts(new[] { box }, material);
            ChiselSurfaceBrowserWindow.ApplyToPart(new[] { box }, 0, material);
            ChiselSurfaceBrowserWindow.ApplyTo(material, new[] { new SurfaceReference(box, 0, default, 0) });
            Assert.That(ChiselGeneratorMaterialPresets.Apply(preset, new[] { box }), Is.Zero);

            foreach (var surface in box.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.Not.EqualTo(material));
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(before));
        }

        [Test]
        public void NoDecalIsPlaced_OnALockedGenerator()
        {
            var box      = LockedBox();
            var material = NewMaterial();
            made.Add(material);

            Assert.That(ChiselSurfaceBrowserDecals.CreateBoxAt(box.transform, material, 0, Vector3.zero, Vector3.back), Is.Null);

            Assert.That(box.transform.childCount, Is.Zero);
        }
    }
}
