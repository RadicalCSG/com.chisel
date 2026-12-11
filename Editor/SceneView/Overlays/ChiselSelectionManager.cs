using System;
using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.Pool;

namespace Chisel.Editors
{

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselSelectionManager
    {
        [UnityEditor.InitializeOnLoadMethod]
        static void Initialize()
        {
            Selection.selectionChanged -= UpdateSelection;
            Selection.selectionChanged += UpdateSelection;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            UpdateSelection();
        }

        // An operation can also change outside SetOperationForSelection: in the inspector, a context menu, an undo
        static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (s_OperationNodes.Count == 0)
                return;
            var prevOperation = s_CurrOperation;
            UpdateOperationSelection();
            if (prevOperation != s_CurrOperation)
                NodeOperationUpdated?.Invoke();
        }

        public static Action NodeOperationUpdated;
        public static Action OperationNodesSelectionUpdated;
        public static Action GeneratorSelectionUpdated;

        static bool s_CurrHaveOperationNodes = false;
        static bool s_CurrHaveGenerators = false;
        static CSGOperationType? s_CurrOperation = null;
        readonly static List<ChiselNodeComponent> s_Nodes = new();
        readonly static List<IChiselHasOperation> s_OperationNodes = new();
        readonly static List<ChiselGeneratorComponent> s_Generators = new();

        internal static void UpdateSelection()
        {
            s_Nodes.Clear();
            s_Nodes.AddRange(Selection.GetFiltered<ChiselNodeComponent>(SelectionMode.DeepAssets));
            s_Generators.Clear();
            s_OperationNodes.Clear();
            foreach (var node in s_Nodes)
            {
                if (node is ChiselGeneratorComponent generator)
                {
                    s_Generators.Add(generator);
                    s_OperationNodes.Add(generator);
                } else if (node is IChiselHasOperation hasOperation)
                {
                    s_OperationNodes.Add(hasOperation);
                }
            }

            var prevOperation = s_CurrOperation;
            UpdateOperationSelection();

            var prevHaveGenerators = s_CurrHaveGenerators;
            s_CurrHaveGenerators = s_Generators.Count > 0;

            var prevHaveOperationNodes = s_CurrHaveOperationNodes;
            s_CurrHaveOperationNodes = s_OperationNodes.Count > 0;

            if (prevHaveGenerators || s_CurrHaveGenerators)
                GeneratorSelectionUpdated?.Invoke();

            if (prevHaveOperationNodes || s_CurrHaveOperationNodes)
                OperationNodesSelectionUpdated?.Invoke();

            if (prevOperation != s_CurrOperation)
                NodeOperationUpdated?.Invoke();
        }


        public static void UpdateOperationSelection()
        {
            s_CurrOperation = null;
            bool found = false;
            foreach (var operationNode in s_OperationNodes)
            {
                if (!found)
                {
                    s_CurrOperation = operationNode.Operation;
                    found = true;
                } else
                if (s_CurrOperation.HasValue && s_CurrOperation.Value != operationNode.Operation)
                    s_CurrOperation = null;
            }
        }

        public static void SetOperationForSelection(CSGOperationType newOperation)
        {
            if (s_CurrOperation == newOperation)
                return;

            foreach (var hasOperation in s_OperationNodes)
                hasOperation.Operation = newOperation;

            var prevOperation = s_CurrOperation;
            UpdateOperationSelection();
            if (prevOperation != s_CurrOperation)
                NodeOperationUpdated?.Invoke();
        }

        public static IReadOnlyList<ChiselGeneratorComponent> SelectedGenerators { get { return s_Generators; } }
        public static bool AreGeneratorsSelected { get { return s_Generators.Count > 0; } }

        public static IReadOnlyList<ChiselNodeComponent> SelectedNodes { get { return s_Nodes; } }
        public static bool AreNodesSelected { get { return s_Nodes.Count > 0; } }

        public static IReadOnlyList<IChiselHasOperation> SelectedOperationNodes { get { return s_OperationNodes; } }
        public static bool AreOperationNodesSelected { get { return s_OperationNodes.Count > 0; } }
        public static CSGOperationType? OperationOfSelectedNodes { get { return s_CurrOperation; } }

        
        struct ExtraPickingData
        {
            public SelectionDescription selectionDescription;
			public Vector3              worldIntersectionPos;
			public Vector3              worldCameraOrigin;
			public float                cameraDistance;
			public GameObject           selectionGameObject;
			public ChiselRenderObjects  renderObjects;
			public int                  descriptionIndex;
        }

        static ExtraPickingData extraPickingData;
		readonly static List<ExtraPickingData> extraPickingDatas = new();

		static bool record = false;

        public static void GetOverlappingObjects(Vector2 screenPos, List<ChiselIntersection> outputIntersections)
		{
			var outputObjects = ListPool<UnityEngine.Object>.Get();
            try
			{
				record = true;
				extraPickingDatas.Clear();
				HandleUtility.GetOverlappingObjects(screenPos, outputObjects);
				record = false;

				extraPickingDatas.Sort(delegate (ExtraPickingData x, ExtraPickingData y)
				{
					return x.cameraDistance.CompareTo(y.cameraDistance);
				});

				outputIntersections.Clear();
				foreach (var extraPickingData in extraPickingDatas)
				{
					var intersection = Convert(extraPickingData);
					outputIntersections.Add(intersection);
				}

			}
            finally
			{
				record = false;
				ListPool<UnityEngine.Object>.Release(outputObjects);
			}
        }

		public static GameObject PickClosestGameObject(Vector2 screenPos, out ChiselIntersection intersection)
		{
			intersection = ChiselIntersection.None;
			var outputIntersections = ListPool<ChiselIntersection>.Get();
			try
			{
				GetOverlappingObjects(screenPos, outputIntersections);
				if (outputIntersections.Count == 0)
					return null;
				intersection = outputIntersections[0];
				return intersection.gameObject;
			}
			finally
			{
				ListPool<ChiselIntersection>.Release(outputIntersections);
			}
		}

		static ChiselIntersection Convert(ExtraPickingData extraPickingData)
		{
            if (extraPickingData.selectionGameObject == null)
                return ChiselIntersection.None;

            if (!extraPickingData.selectionGameObject.TryGetComponent<ChiselNodeComponent>(out var chiselNode))
                return ChiselIntersection.None;
            
			var model = chiselNode.hierarchyItem.Model;
            if (!model)
				return ChiselIntersection.None;

			var selectionDescription = extraPickingData.renderObjects != null
									 ? extraPickingData.renderObjects.DescriptionForPicking(model, extraPickingData.descriptionIndex)
									 : extraPickingData.selectionDescription;

			// what was drawn can be of a brush that has gone since (a displaced surface makes its columns again as it is painted)
			var treeBrush = CSGTreeBrush.FindNoErrors(selectionDescription.brushNodeID);
            if (treeBrush == CSGTreeBrush.Invalid)
				return ChiselIntersection.None;

			var brushMeshBlob = BrushMeshManager.GetBrushMeshBlob(treeBrush.BrushMesh.BrushMeshID);
            if (!brushMeshBlob.IsCreated)
				return ChiselIntersection.None;

			var surfaceIndex = selectionDescription.surfaceIndex;

			ref var brushMesh = ref brushMeshBlob.Value;
			ref var planes = ref brushMesh.localPlanes;
			var nodeToTreeSpace = (Matrix4x4)treeBrush.NodeToTreeSpaceMatrix;
			var plane = new Plane(planes[surfaceIndex].xyz, planes[surfaceIndex].w);
			var treePlane = nodeToTreeSpace.TransformPlane(plane);

			var worldToLocalMatrix = model.transform.worldToLocalMatrix;

			var localRayStart = worldToLocalMatrix.MultiplyPoint(extraPickingData.worldCameraOrigin);
			var localRayVector = worldToLocalMatrix.MultiplyVector((extraPickingData.worldIntersectionPos - extraPickingData.worldCameraOrigin).normalized);
			var localRay = new Ray(localRayStart, localRayVector);

			// The plane facing the viewer, as the surface is drawn: seen from inside a brush (a subtractive brush's walls)
			// it is turned around
			var result_treePlane = Vector3.Dot(treePlane.normal, localRayVector) > 0 ? treePlane.flipped : treePlane;

			var result_treeIntersection = Vector3.zero;
			if (result_treePlane.Raycast(localRay, out float result_dist))
			{
				result_treeIntersection = localRay.GetPoint(result_dist);
			}

			CSGTreeBrushIntersection brushIntersection = new()
			{
				tree = treeBrush.Tree,
				brush = treeBrush,

				surfaceIndex = surfaceIndex,

				surfaceIntersection = new ChiselSurfaceIntersection()
				{
					treePlane = result_treePlane,
					treePlaneIntersection = result_treeIntersection,
					distance = result_dist,
				}
			};
            var chiselIntersection = ChiselSceneQuery.Convert(brushIntersection);
            chiselIntersection.gameObject = extraPickingData.selectionGameObject;
			return chiselIntersection;
		}

		// The intersection picking reports for a brush's surface, seen from worldCameraOrigin at worldIntersectionPos
		internal static ChiselIntersection PickedIntersection(GameObject gameObject, CSGTreeBrush brush, int surfaceIndex, Vector3 worldCameraOrigin, Vector3 worldIntersectionPos)
		{
			return Convert(new ExtraPickingData
			{
				selectionDescription = new SelectionDescription { brushNodeID = brush.CompactNodeID, surfaceIndex = surfaceIndex },
				worldIntersectionPos = worldIntersectionPos,
				worldCameraOrigin    = worldCameraOrigin,
				cameraDistance       = (worldIntersectionPos - worldCameraOrigin).magnitude,
				selectionGameObject  = gameObject
			});
		}

		// The surface with this index in what ChiselRenderObjects.RenderPickingModels drew, seen from worldCameraOrigin at worldIntersectionPos
		internal static bool TryGetPicked(List<SelectionOffset> selectionOffsets, int pickingIndex, Vector3 worldIntersectionPos, Vector3 worldCameraOrigin, out ChiselIntersection intersection)
		{
			intersection = ChiselIntersection.None;
			if (!TryGetPickingData(selectionOffsets, pickingIndex, worldIntersectionPos, worldCameraOrigin, out var pickingData, out _))
				return false;
			intersection = Convert(pickingData);
			return intersection.treeNode;
		}

		static bool TryGetPickingData(List<SelectionOffset> selectionOffsets, int pickingIndex, Vector3 worldPos, Vector3 cameraPos, out ExtraPickingData pickingData, out UnityEngine.Object obj)
		{
			pickingData = default;
			obj = null;
			for (int i = 0; i < selectionOffsets.Count; i++)
			{
				var selectionOffset  = selectionOffsets[i];
				var descriptionIndex = pickingIndex - selectionOffset.offset;
				if (descriptionIndex < 0 || descriptionIndex >= selectionOffset.Count)
					continue;

				pickingData = new ExtraPickingData
				{
					selectionDescription = selectionOffset.selectionIndexDescriptions[descriptionIndex],
					worldIntersectionPos = worldPos,
					worldCameraOrigin = cameraPos,
					cameraDistance = (worldPos - cameraPos).magnitude,
					renderObjects = selectionOffset.renderObjects,
					descriptionIndex = descriptionIndex
				};

				// a trim decal's second half carries the decal's id with a bit set
				obj = Resources.EntityIdToObject(UnityEngine.EntityId.FromULong(ChiselTrimDecals.DecalEntityID(pickingData.selectionDescription.entityID)));
				if (obj is MonoBehaviour monoBehaviour)
					pickingData.selectionGameObject = monoBehaviour.gameObject;
				else
					pickingData.selectionGameObject = obj as GameObject;
				return true;
			}
			return false;
		}

		public static ChiselIntersection LastIntersection
        { 
            get
			{
                return Convert(extraPickingData);
			}
        }

		public static UnityEditor.RenderPickingResult PickingCallback(in UnityEditor.RenderPickingArgs args)
        {
            extraPickingData = default;
			var selectionOffsets = new List<SelectionOffset>();
			int pickingOffset = args.pickingIndex;
			int pickingIndex = ChiselRenderObjects.RenderPickingModels(args.NeedToRenderForPicking, pickingOffset, selectionOffsets);

			UnityEditor.RenderPickingResult result =
                new(pickingIndex - pickingOffset,
		            delegate(int localPickingIndex, Vector3 worldPos, float depth)
			        {
                        localPickingIndex += pickingOffset;
						if (!TryGetPickingData(selectionOffsets, localPickingIndex, worldPos, Camera.current.transform.position, out extraPickingData, out var obj))
						{
							Debug.Log("picking index not found");
							return null;
						}

						if (record)
							extraPickingDatas.Add(extraPickingData);

						return extraPickingData.selectionGameObject != null
							 ? extraPickingData.selectionGameObject
							 : obj;
					});

			return result;
        }
    }
}
