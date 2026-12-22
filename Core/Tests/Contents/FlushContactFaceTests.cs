using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	[TestFixture]
	[Category("Contents")]
	public class FlushContactFaceTests
	{
		static readonly float4[] kSlab = {
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, -0.000000000f, +19.596250000f),
			new(-0.866081530f, +0.000124976f, +0.499902759f, -101.658394691f),
			new(+0.866003425f, +0.000000000f, -0.500038066f, +100.398516838f),
			new(-0.500290606f, -0.000216464f, -0.865857530f, -242.318658487f),
			new(+0.500173430f, +0.000000000f, +0.865925251f, +241.699207126f),
		};
		static readonly float4[] kBrush1 = {
			new(+0.499722453f, +0.000000000f, +0.866185586f, +241.608352902f),
			new(+0.865768711f, +0.000000000f, -0.500444342f, +100.646395536f),
			new(-0.865768711f, +0.000000000f, +0.500444342f, -100.760834020f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.748750000f),
			new(-0.499722453f, -0.000000000f, -0.866185586f, -241.646444038f),
		};
		static readonly float4[] kBrush2 = {
			new(+0.503088273f, -0.124296091f, +0.855250064f, +243.063754992f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.248869699f),
			new(+0.864507187f, +0.000000000f, -0.502620457f, +99.962850708f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -19.901250000f),
			new(-0.507020127f, -0.000000000f, -0.861934215f, -242.489550973f),
		};
		static readonly float4[] kBrush3 = {
			new(+0.507020127f, -0.000000000f, +0.861934215f, +242.470423797f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.320625000f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.173679285f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.248869699f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.901250000f),
			new(-0.507020127f, +0.000000000f, -0.861934215f, -242.489550973f),
		};
		static readonly float4[] kBrush4 = {
			new(+0.499722453f, +0.000000000f, +0.866185586f, +241.608670434f),
			new(+0.865768711f, +0.000000000f, -0.500444342f, +100.837676467f),
			new(-0.865768711f, +0.000000000f, +0.500444342f, -100.952114951f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.748750000f),
			new(-0.499722453f, -0.000000000f, -0.866185586f, -241.646761570f),
		};
		static readonly float4[] kBrush5 = {
			new(+0.492291101f, -0.124301967f, +0.861509427f, +241.811116845f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.440151225f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.363308066f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -19.901250000f),
			new(-0.496138938f, -0.000000000f, -0.868243142f, -241.227184908f),
		};
		static readonly float4[] kBrush6 = {
			new(+0.496138938f, -0.000000000f, +0.868243142f, +241.208056814f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.320625000f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.363308066f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.440151225f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.901250000f),
			new(-0.496138938f, +0.000000000f, -0.868243142f, -241.227184908f),
		};
		static readonly float4[] kBrush7 = {
			new(+0.499722453f, +0.000000000f, +0.866185586f, +241.608987966f),
			new(+0.865768711f, +0.000000000f, -0.500444342f, +101.028957398f),
			new(-0.865768711f, +0.000000000f, +0.500444342f, -101.143395882f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.748750000f),
			new(-0.499722453f, -0.000000000f, -0.866185586f, -241.647079102f),
		};
		static readonly float4[] kBrush8 = {
			new(+0.492817596f, -0.124455104f, +0.861186242f, +241.872141459f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.631432751f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.554589591f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -19.901250000f),
			new(-0.496138938f, -0.000000000f, -0.868243142f, -241.226712026f),
		};
		static readonly float4[] kBrush9 = {
			new(+0.496138938f, -0.000000000f, +0.868243142f, +241.207583931f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.320625000f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.554589591f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.631432751f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.901250000f),
			new(-0.496138938f, +0.000000000f, -0.868243142f, -241.226712026f),
		};
		static readonly float4[] kBrush10 = {
			new(+0.499722453f, +0.000000000f, +0.866185586f, +241.608352902f),
			new(+0.865768711f, +0.000000000f, -0.500444342f, +101.218587958f),
			new(-0.865768711f, +0.000000000f, +0.500444342f, -101.333026442f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.748750000f),
			new(-0.499722453f, -0.000000000f, -0.866185586f, -241.646444038f),
		};
		static readonly float4[] kBrush11 = {
			new(+0.503078551f, -0.124449057f, +0.855233537f, +243.066945139f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.821061532f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.745871117f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -19.901250000f),
			new(-0.507020127f, -0.000000000f, -0.861934215f, -242.494383508f),
		};
		static readonly float4[] kBrush12 = {
			new(+0.507020127f, -0.000000000f, +0.861934215f, +242.475256333f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.320625000f),
			new(+0.867013944f, +0.000000000f, -0.498283876f, +101.745871117f),
			new(-0.867013944f, +0.000000000f, +0.498283876f, -101.821061532f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.901250000f),
			new(-0.507020127f, +0.000000000f, -0.861934215f, -242.494383508f),
		};
		static readonly float4[] kBrush13 = {
			new(+0.499722453f, +0.000000000f, +0.866185586f, +241.608987966f),
			new(+0.865768711f, +0.000000000f, -0.500444342f, +100.456764977f),
			new(-0.865768711f, +0.000000000f, +0.500444342f, -100.571203461f),
			new(-0.000000000f, +1.000000000f, +0.000000000f, -20.358750000f),
			new(+0.000000000f, -1.000000000f, +0.000000000f, +19.748750000f),
			new(-0.499722453f, -0.000000000f, -0.866185586f, -241.647079102f),
		};
		static readonly float4[][] kNeighbors =
		{
			kBrush1, kBrush2, kBrush3, kBrush4, kBrush5, kBrush6, kBrush7, kBrush8, kBrush9, kBrush10, kBrush11, kBrush12, kBrush13
		};

		// Surface 6 is the slab's sixth side
		static float3 FaceNormal => kSlab[5].xyz;

		static ContentsSceneNode Brush(string name, float4[] planes) => ContentsSceneNode.Brush(planes, name: name);

		static ContentsTreeHarness BuildAndUpdate(ContentsScene scene)
		{
			var harness = ContentsTreeHarness.Build(scene);
			Assert.That(harness.Update(), Is.True, "the CSG update did not run");
			Assert.That(harness.Delivered, Is.True, "no meshes were delivered: " + harness.LastUpdateReport);
			return harness;
		}

		// How much of surface 6 the slab draws, in square meters
		static double FaceArea(ContentsTreeHarness harness, ContentsSceneNode slab)
		{
			double area = 0;
			foreach (var triangle in harness.Triangles)
			{
				if (harness.NodeOf(triangle.brushID) != slab)
					continue;
				if (math.dot(triangle.surfaceNormal, FaceNormal) < 0.999f)
					continue;
				area += math.length(math.cross((double3)triangle.b - triangle.a, (double3)triangle.c - triangle.a)) * 0.5;
			}
			return area;
		}

		// On its own the slab draws the whole wall: 40 units tall by about 64 long, so roughly 0.76 x 1.22 m
		[Test]
		public void TheSlabAlone_DrawsSurface6()
		{
			var slab = Brush("slab", kSlab);
			using var harness = BuildAndUpdate(new ContentsScene().Add(slab));
			Assert.That(FaceArea(harness, slab), Is.GreaterThan(0.5), "the slab does not draw surface 6 even by itself");
		}

		// The area the slab keeps when it stands with these neighbors, against the area it keeps alone
		static (double remaining, double alone) WallAgainst(params int[] neighbors)
		{
			double alone;
			{
				var only = Brush("slab", kSlab);
				using var harness = BuildAndUpdate(new ContentsScene().Add(only));
				alone = FaceArea(harness, only);
			}

			var slab = Brush("slab", kSlab);
			var scene = new ContentsScene().Add(slab);
			foreach (var i in neighbors)
				scene.Add(Brush($"neighbor {i}", kNeighbors[i]));
			using var withNeighbors = BuildAndUpdate(scene);
			return (FaceArea(withNeighbors, slab), alone);
		}

		const double kAreaNoise = 1e-3;
		static void TheyTakeNoMoreThanTheyDoSeparately(params int[] neighbors)
		{
			var report = new System.Text.StringBuilder();
			double alone = 0, budget = 0;
			foreach (var i in neighbors)
			{
				var (remainingAlone, aloneArea) = WallAgainst(i);
				alone = aloneArea;
				budget += aloneArea - remainingAlone;
				report.AppendLine($"   neighbor {i} alone takes {aloneArea - remainingAlone:0.0000} m2");
			}

			var (remaining, _) = WallAgainst(neighbors);
			var taken = alone - remaining;
			report.AppendLine($"   together they take {taken:0.0000} m2, and may take at most {budget:0.0000}");
			Assert.That(taken, Is.LessThanOrEqualTo(budget + (alone * kAreaNoise)),
				$"surface 6 keeps {remaining:0.0000} m2 of {alone:0.0000}: the neighbors took {taken:0.0000} m2 of wall " +
				$"between them, more than the {budget:0.0000} m2 they take one at a time, so the loss is not geometry:"
				+ System.Environment.NewLine + report);
		}

		[Test]
		public void EachNeighborOnItsOwn_TakesOnlyItsOwnSliver()
		{
			var report = new System.Text.StringBuilder();
			bool failed = false;
			for (int i = 0; i < kNeighbors.Length; i++)
			{
				var (remaining, alone) = WallAgainst(i);
				report.AppendLine($"   slab + neighbor {i}: {remaining:0.0000} m2 of {alone:0.0000}");
				failed |= remaining <= alone * 0.9;
			}
			if (failed)
				Assert.Fail("a single neighbor took more than a tenth of the wall:" + System.Environment.NewLine + report);
		}

		[Test]
		public void TwoOfThemTogether_TakeNoMoreThanTheyDoSeparately()
		{
			TheyTakeNoMoreThanTheyDoSeparately(0, 1);
		}

		// The same pair, with the wedge added before the post: the result doesn't depend on which brush is later in the tree
		[Test]
		public void TwoOfThemTheOtherWayAround_TakeNoMoreThanTheyDoSeparately()
		{
			TheyTakeNoMoreThanTheyDoSeparately(1, 0);
		}

		[Test]
		public void TheNeighborsCrossingIt_TakeNoMoreThanTheyDoSeparately()
		{
			var all = new int[kNeighbors.Length];
			for (int i = 0; i < all.Length; i++)
				all[i] = i;
			TheyTakeNoMoreThanTheyDoSeparately(all);
		}

		[Test]
		public void EveryPairOfThem_TakesNoMoreThanItsTwoDoSeparately()
		{
			var alone = new double[kNeighbors.Length];
			double whole = 0;
			for (int i = 0; i < kNeighbors.Length; i++)
			{
				var (remaining, aloneArea) = WallAgainst(i);
				alone[i] = aloneArea - remaining;
				whole = aloneArea;
			}

			var report = new System.Text.StringBuilder();
			int broken = 0;
			for (int i = 0; i < kNeighbors.Length; i++)
			{
				for (int j = i + 1; j < kNeighbors.Length; j++)
				{
					var (remaining, _) = WallAgainst(i, j);
					var taken = whole - remaining;
					var budget = alone[i] + alone[j];
					if (taken <= budget + (whole * kAreaNoise))
						continue;
					broken++;
					report.AppendLine($"   {i} and {j} take {taken:0.0000} m2 where {budget:0.0000} is all they account for");
				}
			}
			if (broken > 0)
				Assert.Fail($"{broken} of the 78 pairs took more wall than the two brushes take one at a time:"
					+ System.Environment.NewLine + report);
		}

	}
}
