using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	// Positions on a grid as hash map keys (MixedKey): a map picks a bucket by the low bits of a key's hash
	[TestFixture]
	public class MixedKeyTests
	{
		const int kBuckets = 1024;

		static List<float3> Grid()
		{
			var points = new List<float3>();
			for (int x = 0; x < 32; x++)
				for (int z = 0; z < 32; z++)
					points.Add(new float3(x * 0.25f, 1.5f, z * 0.25f));
			return points;
		}

		static int Buckets(IEnumerable<int> hashes)
		{
			var used = new HashSet<int>();
			foreach (var hash in hashes)
				used.Add(hash & (kBuckets - 1));
			return used.Count;
		}

		// A grid position's float bits end in zeros, and so does their hash by multiplying and adding them: a thousand
		// positions fall into a few buckets as they are, and into most of them mixed
		[Test]
		public void PositionsOnAGrid_FallIntoMostBuckets()
		{
			var grid = Grid();
			var raw = new List<int>(); var mixed = new List<int>();
			foreach (var p in grid)
			{
				raw.Add(p.GetHashCode());
				mixed.Add(new MixedKey<float3>(p).GetHashCode());
			}
			Assert.That(Buckets(raw), Is.LessThan(kBuckets / 16), "the positions' own hashes were expected to cluster");
			Assert.That(Buckets(mixed), Is.GreaterThan(kBuckets / 2), "mixed, the positions fall into a few buckets");
		}

		[Test]
		public void AMixedKey_FindsWhatItsValueFinds()
		{
			NativeParallelHashMap<MixedKey<float3x2>, int> map;
			using var _map = map = new NativeParallelHashMap<MixedKey<float3x2>, int>(16, Allocator.Temp);
			var edge = new float3x2(new float3(0.25f, 0, 1), new float3(0.5f, 0, 1));
			map[edge] = 3;
			Assert.That(map.TryGetValue(new float3x2(new float3(0.25f, 0, 1), new float3(0.5f, 0, 1)), out var value) && value == 3, Is.True);
			Assert.That(map.ContainsKey(new float3x2(new float3(0.5f, 0, 1), new float3(0.25f, 0, 1))), Is.False, "the other way round is another edge");
		}

		static List<int> ValuesOf<TKey>(NativeParallelMultiHashMap<TKey, int> map, TKey key) where TKey : unmanaged, System.IEquatable<TKey>
		{
			var values = new List<int>();
			if (map.TryGetFirstValue(key, out var value, out var it))
			{
				do values.Add(value); while (map.TryGetNextValue(out value, ref it));
			}
			return values;
		}

		static void RemoveValue<TKey>(NativeParallelMultiHashMap<TKey, int> map, TKey key, int value) where TKey : unmanaged, System.IEquatable<TKey>
		{
			if (!map.TryGetFirstValue(key, out var item, out var it))
				return;
			do
			{
				if (item == value) { map.Remove(it); return; }
			} while (map.TryGetNextValue(out item, ref it));
		}

		// The weld reads a position's values in the order a multi map gives them: a mixed key puts them in other buckets but
		// gives them in the same order, also after values were taken out and the map grew
		[Test]
		public void AMultiMapWithMixedKeys_GivesAKeysValuesInTheSameOrder()
		{
			var grid = Grid();
			NativeParallelMultiHashMap<int3, int> raw;
			NativeParallelMultiHashMap<MixedKey<int3>, int> mixed;
			using var _raw   = raw   = new NativeParallelMultiHashMap<int3, int>(16, Allocator.Temp);
			using var _mixed = mixed = new NativeParallelMultiHashMap<MixedKey<int3>, int>(16, Allocator.Temp);
			var random = new Random(7);
			for (int round = 0; round < 6; round++)
			{
				for (int i = 0; i < 3000; i++)
				{
					var key = math.asint(grid[random.NextInt(grid.Count)]);
					raw.Add(key, i + round * 10000);
					mixed.Add(new MixedKey<int3>(key), i + round * 10000);
				}
				for (int i = 0; i < 1000; i++)
				{
					var key    = math.asint(grid[random.NextInt(grid.Count)]);
					var values = ValuesOf(raw, key);
					if (values.Count == 0)
						continue;
					var value = values[random.NextInt(values.Count)];
					RemoveValue(raw, key, value);
					RemoveValue(mixed, new MixedKey<int3>(key), value);
				}
			}
			foreach (var p in grid)
			{
				var key = math.asint(p);
				Assert.That(ValuesOf(mixed, new MixedKey<int3>(key)), Is.EqualTo(ValuesOf(raw, key)), $"the values at {p}");
			}
		}
	}
}
