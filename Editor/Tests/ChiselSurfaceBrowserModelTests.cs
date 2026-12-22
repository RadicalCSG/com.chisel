using System.Collections.Generic;
using NUnit.Framework;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselSurfaceBrowserModelTests
    {
        static ChiselSurfaceBrowserModel.Item Item(string path, params string[] labels)
        {
            var name = path.Substring(path.LastIndexOf('/') + 1).Replace(".mat", "");
            return new ChiselSurfaceBrowserModel.Item { guid = name, path = path, name = name, labels = labels };
        }

        static ChiselSurfaceBrowserModel Model(params string[] hidden)
        {
            var model = new ChiselSurfaceBrowserModel();
            var hiddenFolders = new List<string>(hidden);
            model.isHidden = path => hiddenFolders.Exists(folder => path == folder || path.StartsWith(folder + "/"));
            model.SetItems(new[]
            {
                Item("Assets/Materials/Environment/Concrete/Concrete_Panels.mat", "Concrete", "Wall"),
                Item("Assets/Materials/Environment/Metal/Metal_Floor.mat", "metal", "Floor"),
                Item("Assets/Materials/Trims/Trim_Industrial.mat", "Metal", "Trim"),
                Item("Assets/Models/Characters/Guard.mat", "Character"),
                Item("Packages/com.chisel/Package Resources/Materials/Wall.mat"),
            });
            model.IndexAll();
            return model;
        }

        static List<string> Names(List<ChiselSurfaceBrowserModel.Item> items) { return items.ConvertAll(item => item.name); }

        [Test]
        public void Search_MatchesTheName_AndLabelsWithL()
        {
            var model = Model();
            Assert.That(Names(model.Filter("metal", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor" }));
            Assert.That(Names(model.Filter("l:METAL", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor", "Trim_Industrial" }), "labels ignore case");
            Assert.That(Names(model.Filter("trim l:metal", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Trim_Industrial" }));
        }

        // Hidden folders leave their items out of the grid, counts and labels
        [Test]
        public void AHiddenFolder_IsLeftOutEverywhere()
        {
            var model = Model("Assets/Models");
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Does.Not.Contain("Guard"));
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.EqualTo(4));
            Assert.That(model.Labels().ConvertAll(pair => pair.Key), Does.Not.Contain("Character"));

            var roots = model.BuildFolders(includeHidden: false);
            Assert.That(roots[0].children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Materials" }));
            Assert.That(roots[0].count, Is.EqualTo(3));

            var shown = model.BuildFolders(includeHidden: true);
            var models = shown[0].children.Find(folder => folder.name == "Models");
            Assert.That(models.hidden, Is.True);
            Assert.That(models.count, Is.EqualTo(1), "a hidden folder counts its own");
            Assert.That(shown[0].count, Is.EqualTo(3), "a shown one leaves hidden items out");
        }

        // Folders are trees under Assets and Packages, each counting its subfolders; only folders with items show
        [Test]
        public void Folders_CountTheirSubfolders()
        {
            var roots = Model().BuildFolders(includeHidden: false);
            Assert.That(roots.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Assets", "Packages" }));
            var materials = roots[0].children.Find(folder => folder.name == "Materials");
            Assert.That(materials.count, Is.EqualTo(3));
            Assert.That(materials.children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Environment", "Trims" }));
            Assert.That(materials.children[0].children.ConvertAll(folder => folder.depth), Is.EqualTo(new[] { 3, 3 }));

            var model = Model();
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All, new[] { "Assets/Materials/Environment" })),
                        Is.EqualTo(new[] { "Concrete_Panels", "Metal_Floor" }), "a folder shows what's in its subfolders");
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All, new[] { "Assets/Materials/Trims", "Assets/Models" })),
                        Is.EqualTo(new[] { "Guard", "Trim_Industrial" }), "several folders show what's in any of them");
        }

        // Labels that differ only in case are one label, and adding one reuses its existing spelling
        [Test]
        public void Labels_AreCountedIgnoringCase()
        {
            var model = Model();
            var labels = model.Labels();
            var metal = labels.Find(pair => string.Equals(pair.Key, "metal", System.StringComparison.OrdinalIgnoreCase));
            Assert.That(metal.Value, Is.EqualTo(2));
            Assert.That(labels.FindAll(pair => string.Equals(pair.Key, "metal", System.StringComparison.OrdinalIgnoreCase)).Count, Is.EqualTo(1));
            Assert.That(model.ExistingLabelFor("FLOOR"), Is.EqualTo("Floor"));
            Assert.That(model.ExistingLabelFor("Glass"), Is.EqualTo("Glass"));
        }

        // A filter asks for a trait or its absence; filters combine
        [Test]
        public void Traits_FilterWithAndWithout()
        {
            var model = Model("Assets/Models");
            model.traits.Add(new ChiselSurfaceBrowserModel.Trait { name = "Metal", has = item => System.Array.Exists(item.labels, l => l.ToLower() == "metal") });
            model.traits.Add(new ChiselSurfaceBrowserModel.Trait { name = "Trim",  has = item => item.name.StartsWith("Trim") });
            model.IndexAll();

            model.SetFilter("Metal", ChiselSurfaceBrowserModel.TraitFilter.With);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor", "Trim_Industrial" }));
            model.SetFilter("Trim", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor" }));
            model.SetFilter("Metal", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Concrete_Panels", "Wall" }));
            model.SetFilter("Metal", ChiselSurfaceBrowserModel.TraitFilter.Any);
            model.SetFilter("Trim", ChiselSurfaceBrowserModel.TraitFilter.Any);
            Assert.That(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All).Count, Is.EqualTo(4));

            Assert.That(model.CountWith(model.traits[0]), Is.EqualTo(2));
            Assert.That(ChiselSurfaceBrowserModel.Next(ChiselSurfaceBrowserModel.TraitFilter.Without), Is.EqualTo(ChiselSurfaceBrowserModel.TraitFilter.Any));
        }

        // Plain: none of the other traits; unticking it leaves out the materials that have none
        [Test]
        public void Plain_IsWithoutAnyOtherTrait()
        {
            var model = Model("Assets/Models");
            var metal = new ChiselSurfaceBrowserModel.Trait { name = "Metal", has = item => System.Array.Exists(item.labels, l => l.ToLower() == "metal") };
            model.traits.Add(metal);
            model.traits.Add(ChiselSurfaceBrowserModel.PlainTrait(new[] { metal }));
            model.IndexAll();
            model.SetFilter("Plain", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor", "Trim_Industrial" }));
            Assert.That(model.CountWith(model.traits[1]), Is.EqualTo(2), "Concrete_Panels and Wall");
        }

        // Not set up is a material's list: a decal always has its settings
        [Test]
        public void QuickAccess_NotSetUp_IsAMaterialsList()
        {
            var model = Model("Assets/Models");
            model.isDecal = item => item.name == "Trim_Industrial";
            model.isSetUp = item => item.name != "Wall" && item.name != "Trim_Industrial";
            model.IndexAll();
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.NotSetUp)), Is.EqualTo(new[] { "Wall" }));
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp), Is.EqualTo(1));

            model.mode = ChiselSurfaceBrowserModel.Mode.Decals;
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp), Is.Zero);
            Assert.That(ChiselSurfaceBrowserModel.AppliesTo(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp, ChiselSurfaceBrowserModel.Mode.Decals), Is.False);
            foreach (var quick in new[] { ChiselSurfaceBrowserModel.QuickAccess.All, ChiselSurfaceBrowserModel.QuickAccess.Favorites, ChiselSurfaceBrowserModel.QuickAccess.RecentlyUsed,
                                          ChiselSurfaceBrowserModel.QuickAccess.InThisScene, ChiselSurfaceBrowserModel.QuickAccess.UnusedInThisScene })
                Assert.That(ChiselSurfaceBrowserModel.AppliesTo(quick, ChiselSurfaceBrowserModel.Mode.Decals), Is.True, quick.ToString());
        }

        [Test]
        public void Unused_IsWhatIsntInTheScene()
        {
            var model = Model("Assets/Models");
            model.isInScene = item => item.name == "Metal_Floor";
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.UnusedInThisScene)),
                        Is.EqualTo(new[] { "Concrete_Panels", "Trim_Industrial", "Wall" }), "hidden ones are left out too");
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.UnusedInThisScene), Is.EqualTo(3));
        }

        [Test]
        public void CountPerFolder_IncludesSubfolders()
        {
            var counts = ChiselSurfaceBrowserModel.CountPerFolder(new[] { "Assets/A/B/x.mat", "Assets/A/y.mat", "Packages/P/z.mat" });
            Assert.That(counts["Assets"], Is.EqualTo(2));
            Assert.That(counts["Assets/A"], Is.EqualTo(2));
            Assert.That(counts["assets/a/b"], Is.EqualTo(1), "case is ignored");
            Assert.That(counts["Packages"], Is.EqualTo(1));
            Assert.That(counts.ContainsKey("Assets/C"), Is.False);
        }

        // A package's own folder shows its display name, so it's clear where a material comes from
        [Test]
        public void PackageFolders_ShowThePackagesName()
        {
            var chisel = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.chisel");
            Assume.That(chisel, Is.Not.Null);
            Assert.That(ChiselSurfaceBrowserModel.FolderLabel("Packages/com.chisel", "com.chisel"), Is.EqualTo(chisel.displayName));
            Assert.That(ChiselSurfaceBrowserModel.FolderLabel("Packages/com.chisel/Editor", "Editor"), Is.EqualTo("Editor"));
            Assert.That(ChiselSurfaceBrowserModel.FolderLabel("Assets/Materials", "Materials"), Is.EqualTo("Materials"));
            Assert.That(ChiselSurfaceBrowserModel.PackageNameOf("Packages/com.chisel/Package Resources/x.mat"), Is.EqualTo(chisel.displayName));
            Assert.That(ChiselSurfaceBrowserModel.PackageNameOf("Assets/x.mat"), Is.Null);
        }

        [Test]
        public void HiddenFolders_OnlyThoseWithMaterialsAreCounted()
        {
            var counts = ChiselSurfaceBrowserModel.CountPerFolder(new[] { "Assets/A/x.mat", "Assets/B/C/y.mat" });
            Assert.That(ChiselProjectSettingsEditor.HiddenWithMaterials(new[] { "Assets/A", "Assets/Empty", "Assets/B/C" }, counts), Is.EqualTo(2));
        }

        [Test]
        public void ByDefault_UnitysPackagesAndChiselsDebugMaterialsAreHidden()
        {
            var defaults = ChiselProjectSettingsEditor.DefaultHiddenFolders();
            Assert.That(defaults, Has.Some.StartsWith("Packages/com.unity."));
            Assert.That(defaults, Has.Some.EndsWith("/DebugVisualization"));
            Assert.That(defaults, Has.None.EqualTo("Packages/com.chisel"));
        }

        // The browser changes only what's in the project and not locked: every package's materials are read only, also
        // embedded and local ones, each with the reason its lock's tooltip gives (locks: ChiselLockedAssetsTests)
        [Test]
        public void Materials_InPackages_AreReadOnly()
        {
            Assert.That(ChiselSurfaceBrowserWindow.IsEditable((string)null), Is.False);
            Assert.That(ChiselSurfaceBrowserWindow.ReadOnlyReason("Packages/anything/else.mat"), Is.EqualTo(ChiselSurfaceBrowserWindow.kInPackage));
            Assert.That(ChiselSurfaceBrowserWindow.kInPackage, Does.Contain("package"));
            Assert.That(ChiselSurfaceBrowserWindow.IsEditable("Packages/com.chisel/Package Resources/Materials/URP/Defaults/Floor.mat"), Is.False,
                        "Chisel's own materials, a local package here");
            Assert.That(ChiselSurfaceBrowserWindow.IsEditable("Packages/anything/else.mat"), Is.False);
        }

        // The favorite star is large enough to hit, not much larger; the lock is in the top left, the card's label in the
        // bottom left
        [Test]
        public void TheFavoriteStar_IsLargeEnoughToHit()
        {
            var thumb = new UnityEngine.Rect(0, 0, 96, 96);
            var star = ChiselSurfaceBrowserIcons.StarRect(thumb);
            Assert.That(star.width, Is.InRange(18, 20));
            Assert.That(star.height, Is.InRange(18, 20));
            Assert.That(thumb.Contains(star.min) && thumb.Contains(star.max), Is.True, "inside the thumbnail");
            var lockRect = ChiselSurfaceBrowserIcons.LockRect(thumb);
            Assert.That(lockRect.Overlaps(star), Is.False);
            Assert.That(lockRect.y, Is.LessThan(thumb.center.y), "at the top");
            Assert.That(lockRect.x, Is.LessThan(thumb.center.x), "on the left");
            var label = ChiselSurfaceBrowserIcons.LabelRect(thumb, 30);
            Assert.That(label.Overlaps(lockRect), Is.False, "the label is clear of the lock");
            Assert.That(label.y, Is.GreaterThan(thumb.center.y), "at the bottom");
            Assert.That(label.x, Is.LessThan(thumb.center.x), "on the left");
        }

        [Test]
        public void TheSettingsFolderTree_ListsThePackages()
        {
            Assert.That(ChiselProjectSettingsEditor.SubFoldersOf("Packages"), Does.Contain("Packages/com.chisel"));
        }

        [Test]
        public void TheSidebar_KeepsWithinTheWindow()
        {
            Assert.That(ChiselSurfaceBrowserWindow.ClampSidebarWidth(10, 1200, 380), Is.EqualTo(ChiselSurfaceBrowserWindow.kMinSidebarWidth));
            Assert.That(ChiselSurfaceBrowserWindow.ClampSidebarWidth(300, 1200, 380), Is.EqualTo(300));
            Assert.That(ChiselSurfaceBrowserWindow.ClampSidebarWidth(1000, 1200, 380), Is.EqualTo(1200 - 380 - ChiselSurfaceBrowserWindow.kMinGridWidth), "leaves the grid its smallest");
            Assert.That(ChiselSurfaceBrowserWindow.ClampDetailsWidth(1000, 1200, 0), Is.EqualTo(1200 - ChiselSurfaceBrowserWindow.kMinGridWidth), "the sidebar collapsed leaves the details more room");
        }

        [Test]
        public void ThePreviewHeight_StaysWithinItsLimits()
        {
            Assert.That(ChiselSurfaceBrowserWindow.ClampPreviewHeight(5), Is.EqualTo(ChiselSurfaceBrowserWindow.kMinPreviewHeight));
            Assert.That(ChiselSurfaceBrowserWindow.ClampPreviewHeight(300), Is.EqualTo(300));
            Assert.That(ChiselSurfaceBrowserWindow.ClampPreviewHeight(1e6f), Is.EqualTo(ChiselSurfaceBrowserWindow.kMaxPreviewHeight));
        }

        [Test]
        public void TheDetailsPanel_KeepsWithinTheWindow()
        {
            Assert.That(ChiselSurfaceBrowserWindow.ClampDetailsWidth(1000, 1200), Is.EqualTo(1200 - ChiselSurfaceBrowserWindow.kSidebarWidth - ChiselSurfaceBrowserWindow.kMinGridWidth));
            Assert.That(ChiselSurfaceBrowserWindow.ClampDetailsWidth(10, 1200), Is.EqualTo(ChiselSurfaceBrowserWindow.kMinDetailsWidth));
            Assert.That(ChiselSurfaceBrowserWindow.ClampDetailsWidth(400, 1200), Is.EqualTo(400));
            Assert.That(ChiselSurfaceBrowserWindow.ClampDetailsWidth(400, 500), Is.EqualTo(ChiselSurfaceBrowserWindow.kMinDetailsWidth), "a narrow window still keeps its smallest");
        }

        // Materials, decals and material presets are listed one kind at a time: each mode leaves the others' items out of
        // the grid, counts, folders and labels. Decals and presets are found like materials, by search, label, folder and
        // favorite, and a material's traits don't filter them out
        [Test]
        public void MaterialsDecalsAndPresets_AreListedOneKindAtATime()
        {
            var model = Model("Assets/Models");
            var items = new List<ChiselSurfaceBrowserModel.Item>(model.Items)
            {
                new() { guid = "Wooden", path = "Assets/Presets/Wooden Stairs.asset", name = "Wooden Stairs", labels = new[] { "Wood" }, preset = true },
                new() { guid = "Stone",  path = "Assets/Presets/Stone Stairs.asset",  name = "Stone Stairs",  labels = new[] { "Metal" }, preset = true },
                new() { guid = "Crack",  path = "Assets/Decals/Crack.mat",            name = "Crack",         labels = new[] { "Damage" } }
            };
            model.SetItems(items);
            model.isDecal = item => item.name == "Crack" || item.name == "Trim_Industrial";
            var metal = new ChiselSurfaceBrowserModel.Trait { name = "Metal", has = item => System.Array.Exists(item.labels, l => l.ToLower() == "metal") };
            model.traits.Add(metal);
            model.traits.Add(ChiselSurfaceBrowserModel.PlainTrait(new[] { metal }));
            model.SetFilter("Plain", ChiselSurfaceBrowserModel.TraitFilter.Without);
            model.isFavorite = item => item.name == "Wooden Stairs" || item.name == "Metal_Floor" || item.name == "Trim_Industrial";
            model.IndexAll();

            // materials: no presets or decals anywhere
            Assert.That(model.mode, Is.EqualTo(ChiselSurfaceBrowserModel.Mode.Materials), "the first mode");
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor" }), "the plain ones filtered out");
            model.SetFilter("Plain", ChiselSurfaceBrowserModel.TraitFilter.Any);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Concrete_Panels", "Metal_Floor", "Wall" }));
            model.SetFilter("Plain", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.EqualTo(3));
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.Favorites)), Is.EqualTo(new[] { "Metal_Floor" }));
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.Favorites), Is.EqualTo(1));
            var assets = model.BuildFolders(includeHidden: false)[0];
            Assert.That(assets.children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Materials" }));
            Assert.That(assets.children[0].children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Environment" }), "no decals' folder");
            Assert.That(model.Labels().ConvertAll(pair => pair.Key), Has.None.EqualTo("Wood").And.None.EqualTo("Damage").And.None.EqualTo("Trim"));
            Assert.That(model.CountWith(metal), Is.EqualTo(1), "Metal_Floor; the metal decal isn't counted");

            // decals: no materials or presets anywhere
            model.mode = ChiselSurfaceBrowserModel.Mode.Decals;
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Crack", "Trim_Industrial" }), "traits don't filter them");
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.EqualTo(2));
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.Favorites)), Is.EqualTo(new[] { "Trim_Industrial" }));
            Assert.That(Names(model.Filter("l:damage", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Crack" }));
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All, new[] { "Assets/Decals" })), Is.EqualTo(new[] { "Crack" }), "by folder");
            assets = model.BuildFolders(includeHidden: false)[0];
            Assert.That(assets.children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Decals", "Materials" }));
            Assert.That(assets.children[1].children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Trims" }));
            Assert.That(model.Labels().ConvertAll(pair => pair.Key), Is.EquivalentTo(new[] { "Damage", "Metal", "Trim" }));
            Assert.That(model.CountWith(metal), Is.Zero, "the filters are a material's");

            // presets: no materials or decals anywhere
            model.mode = ChiselSurfaceBrowserModel.Mode.Presets;
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Stone Stairs", "Wooden Stairs" }), "traits don't filter them");
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.EqualTo(2));
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.Favorites)), Is.EqualTo(new[] { "Wooden Stairs" }));
            Assert.That(Names(model.Filter("wooden", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Wooden Stairs" }));
            Assert.That(Names(model.Filter("l:wood", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Wooden Stairs" }));
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All, label: "Metal")), Is.EqualTo(new[] { "Stone Stairs" }), "by label");
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All, new[] { "Assets/Presets" })).Count, Is.EqualTo(2), "by folder");
            Assert.That(model.BuildFolders(includeHidden: false)[0].children.ConvertAll(folder => folder.name), Is.EqualTo(new[] { "Presets" }));
            Assert.That(model.Labels().ConvertAll(pair => pair.Key), Is.EquivalentTo(new[] { "Metal", "Wood" }));
            Assert.That(model.CountWith(model.traits[1]), Is.Zero, "no materials to count");
            Assert.That(ChiselSurfaceBrowserModel.AppliesTo(ChiselSurfaceBrowserModel.QuickAccess.InThisScene, ChiselSurfaceBrowserModel.Mode.Presets), Is.False);
            Assert.That(ChiselSurfaceBrowserModel.AppliesTo(ChiselSurfaceBrowserModel.QuickAccess.Favorites, ChiselSurfaceBrowserModel.Mode.Presets), Is.True);
        }

        // A filter is for materials or for decals: it filters and counts only its own kind, and Plain is none of the
        // materials' filters
        [Test]
        public void Filters_AreForMaterialsOrForDecals()
        {
            var model = Model("Assets/Models");
            model.isDecal = item => item.name == "Trim_Industrial" || item.name == "Metal_Floor";
            var metal = new ChiselSurfaceBrowserModel.Trait { name = "Metal", has = item => System.Array.Exists(item.labels, l => l.ToLower() == "metal") };
            var trim  = new ChiselSurfaceBrowserModel.Trait { name = "Trim decal", has = item => item.name.StartsWith("Trim"), mode = ChiselSurfaceBrowserModel.Mode.Decals };
            model.traits.Add(metal);
            model.traits.Add(trim);
            model.traits.Add(ChiselSurfaceBrowserModel.PlainTrait(new[] { metal }));
            model.IndexAll();

            // materials: Concrete_Panels and Wall, neither metal
            Assert.That(model.CountWith(metal), Is.Zero);
            Assert.That(model.CountWith(trim), Is.Zero, "a decals' filter counts no materials");
            Assert.That(model.CountWith(model.traits[2]), Is.EqualTo(2), "both plain");
            model.SetFilter("Trim decal", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Concrete_Panels", "Wall" }), "nor filters them");

            // decals: Metal_Floor and Trim_Industrial, both labeled metal
            model.mode = ChiselSurfaceBrowserModel.Mode.Decals;
            Assert.That(model.CountWith(trim), Is.EqualTo(1));
            Assert.That(model.CountWith(metal), Is.Zero, "a materials' filter counts no decals");
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor" }), "the trim decal filtered out");
            model.SetFilter("Trim decal", ChiselSurfaceBrowserModel.TraitFilter.Any);
            model.SetFilter("Metal", ChiselSurfaceBrowserModel.TraitFilter.Without);
            model.SetFilter("Plain", ChiselSurfaceBrowserModel.TraitFilter.Without);
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Metal_Floor", "Trim_Industrial" }), "the materials' filters don't filter decals");
        }

        // A material not indexed yet can't be known to be a decal: it waits among the materials until it is, and isn't
        // among the decals before
        [Test]
        public void ADecalNotIndexedYet_IsNotListedAmongTheDecals()
        {
            var model = new ChiselSurfaceBrowserModel { isHidden = _ => false, isDecal = item => item.name == "Crack" };
            model.SetItems(new[] { Item("Assets/Decals/Crack.mat"), Item("Assets/Walls/Brick.mat") });
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Brick", "Crack" }));
            model.mode = ChiselSurfaceBrowserModel.Mode.Decals;
            Assert.That(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All), Is.Empty);

            model.IndexAll();
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Crack" }));
            model.mode = ChiselSurfaceBrowserModel.Mode.Materials;
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.All)), Is.EqualTo(new[] { "Brick" }));
        }

        // Many materials, each asked about once: a quarter metal, every seventh a decal, every third not set up
        static ChiselSurfaceBrowserModel ManyMaterials(int count, int[] asked)
        {
            var model = new ChiselSurfaceBrowserModel();
            model.isHidden = path => { asked[0]++; return path.StartsWith("Assets/Hidden/"); };
            model.isDecal  = item => { asked[0]++; return int.Parse(item.guid) % 7 == 0; };
            model.isSetUp  = item => { asked[0]++; return int.Parse(item.guid) % 3 != 0; };
            var metal = new ChiselSurfaceBrowserModel.Trait { name = "Metal", has = item => { asked[0]++; return int.Parse(item.guid) % 4 == 0; } };
            model.traits.Add(metal);
            model.traits.Add(ChiselSurfaceBrowserModel.PlainTrait(new[] { metal }));
            var items = new List<ChiselSurfaceBrowserModel.Item>();
            for (int i = 0; i < count; i++)
                items.Add(new ChiselSurfaceBrowserModel.Item { guid = i.ToString(), path = (i % 10 == 0 ? "Assets/Hidden/" : "Assets/Shown/") + i + ".mat", name = "m" + i });
            model.SetItems(items);
            return model;
        }

        // the materials, the decals, the materials not set up, metal and plain
        static int[] Counts(ChiselSurfaceBrowserModel model)
        {
            model.mode = ChiselSurfaceBrowserModel.Mode.Decals;
            var decals = model.Count(ChiselSurfaceBrowserModel.QuickAccess.All);
            model.mode = ChiselSurfaceBrowserModel.Mode.Materials;
            return new[]
            {
                model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), decals,
                model.Count(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp), model.CountWith(model.traits[0]), model.CountWith(model.traits[1])
            };
        }

        // The sidebar's counts are read on every repaint: once the materials are indexed, counting asks nothing of them
        [Test]
        public void Counting_AsksNothingOfTheMaterials()
        {
            var asked = new int[1];
            var model = ManyMaterials(700, asked);
            model.IndexAll();
            asked[0] = 0;
            var counts = Counts(model);
            Assert.That(asked[0], Is.Zero, "asked about materials to count them");
            // 630 shown: 0..699 without the multiples of 10; of those 90 decals (multiples of 7), 540 materials. Of the
            // materials, multiples of 3 aren't set up, multiples of 4 are metal (inclusion-exclusion over 10 and 7)
            Assert.That(counts, Is.EqualTo(new[] { 540, 90, 234 - 24 - 34 + 4, 175 - 35 - 25 + 5, 540 - (175 - 35 - 25 + 5) }));
        }

        // Indexing takes a batch at a time; with all batches done the counts are those of indexing everything at once
        [Test]
        public void IndexingInBatches_EndsWithTheCountsOfIndexingAtOnce()
        {
            var asked = new int[1];
            var model = ManyMaterials(3000, asked);
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.Zero, "nothing indexed yet");
            var batches = 0;
            while (model.IsIndexing)
            {
                var indexed = model.IndexSome(0.0001);
                Assert.That(indexed, Is.GreaterThan(0));
                batches++;
            }
            Assert.That(batches, Is.GreaterThan(1), "indexed in more than one batch");
            var batched = Counts(model);
            model.IndexAll();
            Assert.That(batched, Is.EqualTo(Counts(model)));
        }

        // A material that changed is indexed again on its own, and the counts follow
        [Test]
        public void AChangedMaterial_IsIndexedAgainOnItsOwn()
        {
            var asked = new int[1];
            var model = ManyMaterials(700, asked);
            model.IndexAll();
            var metal = model.CountWith(model.traits[0]);
            var plain = model.CountWith(model.traits[1]);
            var indexedAgain = new List<string>();
            model.traits[0].has = item => { indexedAgain.Add(item.guid); return item.guid == "1" || int.Parse(item.guid) % 4 == 0; };
            model.MarkStale("1");
            while (model.IsIndexing)
                model.IndexSome(1);
            Assert.That(indexedAgain, Is.EqualTo(new[] { "1" }));
            Assert.That(model.CountWith(model.traits[0]), Is.EqualTo(metal + 1));
            Assert.That(model.CountWith(model.traits[1]), Is.EqualTo(plain - 1), "Plain follows");
        }

        // Materials added, removed and moved into a hidden folder change the counts by themselves only
        [Test]
        public void AddedRemovedAndMovedMaterials_ChangeTheCounts()
        {
            var asked = new int[1];
            var model = ManyMaterials(700, asked);
            model.IndexAll();
            var all = model.Count(ChiselSurfaceBrowserModel.QuickAccess.All);
            // a material, not a decal (not a multiple of 7)
            model.AddOrUpdate(new ChiselSurfaceBrowserModel.Item { guid = "1003", path = "Assets/Shown/1003.mat", name = "m1003" });
            model.Remove("1");
            model.AddOrUpdate(new ChiselSurfaceBrowserModel.Item { guid = "2", path = "Assets/Hidden/2.mat", name = "m2" });
            while (model.IsIndexing)
                model.IndexSome(1);
            Assert.That(model.Count(ChiselSurfaceBrowserModel.QuickAccess.All), Is.EqualTo(all + 1 - 1 - 1));
            Assert.That(model.Items.Count, Is.EqualTo(700));
            Assert.That(Names(model.Filter("m2", ChiselSurfaceBrowserModel.QuickAccess.All)), Has.None.EqualTo("m2"), "moved into a hidden folder");
        }

        [Test]
        public void RecentlyUsed_KeepsItsOwnOrder()
        {
            var model = Model();
            model.recent = () => new[] { "Trim_Industrial", "Concrete_Panels" };
            Assert.That(Names(model.Filter("", ChiselSurfaceBrowserModel.QuickAccess.RecentlyUsed)), Is.EqualTo(new[] { "Trim_Industrial", "Concrete_Panels" }));
        }
    }
}
