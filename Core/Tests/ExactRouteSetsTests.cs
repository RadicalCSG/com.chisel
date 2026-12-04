using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	// ExactFaceBuilder.RouteSegment keeps a category per set of brushes a segment lies inside: the category, and the
	// routing errors counted, are what routing it every time gives
	[TestFixture]
	public class ExactRouteSetsTests
	{
		const int kBrushes = 40;
		const int C = ExactFaceBuilder.kCategoryCount;

		// One region per brush; a routing of one lookup per brush in which a brush lying inside moves the input on by its
		// own amount, so every set of brushes inside routes to its own category, and one lookup short of rows, which
		// counts routing errors for some inputs
		static void Build(ref ExactFaceBuilder builder, ref ExactRouting routing)
		{
			builder.regions.Add(new ExactRegion { brush = -1 });
			for (int b = 0; b < kBrushes; b++)
			{
				builder.regions.Add(new ExactRegion { brush = b });
				builder.lineRegions.Add(b + 1);
				builder.leftInside.Add(0);
				builder.coveredCategory.Add((byte)CategoryIndex.Inside);
			}
			routing.levels.Add(new int3(0, kBrushes, 0));
			for (int k = 0; k < kBrushes; k++)
			{
				int rowCount = k == 7 ? 2 : C;
				routing.lookupStart.Add(routing.rows.Length / C);
				routing.lookupEnd.Add(routing.rows.Length / C + rowCount);
				routing.lookupBrush.Add(k);
				for (int input = 0; input < rowCount; input++)
					for (int category = 0; category < C; category++)
						routing.rows.Add((ushort)(category == (int)CategoryIndex.Inside ? (input + k + 1) % C : input));
			}
		}

		[Test]
		public void ASegment_IsRoutedAsRoutingItEveryTimeDoes()
		{
			var builder = ExactFaceBuilder.Create();
			var routing = ExactRouting.Create();
			try
			{
				Build(ref builder, ref routing);
				builder.StartRouteSets(ref routing);
				var random = new Random(3);
				int distinct = 0;
				var seen = new System.Collections.Generic.HashSet<string>();
				for (int trial = 0; trial < 400; trial++)
				{
					var key = new System.Text.StringBuilder();
					for (int b = 0; b < kBrushes; b++)
					{
						// a few brushes inside, so sets of the same size come up often
						bool inside = random.NextInt(16) == 0;
						builder.leftInside[b] = (byte)(inside ? 1 : 0);
						if (inside) key.Append(b).Append(',');
					}
					if (seen.Add(key.ToString())) distinct++;
					int errors = builder.routingErrors;
					int expected = builder.Route(ref builder.leftInside, ref routing);
					int expectedErrors = builder.routingErrors - errors;
					for (int again = 0; again < 2; again++)
					{
						errors = builder.routingErrors;
						Assert.That(builder.RouteSegment(ref builder.leftInside, ref routing), Is.EqualTo(expected), $"inside {key}");
						Assert.That(builder.routingErrors - errors, Is.EqualTo(expectedErrors), $"routing errors, inside {key}");
					}
				}
				Assert.That(distinct, Is.LessThan(400), "no set came up twice, so nothing was looked up");
			}
			finally
			{
				builder.Dispose();
				routing.Dispose();
			}
		}
	}
}
