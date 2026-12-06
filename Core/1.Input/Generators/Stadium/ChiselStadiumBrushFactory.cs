using Unity.Mathematics;
using Unity.Collections;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        public static bool GenerateStadium(float3 origin, float width, float height, float length,
                                                  float topLength,     int topSides,
                                                  float bottomLength,  int bottomSides, 
                                                  in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                  out BlobAssetReference<BrushMeshBlob> brushMesh,
                                                  Allocator allocator = Allocator.Persistent)// Indirect
		{
            brushMesh = BlobAssetReference<BrushMeshBlob>.Null;
			using var builder = new BlobBuilder(Allocator.Temp);
			ref var root = ref builder.ConstructRoot<BrushMeshBlob>();
			ref var surfaceDefinition = ref surfaceDefinitionBlob.Value;
			var localVertices = GenerateStadiumVertices(origin, width, height, length,
														topLength, topSides,
														bottomLength, bottomSides, in builder, ref root);

			var sides = StadiumSides(length, topLength, topSides, bottomLength, bottomSides);

			var arrays = CreateExtrudedSubMesh(sides, 0, 1,
											   localVertices, in surfaceDefinitionBlob, in builder, ref root);
			var polygons = arrays.polygons;
			var halfEdges = arrays.halfEdges;

			// as a box: its top and bottom, its straight sides left and right, and its ends (rounded or not) at the front
			// and back
			for (int p = 0; p < polygons.Length; p++)
			{
				var normal = CalculatePlane(in polygons[p], in halfEdges, in localVertices).xyz;
				BoxSides side;
				if (math.abs(normal.y) > 0.5f)
					side = normal.y > 0 ? BoxSides.Top : BoxSides.Bottom;
				else if (math.abs(normal.x) > 0.9999f)
					side = normal.x > 0 ? BoxSides.Right : BoxSides.Left;
				else
					side = normal.z > 0 ? BoxSides.Front : BoxSides.Back;
				SetSurface(ref polygons[p], (int)side, ref surfaceDefinition);
			}

			if (!Validate(in localVertices, in halfEdges, in polygons, logErrors: true))
				return false;

			var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
			root.localPlaneCount = polygons.Length;
			var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
			CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
			UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
			root.localBounds = CalculateBounds(in localVertices);
			brushMesh = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Allocator.Persistent / Confirmed to dispose
			return true;
		}

        /// <summary>The sides around a stadium: each rounded end its sides, an end that isn't rounded one, and the two
        /// straight sides between them when its ends don't meet</summary>
        public static int StadiumSides(float length, float topLength, int topSides, float bottomLength, int bottomSides)
        {
            var haveRoundedTop      = (topLength    > 0) && (topSides    > 1);
            var haveRoundedBottom   = (bottomLength > 0) && (bottomSides > 1);
            var haveCenter			= (length - ((haveRoundedTop ? topLength : 0) + (haveRoundedBottom ? bottomLength : 0))) >= ChiselStadium.kNoCenterEpsilon;
            return (haveCenter ? 2 : 0) + (haveRoundedTop ? topSides : 1) + (haveRoundedBottom ? bottomSides : 1);
        }

        // its bottom vertices, then its top ones: built downwards at a negative height, so its bottom is below its top
        // and it is the right way out
        public static BlobBuilderArray<float3> GenerateStadiumVertices(float3 origin, float diameter, float height, float length,
                                                                       float topLength, int topSides,
                                                                       float bottomLength, int bottomSides,
                                                                       in BlobBuilder builder,
                                                                       ref BrushMeshBlob root)
        {
            var haveRoundedTop      = (topLength    > 0) && (topSides    > 1);
            var haveRoundedBottom   = (bottomLength > 0) && (bottomSides > 1);
            var haveCenter			= (length - ((haveRoundedTop ? topLength : 0) + (haveRoundedBottom ? bottomLength : 0))) >= ChiselStadium.kNoCenterEpsilon;
            var sides               = StadiumSides(length, topLength, topSides, bottomLength, bottomSides);
            var bottomY             = math.min(height, 0);

            var radius			= diameter * 0.5f;

            var vertices = builder.Allocate(ref root.localVertices, sides * 2);
            
            int vertexIndex = 0;
            if (!haveRoundedTop)
            {
                vertices[vertexIndex] = new float3(-radius, 0, length * -0.5f); vertexIndex++;
                vertices[vertexIndex] = new float3( radius, 0, length * -0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= math.radians(-180.0f);
                var degreePerSegment	= math.radians(180.0f / topSides);
                var center				= new float3(0, 0, (length * -0.5f) + topLength);
                for (int s = 0; s <= topSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * topLength);

                    vertices[vertexIndex] = new float3(x, y, z);
                    vertexIndex++;
                }
            }

            if (!haveCenter)
                vertexIndex--;

            //vertexIndex = definition.firstBottomSide;
            if (!haveRoundedBottom)
            {
                vertices[vertexIndex] = new float3( radius, 0, length * 0.5f); vertexIndex++;
                vertices[vertexIndex] = new float3(-radius, 0, length * 0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= 0.0f;
                var degreePerSegment	= math.radians(180.0f / bottomSides);
                var center				= new float3(0, 0, (length * 0.5f) - bottomLength);
                for (int s = 0; s <= bottomSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * bottomLength);

                    vertices[vertexIndex] = new float3(x, y, z);
                    vertexIndex++;
                }
            }

            var extrusion = new float3(0, 1, 0) * math.abs(height);
            for (int s = 0; s < sides; s++)
            {
                vertices[s].y = bottomY;
                vertices[s] += origin;
                vertices[s + sides] = vertices[s] + extrusion;
            }
            return vertices;
        }

        public static bool GenerateStadiumVertices(ChiselStadiumDefinition definition, ref Vector3[] vertices)
        {
            var topSides		= definition.settings.topSides;
            var bottomSides		= definition.settings.bottomSides;
            var sides			= definition.settings.Sides;

            var length			= definition.settings.length;
            var topLength		= definition.settings.topLength;
            var bottomLength	= definition.settings.bottomLength;
            var diameter		= definition.settings.width;
            var radius			= diameter * 0.5f;

            if (vertices == null ||
                vertices.Length != sides * 2)
                vertices		= new Vector3[sides * 2];
            
            var firstTopSide	= definition.settings.FirstTopSide;
            var lastTopSide		= definition.settings.LastTopSide;
            var firstBottomSide = definition.settings.FirstBottomSide;
            var lastBottomSide  = definition.settings.LastBottomSide;

            var haveCenter		= definition.settings.HaveCenter;
            
            int vertexIndex = 0;
            if (!definition.settings.HaveRoundedTop)
            {
                vertices[vertexIndex] = new Vector3(-radius, 0, length * -0.5f); vertexIndex++;
                vertices[vertexIndex] = new Vector3( radius, 0, length * -0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= -180.0f * Mathf.Deg2Rad;
                var degreePerSegment	= (180.0f / topSides) * Mathf.Deg2Rad;
                var center				= new Vector3(0, 0, (length * -0.5f) + topLength);
                for (int s = 0; s <= topSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * topLength);

                    vertices[vertexIndex] = new Vector3(x, y, z);
                    vertexIndex++;
                }
            }

            if (!haveCenter)
                vertexIndex--;

            //vertexIndex = definition.firstBottomSide;
            if (!definition.settings.HaveRoundedBottom)
            {
                vertices[vertexIndex] = new Vector3( radius, 0, length * 0.5f); vertexIndex++;
                vertices[vertexIndex] = new Vector3(-radius, 0, length * 0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= 0.0f * Mathf.Deg2Rad;
                var degreePerSegment	= (180.0f / bottomSides) * Mathf.Deg2Rad;
                var center				= new Vector3(0, 0, (length * 0.5f) - bottomLength);
                for (int s = 0; s <= bottomSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * bottomLength);

                    vertices[vertexIndex] = new Vector3(x, y, z);
                    vertexIndex++;
                }
            }

            var extrusion = new Vector3(0, 1, 0) * definition.settings.height;
            var origin    = (Vector3)definition.settings.origin;
            for (int s = 0; s < sides; s++)
            {
                vertices[s] += origin;
                vertices[s + sides] = vertices[s] + extrusion;
            }
            return true;
        }

    }
}