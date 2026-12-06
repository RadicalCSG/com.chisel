using Unity.Mathematics;
using Unity.Collections;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        public static bool GenerateStadium(float3 origin, float width, float height, float length,
                                                  float backLength,  int backSides,
                                                  float frontLength, int frontSides,
                                                  in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                  out BlobAssetReference<BrushMeshBlob> brushMesh,
                                                  Allocator allocator = Allocator.Persistent)// Indirect
		{
            brushMesh = BlobAssetReference<BrushMeshBlob>.Null;
			using var builder = new BlobBuilder(Allocator.Temp);
			ref var root = ref builder.ConstructRoot<BrushMeshBlob>();
			ref var surfaceDefinition = ref surfaceDefinitionBlob.Value;
			var localVertices = GenerateStadiumVertices(origin, width, height, length,
														backLength, backSides,
														frontLength, frontSides, in builder, ref root);

			var sides = StadiumSides(length, backLength, backSides, frontLength, frontSides);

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
        public static int StadiumSides(float length, float backLength, int backSides, float frontLength, int frontSides)
        {
            var haveRoundedBack     = (backLength  > 0) && (backSides  > 1);
            var haveRoundedFront    = (frontLength > 0) && (frontSides > 1);
            var haveCenter			= (length - ((haveRoundedBack ? backLength : 0) + (haveRoundedFront ? frontLength : 0))) >= ChiselStadium.kNoCenterEpsilon;
            return (haveCenter ? 2 : 0) + (haveRoundedBack ? backSides : 1) + (haveRoundedFront ? frontSides : 1);
        }

        // its bottom vertices, then its top ones: built downwards at a negative height, so its bottom is below its top
        // and it is the right way out
        public static BlobBuilderArray<float3> GenerateStadiumVertices(float3 origin, float diameter, float height, float length,
                                                                       float backLength, int backSides,
                                                                       float frontLength, int frontSides,
                                                                       in BlobBuilder builder,
                                                                       ref BrushMeshBlob root)
        {
            var haveRoundedBack     = (backLength  > 0) && (backSides  > 1);
            var haveRoundedFront    = (frontLength > 0) && (frontSides > 1);
            var haveCenter			= (length - ((haveRoundedBack ? backLength : 0) + (haveRoundedFront ? frontLength : 0))) >= ChiselStadium.kNoCenterEpsilon;
            var sides               = StadiumSides(length, backLength, backSides, frontLength, frontSides);
            var bottomY             = math.min(height, 0);

            var radius			= diameter * 0.5f;

            var vertices = builder.Allocate(ref root.localVertices, sides * 2);
            
            int vertexIndex = 0;
            if (!haveRoundedBack)
            {
                vertices[vertexIndex] = new float3(-radius, 0, length * -0.5f); vertexIndex++;
                vertices[vertexIndex] = new float3( radius, 0, length * -0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= math.radians(-180.0f);
                var degreePerSegment	= math.radians(180.0f / backSides);
                var center				= new float3(0, 0, (length * -0.5f) + backLength);
                for (int s = 0; s <= backSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * backLength);

                    vertices[vertexIndex] = new float3(x, y, z);
                    vertexIndex++;
                }
            }

            if (!haveCenter)
                vertexIndex--;

            //vertexIndex = definition.firstFrontSide;
            if (!haveRoundedFront)
            {
                vertices[vertexIndex] = new float3( radius, 0, length * 0.5f); vertexIndex++;
                vertices[vertexIndex] = new float3(-radius, 0, length * 0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= 0.0f;
                var degreePerSegment	= math.radians(180.0f / frontSides);
                var center				= new float3(0, 0, (length * 0.5f) - frontLength);
                for (int s = 0; s <= frontSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * frontLength);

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
            var backSides		= definition.settings.backSides;
            var frontSides		= definition.settings.frontSides;
            var sides			= definition.settings.Sides;

            var length			= definition.settings.length;
            var backLength		= definition.settings.backLength;
            var frontLength	= definition.settings.frontLength;
            var diameter		= definition.settings.width;
            var radius			= diameter * 0.5f;

            if (vertices == null ||
                vertices.Length != sides * 2)
                vertices		= new Vector3[sides * 2];
            
            var firstBackSide	= definition.settings.FirstBackSide;
            var lastBackSide		= definition.settings.LastBackSide;
            var firstFrontSide = definition.settings.FirstFrontSide;
            var lastFrontSide  = definition.settings.LastFrontSide;

            var haveCenter		= definition.settings.HaveCenter;
            
            int vertexIndex = 0;
            if (!definition.settings.HaveRoundedBack)
            {
                vertices[vertexIndex] = new Vector3(-radius, 0, length * -0.5f); vertexIndex++;
                vertices[vertexIndex] = new Vector3( radius, 0, length * -0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= -180.0f * Mathf.Deg2Rad;
                var degreePerSegment	= (180.0f / backSides) * Mathf.Deg2Rad;
                var center				= new Vector3(0, 0, (length * -0.5f) + backLength);
                for (int s = 0; s <= backSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * backLength);

                    vertices[vertexIndex] = new Vector3(x, y, z);
                    vertexIndex++;
                }
            }

            if (!haveCenter)
                vertexIndex--;

            //vertexIndex = definition.firstFrontSide;
            if (!definition.settings.HaveRoundedFront)
            {
                vertices[vertexIndex] = new Vector3( radius, 0, length * 0.5f); vertexIndex++;
                vertices[vertexIndex] = new Vector3(-radius, 0, length * 0.5f); vertexIndex++;
            } else
            {
                var degreeOffset		= 0.0f * Mathf.Deg2Rad;
                var degreePerSegment	= (180.0f / frontSides) * Mathf.Deg2Rad;
                var center				= new Vector3(0, 0, (length * 0.5f) - frontLength);
                for (int s = 0; s <= frontSides; s++)
                {
                    var hRad = (s * degreePerSegment) + degreeOffset;

                    var x = center.x + (math.cos(hRad) * radius);
                    var y = center.y;
                    var z = center.z + (math.sin(hRad) * frontLength);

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