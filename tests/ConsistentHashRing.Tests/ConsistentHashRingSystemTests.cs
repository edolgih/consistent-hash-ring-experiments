using FluentAssertions;

namespace ConsistentHashRing.Tests;

/*
 Системные сценарии consistent hash ring при изменении состава узлов.
 Фокус на стабильности распределения ключей и минимальном перемещении.
 Проверяет общий баланс и предсказуемость распределения.
 */
[Trait("Category", "Behavior")]
public class ConsistentHashRingSystemTests
{
	[Fact]
	public void AddNode_WhenNewNodeAdded_ReassignsOnlySubsetOfKeys()
	{
		// Arrange
		var sut = CreateRing(replicasPerNode: 200,
			"10.0.0.1:5432",
			"10.0.0.2:5432");

		var keys = CreateKeys(count: 2000, prefix: "k");

		var before = GetAssignments(sut, keys);

		// Act
		sut.AddNode("10.0.0.3:5432", replicas: 200);
		var after = GetAssignments(sut, keys);

		// Assert
		var moved = CountMoved(before, after);

		moved.Should().BeGreaterThan(0);
		moved.Should().BeLessThan(2000);
		moved.Should().BeLessThan(1000);
	}

	[Fact]
	public void AddNode_WithMoreReplicas_ImprovesDistributionBalance()
	{
		// Arrange
		var nodes = new[]
		{
			"10.0.0.1:5432",
			"10.0.0.2:5432",
			"10.0.0.3:5432"
		};

		var lowReplicasRing = CreateRing(replicasPerNode: 10, nodes);
		var highReplicasRing = CreateRing(replicasPerNode: 200, nodes);

		var keys = CreateKeys(count: 5000, prefix: "k");

		// Act
		var lowImbalance = CalculateImbalance(lowReplicasRing, nodes, keys);
		var highImbalance = CalculateImbalance(highReplicasRing, nodes, keys);

		// Assert
		highImbalance.Should().BeLessThan(lowImbalance);
	}

	// ---------------- helpers (new) ----------------

	private static ConsistentHashRing<string> CreateRing(int replicasPerNode, params string[] nodes)
	{
		var sut = new ConsistentHashRing<string>(new Fnv1aHash32(), new StringNodeKeySelector());

		foreach (var node in nodes)
			sut.AddNode(node, replicas: replicasPerNode);

		return sut;
	}

	private static IReadOnlyList<string> CreateKeys(int count, string prefix)
	{
		var keys = new List<string>(capacity: count);

		for (var i = 0; i < count; i++)
			keys.Add($"{prefix}{i}");

		return keys;
	}

	private static IReadOnlyDictionary<string, string> GetAssignments(ConsistentHashRing<string> ring, IReadOnlyList<string> keys)
	{
		var map = new Dictionary<string, string>(capacity: keys.Count);

		for (var i = 0; i < keys.Count; i++)
		{
			var key = keys[i];
			map[key] = ring.GetNode(key);
		}

		return map;
	}

	private static int CountMoved(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after)
	{
		var moved = 0;

		foreach (var (key, beforeNode) in before)
		{
			var afterNode = after[key];
			if (!StringComparer.Ordinal.Equals(beforeNode, afterNode))
				moved++;
		}

		return moved;
	}

	private static int CalculateImbalance(ConsistentHashRing<string> ring, IReadOnlyList<string> nodes, IReadOnlyList<string> keys)
	{
		var counts = new Dictionary<string, int>(capacity: nodes.Count);

		for (var i = 0; i < nodes.Count; i++)
			counts[nodes[i]] = 0;

		for (var i = 0; i < keys.Count; i++)
		{
			var node = ring.GetNode(keys[i]);
			counts[node] = counts[node] + 1;
		}

		var min = int.MaxValue;
		var max = int.MinValue;

		foreach (var node in nodes)
		{
			var c = counts[node];
			if (c < min) min = c;
			if (c > max) max = c;
		}

		return max - min;
	}

	private sealed class StringNodeKeySelector : INodeKeySelector<string>
	{
		public string GetNodeKey(string node) => node;
	}

	private sealed class Fnv1aHash32 : IHash32
	{
		public uint Hash(string value)
		{
			// FNV-1a 32-bit (простая, быстрая, детерминированная)
			const uint offsetBasis = 2166136261;
			const uint prime = 16777619;

			var hash = offsetBasis;

			for (var i = 0; i < value.Length; i++)
			{
				hash ^= value[i];
				hash *= prime;
			}

			return hash;
		}
	}
}
