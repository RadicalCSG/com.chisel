using NUnit.Framework;

namespace Chisel.Core.Tests
{
	// A loop with many nodes is clipped into ears with a grid of its nodes: the same triangles as without it
	[TestFixture]
	public class ExactTriangulatorGridTests
	{
		struct Face : System.IDisposable
		{
			public ExactPlane plane;
			public ExactList<ExactOutputVertex> vertices;
			public ExactList<ExactOutputEdge>   edges;
			public ExactList<ExactLine>         lines;

			public void Dispose() { vertices.Dispose(); edges.Dispose(); lines.Dispose(); }
		}

		static int Line(ref Face face, ExactPlane plane)
		{
			face.lines.Add(new ExactLine { plane = plane, planeId = face.lines.Length });
			return face.lines.Length - 1;
		}

		static int Vertex(ref Face face, ExactPlane x, ExactPlane y, double u, double v)
		{
			face.vertices.Add(new ExactOutputVertex { vertex = ExactVertex.Intersect(face.plane, x, y), x = (float)u, y = (float)v, z = 0 });
			return face.vertices.Length - 1;
		}

		// A rectangle on the lines x = x0, x1 and y = y0, y1: counter-clockwise as the face's outside, clockwise as a hole.
		// On the floor z = 0 an edge on x = c runs along +y forward, one on y = c along -x.
		static void Rectangle(ref Face face, double x0, double y0, double x1, double y1, bool hole)
		{
			ExactPlane X(double c) => ExactPlane.Quantize(1, 0, 0, -c);
			ExactPlane Y(double c) => ExactPlane.Quantize(0, 1, 0, -c);
			int left = Line(ref face, X(x0)), right = Line(ref face, X(x1)), bottom = Line(ref face, Y(y0)), top = Line(ref face, Y(y1));
			int a = Vertex(ref face, X(x0), Y(y0), x0, y0), b = Vertex(ref face, X(x1), Y(y0), x1, y0);
			int c = Vertex(ref face, X(x1), Y(y1), x1, y1), d = Vertex(ref face, X(x0), Y(y1), x0, y1);
			void Edge(ref Face f, int from, int to, int line, bool forward) =>
				f.edges.Add(new ExactOutputEdge { from = from, to = to, line = line, forward = (byte)(forward ? 1 : 0) });
			if (!hole)
			{
				Edge(ref face, a, b, bottom, false); Edge(ref face, b, c, right, true);
				Edge(ref face, c, d, top, true);     Edge(ref face, d, a, left, false);
			} else
			{
				Edge(ref face, a, d, left, true);    Edge(ref face, d, c, top, false);
				Edge(ref face, c, b, right, false);  Edge(ref face, b, a, bottom, true);
			}
		}

		static int[] Triangulate(int gridAbove)
		{
			var face = new Face
			{
				plane    = ExactPlane.Quantize(0, 0, 1, 0),
				vertices = new ExactList<ExactOutputVertex>(64),
				edges    = new ExactList<ExactOutputEdge>(64),
				lines    = new ExactList<ExactLine>(64)
			};
			var triangulator = ExactTriangulator.Create();
			var triangles    = new ExactList<int>(64);
			try
			{
				triangulator.gridAbove = gridAbove;
				Rectangle(ref face, -1, -1, 41, 31, false);
				var random = new Unity.Mathematics.Random(5);
				for (int x = 0; x < 10; x++)
					for (int y = 0; y < 8; y++)
					{
						double u = x * 4 + random.NextInt(0, 4) * 0.25, v = y * 3.75 + random.NextInt(0, 4) * 0.25;
						Rectangle(ref face, u, v, u + 1 + random.NextInt(0, 6) * 0.25, v + 0.75 + random.NextInt(0, 6) * 0.25, true);
					}
				var failure = triangulator.Triangulate(face.plane, ref face.vertices, ref face.edges, ref face.lines, ref triangles);
				Assert.That(failure, Is.EqualTo(ExactTriangulationFailure.None));
				var result = new int[triangles.Length];
				for (int t = 0; t < result.Length; t++)
					result[t] = triangles[t];
				return result;
			}
			finally
			{
				triangles.Dispose();
				triangulator.Dispose();
				face.Dispose();
			}
		}

		[Test]
		public void AFaceWithManyHoles_IsCutIntoTheSameTrianglesWithAndWithoutTheGrid()
		{
			var scanned = Triangulate(int.MaxValue);
			var gridded = Triangulate(4);
			// 324 corners and 80 holes: corners + 2 holes - 2 triangles
			Assert.That(scanned.Length / 3, Is.EqualTo(324 + 2 * 80 - 2), "the face was not cut around every hole");
			Assert.That(gridded, Is.EqualTo(scanned));
		}
	}
}
