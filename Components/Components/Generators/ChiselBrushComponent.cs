using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    [Icon(kIconBasePath + "box_outline" + kIconExtension)]
    public sealed class ChiselBrushComponent : ChiselNodeGeneratorComponent<ChiselBrushDefinition>
    {
        public const string kNodeTypeName = ChiselBrushDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        #region Properties
        public BrushMesh BrushMesh
        {
            get { return definition.BrushOutline; }
            set { if (value == definition.BrushOutline) return; definition.BrushOutline = value; OnValidateState(); }
        }
        #endregion

        protected override bool EnsureTopNodeCreatedInternal(in CSGTree tree, ref CSGTreeNode node, UnityEngine.EntityId entityId)
        {
			if (!OnValidateDefinition())
				return false;

            EnsureOwnBrush(in tree, ref node, entityId);
            return true;
        }

        protected override void UpdateGeneratorNodesInternal(in CSGTree tree, ref CSGTreeNode node)
        {
            CSGTreeNode brush = OwnBrush;
            ChiselNodeHierarchyManager.OnBrushMeshUpdate(this, ref brush);
        }

        public override bool SupportsDisplacement => true;

        // Faces numbered with the brush's surfaces keep them, and the brush keeps them all, while an edit goes on; other
        // numbers become a surface per face
        private protected override int SurfacesNeeded()
        {
            var count = surfaceArray?.surfaces?.Length ?? 0;
            if (definition.NumbersFit(count))
                return count;
            definition.NumberFacesInOrder();
            return definition.RequiredSurfaceCount;
        }

        /// <summary>
        /// Once an edit of the outline is done: its surfaces put in the order of its faces, one each. A face keeps the
        /// surface it is numbered with; a face numbered as an earlier one (a face split in two) gets a copy of that
        /// surface, and one numbered with none of them (a face the edit made) gets newSurface(). The paint and
        /// displacement of a surface go with it; those of a surface no face has any more go. True when anything changed.
        /// </summary>
        public bool NumberSurfacesByFaces(System.Func<ChiselSurface> newSurface)
        {
            var outline = definition.BrushOutline;
            if (definition.IsGivenAsPlanes || outline?.polygons == null || surfaceArray == null)
                return false;
            var surfaces = surfaceArray.surfaces ?? System.Array.Empty<ChiselSurface>();
            var polygons = outline.polygons;
            if (surfaces.Length == polygons.Length)
            {
                var inOrder = true;
                for (int p = 0; p < polygons.Length && inOrder; p++)
                    inOrder = polygons[p].descriptionIndex == p;
                if (inOrder)
                    return false;
            }

            var newIndex = new int[surfaces.Length];
            System.Array.Fill(newIndex, -1);
            var ordered  = new ChiselSurface[polygons.Length];
            for (int p = 0; p < polygons.Length; p++)
            {
                var from = polygons[p].descriptionIndex;
                polygons[p].descriptionIndex = p;
                if (from < 0 || from >= surfaces.Length || surfaces[from] == null)
                {
                    ordered[p] = newSurface();
                    continue;
                }
                if (newIndex[from] >= 0)
                    ordered[p] = CopyOf(surfaces[from]);
                else
                {
                    newIndex[from] = p;
                    ordered[p] = surfaces[from];
                }
                // its hotspot tiles as they were, the seed being hashed with the surface's number
                ordered[p].surfaceDetails.hotspot.seed = HotspotSurface.SeedMovedTo(ordered[p].surfaceDetails.hotspot.seed, from, p);
            }
            surfaceArray.surfaces = ordered;
            RenumberSurfacePaint(newIndex);
            return true;
        }

        static ChiselSurface CopyOf(ChiselSurface surface) =>
            new() { chiselMaterial = surface.chiselMaterial, surfaceDetails = surface.surfaceDetails, paintSpacing = surface.paintSpacing };

        /// <summary>The outline the brush itself is made as: its definition's, with its displaced surfaces moved in
        /// (<see cref="ChiselGeneratorComponent.DisplacedInset"/>)</summary>
        internal BrushMesh OwnBrushOutline
        {
            get
            {
                var outline = definition.BrushOutline;
                if (outline?.planes == null || outline.polygons == null || outline.vertices == null ||
                    outline.planes.Length != outline.polygons.Length || !IsDisplaced)
                    return outline;
                var planes = (Unity.Mathematics.float4[])outline.planes.Clone();
                var moved  = false;
                for (int p = 0; p < planes.Length; p++)
                {
                    var inset = DisplacedInset(outline.polygons[p].descriptionIndex);
                    if (inset <= 0)
                        continue;
                    planes[p].w += inset * Unity.Mathematics.math.length(planes[p].xyz);
                    moved = true;
                }
                if (!moved)
                    return outline;
                var bounds = new Bounds(outline.vertices[0], Vector3.zero);
                foreach (var vertex in outline.vertices)
                    bounds.Encapsulate(vertex);
                bounds.Expand(1);
                var surfaces = new ChiselSurfaceArray();
                BrushMeshFactory.CreateFromPlanes(planes, bounds, ref surfaces, out var inside);
                if (inside?.polygons == null)
                    return outline;
                // CreateFromPlanes numbers a face by its plane: each keeps the surface its plane's polygon had
                for (int p = 0; p < inside.polygons.Length; p++)
                {
                    var plane = inside.polygons[p].descriptionIndex;
                    inside.polygons[p].descriptionIndex = plane >= 0 && plane < outline.polygons.Length ? outline.polygons[plane].descriptionIndex : 0;
                }
                return inside;
            }
        }

        protected override bool GetDisplacementOutline(System.Collections.Generic.List<Unity.Mathematics.float4> planes, System.Collections.Generic.List<int> surfaces)
        {
            var outline = definition.BrushOutline;
            if (outline == null || outline.planes == null || outline.polygons == null || outline.planes.Length != outline.polygons.Length)
                return false;
            for (int p = 0; p < outline.polygons.Length; p++)
            {
                planes.Add(outline.planes[p]);
                surfaces.Add(outline.polygons[p].descriptionIndex);
            }
            return true;
        }
    }
}