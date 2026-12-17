using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [Serializable]
    public class ChiselBrushDefinition : IChiselNodeGenerator
    {
        public const string kNodeTypeName = "Brush";

        const int kLatestVersion = 1;
        [HideInInspector]
        [SerializeField] int version = 0;
        
        [HideInInspector]
        public BrushMesh        brushOutline;

        // A brush added as a component is a cube, from (0, 0, 0) to (1, 1, 1) like a new box, until it is given another
        // shape; only Reset gives it, so a brush saved before it had planes keeps its outline
        static float4[] DefaultPlanes() => new[]
        {
            new float4(-1, 0, 0, 0), new float4(1, 0, 0, -1),
            new float4(0, -1, 0, 0), new float4(0, 1, 0, -1),
            new float4(0, 0, -1, 0), new float4(0, 0, 1, -1)
        };

        [HideInInspector]
        public float4[]         inputPlanes;
        // the planes the outline was derived from: a changed or newly given brush derives it again, an unchanged one not
        [HideInInspector]
        [SerializeField] int    derivedFromHash;

        public bool IsGivenAsPlanes => inputPlanes != null && inputPlanes.Length > 0;

        // Gives the brush as planes, in its own space; its surfaces are then one per plane, in this order
        public void SetPlanes(float4[] planes)
        {
            inputPlanes     = planes == null ? null : (float4[])planes.Clone();
            brushOutline    = null;
            derivedFromHash = 0;
            ResetValidState();
        }


        [HideInInspector]
        [SerializeField] bool   isInsideOut = false;
        [HideInInspector]
        [SerializeField] bool   validState = true;

        public void ResetValidState() 
        {
			validState = true;
			isInsideOut = false; 
        } 
		public BrushMesh BrushOutline
        {
            get { return brushOutline; }
            set
            {
                if (brushOutline == value)
                    return;
				ResetValidState();
				brushOutline = value;
				inputPlanes = null;     // an outline given from outside (an edit): the brush is its outline from now on
			}
        }

		public bool ValidState  { get { return validState; } }
        public bool IsInsideOut { get { return isInsideOut; } }

		string errorMessage = null;

		public bool IsValid
        {
            get
            {
                return brushOutline != null &&
                       brushOutline.vertices != null &&
                       brushOutline.polygons != null &&
                       brushOutline.halfEdges != null &&
                       brushOutline.vertices.Length > 0 &&
                       brushOutline.polygons.Length > 0 &&
                       brushOutline.halfEdges.Length > 0 &&
                       ValidState;
            }
        }

        public void Reset()
        {
			ResetValidState();
            brushOutline = null;
            inputPlanes = DefaultPlanes();
            derivedFromHash = 0;
		}

        public bool EnsurePlanarPolygons()
        {
            if (!IsValid)
                return false;

            // Split non planar polygons into convex pieces
            return brushOutline.SplitNonPlanarPolygons();
        }

        public int RequiredSurfaceCount { get { return IsGivenAsPlanes ? inputPlanes.Length : (brushOutline?.polygons?.Length ?? 0); } }

        public string GetSurfaceName(int index) { return null; }
        public IChiselGeneratorParts Parts => null;
        public bool IsSurfaceUsed(int index) { return true; }

        /// <summary>Whether every face is numbered with one of that many surfaces. While an edit goes on its faces keep the
        /// surfaces they had, and the brush its surfaces, a face gone included; once it is done they are put in the order
        /// of the faces, one each (ChiselBrushComponent.NumberSurfacesByFaces).</summary>
        public bool NumbersFit(int surfaceCount)
        {
            if (IsGivenAsPlanes || brushOutline?.polygons == null || surfaceCount <= 0)
                return false;
            foreach (var polygon in brushOutline.polygons)
            {
                if (polygon.descriptionIndex < 0 || polygon.descriptionIndex >= surfaceCount)
                    return false;
            }
            return true;
        }

        /// <summary>A surface per face, in the order of the faces, for numbers that don't fit the surfaces (a new brush, an
        /// outline made elsewhere). Not for a brush given as planes, whose faces have their plane's.</summary>
        public void NumberFacesInOrder()
        {
            if (IsGivenAsPlanes || brushOutline?.polygons == null)
                return;
            for (int p = 0; p < brushOutline.polygons.Length; p++)
                brushOutline.polygons[p].descriptionIndex = p;
        }

        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition)
        {
            if (surfaceDefinition.surfaces == null ||
                surfaceDefinition.surfaces.Length == 0)
                return;

            // given as planes: each face already has its plane's index, and the surfaces are one per plane
            if (IsGivenAsPlanes || NumbersFit(surfaceDefinition.surfaces.Length))
                return;
            NumberFacesInOrder();
        }

		bool ValidatePlanes()
		{
			if (version != kLatestVersion)
				version = kLatestVersion;
			int hash = HashOf(inputPlanes);
			if (brushOutline == null || derivedFromHash != hash)
			{
				if (!ExactBrushOutline.FromPlanes(inputPlanes, out var outline, out var problem))
				{
					errorMessage = "Brush given as " + inputPlanes.Length + " planes: " + problem;
					Debug.LogError(errorMessage);
					brushOutline = null;
					validState = false;
					return false;
				}
				brushOutline = outline;
				derivedFromHash = hash;
			}
			isInsideOut = false;
			return validState;
		}

		static int HashOf(float4[] planes)
		{
			unchecked
			{
				uint hash = 2166136261;
				for (int p = 0; p < planes.Length; p++)
				{
					var bits = math.asuint(planes[p]);
					hash = (hash ^ bits.x) * 16777619; hash = (hash ^ bits.y) * 16777619;
					hash = (hash ^ bits.z) * 16777619; hash = (hash ^ bits.w) * 16777619;
				}
				return hash == 0 ? 1 : (int)hash;     // 0 is "never derived"
			}
		}

		public bool Validate()
		{
			try
			{
				if (IsGivenAsPlanes)
					return ValidatePlanes();
				if (!IsValid)
                    return false;

			    errorMessage = string.Empty;
                if (version != kLatestVersion)
                    version = kLatestVersion;

				if (!brushOutline.ValidateData(out errorMessage))
                {
                    Debug.LogError(errorMessage);
                    validState = false;
                    return false;
				}

				// Generators give planes: an outline that carries its planes keeps them (the editor's tools fit them again
				// whenever they change the outline); only one without planes gets them fitted
				if (brushOutline.planes == null || brushOutline.planes.Length != brushOutline.polygons.Length)
					brushOutline.CalculatePlanes();

				// If the brush is concave, we set the generator to not be valid, so that when we commit, it will be reverted.
				// Not logged: it happens while a shape is dragged, and the inspector shows why (GetMessages)
				if (!brushOutline.ValidateShape(out errorMessage))
				{
					validState = false;
					return false;
				}

				{
                    // Detect if outline is inside-out and if so, just invert all polygons.
                    isInsideOut = brushOutline.IsInsideOut();
                    if (isInsideOut)
                    {
                        brushOutline.Invert();
                        isInsideOut = false;
                    }
                     
                }
                return true;
            }
            catch (Exception ex)
            {
                if (string.IsNullOrWhiteSpace(errorMessage))
                {
                    errorMessage = ex.ToString();
				}
                throw ex;
            }
        }

        /*
        public bool Generate(ref ChiselBrushContainer brushContainer)
        {
            Profiler.BeginSample("GenerateBrush");
            try
            {
                if (!IsValid)
                    return false;

                Profiler.BeginSample("EnsureSize");
                brushContainer.EnsureSize(1);
                Profiler.EndSample();

                Profiler.BeginSample("new_BrushMesh");
                BrushMesh brushMesh;
                if (brushContainer.brushMeshes[0] == null)
                {
                    brushMesh = new BrushMesh(brushOutline);
                    brushContainer.brushMeshes[0] = brushMesh;
                } else
                {
                    brushContainer.brushMeshes[0].CopyFrom(brushOutline);
                    brushMesh = brushContainer.brushMeshes[0];
                }
                Profiler.EndSample();

                Profiler.BeginSample("Definition.Validate");
                Validate();
                Profiler.EndSample();

                Profiler.BeginSample("Assign Materials");
                for (int p = 0; p < brushMesh.polygons.Length; p++)
                    brushMesh.polygons[p].surface = surfaceDefinition.surfaces[p];
                Profiler.EndSample();

                Profiler.BeginSample("BrushMesh.Validate");
                var valid = brushMesh.Validate();
                Profiler.EndSample();
                return valid;
            }
            finally
            {
                Profiler.EndSample();
            }
        }*/

        public UnityEngine.Hash128 GetInputHash()
        {
            var hash    = new UnityEngine.Hash128();
            var version = kLatestVersion;
            var state   = (isInsideOut ? 1 : 0) | (validState ? 2 : 0);
            hash.Append(ref version);
            hash.Append(ref state);
            if (brushOutline == null ||
                brushOutline.vertices == null ||
                brushOutline.halfEdges == null ||
                brushOutline.polygons == null)
            {
                var nothing = -1;
                hash.Append(ref nothing);
                return hash;
            }
            hash.Append(brushOutline.vertices);
            hash.Append(brushOutline.halfEdges);
            // A polygon holds a surface, which is a reference: only the shape is hashed here, the surfaces are
            // hashed with the component that owns them
            var polygonCount = brushOutline.polygons.Length;
            hash.Append(ref polygonCount);
            for (int p = 0; p < polygonCount; p++)
            {
                var polygon = brushOutline.polygons[p];
                hash.Append(ref polygon.firstEdge);
                hash.Append(ref polygon.edgeCount);
                hash.Append(ref polygon.descriptionIndex);
            }
            return hash;
        }

        public void OnEdit(IChiselHandles handles)
        {
        }

        // an invalid brush can have anything in it: what doesn't refer to something in it is left out
        public void DrawOutline(IChiselHandleRenderer renderer)
        {
            var vertices  = brushOutline?.vertices;
            var halfEdges = brushOutline?.halfEdges;
            var polygons  = brushOutline?.polygons;
            if (vertices == null || halfEdges == null || polygons == null)
                return;
            foreach (var polygon in polygons)
            {
                var last = polygon.firstEdge + polygon.edgeCount - 1;
                if (polygon.firstEdge < 0 || polygon.edgeCount < 2 || last >= halfEdges.Length)
                    continue;
                for (int previous = last, edge = polygon.firstEdge; edge <= last; previous = edge, edge++)
                {
                    var from = halfEdges[previous].vertexIndex;
                    var to   = halfEdges[edge].vertexIndex;
                    var twin = halfEdges[edge].twinIndex;
                    // drawn by its twin, when that has the same two vertices
                    if (twin >= 0 && twin < edge && halfEdges[twin].vertexIndex == from && halfEdges[twin].twinIndex == edge)
                        continue;
                    if (from >= 0 && from < vertices.Length && to >= 0 && to < vertices.Length)
                        renderer.RenderLine(vertices[from], vertices[to]);
                }
            }
        }

		public void GetMessages(IChiselMessageHandler messages)
        {
            if (!IsValid || !ValidState)
			{
                if (!string.IsNullOrWhiteSpace(errorMessage))
                {
                    if (messages.Destination == MessageDestination.Hierarchy)
                        messages.Warning("The brush is in an invalid state. View brush in inspector for more details.");
                    else
						messages.Warning(errorMessage);
                }
			}
		}
    }
} 
