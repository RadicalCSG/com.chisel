using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The parts of the selected generators (their surfaces by name: tread, riser, step nose...) and the material each
    // has, under a row for all of them (or the surfaces selected on their own); a material is put on a row by dropping
    // it there, or picked with the row selected
    public sealed partial class ChiselSurfaceBrowserWindow
    {
        public struct Part
        {
            public int      index;      // the generator's surface
            public string   name;
            public Material material;   // null: the parts' materials differ between the generators
            public bool     mixed;
        }

        /// <summary>The selected generators</summary>
        static List<ChiselGeneratorComponent> SelectedGenerators()
        {
            var generators = new List<ChiselGeneratorComponent>();
            foreach (var gameObject in Selection.gameObjects)
            {
                if (gameObject != null && gameObject.TryGetComponent<ChiselGeneratorComponent>(out var generator) && !generators.Contains(generator))
                    generators.Add(generator);
            }
            return generators;
        }

        /// <summary>
        /// The parts the generators have: their used surfaces, by name, in order. With several generators, the parts of
        /// the first that the others have too (the same surface, the same name), and whether their materials differ
        /// </summary>
        public static List<Part> PartsOf(IReadOnlyList<ChiselGeneratorComponent> generators)
        {
            var parts = new List<Part>();
            if (generators == null || generators.Count == 0 || generators[0] == null)
                return parts;
            var first = generators[0];
            var surfaces = first.SurfaceDefinition?.surfaces;
            if (surfaces == null)
                return parts;
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (!first.IsSurfaceListed(i))
                    continue;
                var name = ChiselGeneratorMaterialPreset.PartName(first, i);
                var part = new Part { index = i, name = name, material = surfaces[i]?.RenderMaterial };
                var shared = true;
                for (int g = 1; g < generators.Count && shared; g++)
                {
                    var other = generators[g];
                    var otherSurfaces = other != null ? other.SurfaceDefinition?.surfaces : null;
                    if (otherSurfaces == null || i >= otherSurfaces.Length || !other.IsSurfaceListed(i) ||
                        (other.GetSurfaceName(i) ?? string.Empty) != (first.GetSurfaceName(i) ?? string.Empty))
                        shared = false;
                    else if (otherSurfaces[i]?.RenderMaterial != part.material)
                        part.mixed = true;
                }
                if (!shared)
                    continue;
                if (part.mixed)
                    part.material = null;
                parts.Add(part);
            }
            return parts;
        }

        // the part clicked last; -1 for the row above the parts (All, or Selected surfaces), which a material picked
        // then goes on
        [SerializeField] int selectedPart = -1;

        /// <summary>Whether the selected surfaces stand for the generators as a whole: none are selected, or all of theirs
        /// are, as selecting a generator selects all its surfaces</summary>
        public static bool SelectsAll(IReadOnlyList<ChiselGeneratorComponent> generators, HashSet<SurfaceReference> selected)
        {
            if (selected == null || selected.Count == 0)
                return true;
            var all   = new List<SurfaceReference>();
            var count = 0;
            foreach (var generator in generators)
            {
                all.Clear();
                if (!ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, all))
                    continue;
                foreach (var surface in all)
                {
                    if (!selected.Contains(surface))
                        return false;
                    count++;
                }
            }
            return count == selected.Count;
        }

        /// <summary>The row above the parts: every side of the generators, or only the surfaces selected</summary>
        public static string TopRowName(bool all) => all ? "All" : "Selected surfaces";

        // the surfaces selected before a part was clicked: a part clicked selects its own surfaces (for the tools to show
        // them), and those selected before are selected again back on the row above
        HashSet<SurfaceReference> surfacesBeforePart;
        static readonly HashSet<SurfaceReference> s_NoSurfaces = new();

        /// <summary>The surfaces selected of one's own: while a part clicked has its surfaces selected, the ones selected
        /// before it was</summary>
        HashSet<SurfaceReference> OwnSurfaceSelection(IReadOnlyList<ChiselGeneratorComponent> generators)
        {
            var selection = ChiselSurfaceSelectionManager.Selection;
            if (selectedPart < 0 || !selection.SetEquals(SurfacesOfPart(generators, selectedPart)))
                return selection;
            return surfacesBeforePart ?? s_NoSurfaces;
        }

        /// <summary>Whether the row above the parts stands for every side of the generators (All)</summary>
        internal bool TopRowIsAll(IReadOnlyList<ChiselGeneratorComponent> generators)
        {
            return SelectsAll(generators, OwnSurfaceSelection(generators));
        }

        /// <summary>Puts a material on every surface of each generator, undoably; on none when one of them is locked</summary>
        public static void ApplyToAllParts(IReadOnlyList<ChiselGeneratorComponent> generators, Material material)
        {
            if (material == null || generators == null)
                return;
            var changed = new List<Object>();
            foreach (var generator in generators)
            {
                if (generator != null && generator.SurfaceDefinition?.surfaces != null)
                    changed.Add(generator);
            }
            if (changed.Count > 0 && !ChiselLockGUI.TryRecord(changed.ToArray(), "Apply Material To All Parts"))
                return;
            foreach (ChiselGeneratorComponent generator in changed)
            {
                foreach (var surface in generator.SurfaceDefinition.surfaces)
                {
                    if (surface != null)
                        surface.RenderMaterial = material;
                }
                generator.SetDirty();
                EditorUtility.SetDirty(generator);
            }
            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(material));
            ChiselSceneMaterialUsage.SetDirty();
        }

        /// <summary>With the row above the parts selected and the generators selected as a whole, puts a material on every
        /// side of them; false otherwise</summary>
        bool ApplyToAllOfSelected(Material material)
        {
            if (material == null || selectedPart >= 0)
                return false;
            var generators = SelectedGenerators();
            if (generators.Count == 0 || !SelectsAll(generators, ChiselSurfaceSelectionManager.Selection))
                return false;
            ApplyToAllParts(generators, material);
            MarkDirty();
            return true;
        }

        // the material the top row's surfaces share; null and mixed when they differ
        static Material TopRowMaterial(List<Part> parts, bool all, HashSet<SurfaceReference> ownSelection, out bool mixed)
        {
            mixed = false;
            Material shared = null;
            var first = true;
            if (all)
            {
                foreach (var part in parts)
                {
                    if (part.mixed || (!first && part.material != shared))
                    {
                        mixed = true;
                        return null;
                    }
                    shared = part.material;
                    first  = false;
                }
                return shared;
            }
            foreach (var surface in ownSelection)
            {
                var material = surface.RenderMaterial;
                if (!first && material != shared)
                {
                    mixed = true;
                    return null;
                }
                shared = material;
                first  = false;
            }
            return shared;
        }

        /// <summary>The parts the selected surfaces are of: those of the generators' surfaces that are selected</summary>
        public static HashSet<int> PartsOfSurfaces(IReadOnlyList<ChiselGeneratorComponent> generators, IEnumerable<SurfaceReference> surfaces)
        {
            var parts = new HashSet<int>();
            if (generators == null || surfaces == null)
                return parts;
            foreach (var surface in surfaces)
            {
                if (surface?.node == null)
                    continue;
                foreach (var generator in generators)
                {
                    // the generator's surface (its part) is the description, not the brush's polygon
                    if (surface.node == generator)
                    {
                        parts.Add(surface.descriptionIndex);
                        break;
                    }
                }
            }
            return parts;
        }

        /// <summary>Every surface of a part, on every brush of each generator that has it</summary>
        public static HashSet<SurfaceReference> SurfacesOfPart(IReadOnlyList<ChiselGeneratorComponent> generators, int partIndex)
        {
            var result = new HashSet<SurfaceReference>();
            var all = new List<SurfaceReference>();
            foreach (var generator in generators)
            {
                all.Clear();
                if (!ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, all))
                    continue;
                foreach (var surface in all)
                {
                    if (surface.descriptionIndex == partIndex)
                        result.Add(surface);
                }
            }
            return result;
        }

        /// <summary>The part clicked, when the selected generators still have it</summary>
        Part? SelectedPart(List<Part> parts)
        {
            foreach (var part in parts)
            {
                if (part.index == selectedPart)
                    return part;
            }
            return null;
        }

        /// <summary>Puts a material on the part clicked, of the selected generators; false when no part is selected</summary>
        bool ApplyToSelectedPart(Material material)
        {
            if (material == null || selectedPart < 0)
                return false;
            var generators = SelectedGenerators();
            if (SelectedPart(PartsOf(generators)) is not Part part || (!part.mixed && part.material == material))
                return false;
            ApplyToPart(generators, part.index, material);
            MarkDirty();
            return true;
        }

        /// <summary>Puts a material on a part (a surface) of each generator, undoably; on none when one of them is locked</summary>
        public static void ApplyToPart(IReadOnlyList<ChiselGeneratorComponent> generators, int surfaceIndex, Material material)
        {
            if (material == null || generators == null)
                return;
            var changed = new List<Object>();
            foreach (var generator in generators)
            {
                if (generator != null)
                    changed.Add(generator);
            }
            if (changed.Count > 0 && !ChiselLockGUI.TryRecord(changed.ToArray(), "Apply Material To Part"))
                return;
            foreach (var generator in generators)
            {
                var surfaces = generator != null ? generator.SurfaceDefinition?.surfaces : null;
                if (surfaces == null || surfaceIndex < 0 || surfaceIndex >= surfaces.Length || surfaces[surfaceIndex] == null)
                    continue;
                surfaces[surfaceIndex].RenderMaterial = material;
                // rebuilt, so the scene shows it
                generator.SetDirty();
                EditorUtility.SetDirty(generator);
            }
            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(material));
            ChiselSceneMaterialUsage.SetDirty();
        }

        // no generator selected any more: no part either
        void NoPartsGUI()
        {
            if (selectedPart >= 0)
                DeselectPart();
            partsFocused = false;
        }

        // the parts of the selected generators, in a section of the sidebar of their own: the title and the row above
        // the parts stay, the parts scroll between them and the preset button
        void PartsGUI(Rect rect, List<ChiselGeneratorComponent> generators, List<Part> parts)
        {
            GUILayout.BeginArea(rect);
            GUILayout.Space(kPartsTopSpace);
            var title = generators.Count == 1 ? generators[0].name : $"{generators.Count} generators";
            GUI.Label(GUILayoutUtility.GetRect(0, kPartsTitleHeight, GUILayout.ExpandWidth(true)),
                      new GUIContent("PARTS OF " + title.ToUpperInvariant(), "Drop a material on a part to put it there"), EditorStyles.miniBoldLabel);
            var evt = Event.current;
            var selection = ChiselSurfaceSelectionManager.Selection;

            // above the parts: every side, or the surfaces selected on their own; a material picked goes there
            var ownSelection = OwnSurfaceSelection(generators);
            var all = SelectsAll(generators, ownSelection);
            var topMaterial = TopRowMaterial(parts, all, ownSelection, out var topMixed);
            var topRowEvent = RowGUI(TopRowName(all), topMaterial, topMixed, selectedPart < 0, false, 0, out var topUnderMouse);
            if (topUnderMouse)
            {
                partUnderMouse       = kTopRow;
                generatorsUnderMouse = generators;
            }
            switch (topRowEvent)
            {
                case RowEvent.Clicked:   SelectTopRow(generators, topMaterial); break;
                case RowEvent.Dropped:
                {
                    var material = (Material)DragAndDrop.objectReferences[0];
                    if (all) ApplyToAllParts(generators, material);
                    else     ApplyTo(material, ownSelection);
                    MarkDirty();
                    break;
                }
            }

            // the parts the surfaces selected in the scene are of, lighter than the one clicked
            var presetButton = ChiselGeneratorMaterialPresets.HavePresets(generators);
            var view = Mathf.Max(0, rect.height - PartsContentHeight(0, presetButton));
            var inScene = PartsOfSurfaces(generators, selection);
            partsScroll = EditorGUILayout.BeginScrollView(partsScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none, GUILayout.Height(view));
            // rows scrolled out of view take no clicks or drops
            rowsVisible = new Rect(float.MinValue / 2, partsScroll.y, float.MaxValue, view);
            foreach (var part in parts)
            {
                var rowEvent = RowGUI(part.name, part.material, part.mixed, part.index == selectedPart, inScene.Contains(part.index), kPartIndent, out var underMouse);
                if (underMouse)
                {
                    partUnderMouse       = part.index;
                    generatorsUnderMouse = generators;
                }
                switch (rowEvent)
                {
                    // selected (again: back to the row above)
                    case RowEvent.Clicked:
                        if (selectedPart == part.index) SelectTopRow(generators, topMaterial);
                        else                            SelectPart(generators, part);
                        break;
                    case RowEvent.Dropped:
                        ApplyToPart(generators, part.index, (Material)DragAndDrop.objectReferences[0]);
                        MarkDirty();
                        break;
                }
            }
            rowsVisible = kAllVisible;
            EditorGUILayout.EndScrollView();
            if (presetButton)
                PresetButtonGUI(generators);

            // up and down go through the rows while the list has the keys, the one selected scrolled into view
            if (partsFocused && evt.type == EventType.KeyDown && !EditorGUIUtility.editingTextField &&
                (evt.keyCode == KeyCode.UpArrow || evt.keyCode == KeyCode.DownArrow))
            {
                var at   = parts.FindIndex(part => part.index == selectedPart);
                var next = Mathf.Clamp(at + (evt.keyCode == KeyCode.DownArrow ? 1 : -1), -1, parts.Count - 1);
                if (next < 0) SelectTopRow(generators, topMaterial);
                else          SelectPart(generators, parts[next]);
                partsScroll.y = ScrolledTo(partsScroll.y, Mathf.Max(0, next), view);
                evt.Use();
            }
            GUILayout.EndArea();
        }

        internal const float kPartRowHeight     = 20;
        const float kPartsTopSpace              = 6;
        const float kPartsTitleHeight           = 18;

        /// <summary>Where the first part's row starts in the window, scrolled to the top: under the toolbar, the parts'
        /// title and the row above the parts</summary>
        internal static float FirstPartRowY => ToolbarHeight + kPartsTopSpace + kPartsTitleHeight + kPartRowHeight;
        const float kPresetButtonHeight         = 20;
        const float kPresetButtonSpace          = 4;

        Vector2 partsScroll;
        static readonly Rect kAllVisible = new Rect(float.MinValue / 2, float.MinValue / 2, float.MaxValue, float.MaxValue);
        Rect    rowsVisible = kAllVisible;

        /// <summary>How tall the parts' section is with all its rows shown: its title, the row above the parts, the
        /// parts, and the preset button when there is one</summary>
        internal static float PartsContentHeight(int parts, bool presetButton)
        {
            return kPartsTopSpace + kPartsTitleHeight + (1 + parts) * kPartRowHeight +
                   (presetButton ? kPresetButtonSpace * 2 + kPresetButtonHeight : 0);
        }

        /// <summary>Where the list scrolls to so that a row is in view: as it is when the row is, else just far enough</summary>
        internal static float ScrolledTo(float scroll, int row, float view)
        {
            var top = row * kPartRowHeight;
            if (top < scroll)
                return top;
            if (top + kPartRowHeight > scroll + view)
                return top + kPartRowHeight - view;
            return scroll;
        }

        const float kPartIndent = 12;
        const float kNameMaterialGap = 6;

        /// <summary>A row's name gets the width it needs (up to the row's end), the material's name the rest after it</summary>
        internal static Rect NameAndMaterialRects(ref Rect nameRect, float rowEnd, float nameWidth)
        {
            nameRect.width = Mathf.Max(0, Mathf.Min(nameWidth, rowEnd - nameRect.x));
            var materialX = nameRect.xMax + kNameMaterialGap;
            return new Rect(materialX, nameRect.y, Mathf.Max(0, rowEnd - materialX), nameRect.height);
        }

        enum RowEvent { None, Clicked, Dropped }

        // one row of the list: the material's thumbnail, the name, and the material's name
        RowEvent RowGUI(string name, Material material, bool mixed, bool selected, bool inScene, float indent) =>
            RowGUI(name, material, mixed, selected, inScene, indent, out _);

        RowEvent RowGUI(string name, Material material, bool mixed, bool selected, bool inScene, float indent, out bool hovering)
        {
            var evt = Event.current;
            var rect = GUILayoutUtility.GetRect(0, kPartRowHeight, GUILayout.ExpandWidth(true));
            // while laid out the row has no place yet
            hovering = evt.type != EventType.Layout && rect.Contains(evt.mousePosition) && rowsVisible.Contains(evt.mousePosition);
            var dragged = hovering && DragAndDrop.objectReferences.Length == 1 && DragAndDrop.objectReferences[0] is Material;
            if (evt.type == EventType.Repaint)
            {
                if (selected)
                    EditorGUI.DrawRect(rect, ChiselEditorColors.Selection(0.5f));
                else if (inScene)
                    EditorGUI.DrawRect(rect, ChiselEditorColors.Selection(0.22f));
                if (dragged)
                    EditorGUI.DrawRect(rect, ChiselEditorColors.Selection(0.35f));
            }

            // the material itself, as in the grid: its preview, or a decal's image flat
            var thumb = new Rect(rect.x + 6 + indent, rect.y + 2, 16, 16);
            if (evt.type is EventType.Layout or EventType.Repaint && material != null)
            {
                if (ChiselSurfaceBrowserDecals.IsDecal(material))
                    DrawImage(thumb, material, 0);
                else
                {
                    // never the generic material icon: nothing until the preview has loaded
                    var sheetTexture = ChiselMaterialThumbnail.IsSheet(material) ? ChiselTextureScale.MainTextureOf(material) : null;
                    if (sheetTexture == null && evt.type == EventType.Layout)
                        previews.Ask(material);
                    var preview = sheetTexture != null ? sheetTexture : previews.Of(material);
                    if (preview != null)
                        GUI.DrawTexture(thumb, preview, ScaleMode.ScaleToFit);
                    if (sheetTexture == null && (previews.IsBehind || AssetPreview.IsLoadingAssetPreview(material.GetEntityId())))
                        Repaint();
                }
            }
            // the name as wide as it is, the material's name in what's left
            var materialName = mixed ? "(mixed)" : material != null ? material.name : "(none)";
            var nameRect = new Rect(thumb.xMax + 4, rect.y, 0, rect.height);
            var materialRect = NameAndMaterialRects(ref nameRect, rect.xMax - 4, EditorStyles.label.CalcSize(new GUIContent(name)).x);
            GUI.Label(nameRect, name);
            GUI.Label(materialRect, new GUIContent(materialName, "Its material: " + materialName),
                      new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip });

            switch (evt.type)
            {
                case EventType.DragUpdated when dragged:
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    evt.Use();
                    return RowEvent.None;
                case EventType.DragPerform when dragged:
                    DragAndDrop.AcceptDrag();
                    evt.Use();
                    return RowEvent.Dropped;
                case EventType.MouseDown when evt.button == 0 && hovering:
                    // the list takes the keys
                    partsFocused = true;
                    GUIUtility.keyboardControl = 0;
                    evt.Use();
                    return RowEvent.Clicked;
            }
            return RowEvent.None;
        }

        // the row above the parts selected: with a part selected before, the surfaces selected before it are again
        internal void SelectTopRow(IReadOnlyList<ChiselGeneratorComponent> generators, Material material)
        {
            if (selectedPart >= 0)
                ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>(OwnSurfaceSelection(generators)));
            DeselectPart();
            if (material != null)
                Select(ChiselSurfaceBrowserPrefs.ItemOf(material));
        }

        // the parts as they are saved as a new preset; a preset is put on them by picking it in the presets' mode
        void PresetButtonGUI(List<ChiselGeneratorComponent> generators)
        {
            var rect = GUILayoutUtility.GetRect(0, kPresetButtonHeight + kPresetButtonSpace * 2, GUILayout.ExpandWidth(true));
            rect = new Rect(rect.x + 4, rect.y + kPresetButtonSpace, rect.width - 8, kPresetButtonHeight);
            using (new EditorGUI.DisabledScope(generators.Count != 1))
            {
                var tooltip = generators.Count == 1 ? "Save the materials of its parts as a new preset"
                                                    : "Select one generator to save its materials as a preset";
                if (GUI.Button(rect, new GUIContent("Save as Preset", tooltip), EditorStyles.miniButton))
                {
                    NewPreset(generators[0]);
                    GUIUtility.ExitGUI();
                }
            }
        }

        // the list of parts has the arrow keys (after a part was clicked), not the grid
        bool partsFocused;

        // a part selected: all its surfaces selected in the scene (shown in any tool), its material in the grid
        internal void SelectPart(IReadOnlyList<ChiselGeneratorComponent> generators, Part part)
        {
            surfacesBeforePart = new HashSet<SurfaceReference>(OwnSurfaceSelection(generators));
            selectedPart = part.index;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, SurfacesOfPart(generators, part.index));
            UpdatePartHighlight();
            if (part.material != null)
                Select(ChiselSurfaceBrowserPrefs.ItemOf(part.material));
            Repaint();
        }

        void DeselectPart()
        {
            selectedPart = -1;
            surfacesBeforePart = null;
            UpdatePartHighlight();
            Repaint();
        }

        /// <summary>The row above the parts, as a row under the mouse</summary>
        internal const int kTopRow = -2;

        // the row under the mouse (a part, kTopRow, or -1 for none), its surfaces highlighted in the scene
        int hoveredPart = -1;

        // the row found under the mouse as the window handled an event, and of which generators
        int partUnderMouse = -1;
        IReadOnlyList<ChiselGeneratorComponent> generatorsUnderMouse;

        /// <summary>A row under the mouse has the surfaces it stands for highlighted in the scene, in every tool: a
        /// part's, or the row above the parts' (kTopRow); -1 for none</summary>
        internal void HoverPart(IReadOnlyList<ChiselGeneratorComponent> generators, int partIndex)
        {
            if (generators == null || generators.Count == 0)
                partIndex = -1;
            if (partIndex == hoveredPart)
                return;
            hoveredPart = partIndex;
            ChiselOutlineRenderer.HighlightSurfaces(partIndex != -1 ? SurfacesOfRow(generators, partIndex) : null);
        }

        // the generators' surfaces a row stands for: a part's; above the parts every surface of the generators (All),
        // or the surfaces selected on their own
        HashSet<GeneratorSurface> SurfacesOfRow(IReadOnlyList<ChiselGeneratorComponent> generators, int row)
        {
            IEnumerable<SurfaceReference> faces;
            if (row != kTopRow)
                faces = SurfacesOfPart(generators, row);
            else if (TopRowIsAll(generators))
            {
                var all = new List<SurfaceReference>();
                foreach (var generator in generators)
                    ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, all);
                faces = all;
            } else
                faces = OwnSurfaceSelection(generators);
            var surfaces = new HashSet<GeneratorSurface>();
            foreach (var face in faces)
                surfaces.Add(face.GeneratorSurface);
            return surfaces;
        }

        void UnhoverPart() { HoverPart(null, -1); }

        // the mouse moved, or a drag moved, over the window: the part under it now is hovered; the mouse left it: none is
        void HoverPartUnderMouse(EventType eventType)
        {
            switch (eventType)
            {
                case EventType.MouseMove:
                case EventType.DragUpdated:
                    HoverPart(generatorsUnderMouse, partUnderMouse);
                    break;
                case EventType.MouseLeaveWindow:
                    UnhoverPart();
                    break;
            }
        }

        // the part's surfaces show in any tool while a part is selected and the browser has focus
        void UpdatePartHighlight()
        {
            ChiselOutlineRenderer.ShowSelectedSurfaces = selectedPart >= 0 && hasFocus;
        }

        void OnLostFocus()
        {
            UpdatePartHighlight();
            dropTextFocus = true;
            Repaint();
        }

        // the material's menu: put it on a part of the selected generators
        void AddPartsMenu(GenericMenu menu, Material material)
        {
            var generators = SelectedGenerators();
            var parts = PartsOf(generators);
            if (parts.Count == 0 || ChiselSurfaceBrowserDecals.IsDecal(material))
                return;
            foreach (var part in parts)
            {
                var index = part.index;
                menu.AddItem(new GUIContent("Apply to Part/" + part.name), !part.mixed && part.material == material,
                             () => { ApplyToPart(generators, index, material); MarkDirty(); });
            }
        }
    }
}
