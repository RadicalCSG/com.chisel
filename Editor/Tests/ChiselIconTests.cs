using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Every icon Chisel shows is there, in both skins, and is loaded by its file's exact name: Windows and macOS find a
    // file whatever the case of its name, but Linux only by its exact name, so an icon asked for by a name in another
    // case is missing there alone. These tests see it on any of them, as the names are compared exactly.
    [TestFixture]
    public class ChiselIconTests
    {
        const string kPackageFolder = "Packages/com.chisel/";

        [TearDown]
        public void TearDown()
        {
            ChiselEditorResources.ClearCache();
        }

        // The package's folder on disk
        static string PackageFolderOnDisk()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ChiselEditorResources).Assembly);
            Assert.That(package, Is.Not.Null, "Chisel is not a package here");
            return package.resolvedPath.Replace('\\', '/') + "/";
        }

        // The files in a folder of the package, by their names exactly as they are on disk
        static HashSet<string> FileNamesOnDisk(string folderInPackage)
        {
            var folder = PackageFolderOnDisk() + folderInPackage;
            return new HashSet<string>(Directory.GetFiles(folder).Select(Path.GetFileName), StringComparer.Ordinal);
        }

        static bool IsChisels(Type type)
        {
            var assembly = type.Assembly.GetName().Name;
            return assembly.StartsWith("com.chisel", StringComparison.Ordinal) && !assembly.Contains("tests");
        }

        // Every icon Chisel asks for, and what asks for it: the fixed ones, every generator's placement tool's, and the
        // ones the toggle flags of every enum that is drawn as toggles, and the values of every enum drawn as buttons, name
        static List<(string what, ChiselIcon icon)> IconsChiselUses()
        {
            var icons = new List<(string, ChiselIcon)>();
            foreach (var field in typeof(ChiselIcon).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType == typeof(ChiselIcon))
                    icons.Add(($"ChiselIcon.{field.Name}", (ChiselIcon)field.GetValue(null)));
            }

            Assert.That(ChiselGeneratorManager.s_GeneratorModes, Is.Not.Null.And.Not.Empty, "no generators found");
            foreach (var generator in ChiselGeneratorManager.s_GeneratorModes)
                icons.Add(($"generator {generator.ToolName}", ChiselIcon.OfGenerator(generator.ToolName)));

            var toggled = new HashSet<Type>();
            foreach (var field in TypeCache.GetFieldsWithAttribute<ToggleFlagsAttribute>())
            {
                if (IsChisels(field.DeclaringType) && field.FieldType.IsEnum)
                    toggled.Add(field.FieldType);
            }
            Assert.That(toggled, Is.Not.Empty, "no toggle flags found");
            foreach (var type in toggled)
            {
                foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Static))
                {
                    if (!ToggleFlagsPropertyDrawer.ToggleIconsOf(member, out _, out var inactive, out var active))
                        continue;
                    icons.Add(($"toggle flag {type.Name}.{member.Name}", inactive));
                    icons.Add(($"toggle flag {type.Name}.{member.Name}, active", active));
                }
            }

            var values = new HashSet<string>();
            foreach (var field in TypeCache.GetFieldsWithAttribute<EnumToggleButtonsAttribute>())
            {
                if (!IsChisels(field.DeclaringType))
                    continue;
                foreach (var value in field.FieldType.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    var attribute = value.GetCustomAttribute<EnumToggleIconAttribute>();
                    if (attribute != null && values.Add(attribute.Icon))
                        icons.Add(($"{field.FieldType.Name}.{value.Name}", new ChiselIcon(attribute.Icon)));
                }
            }
            Assert.That(values, Is.Not.Empty, "no enums drawn as buttons with icons found");

            foreach (var field in TypeCache.GetFieldsWithAttribute<BoolToggleIconsAttribute>())
            {
                if (!IsChisels(field.DeclaringType))
                    continue;
                var attribute = field.GetCustomAttribute<BoolToggleIconsAttribute>();
                icons.Add(($"{field.DeclaringType.Name}.{field.Name}, off", new ChiselIcon(attribute.OffIcon)));
                icons.Add(($"{field.DeclaringType.Name}.{field.Name}, on",  new ChiselIcon(attribute.OnIcon)));
            }
            return icons;
        }

        // Each icon Chisel asks for is there in both skins, inactive and active (or its plain look in their place), by
        // the exact name of its file
        [Test]
        public void EveryIconChiselUses_IsThere_InBothSkins_ByItsFilesExactName()
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            var missing = new List<string>();
            foreach (var (what, icon) in IconsChiselUses())
            {
                foreach (var dark in new[] { false, true })
                {
                    foreach (var active in new[] { false, true })
                    {
                        var look = $"{(dark ? "dark" : "light")} skin, {(active ? "active" : "inactive")}";
                        var path = ChiselEditorResources.FindIconPath(icon, dark, active);
                        if (path == null)
                            missing.Add($"{what} ({icon.name}): {look}: no image");
                        else if (!path.StartsWith(kPackageFolder + "Editor Resources/Icons/", StringComparison.Ordinal) || !files.Contains(Path.GetFileName(path)))
                            missing.Add($"{what} ({icon.name}): {look}: {path} is not a file by that exact name");
                    }
                }
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // And it loads, in the editor's own skin
        [Test]
        public void EveryIconChiselUses_Loads()
        {
            var missing = new List<string>();
            foreach (var (what, icon) in IconsChiselUses())
            {
                var images = ChiselEditorResources.LoadIconImages(icon);
                if (images == null || images[0] == null || images[1] == null)
                    missing.Add($"{what} ({icon.name})");
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // The guidelines (CONTRIBUTING.md, Icons): an icon's name is lowercase words joined by underscores
        static readonly System.Text.RegularExpressions.Regex kIconName = new(@"^[a-z0-9]+(_[a-z0-9]+)*$");

        // and its files are "<name>.png", with "d_" in front for the dark skin, " on" behind for the active look and
        // "@2x" last for double resolution
        static readonly System.Text.RegularExpressions.Regex kIconFileName = new(@"^(d_)?[a-z0-9]+(_[a-z0-9]+)*( on)?(@2x)?\.png$");

        // Chisel asks for each of its icons by a name that follows the guidelines
        [Test]
        public void EveryIconChiselUses_IsNamedByTheGuidelines()
        {
            var wrong = IconsChiselUses().Where(icon => icon.icon.name == null || !kIconName.IsMatch(icon.icon.name))
                                         .Select(icon => $"{icon.what}: \"{icon.icon.name}\"")
                                         .ToList();
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // Every file in the icons folder is an icon named by the guidelines, with its .meta
        [Test]
        public void EveryIconFile_IsNamedByTheGuidelines()
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            var wrong = new List<string>();
            foreach (var file in files)
            {
                if (file.EndsWith(".meta", StringComparison.Ordinal))
                {
                    if (!files.Contains(file.Substring(0, file.Length - ".meta".Length)))
                        wrong.Add($"{file}: a .meta without its file");
                    continue;
                }
                if (!kIconFileName.IsMatch(file))
                    wrong.Add($"{file}: not named [d_]<name>[ on][@2x].png, all lowercase");
                if (!files.Contains(file + ".meta"))
                    wrong.Add($"{file}: no .meta");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // A dark, active or double resolution file has the file without that next to it, which the editor falls back to
        [Test]
        public void EveryIconFilesVariant_HasTheFileWithoutIt()
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            var missing = new List<string>();
            foreach (var file in files.Where(file => kIconFileName.IsMatch(file)))
            {
                var name = file.Substring(0, file.Length - ".png".Length);
                if (name.EndsWith("@2x", StringComparison.Ordinal))
                    Expect(file, name.Substring(0, name.Length - "@2x".Length) + ".png");
                else if (name.EndsWith(" on", StringComparison.Ordinal))
                    Expect(file, name.Substring(0, name.Length - " on".Length) + ".png");
                else if (name.StartsWith("d_", StringComparison.Ordinal))
                    Expect(file, name.Substring("d_".Length) + ".png");
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));

            void Expect(string file, string without)
            {
                if (!files.Contains(without))
                    missing.Add($"{file} without {without}");
            }
        }

        // Every icon file has its file for the other skin: a light file its "d_" file and a dark file its light one, at
        // the same resolution and in the same look. Without it the editor falls back to another file, which in the dark
        // skin can be the inactive look of an active toggle. A generator's icon is the exception: it is a picture of the
        // generator in color, the same in both skins, so its one file is shown in both
        [Test]
        public void EveryIconFile_HasItsOtherSkinsFile()
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            var generators = GeneratorIconNames();
            var missing = new List<string>();
            foreach (var file in files.Where(file => kIconFileName.IsMatch(file)))
            {
                if (generators.Contains(IconNameOf(file)))
                    continue;
                var other = file.StartsWith("d_", StringComparison.Ordinal) ? file.Substring("d_".Length) : "d_" + file;
                if (!files.Contains(other))
                    missing.Add($"{file} without {other}");
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // Every icon but a generator's has its active look, in each skin and at each resolution it has. Without it an
        // icon shown as on, a pressed toggle or the tool in use, looks the same as while it is off
        [Test]
        public void EveryIconFile_HasItsActiveLook()
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            var generators = GeneratorIconNames();
            var missing = new List<string>();
            foreach (var file in files.Where(file => kIconFileName.IsMatch(file) && !file.Contains(" on")))
            {
                if (generators.Contains(IconNameOf(file)))
                    continue;
                var name   = file.Substring(0, file.Length - ".png".Length);
                var active = name.EndsWith("@2x", StringComparison.Ordinal) ? name.Substring(0, name.Length - "@2x".Length) + " on@2x.png" : name + " on.png";
                if (!files.Contains(active))
                    missing.Add($"{file} without {active}");
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // A toolbar toggle shows an icon's active look while it is on and its plain look while it is off, as Unity's own
        // toggles do
        [Test]
        public void AToolbarToggle_ShowsTheActiveLookWhileItIsOn()
        {
            var images = ChiselEditorResources.LoadIconImages(ChiselIcon.BoundsSnap);
            Assume.That(images[0], Is.Not.SameAs(images[1]), "it has an active look of its own");
            var toggle = new UnityEditor.Toolbars.EditorToolbarToggle();
            ChiselToolbarUtility.SetupToolbarElement(toggle, ChiselIcon.BoundsSnap, "Bounds Snapping");
            Assert.That(toggle.offIcon, Is.SameAs(images[0]), "off: its plain look");
            Assert.That(toggle.onIcon,  Is.SameAs(images[1]), "on: its active look");
        }

        // Every choice shown as an icon button has its name at the start of its description, up to a colon: its button
        // shows that name where it has room
        [Test]
        public void EveryIconChoice_HasItsNameInItsDescription()
        {
            var nameless = new List<string>();
            foreach (var field in TypeCache.GetFieldsWithAttribute<EnumToggleButtonsAttribute>())
            {
                if (!IsChisels(field.DeclaringType))
                    continue;
                foreach (var value in field.FieldType.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    var attribute = value.GetCustomAttribute<EnumToggleIconAttribute>();
                    if (attribute != null && EnumToggleButtonsPropertyDrawer.ChoiceName(attribute.Description) == null)
                        nameless.Add($"{field.FieldType.Name}.{value.Name}: \"{attribute.Description}\"");
                }
            }
            foreach (var field in TypeCache.GetFieldsWithAttribute<BoolToggleIconsAttribute>())
            {
                if (!IsChisels(field.DeclaringType))
                    continue;
                var attribute = field.GetCustomAttribute<BoolToggleIconsAttribute>();
                foreach (var description in new[] { attribute.OffDescription, attribute.OnDescription })
                {
                    if (EnumToggleButtonsPropertyDrawer.ChoiceName(description) == null)
                        nameless.Add($"{field.DeclaringType.Name}.{field.Name}: \"{description}\"");
                }
            }
            Assert.That(nameless.Distinct().ToList(), Is.Empty, string.Join("\n", nameless.Distinct()));
        }

        // The icon names of every generator's placement tool
        static HashSet<string> GeneratorIconNames()
        {
            Assert.That(ChiselGeneratorManager.s_GeneratorModes, Is.Not.Null.And.Not.Empty, "no generators found");
            return new HashSet<string>(ChiselGeneratorManager.s_GeneratorModes.Select(generator => ChiselIcon.OfGenerator(generator.ToolName).name), StringComparer.Ordinal);
        }

        // The name of the icon a file named by the guidelines belongs to: without "d_", " on", "@2x" and ".png"
        static string IconNameOf(string file)
        {
            var name = file.Substring(0, file.Length - ".png".Length);
            if (name.EndsWith("@2x", StringComparison.Ordinal))
                name = name.Substring(0, name.Length - "@2x".Length);
            if (name.EndsWith(" on", StringComparison.Ordinal))
                name = name.Substring(0, name.Length - " on".Length);
            if (name.StartsWith("d_", StringComparison.Ordinal))
                name = name.Substring("d_".Length);
            return name;
        }

        // Every look of an icon's file belongs to the same icon
        [TestCase("box.png", "box")]
        [TestCase("d_linear_stairs on@2x.png", "linear_stairs")]
        [TestCase("d_box on.png", "box")]
        [TestCase("box@2x.png", "box")]
        public void AnIconFilesIconName_IsItsNameWithoutItsSkinLookAndResolution(string file, string expected)
        {
            Assert.That(IconNameOf(file), Is.EqualTo(expected));
        }

        // Pixels this transparent or more are not seen, so they don't count for where an icon's drawing is
        const byte kMaxUnseenAlpha = 8;

        // The middle of what an icon's file draws, in pixels from the middle of the image, left to right
        static float HorizontalOffCenter(Color32[] pixels, int width, int height)
        {
            int left = width, right = -1;
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (pixels[row + x].a <= kMaxUnseenAlpha)
                        continue;
                    if (x < left)  left  = x;
                    if (x > right) right = x;
                }
            }
            if (right < left)
                return float.NaN;
            return (left + right + 1) * 0.5f - width * 0.5f;
        }

        // Every icon is drawn in the middle of its image, so it sits in the middle of its button: at most half a pixel
        // off, when its drawing and its image differ by an odd number of pixels in width
        [Test]
        public void EveryIconFile_IsDrawnInTheMiddleOfItsImage()
        {
            var folder = PackageFolderOnDisk() + "Editor Resources/Icons/";
            var wrong = new List<string>();
            var texture = new Texture2D(2, 2);
            try
            {
                foreach (var file in FileNamesOnDisk("Editor Resources/Icons").Where(file => file.EndsWith(".png", StringComparison.Ordinal)).OrderBy(file => file, StringComparer.Ordinal))
                {
                    if (!texture.LoadImage(File.ReadAllBytes(folder + file)))
                    {
                        wrong.Add($"{file}: does not load");
                        continue;
                    }
                    var offCenter = HorizontalOffCenter(texture.GetPixels32(), texture.width, texture.height);
                    if (float.IsNaN(offCenter))
                        wrong.Add($"{file}: draws nothing");
                    else if (Mathf.Abs(offCenter) > 0.5f)
                        wrong.Add($"{file}: drawn {offCenter:+0.0;-0.0}px off the middle of its {texture.width}px");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // The middle is found from what is seen, by the drawing's left and right ends
        [TestCase(16, 0, 15, -0.5f)]
        [TestCase(16, 1, 15,  0.0f)]
        [TestCase(16, 1, 16,  0.5f)]
        [TestCase(32, 2, 28, -1.0f)]
        public void AnIconsMiddle_IsFoundFromItsDrawnEnds(int width, int left, int rightEnd, float expected)
        {
            var pixels = new Color32[width * 2];
            var seen   = new Color32(255, 255, 255, 255);
            var unseen = new Color32(255, 255, 255, kMaxUnseenAlpha);
            pixels[left]                 = seen;
            pixels[width + rightEnd - 1] = seen;
            // unseen pixels further out don't count
            if (left > 0)
                pixels[0] = unseen;
            if (rightEnd < width)
                pixels[width + width - 1] = unseen;
            Assert.That(HorizontalOffCenter(pixels, width, 2), Is.EqualTo(expected));
        }

        // A component without an [Icon] shows Unity's script icon in its inspector header and the Add Component menu
        [Test]
        public void EveryComponentInTheAddComponentMenu_HasItsOwnIcon()
        {
            var checkedAny = false;
            var missing = new List<string>();
            foreach (var type in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
            {
                if (type.IsAbstract || !IsChisels(type))
                    continue;
                var menu = type.GetCustomAttribute<AddComponentMenu>(inherit: false);
                if (menu == null || string.IsNullOrEmpty(menu.componentMenu))
                    continue;
                checkedAny = true;
                if (type.GetCustomAttribute<IconAttribute>(inherit: false) == null)
                    missing.Add(type.Name);
            }
            Assert.That(checkedAny, Is.True, "no Chisel component in the Add Component menu");
            Assert.That(missing, Is.Empty, "without an icon of their own");
        }

        // Unity loads a component's [Icon] by the path given, which on Linux must name the file exactly
        [Test]
        public void EveryIconAttribute_NamesItsFileExactly()
        {
            var checkedAny = false;
            var wrong = new List<string>();
            var pathMember = typeof(IconAttribute).GetProperty("path", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(pathMember, Is.Not.Null, "IconAttribute has no path");
            foreach (var type in TypeCache.GetTypesWithAttribute<IconAttribute>())
            {
                if (!IsChisels(type))
                    continue;
                var attribute = type.GetCustomAttribute<IconAttribute>(inherit: false);
                if (attribute == null)
                    continue;
                checkedAny = true;
                var path = (string)pathMember.GetValue(attribute);
                if (!path.StartsWith(kPackageFolder, StringComparison.Ordinal))
                {
                    wrong.Add($"{type.Name}: {path} is not in the package");
                    continue;
                }
                var inPackage = path.Substring(kPackageFolder.Length);
                var folder = Path.GetDirectoryName(inPackage).Replace('\\', '/');
                if (!Directory.Exists(PackageFolderOnDisk() + folder) || !FileNamesOnDisk(folder).Contains(Path.GetFileName(inPackage)))
                    wrong.Add($"{type.Name}: no file named exactly {path}");
            }
            Assert.That(checkedAny, Is.True, "no [Icon] found");
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // The edit tools' icons are set on their scripts, as references to the images (by guid, whatever their names)
        [Test]
        public void EveryEditTool_HasItsIcons_InBothSkins()
        {
            var tools = TypeCache.GetTypesDerivedFrom<ChiselEditToolBase>().Where(type => !type.IsAbstract).ToList();
            Assert.That(tools, Is.Not.Empty, "no edit tools found");
            var missing = new List<string>();
            foreach (var tool in tools)
            {
                MonoImporter importer = null;
                foreach (var guid in AssetDatabase.FindAssets($"t:MonoScript {tool.Name}"))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass() == tool)
                        importer = AssetImporter.GetAtPath(path) as MonoImporter;
                }
                if (importer == null)
                {
                    missing.Add($"{tool.Name}: its script is not found");
                    continue;
                }
                foreach (var name in new[] { nameof(ChiselEditToolBase.m_ToolIcon), nameof(ChiselEditToolBase.m_ToolIconDark) })
                {
                    if (importer.GetDefaultReference(name) == null)
                        missing.Add($"{tool.Name}: {name}");
                }
            }
            Assert.That(missing, Is.Empty, string.Join("\n", missing));
        }

        // The Chisel Tools mode shows a chisel in the toolbar, not its initials
        [Test]
        public void TheChiselToolsMode_HasItsOwnIcon()
        {
            // the editor gives a tool or tool context its icon here
            var utility = typeof(UnityEditor.EditorTools.EditorToolContext).Assembly.GetType("UnityEditor.EditorTools.EditorToolUtility");
            Assert.That(utility, Is.Not.Null, "the editor no longer has EditorToolUtility");
            var getIcon = utility.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                                 .FirstOrDefault(method => method.Name == "GetIcon" && method.GetParameters().Length >= 1 && method.GetParameters()[0].ParameterType == typeof(Type));
            Assert.That(getIcon, Is.Not.Null, "the editor no longer has EditorToolUtility.GetIcon(Type)");
            var arguments = getIcon.GetParameters().Select(parameter => parameter.HasDefaultValue ? parameter.DefaultValue : null).ToArray();
            arguments[0] = typeof(ChiselToolsContext);
            var icon = getIcon.Invoke(null, arguments);
            var image = icon as Texture ?? (icon as GUIContent)?.image;
            Assert.That(image, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(image), Does.EndWith("chisel_tools.png").Or.EndWith("chisel_tools@2x.png"));
        }

        // The image files of the icons Chisel shows: every look of every icon it asks for by name, the files its [Icon]s
        // name (and their dark skin's) and the images its edit tools are given
        static List<(string what, string path)> IconFilesChiselShows()
        {
            var files = new List<(string, string)>();
            foreach (var (what, icon) in IconsChiselUses())
            {
                foreach (var dark in new[] { false, true })
                {
                    foreach (var active in new[] { false, true })
                    {
                        var path = ChiselEditorResources.FindIconPath(icon, dark, active);
                        if (path != null)
                            files.Add((what, path));
                    }
                }
            }
            var pathMember = typeof(IconAttribute).GetProperty("path", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (var type in TypeCache.GetTypesWithAttribute<IconAttribute>())
            {
                var attribute = IsChisels(type) ? type.GetCustomAttribute<IconAttribute>(inherit: false) : null;
                if (attribute == null)
                    continue;
                var path = (string)pathMember.GetValue(attribute);
                files.Add((type.Name, path));
                var dark = Path.GetDirectoryName(path).Replace('\\', '/') + "/d_" + Path.GetFileName(path);
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(dark) != null)
                    files.Add(($"{type.Name}, dark", dark));
            }
            foreach (var tool in TypeCache.GetTypesDerivedFrom<ChiselEditToolBase>().Where(type => !type.IsAbstract))
            {
                foreach (var guid in AssetDatabase.FindAssets($"t:MonoScript {tool.Name}"))
                {
                    var script = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.LoadAssetAtPath<MonoScript>(script)?.GetClass() != tool)
                        continue;
                    var importer = (MonoImporter)AssetImporter.GetAtPath(script);
                    foreach (var name in new[] { nameof(ChiselEditToolBase.m_ToolIcon), nameof(ChiselEditToolBase.m_ToolIconActive), nameof(ChiselEditToolBase.m_ToolIconDark), nameof(ChiselEditToolBase.m_ToolIconDarkActive) })
                    {
                        var image = importer.GetDefaultReference(name);
                        if (image != null)
                            files.Add(($"{tool.Name}.{name}", AssetDatabase.GetAssetPath(image)));
                    }
                }
            }
            return files;
        }

        // Each icon is drawn for the size it is shown at (16 or 32 points), with an "@2x" twice that size next to it
        // for screens with two pixels to a point
        [Test]
        public void EveryIconChiselShows_HasItsDoubleResolution()
        {
            var files = IconFilesChiselShows();
            Assert.That(files, Is.Not.Empty);
            var wrong = new List<string>();
            foreach (var (what, path) in files.Distinct())
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.EndsWith(ChiselEditorResources.kLargeIconID, StringComparison.Ordinal))
                {
                    wrong.Add($"{what}: {path} is the double resolution, not the icon itself");
                    continue;
                }
                var image = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                var large = AssetDatabase.LoadAssetAtPath<Texture2D>(Path.GetDirectoryName(path).Replace('\\', '/') + "/" + name + ChiselEditorResources.kLargeIconID + ".png");
                if (image == null)
                    wrong.Add($"{what}: {path} does not load");
                else if (image.width != image.height || (image.width != 16 && image.width != 32))
                    wrong.Add($"{what}: {path} is {image.width}x{image.height}, not 16 or 32 square");
                else if (large == null)
                    wrong.Add($"{what}: {path} has no {name}{ChiselEditorResources.kLargeIconID}.png");
                else if (large.width != image.width * 2 || large.height != image.height * 2)
                    wrong.Add($"{what}: {name}{ChiselEditorResources.kLargeIconID}.png is {large.width}x{large.height}, not twice {image.width}");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // An edit tool is given its icon's image; on a screen with more than one pixel to a point it shows the double
        // resolution next to it
        [Test]
        public void AnIconImage_OnAHighResolutionScreen_IsItsDoubleResolution()
        {
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(kPackageFolder + "Editor Resources/Icons/paint_add.png");
            Assert.That(image, Is.Not.Null);
            Assert.That(ChiselEditorResources.ForScreen(image, 1.0f), Is.SameAs(image));
            Assert.That(AssetDatabase.GetAssetPath(ChiselEditorResources.ForScreen(image, 2.0f)), Does.EndWith("/paint_add@2x.png"));
            Assert.That(AssetDatabase.GetAssetPath(ChiselEditorResources.ForScreen(image, 1.5f)), Does.EndWith("/paint_add@2x.png"));
            Assert.That(ChiselEditorResources.ForScreen(null, 2.0f), Is.Null);
        }

        // Docked or collapsed, every Chisel overlay shows its own icon, not its initials
        [Test]
        public void EveryOverlay_HasItsOwnIcon()
        {
            var getIcon = typeof(UnityEditor.Overlays.Overlay).GetMethod("GetCollapsedIconContent", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(getIcon, Is.Not.Null, "the editor no longer has Overlay.GetCollapsedIconContent");
            var overlays = TypeCache.GetTypesWithAttribute<UnityEditor.Overlays.OverlayAttribute>().Where(IsChisels).ToList();
            Assert.That(overlays, Is.Not.Empty);
            var wrong = new List<string>();
            foreach (var type in overlays)
            {
                var overlay = (UnityEditor.Overlays.Overlay)Activator.CreateInstance(type, nonPublic: true);
                // its one argument says whether the overlay is shown as on; the icon is looked for either way
                var arguments = getIcon.GetParameters().Select(parameter => parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null).ToArray();
                var image = (getIcon.Invoke(overlay, arguments) as GUIContent)?.image;
                var path = image == null ? null : AssetDatabase.GetAssetPath(image);
                if (path == null || !path.StartsWith(kPackageFolder + "Editor Resources/Icons/", StringComparison.Ordinal))
                    wrong.Add($"{type.Name}: {path ?? "no icon"}");
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        // The clip modes' buttons show what each keeps
        [Test]
        public void TheClipModes_ShowTheirIcons()
        {
            var modes = (GUIContent[])typeof(ChiselClipOverlay).GetField("kModes", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Assert.That(modes.Select(mode => mode.image == null ? null : Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(mode.image)).Replace("d_", "").Replace(ChiselEditorResources.kLargeIconID, "")),
                        Is.EqualTo(new[] { "remove_front", "remove_behind", "split" }));
        }

        // The snap settings are in the Chisel Global toolbar, after the center pivot buttons, not a toolbar of their own
        [Test]
        public void TheSnapSettings_AreInTheGlobalToolbar_AfterCenterPivot()
        {
            var overlay = (UnityEditor.Overlays.ToolbarOverlay)Activator.CreateInstance(typeof(ChiselGlobalToolbar), nonPublic: true);
            var elements = overlay.toolbarElements.ToList();
            var snaps = new[]
            {
                BoundsSnappingToggle.id, PivotSnappingToggle.id, EdgeSnappingToggle.id, VertexSnappingToggle.id,
                SurfaceSnappingToggle.id, UVGridSnappingToggle.id, UVEdgeSnappingToggle.id, UVVertexSnappingToggle.id
            };
            var after = elements.IndexOf(CenterPivotOnEachNodeInSelectionButton.id) + 1;
            Assert.That(after, Is.GreaterThan(0));
            Assert.That(elements.Skip(after).Take(snaps.Length), Is.EqualTo(snaps));
            var snapToolbars = TypeCache.GetTypesWithAttribute<UnityEditor.Overlays.OverlayAttribute>().Where(IsChisels)
                                        .Where(type => type != typeof(ChiselGlobalToolbar) &&
                                                       typeof(UnityEditor.Overlays.ToolbarOverlay).IsAssignableFrom(type) &&
                                                       ((UnityEditor.Overlays.ToolbarOverlay)Activator.CreateInstance(type, nonPublic: true)).toolbarElements.Intersect(snaps).Any());
            Assert.That(snapToolbars, Is.Empty);
        }

        // The Surface Browser's tab shows its icon with its name
        [Test]
        public void TheSurfaceBrowsersTab_HasItsIcon()
        {
            var window = ScriptableObject.CreateInstance<ChiselSurfaceBrowserWindow>();
            try
            {
                Assert.That(window.titleContent.text, Is.EqualTo("Surface Browser"));
                Assert.That(window.titleContent.image, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(window.titleContent.image), Does.EndWith("box_surfaces.png"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        // The editor's own icons Chisel shows
        [TestCase("MoveTool")]
        [TestCase("MoveTool On")]
        [TestCase("eyeDropper.Large")]
        [TestCase("d_eyeDropper.Large")]
        [TestCase("console.warnicon.sml")]
        [TestCase("d_console.warnicon.sml")]
        [TestCase("Refresh")]
        [TestCase("d_Refresh")]
        [TestCase("Toolbar Plus")]
        [TestCase("d_Toolbar Plus")]
        public void TheEditorsOwnIconsChiselUses_AreThere(string name)
        {
            Assert.That(EditorGUIUtility.FindTexture(name), Is.Not.Null);
        }

        // The Chisel Global toolbar's rebuild button shows Unity's own Refresh icon
        [Test]
        public void TheRebuildButton_ShowsUnitysRefreshIcon()
        {
            var unitys = EditorGUIUtility.IconContent("Refresh").image;
            Assert.That(unitys, Is.Not.Null);
            Assert.That(new RebuildAllButton().icon, Is.SameAs(unitys));
        }

        // The button that adds or removes generators, after the generators' buttons, shows Unity's own Toolbar Plus
        [Test]
        public void TheAddGeneratorsButton_ShowsUnitysToolbarPlus()
        {
            var unitys = EditorGUIUtility.IconContent("Toolbar Plus").image;
            Assert.That(unitys, Is.Not.Null);
            ChiselPlacementToolsSelectionWindow.InitializeIcons();
            Assert.That(ChiselPlacementToolsSelectionWindow.AddButtonContent.image, Is.SameAs(unitys));
            Assert.That(ChiselPlacementToolsSelectionWindow.AddButtonContent.tooltip, Is.Not.Empty);
        }

        // The images are found by their names whatever the case of either, and loaded by the path they are at
        [Test]
        public void AnImage_IsFoundWhateverTheCaseOfItsName_AtItsOwnPath()
        {
            var folders = new[] { "Packages/p/Editor Resources", "Assets/Editor Resources" };
            var index = ChiselEditorResources.IndexImages(folders, new[]
            {
                "Packages/p/Editor Resources/Icons/BoundsSnap ON.png",
                "Packages/p/Editor Resources/Icons/d_convertToBrush.png",
                "Packages/p/Editor Resources/Icons/csg_additive On@2x.png",
                "Packages/p/Editor Resources/Icons/readme.txt",
                "Assets/Other/BoundsSnap.png",
            });
            Assert.That(index["icons/boundssnap on"], Is.EqualTo("Packages/p/Editor Resources/Icons/BoundsSnap ON.png"));
            Assert.That(index["icons/d_converttobrush"], Is.EqualTo("Packages/p/Editor Resources/Icons/d_convertToBrush.png"));
            Assert.That(index["icons/csg_additive on@2x"], Is.EqualTo("Packages/p/Editor Resources/Icons/csg_additive On@2x.png"));
            Assert.That(index.Count, Is.EqualTo(3), "only the images in the folders");
        }

        // The package's own image is found before one by the same name in the project
        [Test]
        public void ThePackagesImage_IsFoundBeforeTheProjects()
        {
            var folders = new[] { "Packages/p/Editor Resources", "Assets/Editor Resources" };
            var index = ChiselEditorResources.IndexImages(folders, new[]
            {
                "Assets/Editor Resources/Icons/rebuild.png",
                "Packages/p/Editor Resources/Icons/Rebuild.png",
            });
            Assert.That(index["icons/rebuild"], Is.EqualTo("Packages/p/Editor Resources/Icons/Rebuild.png"));
        }

        // The icons Linux didn't find, asked for by a name in another case than their file's: found by the file's name
        [TestCase("Bounds_Snap")]
        [TestCase("UV_VERTEX_SNAP")]
        [TestCase("Convert_To_Brush")]
        [TestCase("center_pivot_on_selection_Center")]
        [TestCase("CENTER_PIVOT_ON_EACH")]
        public void AnIconAskedForInAnotherCase_IsFoundByItsFilesExactName(string name)
        {
            var files = FileNamesOnDisk("Editor Resources/Icons");
            foreach (var dark in new[] { false, true })
            {
                var path = ChiselEditorResources.FindIconPath(new ChiselIcon(name), dark, active: false);
                Assert.That(path, Is.Not.Null, $"{name}, {(dark ? "dark" : "light")} skin");
                Assert.That(files, Does.Contain(Path.GetFileName(path)), $"{name}, {(dark ? "dark" : "light")} skin");
            }
        }
    }
}
