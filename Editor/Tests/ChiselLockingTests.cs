using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // What keeps everything Chisel has, and everything added later, from changing what is locked in version control
    // (ChiselEditability): inspectors are read-only through their base, a locked generator's handles change nothing, and
    // edits go through the one check that refuses them
    [TestFixture]
    public sealed class ChiselLockingTests
    {
        // Records what is asked of the handles a locked generator's handles wrap, and answers with defaults
        public class HandlesRecorder : DispatchProxy
        {
            public readonly List<string> calls = new();

            protected override object Invoke(MethodInfo method, object[] args)
            {
                calls.Add(method.Name);
                var type = method.ReturnType;
                return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
            }
        }

        static object DefaultOf(Type type)
        {
            if (type.IsByRef)
                type = type.GetElementType();
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        [Test]
        public void ALockedGeneratorsHandles_ShowWhatTheyMeasure_ButNoneOfThemChangesAnything()
        {
            var wrapped  = DispatchProxy.Create<IChiselHandles, HandlesRecorder>();
            var recorder = (HandlesRecorder)(object)wrapped;
            var locked   = new ChiselLockedHandles(wrapped);

            Assert.That(locked.disabled, Is.True);
            Assert.That(locked.modified, Is.False);
            Assert.That(locked.lastHandleHadFocus, Is.False);
            Assert.That(locked.lastHandleIsDragged, Is.False);
            Assert.That(locked.isEditingMeasurement, Is.False);

            var handleMethods = new[] { typeof(IChiselHandles) }.Concat(typeof(IChiselHandles).GetInterfaces())
                                                               .SelectMany(type => type.GetMethods())
                                                               .Where(method => method.Name.StartsWith("Do"))
                                                               .ToArray();
            Assume.That(handleMethods, Is.Not.Empty);
            foreach (var method in handleMethods)
            {
                var parameters = method.GetParameters();
                var args       = parameters.Select(parameter => DefaultOf(parameter.ParameterType)).ToArray();
                var before     = (object[])args.Clone();
                var result     = method.Invoke(locked, args);
                if (method.ReturnType == typeof(bool))
                    Assert.That(result, Is.False, $"{method} says it changed something");
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (parameters[i].ParameterType.IsByRef && !parameters[i].IsOut)
                        Assert.That(args[i], Is.EqualTo(before[i]), $"{method} changed {parameters[i].Name}");
                }
            }
            Assert.That(recorder.calls.Where(name => name.StartsWith("Do")), Is.Empty,
                        "a handle that could change something is passed on to the handles that do");
            Assert.That(recorder.calls, Does.Contain(nameof(IChiselHandles.RenderBoxMeasurements)), "measurements are shown");
        }

        [Test]
        public void ASelectedGeneratorChiselMayNotChange_IsOutlinedInTheLockedColor()
        {
            var selection   = Selection.objects;
            var colorWasSet = ChiselColors.LockedOutline.IsSet;
            var color       = ChiselColors.LockedOutline.Value;
            var model       = new GameObject("Model").AddComponent<ChiselModelComponent>();
            try
            {
                ChiselColors.LockedOutline.Value = new Color(0.2f, 0.3f, 0.9f, 1);
                var locked   = AddBox(model, "Locked", 0);
                var unlocked = AddBox(model, "Not locked", 2);
                locked.gameObject.hideFlags = HideFlags.NotEditable;
                UpdateModels();
                Selection.objects = new Object[] { locked.gameObject, unlocked.gameObject };
                ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();

                Assert.That((Vector4)OutlineColorOf(locked),   Is.EqualTo((Vector4)ChiselColors.LockedOutline.Value));
                Assert.That((Vector4)OutlineColorOf(unlocked), Is.Not.EqualTo((Vector4)ChiselColors.LockedOutline.Value));
            }
            finally
            {
                Selection.objects = selection;
                Object.DestroyImmediate(model.gameObject);
                UpdateModels();
                if (colorWasSet) ChiselColors.LockedOutline.Value = color; else ChiselColors.LockedOutline.Reset();
                ChiselOutlineRenderer.Instance.UpdateBrushOutlinesNow();
            }
        }

        [Test]
        public void NothingIsMade_UnderALockedParent()
        {
            var parent = new GameObject("Locked") { hideFlags = HideFlags.NotEditable };
            try
            {
                Assert.That(ChiselComponentFactory.Create<ChiselBoxComponent>("Box", parent.transform), Is.Null);
                Assert.That(ChiselNodeEditorBase.MenuCreateComposite(new MenuCommand(parent), CSGOperationType.Subtractive), Is.Null);
                Assert.That(ChiselComponentFactory.AddComponent<ChiselBoxComponent>(parent), Is.Null);

                Assert.That(parent.transform.childCount, Is.Zero);
                Assert.That(parent.GetComponent<ChiselBoxComponent>(), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void TheCompositeMenu_MakesACompositeWithItsOperation_UnderWhatItIsUsedOn()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            try
            {
                var composite = ChiselNodeEditorBase.MenuCreateComposite(new MenuCommand(model.gameObject), CSGOperationType.Subtractive);

                Assert.That(composite, Is.Not.Null);
                Assert.That(composite.Operation, Is.EqualTo(CSGOperationType.Subtractive));
                Assert.That(composite.transform.parent, Is.EqualTo(model.transform));
            }
            finally
            {
                Object.DestroyImmediate(model.gameObject);
                UpdateModels();
            }
        }

        [Test]
        public void LockedObjects_AreNotWrappedInACompositeOrModel_AndNothingIsMadeForThem()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            try
            {
                var box = AddBox(model, "Locked", 0);
                UpdateModels();
                box.gameObject.hideFlags = HideFlags.NotEditable;
                var children = model.transform.childCount;

                Assert.That(ChiselNodeEditorBase.EncapsulateInComposite(new[] { box.gameObject }), Is.Null);
                Assert.That(ChiselNodeEditorBase.CreateModelFor(new Object[] { box }), Is.Null);

                Assert.That(model.transform.childCount, Is.EqualTo(children), "nothing was made next to it");
                Assert.That(box.transform.parent, Is.EqualTo(model.transform));
            }
            finally
            {
                Object.DestroyImmediate(model.gameObject);
                UpdateModels();
            }
        }

        [Test]
        public void ALockedGenerator_IsNotConvertedToBrushes()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            try
            {
                var box = AddBox(model, "Locked", 0);
                UpdateModels();
                box.gameObject.hideFlags = HideFlags.NotEditable;

                Assert.That(ConvertToBrushesButton.ConvertToBrushes(box), Is.False);

                Assert.That(box != null, Is.True, "the generator is still there");
                Assert.That(box.GetComponent<ChiselBrushComponent>(), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(model.gameObject);
                UpdateModels();
            }
        }

        static ChiselBoxComponent AddBox(ChiselModelComponent model, string name, float x)
        {
            var box = new GameObject(name).AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.transform.localPosition = new Vector3(x, 0, 0);
            return box;
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static Color OutlineColorOf(ChiselGeneratorComponent generator)
        {
            var brushes = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            Assert.That(brushes, Is.Not.Empty, generator.name);
            Color color = default;
            foreach (var brush in brushes)
                Assert.That(ChiselOutlineRenderer.Instance.TryGetOutlineColor(brush, out color, out _), Is.True, generator.name);
            return color;
        }

        static bool IsChiselAssembly(Assembly assembly)
        {
            var name = assembly.GetName().Name;
            return name.StartsWith("com.chisel") && !name.EndsWith(".tests");
        }

        [Test]
        public void EveryChiselInspector_IsReadOnlyWhenWhatItShowsIsLocked()
        {
            var inspectors = TypeCache.GetTypesWithAttribute<CustomEditor>()
                                      .Where(type => !type.IsAbstract && IsChiselAssembly(type.Assembly))
                                      .ToArray();
            Assume.That(inspectors, Is.Not.Empty);
            Assert.That(inspectors.Where(type => !typeof(ChiselEditorBase).IsAssignableFrom(type)).Select(type => type.FullName),
                        Is.Empty, "inspectors that don't derive from ChiselEditorBase");
        }

        // Ways to change what is saved, other than through ChiselEditability, and ways around its checks
        static readonly Regex kDirectWrite = new(@"Undo\.(RecordObjects?|RegisterCompleteObjectUndo|RegisterFullObjectHierarchyUndo|SetTransformParent|AddComponent|RegisterCreatedObjectUndo|DestroyObjectImmediate|MoveGameObjectToScene)\(|\.ApplyModifiedProperties(WithoutUndo)?\(|SafeDestroyWithUndo\(|EvenIfLocked\b");

        // Files that keep Chisel's generated output (meshes, renderers, colliders) up to date with what is in a scene,
        // which is rebuilt whether the scene is locked or not
        static readonly Dictionary<string, int> kGeneratedOutput = new()
        {
            { "Components/Components/Generated/ChiselColliderObjects.cs",   2 },
            { "Components/Components/Generated/ChiselGeneratedObjects.cs",  3 },
            { "Components/Components/Generated/ChiselRenderableObjects.cs", 5 },
            { "Components/Utility/ChiselObjectUtility.cs",                  6 },
        };

        // Files that make objects even in a locked scene: the default model a scene's root nodes go into, and the
        // factory that makes it (ChiselEditability.CreateGameObjectEvenIfLocked)
        static readonly Dictionary<string, int> kEvenIfLocked = new()
        {
            { "Components/Managers/ChiselModelManager.cs",     1 },
            { "Components/Utility/ChiselComponentFactory.cs",  3 },
        };

        // Files that record editor state that isn't saved (selections), which nothing locks, with their number of writes
        static readonly Dictionary<string, int> kUnsavedState = new()
        {
            { "Editor/ComponentEditors/Base/ChiselEditableOutline.cs",   9 },
            { "Editor/ComponentEditors/Base/ChiselTopologySelection.cs", 3 },
            { "Editor/SceneView/Selection/ChiselSyncSelection.cs",       3 },
            { "Editor/SceneView/Utilities/SingletonManager.cs",          1 },
        };

        // Files that still write past ChiselEditability, with their number of writes. This list only gets shorter: what
        // is made to check for locks is taken off it, and nothing is added to it.
        static readonly Dictionary<string, int> kNotCheckedYet = new()
        {
            // surface, UV, paint, hotspot and decal tools
            { "Editor/ComponentEditors/Decals/ChiselDecalEditor.cs",        12 },
            { "Editor/ComponentEditors/Decals/DecalImagePicker.cs",         1 },
            { "Editor/DragAndDrop/ChiselDragAndDropMaterial.cs",            1 },
            { "Editor/EditorTools/ChiselBrushClip.cs",                      3 },
            { "Editor/EditorTools/ChiselExtrudeTool.cs",                    2 },
            { "Editor/EditorTools/ChiselHotspotGroupEdit.cs",               1 },
            { "Editor/EditorTools/ChiselPaintTool.cs",                      2 },
            { "Editor/EditorTools/ChiselSurfaceShapeTool.cs",               1 },
            { "Editor/EditorTools/ChiselTextureLockEdit.cs",                1 },
            { "Editor/EditorTools/ChiselUVConnectTool.cs",                  3 },
            { "Editor/EditorTools/ChiselUVMoveTool.cs",                     1 },
            { "Editor/EditorTools/ChiselUVRotateTool.cs",                   1 },
            { "Editor/EditorTools/ChiselUVScaleTool.cs",                    1 },
            { "Editor/EditorTools/ChiselUVToolCommon.cs",                   6 },
            { "Editor/PropertyDrawers/HotspotTileChoice.cs",                1 },
            { "Editor/PropertyDrawers/SurfaceDetailsPropertyDrawer.cs",     1 },
            // assets and settings
            { "Core/1.Input/Materials/ChiselProjectSettings.cs",            1 },
            { "Editor/Settings/ChiselContentsSettings.cs",                  3 },
            { "Editor/Settings/ChiselPaintSettingsProvider.cs",             2 },
            { "Editor/Settings/ChiselProjectSettingsEditor.cs",             1 },
            { "Editor/SurfaceBrowser/ChiselAssetLabels.cs",                 1 },
            { "Editor/SurfaceBrowser/ChiselGeneratorMaterialPresets.cs",    3 },
            { "Editor/SurfaceBrowser/ChiselSurfaceBrowserDecals.cs",        4 },
            { "Editor/SurfaceBrowser/ChiselSurfaceBrowserParts.cs",         2 },
            { "Editor/SurfaceBrowser/ChiselSurfaceBrowserWindow.cs",        2 },
            { "Editor/SurfaceEditors/ChiselHotspotLayoutWindow.cs",         3 },
        };

        static readonly Dictionary<string, int>[] kAllowLists = { kUnsavedState, kGeneratedOutput, kEvenIfLocked, kNotCheckedYet };

        static bool TryGetAllowed(string path, out int allowed)
        {
            foreach (var list in kAllowLists)
            {
                if (list.TryGetValue(path, out allowed))
                    return true;
            }
            allowed = 0;
            return false;
        }

        [Test]
        public void NothingNew_ChangesWhatIsSaved_WithoutCheckingForLocks()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ChiselEditability).Assembly);
            Assume.That(package, Is.Not.Null, "Chisel is a package");
            var root = Path.GetFullPath(package.assetPath).Replace('\\', '/').TrimEnd('/') + "/";

            var found = new Dictionary<string, int>();
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var path = file.Replace('\\', '/').Substring(root.Length);
                if (path.Contains("/Tests/") || path.EndsWith("/ChiselEditability.cs"))
                    continue;
                var count = 0;
                foreach (var line in File.ReadLines(file))
                {
                    var code = line.TrimStart();
                    if (!code.StartsWith("//") && kDirectWrite.IsMatch(code))
                        count++;
                }
                if (count > 0)
                    found[path] = count;
            }

            var problems = new List<string>();
            foreach (var pair in found)
            {
                if (TryGetAllowed(pair.Key, out var allowed))
                {
                    if (pair.Value > allowed)
                        problems.Add($"{pair.Key}: {pair.Value - allowed} more write(s) past ChiselEditability than before");
                    else if (pair.Value < allowed)
                        problems.Add($"{pair.Key}: {allowed - pair.Value} fewer, lower its number here to {pair.Value}");
                } else
                    problems.Add($"{pair.Key}: {pair.Value} write(s) past ChiselEditability (use TryRecord or TryApply)");
            }
            foreach (var path in kAllowLists.SelectMany(list => list.Keys))
            {
                if (!found.ContainsKey(path))
                    problems.Add($"{path}: no longer writes past ChiselEditability, take it off the list");
            }
            Assert.That(problems, Is.Empty);
        }
    }
}
