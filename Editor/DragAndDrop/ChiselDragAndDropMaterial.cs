using System.Collections.Generic;
using System.Linq;
using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.Pool;

namespace Chisel.Editors
{
    public sealed class ChiselDragAndDropMaterial : IChiselDragAndDropOperation
    {
        public ChiselDragAndDropMaterial(Material dragMaterial)
        {
            Undo.IncrementCurrentGroup();
            this.dragMaterial = dragMaterial;
        }

        Material			    dragMaterial			= null;

        SurfaceReference[]      prevSurfaceReferences   = null;
        Material[]			    prevMaterials			= null;

        ChiselNodeComponent[]            prevNodes	            = null;

        public static IChiselDragAndDropOperation AcceptDrag()
        {
            // Sometimes this method gets randomly called due to unity weirdness when we're not actually drag & dropping
            if (DragAndDrop.objectReferences == null ||
                DragAndDrop.objectReferences.Length == 0)
                return null;

            var dragMaterial = DragAndDrop.objectReferences[0] as Material;
            if (!dragMaterial)
                return null;

            return new ChiselDragAndDropMaterial(dragMaterial);
        }

        internal void UndoPrevSurfaceReference()
        {
            if (prevSurfaceReferences == null)
                return;

            for (int i = 0; i < prevSurfaceReferences.Length; i++)
                prevSurfaceReferences[i].RenderMaterial = prevMaterials[i];

            prevMaterials = null;
            prevSurfaceReferences = null;
            prevNodes = null;
        }


        internal void ApplyMaterialToSurface(SurfaceReference[] surfaceReferences)
        {
            if (surfaceReferences == null ||
                surfaceReferences.Length == 0)
                return;

            if (prevSurfaceReferences == null ||
                prevSurfaceReferences.Length != surfaceReferences.Length)
            {
                prevMaterials           = new Material[surfaceReferences.Length];
                prevSurfaceReferences   = new SurfaceReference[surfaceReferences.Length];
            }

            var tempNodes = HashSetPool<ChiselNodeComponent>.Get();
            try
            {
                // every material is read before any is changed: surfaces can share one (a generator's surfaces made
                // from one surface of its definition), and a later one would read the dragged material as its own
                for (int i = 0; i < surfaceReferences.Length; i++)
                {
                    tempNodes.Add(surfaceReferences[i].node);
                    prevMaterials[i] = surfaceReferences[i].RenderMaterial;
                    prevSurfaceReferences[i] = surfaceReferences[i];
                }
                for (int i = 0; i < surfaceReferences.Length; i++)
                    surfaceReferences[i].RenderMaterial = dragMaterial;
                prevNodes = tempNodes.ToArray();
            }
            finally
            {
                HashSetPool<ChiselNodeComponent>.Release(tempNodes);
            }
        }

        static bool Equals(SurfaceReference[] surfacesA, SurfaceReference[] surfacesB)
        {
            if (surfacesA == null)
            {
                if (surfacesB == null)
                    return true;
                return false;
            }
            if (surfacesB == null)
                return false;

            if (surfacesA.Length != surfacesB.Length)
                return false;

            for (int i = 0; i < surfacesA.Length; i++)
            {
                if (surfacesA[i] != surfacesB[i])
                    return false;
            }
            return true;
        }

        /// <summary>
        /// What a dragged material goes on, of the brush or generator under the mouse (<paramref name="objectSurfaces"/>):
        /// the surface under the mouse, or all the selected surfaces when it's one of them. Inverted (the action key held),
        /// every surface of the object but those. With shift, every surface of the object. Surfaces of locked objects
        /// are left out (<see cref="ChiselEditability"/>)
        /// </summary>
        internal static SurfaceReference[] Targets(List<SurfaceReference> objectSurfaces, SurfaceReference hovered, bool shift,
                                                   bool inverted, HashSet<SurfaceReference> selection)
        {
            var targets = AllTargets(objectSurfaces, hovered, shift, inverted, selection);
            var editable = 0;
            foreach (var target in targets)
            {
                if (!ChiselEditability.IsLocked(target.node))
                    targets[editable++] = target;
            }
            if (editable < targets.Length)
                System.Array.Resize(ref targets, editable);
            return targets;
        }

        static SurfaceReference[] AllTargets(List<SurfaceReference> objectSurfaces, SurfaceReference hovered, bool shift,
                                             bool inverted, HashSet<SurfaceReference> selection)
        {
            if (hovered == null)
                return System.Array.Empty<SurfaceReference>();
            if (shift)
                return objectSurfaces.ToArray();
            var targets = selection != null && selection.Contains(hovered)
                        ? new HashSet<SurfaceReference>(selection) { hovered }
                        : new HashSet<SurfaceReference> { hovered };
            if (!inverted)
                return targets.ToArray();
            // by the generators' surfaces: a material is on all the faces of one
            var left = new HashSet<GeneratorSurface>();
            foreach (var target in targets)
                left.Add(target.GeneratorSurface);
            var others = new List<SurfaceReference>(objectSurfaces.Count);
            foreach (var surface in objectSurfaces)
            {
                if (!left.Contains(surface.GeneratorSurface))
                    others.Add(surface);
            }
            return others.ToArray();
        }

        public void UpdateDrag()
        {
            var evt   = Event.current;
            var found = ListPool<SurfaceReference>.Get();
            try
            {
                // every surface of the object under the mouse, to choose from
                ChiselClickSelectionManager.FindSurfaceReferences(evt.mousePosition, true, found, out _, out var hovered);
                var inverted = Application.platform == RuntimePlatform.OSXEditor ? evt.command : evt.control;
                var surfaceReferences = Targets(found, hovered, evt.shift, inverted, ChiselSurfaceSelectionManager.Selection);
                if (Equals(prevSurfaceReferences, surfaceReferences))
                    return;
                UndoPrevSurfaceReference();
                ApplyMaterialToSurface(surfaceReferences);
            }
            finally
            {
                ListPool<SurfaceReference>.Release(found);
            }
        }

        public void PerformDrag()
        {
            var surfaceReferences = prevSurfaceReferences;
            var nodes             = prevNodes;
            UndoPrevSurfaceReference();
            if (nodes == null || nodes.Length == 0)
                return;
            if (!ChiselLockGUI.TryRecord(nodes, "Drag & drop material"))
                return;
            ApplyMaterialToSurface(surfaceReferences);
            Undo.CollapseUndoOperations(Undo.GetCurrentGroup());
            Undo.FlushUndoRecordObjects();
        }

        public void CancelDrag()
        {
            Undo.RevertAllInCurrentGroup();
            UndoPrevSurfaceReference();
        }
    }
}
