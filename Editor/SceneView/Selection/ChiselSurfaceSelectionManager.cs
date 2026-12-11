using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Chisel.Core;
using Chisel.Components;
using Unity.Mathematics;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    // The brush faces of a set of generator surfaces, worked out again when the set changes or the generators made other
    // brushes
    sealed class GeneratorSurfaceFaces
    {
        public readonly HashSet<SurfaceReference> faces = new();
        bool surfacesChanged = true;
        bool brushesMayHaveChanged;
        uint madeOf;

        static readonly HashSet<ChiselGeneratorComponent> s_Seen       = new();
        static readonly List<ChiselGeneratorComponent>    s_Generators = new();
        static readonly List<SurfaceReference>            s_All        = new();

        public void SurfacesChanged()       { surfacesChanged = true; }
        public void BrushesMayHaveChanged() { brushesMayHaveChanged = true; }

        public HashSet<SurfaceReference> Of(HashSet<GeneratorSurface> surfaces)
        {
            if (!surfacesChanged && !brushesMayHaveChanged)
                return faces;
            foreach (var surface in surfaces)
            {
                if (surface.generator && s_Seen.Add(surface.generator))
                    s_Generators.Add(surface.generator);
            }
            s_Seen.Clear();
            uint hash = 1;
            foreach (var generator in s_Generators)
                hash = MadeOf(generator.TopTreeNode, hash);
            if (surfacesChanged || hash != madeOf)
            {
                faces.Clear();
                foreach (var generator in s_Generators)
                {
                    s_All.Clear();
                    if (!ChiselSurfaceSelectionManager.GetAllSurfaceReferences(generator, s_All))
                        continue;
                    foreach (var face in s_All)
                    {
                        if (surfaces.Contains(face.GeneratorSurface))
                            faces.Add(face);
                    }
                }
                s_All.Clear();
            }
            madeOf = hash;
            surfacesChanged = brushesMayHaveChanged = false;
            s_Generators.Clear();
            return faces;
        }

        // the brushes a node is made of, and their meshes: which faces they have, and which surface each one is
        static uint MadeOf(CSGTreeNode node, uint hash)
        {
            if (!node.Valid)
                return math.hash(new uint2(hash, 0));
            hash = math.hash(new uint3(hash, (uint)node.GetHashCode(), (uint)node.Type));
            if (node.Type == CSGNodeType.Brush)
                return math.hash(new uint2(hash, (uint)((CSGTreeBrush)node).BrushMesh.BrushMeshID));
            var count = node.Count;
            hash = math.hash(new uint2(hash, (uint)count));
            for (int c = 0; c < count; c++)
                hash = MadeOf(node[c], hash);
            return hash;
        }
    }

    [Serializable]
    public class ChiselSurfaceSelection : ISingletonData
    {
        // the generators' surfaces selected (not the brush faces picked: those are where they are now), kept in
        // selectedSurfacesArray, which Unity can save
        [NonSerialized]
        public HashSet<GeneratorSurface> selectedSurfaces = new();
        public GeneratorSurface[] selectedSurfacesArray;

        [NonSerialized]
        public HashSet<GeneratorSurface> hoverSurfaces = new();

        [NonSerialized]
        internal GeneratorSurfaceFaces selectedFaces = new();
        [NonSerialized]
        internal GeneratorSurfaceFaces hoverFaces = new();

        public void OnAfterDeserialize()
        {
            selectedSurfaces.Clear();
            if (selectedSurfacesArray != null)
                selectedSurfaces.AddRange(selectedSurfacesArray);
            selectedFaces.SurfacesChanged();
        }

        public void OnBeforeSerialize()
        {
            selectedSurfacesArray = selectedSurfaces.ToArray();
        }

        internal void Clean()
        {
            if (selectedSurfaces.RemoveWhere(surface => !surface.generator) > 0)
                selectedFaces.SurfacesChanged();
            if (hoverSurfaces.RemoveWhere(surface => !surface.generator) > 0)
                hoverFaces.SurfacesChanged();
            if (selectedSurfacesArray != null && Array.Exists(selectedSurfacesArray, surface => !surface.generator))
                selectedSurfacesArray = Array.FindAll(selectedSurfacesArray, surface => surface.generator);
        }
    }
    
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    /// <summary>
    /// The surfaces selected and hovered in the surface tools. A surface is a generator's (<see cref="GeneratorSurface"/>):
    /// picking any face of it selects all of them. <see cref="Selection"/> and <see cref="Hovered"/> are those faces.
    /// </summary>
    public class ChiselSurfaceSelectionManager : SingletonManager<ChiselSurfaceSelection, ChiselSurfaceSelectionManager>
    {
        public static Action SelectionChanged;
        public static Action HoverChanged;

        protected override void Initialize()
        {
            UnityEditor.Selection.selectionChanged -= OnSelectionChanged;
            UnityEditor.Selection.selectionChanged += OnSelectionChanged;
            UnityEditor.EditorTools.ToolManager.activeToolChanged -= OnActiveToolChanged;
            UnityEditor.EditorTools.ToolManager.activeToolChanged += OnActiveToolChanged;
            ChiselModelManager.Instance.PostUpdateModels -= OnPostUpdateModels;
            ChiselModelManager.Instance.PostUpdateModels += OnPostUpdateModels;
        }

        protected override void Shutdown()
        {
            UnityEditor.Selection.selectionChanged -= OnSelectionChanged;
            UnityEditor.EditorTools.ToolManager.activeToolChanged -= OnActiveToolChanged;
            ChiselModelManager.Instance.PostUpdateModels -= OnPostUpdateModels;
        }

        // the generators may have made other brushes
        static void OnPostUpdateModels()
        {
            Data.selectedFaces.BrushesMayHaveChanged();
            Data.hoverFaces.BrushesMayHaveChanged();
        }

        public static bool HaveSelection
        {
            get { return Data.selectedSurfaces.Count > 0; }
        }

        /// <summary>The brush faces of the surfaces selected; not to be changed</summary>
        public static HashSet<SurfaceReference> Selection 
        {
            get { return Data.selectedFaces.Of(Data.selectedSurfaces); }
        }

        /// <summary>The brush faces of the surfaces hovered; not to be changed</summary>
        public static HashSet<SurfaceReference> Hovered
        {
            get { return Data.hoverFaces.Of(Data.hoverSurfaces); }
        }

        /// <summary>The generators' surfaces selected; not to be changed</summary>
        public static HashSet<GeneratorSurface> SelectedSurfaces
        {
            get { return Data.selectedSurfaces; }
        }

        /// <summary>The generators' surfaces hovered; not to be changed</summary>
        public static HashSet<GeneratorSurface> HoveredSurfaces
        {
            get { return Data.hoverSurfaces; }
        }

        public static HashSet<ChiselNodeComponent> SelectedNodes 
        {
            get
            {
                var uniqueNodes = new HashSet<ChiselNodeComponent>();
                foreach (var selectedSurface in Data.selectedSurfaces)
                {
                    if (selectedSurface.generator)
                        uniqueNodes.Add(selectedSurface.generator);
                }
                return uniqueNodes;
            }
        }
        
        public static HashSet<GameObject> SelectedGameObjects
        {
            get
            {
                var uniqueNodes = new HashSet<GameObject>();
                foreach (var selectedSurface in Data.selectedSurfaces)
                {
                    if (selectedSurface.generator)
                        uniqueNodes.Add(selectedSurface.generator.gameObject);
                }
                return uniqueNodes;
            }
        }

        public static bool IsSelected(SurfaceReference surface)
        {
            return surface != null && Data.selectedSurfaces.Contains(surface.GeneratorSurface);
        }

        public static bool IsAnySelected(IEnumerable<SurfaceReference> selection)
        {
            foreach(var surface in selection)
            {
                if (IsSelected(surface))
                    return true;
            }
            return false;
        }

        /// <summary>One face of each surface selected, to change each surface once: <paramref name="preferred"/> for its
        /// own surface, of the others' the one with the highest <paramref name="preference"/>, and the first of those (by
        /// brush and polygon)</summary>
        internal static List<SurfaceReference> OneFacePerSurface(SurfaceReference preferred, Func<SurfaceReference, float> preference = null)
        {
            var chosen   = new Dictionary<GeneratorSurface, SurfaceReference>();
            var chosenBy = new Dictionary<GeneratorSurface, float>();
            foreach (var face in Selection)
            {
                var surface = face.GeneratorSurface;
                var by      = preference != null ? preference(face) : 0;
                if (chosen.TryGetValue(surface, out var other) && (by < chosenBy[surface] || (by == chosenBy[surface] && !Before(face, other))))
                    continue;
                chosen[surface]   = face;
                chosenBy[surface] = by;
            }
            if (preferred != null && chosen.ContainsKey(preferred.GeneratorSurface))
                chosen[preferred.GeneratorSurface] = preferred;
            return new List<SurfaceReference>(chosen.Values);
        }

        static bool Before(SurfaceReference a, SurfaceReference b)
        {
            var brushA = a.brush.NodeID.GetHashCode();
            var brushB = b.brush.NodeID.GetHashCode();
            return brushA != brushB ? brushA < brushB : a.surfaceIndex < b.surfaceIndex;
        }

        // the generators' surfaces the faces are of
        static HashSet<GeneratorSurface> SurfacesOf(IEnumerable<SurfaceReference> faces)
        {
            var surfaces = new HashSet<GeneratorSurface>();
            if (faces == null)
                return surfaces;
            foreach (var face in faces)
            {
                if (face != null && face.node)
                    surfaces.Add(face.GeneratorSurface);
            }
            return surfaces;
        }


        public static bool Hover(HashSet<SurfaceReference> surfaces)
        {
            if (!HoverInternal(SurfacesOf(surfaces)))
                return false;
            if (HoverChanged != null)
                HoverChanged.Invoke();
            return true;
        }

        public static bool Unhover(HashSet<SurfaceReference> surfaces)
        {
            if (!UnhoverInternal(SurfacesOf(surfaces)))
                return false;
            if (HoverChanged != null)
                HoverChanged.Invoke();
            return true;
        }

        public static bool UnhoverAll()
        {
            if (!UnhoverAllInternal())
                return false;
            if (HoverChanged != null)
                HoverChanged.Invoke();
            return true;
        }

        static bool HoverInternal(HashSet<GeneratorSurface> surfaces)
        {
            if (!Data.hoverSurfaces.AddRange(surfaces))
                return false;
            Data.hoverFaces.SurfacesChanged();
            return true;
        }
        
        static bool UnhoverInternal(HashSet<GeneratorSurface> surfaces)
        {
            if (!Data.hoverSurfaces.RemoveRange(surfaces))
                return false;
            Data.hoverFaces.SurfacesChanged();
            return true;
        }

        static bool UnhoverAllInternal()
        {
            if (Data.hoverSurfaces.Count == 0)
                return false;
            Data.hoverSurfaces.Clear();
            Data.hoverFaces.SurfacesChanged();
            return true;
        }


        public static bool Select(HashSet<SurfaceReference> surfaces)
        {
            if (!SelectInternal(SurfacesOf(surfaces)))
                return false;
			SelectionChanged?.Invoke();
			return true;
        }

        public static bool Deselect(HashSet<SurfaceReference> surfaces)
        {
            if (!DeselectInternal(SurfacesOf(surfaces)))
                return false;
			SelectionChanged?.Invoke();
			return true;
        }

        public static bool DeselectAll()
        {
            if (!DeselectAllInternal())
                return false;
			SelectionChanged?.Invoke();
			return true;
        }


        // record: an undo step of its own. Not when the surfaces only follow the selected objects: undoing the objects'
        // selection has them follow again, and a step of their own would have to be undone first (after making a
        // generator, before it goes)
        static bool SelectInternal(HashSet<GeneratorSurface> surfaces, bool record = true)
        {
            if (surfaces.Count == 0)
                return false;
            if (record)
                RecordUndo("Modified Surface Selection");
            if (!Data.selectedSurfaces.AddRange(surfaces))
                return false;
            Data.selectedFaces.SurfacesChanged();
            return true;
        }

        static bool DeselectInternal(HashSet<GeneratorSurface> surfaces, bool record = true)
        {
            if (surfaces.Count == 0)
                return false;
            if (record)
                RecordUndo("Modified Surface Selection");
            if (!Data.selectedSurfaces.RemoveRange(surfaces))
                return false;
            Data.selectedFaces.SurfacesChanged();
            return true;
        }

        static bool DeselectAllInternal(bool record = true)
        {
            if (Data.selectedSurfaces.Count == 0)
                return false;

            if (record)
                RecordUndo("Deselected All Surfaces");
            Data.selectedSurfaces.Clear();
            Data.selectedFaces.SurfacesChanged();
            return true;
        }
        

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool GetAllSurfaces(ChiselNodeComponent chiselNode, CSGTreeNode node, CSGTreeBrush? findBrush, List<SurfaceReference> surfaces)
        {
            switch (node.Type)
            {
                case CSGNodeType.Brush:  return GetAllSurfaces(chiselNode, (CSGTreeBrush)node,  findBrush, surfaces);
                case CSGNodeType.Branch: return GetAllSurfaces(chiselNode, (CSGTreeBranch)node, findBrush, surfaces);
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool GetAllSurfaces(ChiselNodeComponent chiselNode, CSGTreeBranch branch, CSGTreeBrush? findBrush, List<SurfaceReference> surfaces)
        {
            if (!branch.Valid)
                return false;

            // every child, not just up to the first one with surfaces: a generator's surfaces are on all its brushes
            var found = false;
            for (int i = 0; i < branch.Count; i++)
                found |= GetAllSurfaces(chiselNode, branch[i], findBrush, surfaces);
            return found;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool GetAllSurfaces(ChiselNodeComponent chiselNode, CSGTreeBrush brush, CSGTreeBrush? findBrush, List<SurfaceReference> surfaces)
        {
            if (!brush.Valid)
                return false;

            if (findBrush.HasValue && findBrush.Value != brush)
                return false;

            var brushMeshBlob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh.BrushMeshID);
            if (!brushMeshBlob.IsCreated)
                return false;

            ref var brushMesh = ref brushMeshBlob.Value;
            for (int i = 0; i < brushMesh.polygons.Length; i++)
            {
                var surfaceIndex = i;
                var descriptionIndex = brushMesh.polygons[i].descriptionIndex;
                //surfaces.Add(new SurfaceReference(this, brushContainerAsset, 0, 0, i, surfaceID));
                surfaces.Add(new SurfaceReference(chiselNode, descriptionIndex, brush, surfaceIndex));
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GetAllSurfaceReferences(ChiselNodeComponent chiselNode, CSGTreeBrush brush, List<SurfaceReference> surfaces)
        {
            if (!chiselNode || !chiselNode.TopTreeNode.Valid)
                return false;

            if (!GetAllSurfaces(chiselNode, chiselNode.TopTreeNode, brush, surfaces))
                return false;
            return surfaces.Count > 0;
        }


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GetAllSurfaceReferences(ChiselNodeComponent chiselNode, List<SurfaceReference> surfaces)
        {
            if (!chiselNode || !chiselNode.TopTreeNode.Valid)
                return false;

            if (!GetAllSurfaces(chiselNode, chiselNode.TopTreeNode, null, surfaces))
                return false;

            return surfaces.Count > 0;
        }

        readonly static List<SurfaceReference> s_TempSurfaces = new List<SurfaceReference>();

        // the surfaces a generator has faces of (not every one its definition has: some aren't used)
        static bool AllSurfacesOf(ChiselNodeComponent node, HashSet<GeneratorSurface> surfaces)
        {
            s_TempSurfaces.Clear();
            var found = GetAllSurfaceReferences(node, s_TempSurfaces);
            foreach (var face in s_TempSurfaces)
                surfaces.Add(face.GeneratorSurface);
            s_TempSurfaces.Clear();
            return found;
        }

        static void OnSelectionChanged() => FollowSelectedObjects(ChiselSurfaceTools.IsActive);

        static void OnActiveToolChanged()
        {
            if (ChiselSurfaceTools.IsActive)
                FollowSelectedObjects(wholeObjects: true);
            else
                DeselectWholeObjects();
        }

        /// <summary>
        /// Keeps the surfaces of the selected objects selected, and drops those of objects no longer selected. With
        /// <paramref name="wholeObjects"/> (a surface tool in use) a selected brush or generator without surfaces selected
        /// of its own has all of them selected. The selected objects are left as they are
        /// </summary>
        internal static void FollowSelectedObjects(bool wholeObjects)
        {
            var gameObjects			= new HashSet<GameObject>(UnityEditor.Selection.gameObjects);
            var usedGameObjects		= new HashSet<GameObject>();
            var newSelectedSurfaces = new HashSet<GeneratorSurface>();
            foreach(var selection in Data.selectedSurfaces)
            {
                if (!selection.generator)
                    continue;
                var gameObject = selection.generator.gameObject;
                if (!gameObject ||
                    !gameObjects.Contains(gameObject))
                    continue;
                newSelectedSurfaces.Add(selection);
                usedGameObjects.Add(gameObject);
            }

            if (wholeObjects)
            {
                foreach(var gameObject in gameObjects)
                {
                    if (usedGameObjects.Contains(gameObject))
                        continue;

                    var chiselNode = gameObject.GetComponent<ChiselNodeComponent>();
                    if (chiselNode == null || !(chiselNode is ChiselGeneratorComponent))
                        continue;

                    // it may not have its brushes yet
                    AllSurfacesOf(chiselNode, newSelectedSurfaces);
                }
            }
            if (newSelectedSurfaces.SetEquals(Data.selectedSurfaces))
                return;
            DeselectAllInternal(record: false);
            SelectInternal(newSelectedSurfaces, record: false);
            SelectionChanged?.Invoke();
        }

        /// <summary>Deselects the surfaces of every object that has all of them selected: an object selected as a whole</summary>
        internal static void DeselectWholeObjects()
        {
            var whole = new HashSet<GeneratorSurface>();
            var all   = new HashSet<GeneratorSurface>();
            foreach (var node in SelectedNodes)
            {
                all.Clear();
                if (AllSurfacesOf(node, all) && Data.selectedSurfaces.IsSupersetOf(all))
                    whole.UnionWith(all);
            }
            // they only followed the selected objects into the surface tool
            if (DeselectInternal(whole, record: false))
                SelectionChanged?.Invoke();
        }

        public static bool UpdateSelection(SelectionType selectionType, HashSet<SurfaceReference> surfaces)
        {
            bool modified = false;
            if (selectionType == SelectionType.Replace)
            {
                modified = DeselectAllInternal();
            }
            
            if (surfaces != null)
            { 
                if (selectionType == SelectionType.Subtractive)
                    modified = DeselectInternal(SurfacesOf(surfaces)) || modified;
                else
                    modified = SelectInternal(SurfacesOf(surfaces)) || modified;
            }

            UnityEditor.Selection.selectionChanged -= OnSelectionChanged;

            if (SelectedGameObjects.Count == 0)
            {
                // To prevent the EditorTool from exiting the moment we deselect all surfaces, we leave one object 'selected'
                var selected = UnityEditor.Selection.GetFiltered<ChiselNodeComponent>(SelectionMode.Deep | SelectionMode.Editable);
                if (selected.Length > 0)
                {
                    UnityEditor.Selection.activeObject = selected[0];
                } 
            } else
                UnityEditor.Selection.objects = SelectedGameObjects.ToArray();

            UnityEditor.Selection.selectionChanged += OnSelectionChanged;
            if (modified && SelectionChanged != null)
                SelectionChanged.Invoke();
            return modified;
        }

        // Hack to ensure we don't have objects that have been removed
        internal static void Clean()
        {
            Data.Clean();
        }

        public static bool SetHovering(SelectionType selectionType, HashSet<SurfaceReference> surfaces)
        {
            bool modified;
            if (surfaces != null)
            {
                var hovered = SurfacesOf(surfaces);
                switch (selectionType)
                {
                    default:
                    {
                        modified = Data.hoverSurfaces.Set(hovered);
                        break;
                    }
                    case SelectionType.Subtractive:
                    {
                        modified = Data.hoverSurfaces.SetCommon(hovered, Data.selectedSurfaces);
                        break;
                    }
                }
                if (modified)
                    Data.hoverFaces.SurfacesChanged();
            } else
                modified = UnhoverAllInternal();

            if (modified && HoverChanged != null)
                HoverChanged.Invoke();
            return modified;
        }
    }

}
