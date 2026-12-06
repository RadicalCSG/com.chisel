using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // What the clip tool keeps of the brushes it cuts, by the side of its plane (in front is the side its normal points to)
    public enum ChiselClipMode { KeepBehind, KeepInFront, Split }

    // Cuts brushes with a plane in the world, undoably
    static class ChiselBrushClip
    {
        internal const string kUndoName = "Clip brushes";

        /// <summary>The brushes cut by the plane as the mode says; the brushes left afterwards, the halves split off
        /// included. A brush wholly on the side that is removed is destroyed, one wholly on the side that is kept is left
        /// as it was; the face a cut makes gets the active material.</summary>
        public static List<ChiselBrushComponent> Apply(IEnumerable<ChiselBrushComponent> brushes, Plane worldPlane, ChiselClipMode mode)
        {
            var left = new List<ChiselBrushComponent>();
            foreach (var brush in brushes)
            {
                if (!brush || brush.definition?.BrushOutline == null)
                    continue;
                // a locked brush is left as it is
                if (!ChiselEditability.TryMakeEditable(new Object[] { brush.gameObject }))
                {
                    ChiselLockGUI.ShowRefused(ChiselEditability.LockReason(brush));
                    left.Add(brush);
                    continue;
                }

                var plane = LocalPlane(brush, worldPlane);
                if (mode == ChiselClipMode.KeepInFront)
                    plane = -plane;

                var side = brush.definition.BrushOutline.SideOf(plane);
                if (side == BrushMesh.PlaneSide.Behind)
                {
                    left.Add(brush);
                    continue;
                }
                if (side == BrushMesh.PlaneSide.InFront)
                {
                    if (mode == ChiselClipMode.Split || !ChiselEditability.TryDestroy(brush.gameObject))
                        left.Add(brush);
                    continue;
                }

                if (mode == ChiselClipMode.Split)
                {
                    var other = Duplicate(brush);
                    if (other)
                    {
                        Clip(other, -plane);
                        left.Add(other);
                    }
                }
                Clip(brush, plane);
                left.Add(brush);
            }
            return left;
        }

        // the plane in the space the brush's outline is in
        static float4 LocalPlane(ChiselBrushComponent brush, Plane worldPlane)
        {
            var local = brush.GlobalTransformation.inverse.TransformPlane(worldPlane);
            return new float4(local.normal, local.distance);
        }

        static ChiselBrushComponent Duplicate(ChiselBrushComponent brush)
        {
            var source = brush.gameObject;
            var copy   = ChiselEditability.TryInstantiate(source, source.transform.parent, kUndoName);
            if (!copy)
                return null;
            copy.name  = source.name;
            copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
            return copy.GetComponent<ChiselBrushComponent>();
        }

        // The faces the cut leaves keep their surfaces, the cut's is a new one with the active material
        static void Clip(ChiselBrushComponent brush, float4 plane)
        {
            if (!ChiselEditability.TryRecord(brush, kUndoName))
                return;
            var cutIndex = brush.SurfaceDefinition.surfaces?.Length ?? 0;

            var outline = new BrushMesh(brush.definition.BrushOutline);
            if (!outline.Clip(plane, cutIndex))
                return;

            brush.definition.BrushOutline = outline;
            brush.NumberSurfacesByFaces(ChiselActiveMaterial.NewSurface);
            // the indices the brush's vertex, edge and face selection holds are of the outline it had
            ChiselTopologySelectionManager.DeselectAll(brush);
            brush.OnValidate();
        }
    }
}
