using Chisel.Core;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Pool;
using System.Linq;
using System;
using Unity.Mathematics;

namespace Chisel.Components
{
	public enum VisibilityState
	{
		Unknown = 0,
		AllVisible = 1,
		AllInvisible = 2,
		Mixed = 3
	}

	public static class ChiselSceneQuery
    {
        public static ChiselIntersection Convert(CSGTreeBrushIntersection intersection)
        {
			var node  = Resources.EntityIdToObject(intersection.brush.EntityId) as ChiselNodeComponent;
            var model = Resources.EntityIdToObject(intersection.tree.EntityId) as ChiselModelComponent;

            var treeLocalToWorldMatrix  = model.transform.localToWorldMatrix;            
            
            var worldPlaneIntersection  = treeLocalToWorldMatrix.MultiplyPoint(intersection.surfaceIntersection.treePlaneIntersection);
            var worldPlane              = treeLocalToWorldMatrix.TransformPlane(intersection.surfaceIntersection.treePlane);
            
            return new ChiselIntersection()
            {
                treeNode                = node,
                model                   = model,
                worldPlane              = worldPlane,
                worldPlaneIntersection  = worldPlaneIntersection,
                brushIntersection       = intersection
            };
        }

		public static bool FindFirstWorldIntersection(List<ChiselIntersection> foundIntersections, Vector3 worldRayStart, Vector3 worldRayEnd, int visibleLayers = ~0, SurfaceDestinationFlags visibleLayerFlags = SurfaceDestinationFlags.Renderable, bool ignoreBackfaced = false, bool ignoreDiscarded = false, GameObject[] ignore = null, GameObject[] filter = null)
        {
            ChiselModelManager.Instance.BuildModelsWithSavedOutputs();
            bool found = false;

            var ignoreEntityIDs = HashSetPool<ulong>.Get();
            var filterEntityIDs = HashSetPool<ulong>.Get();
            var ignoreNodes = ListPool<CSGTreeNode>.Get();
            var filterNodes = ListPool<CSGTreeNode>.Get();
            try
            {
                if (ignore != null)
                {
                    foreach (var go in ignore)
                    {
                        if (go.TryGetComponent<ChiselNodeComponent>(out var node))
                        {
                            ChiselNodeHierarchyManager.GetChildrenOfHierarchyItemNoAlloc(node.hierarchyItem, ignoreNodes);
                            ignoreEntityIDs.Add(UnityEngine.EntityId.ToULong(node.GetEntityId()));
                        }
                    }
                }
                if (filter != null)
                {
                    foreach (var go in filter)
					{
						if (go.TryGetComponent<ChiselNodeComponent>(out var node))
						{
                            ChiselNodeHierarchyManager.GetChildrenOfHierarchyItemNoAlloc(node.hierarchyItem, filterNodes);
                            filterEntityIDs.Add(UnityEngine.EntityId.ToULong(node.GetEntityId()));
                            if (node.hierarchyItem != null &&
                                node.hierarchyItem.Model)
                                filterEntityIDs.Add(UnityEngine.EntityId.ToULong(node.hierarchyItem.Model.GetEntityId()));
                        }
                    }
                }

				using var allTrees = new NativeList<CSGTree>(Allocator.Temp);
				CompactHierarchyManager.GetAllTrees(allTrees);
				for (var t = 0; t < allTrees.Length; t++)
				{
					var tree = allTrees[t];
					var model = Resources.EntityIdToObject(tree.EntityId) as ChiselModelComponent;
					if (!ChiselModelManager.Instance.IsSelectable(model))
						continue;

					if (((1 << model.gameObject.layer) & visibleLayers) == 0)
						continue;

					var modeEntityID = UnityEngine.EntityId.ToULong(model.GetEntityId());
					if (ignoreEntityIDs.Contains(modeEntityID) ||
						(filterEntityIDs.Count > 0 && !filterEntityIDs.Contains(modeEntityID)))
						continue;

					var query = ChiselSceneQuery.GetMeshQuery(model);
					var visibleQueries = ChiselSceneQuery.GetVisibleQueries(query, visibleLayerFlags);

					// We only accept RayCasts into this model if it's visible
					if (visibleQueries == null ||
						visibleQueries.Length == 0)
						return false;

					Vector3 treeRayStart;
					Vector3 treeRayEnd;

					var transform = model.transform;
					if (transform)
					{
						var worldToLocalMatrix = transform.worldToLocalMatrix;
						treeRayStart = worldToLocalMatrix.MultiplyPoint(worldRayStart);
						treeRayEnd = worldToLocalMatrix.MultiplyPoint(worldRayEnd);
					}
					else
					{
						treeRayStart = worldRayStart;
						treeRayEnd = worldRayEnd;
					}

					var treeIntersections = RayCastMulti(visibleQueries, tree, treeRayStart, treeRayEnd, ignoreNodes, filterNodes, ignoreBackfaced, ignoreDiscarded);
					if (treeIntersections == null)
						continue;

					for (var i = 0; i < treeIntersections.Length; i++)
					{
						var intersection = treeIntersections[i];
						var brush = intersection.brush;
						var entityID = UnityEngine.EntityId.ToULong(brush.EntityId);

						if ((filterEntityIDs.Count > 0 && !filterEntityIDs.Contains(entityID)) ||
							ignoreEntityIDs.Contains(entityID))
							continue;

						foundIntersections.Add(Convert(intersection));
						found = true;
					}
				}
				return found;
			}
            finally
            {
                HashSetPool<ulong>.Release(ignoreEntityIDs);
                HashSetPool<ulong>.Release(filterEntityIDs);
                ListPool<CSGTreeNode>.Release(ignoreNodes);
                ListPool<CSGTreeNode>.Release(filterNodes);
            }
        }

        public static bool GetNodesInFrustum(Frustum frustum, int visibleLayers, SurfaceDestinationFlags visibleLayerFlags, ref HashSet<CSGTreeNode> rectFoundNodes)
        {
            ChiselModelManager.Instance.BuildModelsWithSavedOutputs();
            rectFoundNodes.Clear();
            var planes = new Plane[6];
            Vector4 srcVector;

			using var allTrees = new NativeList<CSGTree>(Allocator.Temp);
			CompactHierarchyManager.GetAllTrees(allTrees);
			for (var t = 0; t < allTrees.Length; t++)
			{
				var tree = allTrees[t];
				var model = Resources.EntityIdToObject(tree.EntityId) as ChiselModelComponent;
				if (!ChiselModelManager.Instance.IsSelectable(model))
					continue;

				if (((1 << model.gameObject.layer) & visibleLayers) == 0)
					continue;

				var query = ChiselSceneQuery.GetMeshQuery(model);
				var visibleQueries = ChiselSceneQuery.GetVisibleQueries(query, visibleLayerFlags);

				// We only accept RayCasts into this model if it's visible
				if (visibleQueries == null ||
					visibleQueries.Length == 0)
					continue;

				// Transform the frustum into the space of the tree				
				var transform = model.transform;
				var worldToLocalMatrixInversed = transform.localToWorldMatrix;   // localToWorldMatrix == worldToLocalMatrix.inverse
				var worldToLocalMatrixInversedTransposed = worldToLocalMatrixInversed.transpose;
				for (int p = 0; p < 6; p++)
				{
					var srcPlane = frustum.Planes[p];
					srcVector.x = srcPlane.normal.x;
					srcVector.y = srcPlane.normal.y;
					srcVector.z = srcPlane.normal.z;
					srcVector.w = srcPlane.distance;

					srcVector = worldToLocalMatrixInversedTransposed * srcVector;

					planes[p].normal = srcVector;
					planes[p].distance = srcVector.w;
				}

				var treeNodesInFrustum = GetNodesInFrustum(tree, visibleQueries, planes);
				if (treeNodesInFrustum == null)
					continue;

				for (int n = 0; n < treeNodesInFrustum.Length; n++)
				{
					var treeNode = treeNodesInFrustum[n];
					rectFoundNodes.Add(treeNode);
				}
			}
			return rectFoundNodes.Count > 0;
		}

		public static MeshQuery[] GetMeshQuery(ChiselModelComponent model)
		{
			if (model.CreateRenderComponents &&
				model.CreateColliderComponents)
				return MeshQuery.DefaultQueries;

			if (model.CreateRenderComponents)
				return MeshQuery.RenderOnly;
			else
				return MeshQuery.CollisionOnly;
		}

		public static MeshQuery[] GetVisibleQueries(MeshQuery[] queryArray, SurfaceDestinationFlags visibleLayerFlags)
		{
			var queryList = queryArray.ToList();
			for (int n = queryList.Count - 1; n >= 0; n--)
			{
				if ((visibleLayerFlags & queryList[n].LayerQuery) == visibleLayerFlags)
					continue;
				queryList.RemoveAt(n);
			}
			return queryList.ToArray();
		}
		
        static bool IsSurfaceVisible(MeshQuery[] meshQueries, ref ChiselSurfaceRenderBuffer surface)
        {
            // Compare surface with 'current' meshquery (is this surface even being rendered???)
            for (int n = 0; n < meshQueries.Length; n++)
            {
                var meshQuery = meshQueries[n];
                var destinationFlags = surface.destinationFlags;
                if ((destinationFlags & meshQuery.LayerQueryMask) == meshQuery.LayerQuery)
                    return true;
            }
            return false;
        }

        static bool IsPointInsideSurface(ref ChiselSurfaceRenderBuffer surface, float3 treeSpacePoint, out float3 treeSpaceNormal)
        {
            ref var triangles	= ref surface.indices;
            ref var vertices    = ref surface.colliderVertices;

            for (int i = 0, triangle_count = triangles.Length; i < triangle_count; i += 3)
	        {
                var v0 = vertices[triangles[i + 0]];
                var v1 = vertices[triangles[i + 1]];
                var v2 = vertices[triangles[i + 2]];

                if (MathExtensions.PointInTriangle(treeSpacePoint, v0, v2, v1)) 
                {
                    treeSpaceNormal = math.normalizesafe(math.cross(v2 - v0, v2 - v1));
                    return true;
                }
	        }

            treeSpaceNormal = float3.zero;
            return false;
        }
        
        // An opaque decal takes its part out of the surface it covers, so there the
        // surface is only in the decal's slots, after the brush's own surfaces.
        static bool IsPointInsideSurfaceOrItsDecals(ref BlobArray<ChiselSurfaceRenderBuffer> surfaces, int surfaceIndex, int surfaceCount,
                                                    float3 treeSpacePoint, out float3 treeSpaceNormal)
        {
            if (IsPointInsideSurface(ref surfaces[surfaceIndex], treeSpacePoint, out treeSpaceNormal))
                return true;
            for (int s = surfaceCount; s < surfaces.Length; s++)
            {
                if (surfaces[s].baseSurfaceIndex != surfaceIndex)
                    continue;
                if (IsPointInsideSurface(ref surfaces[s], treeSpacePoint, out treeSpaceNormal))
                    return true;
            }
            return false;
        }

        /// <summary>Whether anything of a face was drawn when its model was last built: not when it's inside other brushes</summary>
        public static bool IsDrawn(SurfaceReference surface)
        {
            if (!ChiselHotspotRepeats.TryGetBuilt(surface, out var buffer))
                return false;
            var brushMesh = surface.BrushMeshBlob;
            return brushMesh.IsCreated &&
                   HasTriangles(ref buffer.Value.surfaces, surface.surfaceIndex, brushMesh.Value.polygons.Length);
        }

        /// <summary>Adds the vertices, in the world, of what was drawn of a face when its model was last built</summary>
        public static void GetDrawnVertices(SurfaceReference surface, List<Vector3> vertices)
        {
            if (!ChiselHotspotRepeats.TryGetBuilt(surface, out var buffer))
                return;
            var brushMesh = surface.BrushMeshBlob;
            if (!brushMesh.IsCreated)
                return;
            var modelToWorld = ChiselNodeHierarchyManager.FindModelTransformMatrixOfTransform(surface.node.transform);
            ref var surfaces = ref buffer.Value.surfaces;
            AddVertices(ref surfaces[surface.surfaceIndex], modelToWorld, vertices);
            for (int s = brushMesh.Value.polygons.Length; s < surfaces.Length; s++)
            {
                if (surfaces[s].baseSurfaceIndex == surface.surfaceIndex)
                    AddVertices(ref surfaces[s], modelToWorld, vertices);
            }
        }

        static void AddVertices(ref ChiselSurfaceRenderBuffer surface, Matrix4x4 modelToWorld, List<Vector3> vertices)
        {
            if (surface.indices.Length == 0)
                return;
            for (int v = 0; v < surface.colliderVertices.Length; v++)
                vertices.Add(modelToWorld.MultiplyPoint3x4(surface.colliderVertices[v]));
        }

        static bool HasTriangles(ref BlobArray<ChiselSurfaceRenderBuffer> surfaces, int surfaceIndex, int surfaceCount)
        {
            if (surfaces[surfaceIndex].indices.Length > 0)
                return true;
            for (int s = surfaceCount; s < surfaces.Length; s++)
            {
                if (surfaces[s].baseSurfaceIndex == surfaceIndex &&
                    surfaces[s].indices.Length > 0)
                    return true;
            }
            return false;
        }

        // Requirement: out values only set when something is found, otherwise are not modified
        static bool BrushRayCast (MeshQuery[]       meshQueries,
                                  CSGTree           tree,
                                  CSGTreeBrush      brush,

                                  ref BlobArray<ChiselSurfaceRenderBuffer> surfaces,

						          Vector3           treeSpaceRayStart,
						          Vector3           treeSpaceRayEnd,

                                  bool              ignoreBackfaced,
                                  bool              ignoreDiscarded,

                                  List<CSGTreeBrushIntersection> foundIntersections)
        {
            var brushMeshEntityID = brush.BrushMesh.brushMeshHash;
            var brushMeshBlob       = BrushMeshManager.GetBrushMeshBlob(brushMeshEntityID);
            if (!brushMeshBlob.IsCreated)
                return false;

            ref var brushMesh = ref brushMeshBlob.Value;
            ref var planes = ref brushMesh.localPlanes;
            ref var planeCount = ref brushMesh.localPlaneCount;
            if (planeCount == 0)
		        return false;

            var treeToNodeSpace = (Matrix4x4)brush.TreeToNodeSpaceMatrix;
            var nodeToTreeSpace = (Matrix4x4)brush.NodeToTreeSpaceMatrix;

            var brushRayStart	= treeToNodeSpace.MultiplyPoint(treeSpaceRayStart);
            var brushRayEnd     = treeToNodeSpace.MultiplyPoint(treeSpaceRayEnd);
	        var brushRayDelta	= brushRayEnd - brushRayStart;

            var found		    = false;

            var brush_ray_start	= brushRayStart;
            var brush_ray_end	= brushRayEnd;
            for (var s = 0; s < planeCount; s++)
            {
                // Compare surface with 'current' meshquery (is this surface even being rendered???)
                if (ignoreDiscarded)
                {
                    if (!HasTriangles(ref surfaces, s, planeCount))
                        continue;

                    if (!IsSurfaceVisible(meshQueries, ref surfaces[s]))
                        continue;

                    Debug.Assert(surfaces[s].surfaceIndex == s);
                }

                var plane = new Plane(planes[s].xyz, planes[s].w);
                var s_dist = plane.GetDistanceToPoint(brush_ray_start);
                var e_dist = plane.GetDistanceToPoint(brush_ray_end);
                var length = s_dist - e_dist;

                var t = s_dist / length;
                if (!(t >= 0.0f && t <= 1.0f)) // NaN will return false on both comparisons, outer not is intentional
                    continue;

                var delta = brushRayDelta * t;

                var intersection = brush_ray_start + delta;

                // make sure the point is on the brush
                //if (!brushMesh.localBounds.Contains(intersection))
                //    continue;
                bool skipSurface = false;
                for (var s2 = 0; s2 < planeCount; s2++)
                {
                    if (s == s2)
                        continue;

                    var plane2 = new Plane(planes[s2].xyz, planes[s2].w);
                    var pl_dist = plane2.GetDistanceToPoint(intersection);
                    if (pl_dist > MathExtensions.kDistanceEpsilon) { skipSurface = true; break; }
                }

                if (skipSurface)
                    continue;
                
                var treeIntersection = nodeToTreeSpace.MultiplyPoint(intersection);
                if (!IsPointInsideSurfaceOrItsDecals(ref surfaces, s, planeCount, treeIntersection, out var treeSpaceNormal))
                {
                    if (ignoreDiscarded)
                        continue;
                }

                var localSpaceNormal = treeToNodeSpace.MultiplyVector(treeSpaceNormal);

                // Ignore backfaced culled triangles
                if (ignoreBackfaced && math.dot(localSpaceNormal, brushRayStart - intersection) < 0)
                    continue;

                found = true;
                var result_isReversed		    = math.dot(localSpaceNormal, plane.normal) < 0;
                var result_localPlane           = plane;
                var result_surfaceIndex         = s;
                var result_localIntersection    = intersection;

                var treePlane               = nodeToTreeSpace.TransformPlane(result_localPlane);

                var result_dist             = delta.sqrMagnitude;
                var result_treeIntersection = nodeToTreeSpace.MultiplyPoint(result_localIntersection);
                var result_treePlane        = result_isReversed ? treePlane.flipped : treePlane;

                foundIntersections.Add(new CSGTreeBrushIntersection()
                { 
                    tree            = tree,
                    brush           = brush,

                    surfaceIndex    = result_surfaceIndex,

                    surfaceIntersection = new ChiselSurfaceIntersection()
                    {
                        treePlane               = result_treePlane,
                        treePlaneIntersection   = result_treeIntersection,
			            distance			    = result_dist,
                    }
                });
            }

	        return found;
        }



		public static CSGTreeBrushIntersection[] RayCastMulti(MeshQuery[]       meshQueries, 
                                                              CSGTree           tree,
                                                              Vector3           treeSpaceRayStart,
                                                              Vector3           treeSpaceRayEnd,
                                                              List<CSGTreeNode> ignoreNodes = null,
                                                              List<CSGTreeNode> filterNodes = null,
                                                              bool              ignoreBackfaced = true, 
                                                              bool              ignoreDiscarded = true)
        {
            if (!tree.Valid)
                return null;
            ChiselModelManager.Instance.BuildModelsWithSavedOutputs();
			
            var ignoreNodeIndices = HashSetPool<CSGTreeNode>.Get();
			var filterNodeIndices = HashSetPool<CSGTreeNode>.Get();
			var foundIntersections = ListPool<CSGTreeBrushIntersection>.Get();
			try
			{ 
                ignoreNodeIndices.Clear();
                if (ignoreNodes != null)
                {
                    for (var i = 0; i < ignoreNodes.Count; i++)
                    {
                        if (!ignoreNodes[i].Valid ||
                            ignoreNodes[i].Type != CSGNodeType.Brush)
                            continue;

                        ignoreNodeIndices.Add(ignoreNodes[i]);
                    }
                }
                filterNodeIndices.Clear();
                if (filterNodes != null)
                {
                    for (var i = 0; i < filterNodes.Count; i++)
                    {
                        if (!filterNodes[i].Valid ||
                            filterNodes[i].Type != CSGNodeType.Brush)
                            continue; 

                        filterNodeIndices.Add(filterNodes[i]);
                    }
                }

                foundIntersections.Clear();

			    // only the brushes whose bounds the ray may meet; each is still tested below as every brush was
			    using var treeBrushes = new NativeList<CompactNodeID>(Allocator.Temp);
			    CompactHierarchyTreeNodes.AlongRay(tree, treeSpaceRayStart, treeSpaceRayEnd, treeBrushes);

			    var brushCount = treeBrushes.Length;
			    if (brushCount == 0)
				    return null;

			    var treeSpaceRay = new Ray(treeSpaceRayStart, treeSpaceRayEnd - treeSpaceRayStart);
			    var brushRenderBufferLookup = ChiselTreeLookup.Value[tree].brushRenderBufferLookup;

			    for (int i = 0; i < brushCount; i++)
			    {
				    var brush = CSGTreeBrush.Find(treeBrushes[i]);
    #if UNITY_EDITOR
				    if (!brush.IsSelectable)
					    continue;
    #endif
				    var minMaxAABB = brush.Bounds;
				    if (minMaxAABB.IsEmpty())
					    continue;
				    if (ignoreNodeIndices.Contains(brush) ||
					    (filterNodeIndices.Count > 0 && !filterNodeIndices.Contains(brush)))
					    continue;

				    var brushCompactNodeID = CompactHierarchyManager.GetCompactNodeID(brush);
				    if (!brushRenderBufferLookup.TryGetValue(brushCompactNodeID, out var brushRenderBuffer))
					    continue;

				    var bounds = new Bounds((minMaxAABB.Max + minMaxAABB.Min) / 2, minMaxAABB.Max - minMaxAABB.Min);
				    if (!bounds.IntersectRay(treeSpaceRay))
					    continue;

				    BrushRayCast(meshQueries, tree, brush,

								    ref brushRenderBuffer.Value.surfaces,

								    treeSpaceRayStart,
								    treeSpaceRayEnd,

								    ignoreBackfaced,
								    ignoreDiscarded,

								    foundIntersections);
			    }

			    if (foundIntersections.Count == 0)
				    return null;

			    return foundIntersections.ToArray();
            }
            finally
			{
				ListPool<CSGTreeBrushIntersection>.Release(foundIntersections);
				HashSetPool<CSGTreeNode>.Release(ignoreNodeIndices);
				HashSetPool<CSGTreeNode>.Release(filterNodeIndices);
			}
		}

        public static CSGTreeNode[] GetNodesInFrustum(CSGTree       tree,
                                                      MeshQuery[]   meshQueries,
                                                      Plane[]       planes)
        {
            ChiselModelManager.Instance.BuildModelsWithSavedOutputs();
            if (planes == null)
                throw new ArgumentNullException("planes");

            if (planes.Length != 6)
                throw new ArgumentException("planes requires to be an array of length 6", "planes");

            for (int p = 0; p < 6; p++)
            {
                var plane       = planes[p];
                var normal      = plane.normal;
                var distance    = plane.distance;
                var n = normal.x + normal.y + normal.z + distance;
                if (float.IsInfinity(n) || float.IsNaN(n))
                    return null;
            }

			using var treeBrushes = new NativeList<CompactNodeID>(Allocator.Temp);
			CompactHierarchyTreeNodes.Get(tree, treeBrushes);

			var brushCount = treeBrushes.Length;
			if (brushCount == 0)
				return null;

            var foundNodes   = ListPool<CSGTreeNode>.Get();
            var partlyOutside = HashSetPool<EntityId>.Get();
			try
			{
			    var brushRenderBufferLookup = ChiselTreeLookup.Value[tree].brushRenderBufferLookup;

			    for (int i = 0; i < brushCount; i++)
			    {
				    var brush = CSGTreeBrush.Find(treeBrushes[i]);
    #if UNITY_EDITOR
				    if (!brush.IsSelectable)
					    continue;
    #endif
				    var minMaxAABB = brush.Bounds;
				    if (minMaxAABB.IsEmpty())
					    continue;

				    var bounds = new Bounds((minMaxAABB.Max + minMaxAABB.Min) / 2, minMaxAABB.Max - minMaxAABB.Min);

				    bool intersectsFrustum = false;
				    for (int p = 0; p < 6; p++)
				    {
					    if (planes[p].IsOutside(bounds))
						    goto OutsideBrush;

					    if (!planes[p].IsInside(bounds))
						    intersectsFrustum = true;
				    }

				    if (intersectsFrustum)
				    {
					    var brushCompactNodeID = CompactHierarchyManager.GetCompactNodeID(brush);
					    if (!brushRenderBufferLookup.TryGetValue(brushCompactNodeID, out var brushRenderBuffers) ||
						    !brushRenderBuffers.IsCreated)
						    continue;

					    ref var surfaceRenderBuffers = ref brushRenderBuffers.Value.surfaces;

					    bool haveVisibleSurfaces = false;

					    // Double check if the vertices of the brush are inside the frustum
					    for (int s = 0; s < surfaceRenderBuffers.Length; s++)
					    {
						    ref var surfaceRenderBuffer = ref surfaceRenderBuffers[s];

						    // Compare surface with 'current' meshquery (is this surface even being rendered???)
						    if (!IsSurfaceVisible(meshQueries, ref surfaceRenderBuffer))
							    goto SkipSurface;

						    ref var vertices = ref surfaceRenderBuffer.colliderVertices;
						    for (int p = 0; p < 6; p++)
						    {
							    var plane = planes[p];
							    for (int v = 0; v < vertices.Length; v++)
							    {
								    var distance = plane.GetDistanceToPoint(vertices[v]);
								    if (distance > MathExtensions.kFrustumDistanceEpsilon)
									    // If we have a visible surface that is outside the frustum, we skip the brush
									    // (we only want brushes that are completely inside the frustum)
									    goto OutsideBrush;
							    }
						    }
						    // Make sure we find at least one single visible surface inside the frustum
						    haveVisibleSurfaces = true;
					    SkipSurface:
						    ;
					    }

					    // If we haven't found a single visible surface inside the frustum, skip the brush
					    if (!haveVisibleSurfaces)
						    goto SkipBrush;
				    }

				    foundNodes.Add((CSGTreeNode)brush);
				    continue;
			    OutsideBrush:
				    // A node (a generator) is only found when all of its brushes that can be seen are inside
				    if (HasVisibleSurfaces(brushRenderBufferLookup, brush, meshQueries))
					    partlyOutside.Add(brush.EntityId);
			    SkipBrush:
				    ;
			    }

			    if (partlyOutside.Count > 0)
				    foundNodes.RemoveAll(node => partlyOutside.Contains(node.EntityId));

			    if (foundNodes.Count == 0)
				    return null;

			    return foundNodes.ToArray();
            }
            finally
			{
				ListPool<CSGTreeNode>.Release(foundNodes);
				HashSetPool<EntityId>.Release(partlyOutside);
			}
		}

		static bool HasVisibleSurfaces(NativeParallelHashMap<CompactNodeID, BlobAssetReference<ChiselBrushRenderBuffer>> brushRenderBufferLookup, CSGTreeBrush brush, MeshQuery[] meshQueries)
		{
			var brushCompactNodeID = CompactHierarchyManager.GetCompactNodeID(brush);
			if (!brushRenderBufferLookup.TryGetValue(brushCompactNodeID, out var brushRenderBuffers) ||
				!brushRenderBuffers.IsCreated)
				return false;

			ref var surfaceRenderBuffers = ref brushRenderBuffers.Value.surfaces;
			for (int s = 0; s < surfaceRenderBuffers.Length; s++)
			{
				if (IsSurfaceVisible(meshQueries, ref surfaceRenderBuffers[s]) &&
					surfaceRenderBuffers[s].colliderVertices.Length > 0)
					return true;
			}
			return false;
		}
	}
}
