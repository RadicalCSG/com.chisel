using NUnit.Framework;

namespace Chisel.Core.Tests
{
	// ExactLineIndex finds the line an edge of a face lies on as comparing it with every line would
	[TestFixture]
	public class ExactLineIndexTests
	{
		const long kUnit = 1L << ExactPlane.kPointShift;

		static ExactPoint P(double x, double y, double z) => new ExactPoint((long)(x * kUnit), (long)(y * kUnit), (long)(z * kUnit));

		// The plane through a line of the floor (y = 0.25) from (x0, z0) to (x1, z1), tilted by `lean` out of the vertical, made
		// from points `scale` apart: the same line in the floor from planes of other sizes and slants
		static ExactPlane Wall(double x0, double z0, double x1, double z1, double lean, double scale)
		{
			var dx = (x1 - x0) * scale; var dz = (z1 - z0) * scale;
			return ExactPlane.FromPoints(P(x0, 0.25, z0), P(x0 + dx, 0.25, z0 + dz), P(x0 + lean * dz, 1.25, z0 - lean * dx));
		}

		static int Scan(in ExactPlane face, ref ExactList<ExactLine> lines, in ExactPlane plane, int planeId, out int orientation)
		{
			for (int l = 0; l < lines.Length; l++)
			{
				orientation = ExactLineIndex.Match(face, lines[l], plane, planeId);
				if (orientation != 0)
					return l;
			}
			orientation = 0;
			return -1;
		}

		[Test]
		public void AnEdge_FindsTheLineAScanFinds()
		{
			var face    = ExactPlane.FromPoints(P(0, 0.25, 0), P(0, 0.25, 1), P(1, 0.25, 0));
			var planes  = new System.Collections.Generic.List<(ExactPlane plane, int id)>();
			var random  = new Unity.Mathematics.Random(11);
			int nextId  = 0;
			// lines along both axes and diagonals, each made several times: other sizes, slants and the other way round
			for (int i = 0; i < 40; i++)
			{
				// apart: z for the lines along x, x for those along z, x - z for the diagonals
				double x = i * 1.25 - 20, z = 10 - i * 0.75;
				var (dx, dz) = (i % 3) switch { 0 => (1.0, 0.0), 1 => (0.0, 1.0), _ => (1.0, 1.0) };
				for (int copy = 0; copy < 4; copy++)
				{
					var reverse = (copy & 1) != 0;
					var plane = reverse ? Wall(x + dx, z + dz, x, z, copy * 0.5, 1 + copy)
										: Wall(x, z, x + dx, z + dz, copy * 0.25, 1 + copy);
					planes.Add((plane, nextId++));
					if (copy == 0)
						planes.Add((plane, nextId - 1));    // the same plane again, as another region's edge on it would be
				}
			}
			// shuffled, so lines are found in any order
			for (int i = planes.Count - 1; i > 0; i--)
			{
				int j = random.NextInt(i + 1);
				(planes[i], planes[j]) = (planes[j], planes[i]);
			}

			var lines = new ExactList<ExactLine>(16);
			var index = ExactLineIndex.Create();
			try
			{
				int indexed = 0;
				foreach (var (plane, id) in planes)
				{
					int expected = Scan(face, ref lines, plane, id, out var expectedOrientation);
					int found = index.Find(face, ref lines, plane, id, out var orientation);
					Assert.That((found, orientation), Is.EqualTo((expected, expectedOrientation)), $"plane {id}");
					if (found < 0)
					{
						index.Add(face, plane, lines.Length);
						lines.Add(new ExactLine { plane = plane, planeId = id });
					} else
						indexed++;
				}
				Assert.That(lines.Length, Is.EqualTo(40), "every line once");
				Assert.That(indexed, Is.EqualTo(planes.Count - 40), "every other edge found on its line");
			}
			finally
			{
				lines.Dispose();
				index.Dispose();
			}
		}
	}
}
