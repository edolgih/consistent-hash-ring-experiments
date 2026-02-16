using FluentAssertions;
using NSubstitute;

namespace ConsistentHashRing.Tests;

/*
 Юнит-тесты основных операций consistent hash ring.
 Фокус на выборе узла для ключа и корректности изменения кольца.
 Проверяет детерминизм и базовые граничные случаи.
 */
[Trait("Category", "Unit")]
public class ConsistentHashRingUnitTests
{
	[Fact]
	public void GetNode_WhenRingIsEmpty_ThrowsInvalidOperationException()
	{
		// Arrange
		var sut = CreateSut<string>();

		// Act
		var act = () => sut.GetNode("k1");

		// Assert
		act.Should().Throw<InvalidOperationException>();
	}

	[Fact]
	public void GetNode_WhenKeyIsNull_ThrowsArgumentNullException()
	{
		// Arrange
		var sut = CreateSut<string>();

		// Act
		var act = () => sut.GetNode(null!);

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void AddNode_WithNullNode_ThrowsArgumentNullException()
	{
		// Arrange
		var sut = CreateSut<string>();

		// Act
		var act = () => sut.AddNode(null!);

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void AddNode_WithReplicasLessThan1_ThrowsArgumentOutOfRangeException()
	{
		// Arrange
		var sut = CreateSut<string>();

		// Act
		var act = () => sut.AddNode("n1", replicas: 0);

		// Assert
		act.Should().Throw<ArgumentOutOfRangeException>();
	}

	[Fact]
	public void AddNode_WhenNodeKeySelectorReturnsNull_ThrowsArgumentException()
	{
		// Arrange
		var sut = CreateSutWithNullNodeKeySelector<string>();

		// Act
		var act = () => sut.AddNode("n1", replicas: 1);

		// Assert
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void RemoveNode_WhenNodeIsMissing_ReturnsFalse()
	{
		// Arrange
		var sut = CreateSut<string>();

		// Act
		var actual = sut.RemoveNode("n1");

		// Assert
		actual.Should().BeFalse();
	}

	[Fact]
	public void RemoveNode_WhenNodeExists_ReturnsTrue()
	{
		// Arrange
		var sut = CreateSutWithTwoNodes(out var n1, out _);

		// Act
		var actual = sut.RemoveNode(n1);

		// Assert
		actual.Should().BeTrue();
	}

	[Fact]
	public void RemoveNode_WhenNodeKeySelectorReturnsNull_ThrowsArgumentException()
	{
		// Arrange
		var sut = CreateSutWithNullNodeKeySelector<string>();

		// Act
		var act = () => sut.RemoveNode("n1");

		// Assert
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void GetNode_WhenSingleNode_ReturnsThatNode()
	{
		// Arrange
		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["k1"] = 123u
		});
		var sut = CreateSut(hash);
		sut.AddNode("n1", replicas: 1);

		// Act
		var actual = sut.GetNode("k1");

		// Assert
		actual.Should().Be("n1");
	}

	[Fact]
	public void GetNode_WhenKeyHashIsBeforeFirstPoint_ReturnsFirstPointNode()
	{
		// Arrange
		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 100u, // first point
			["n2#0"] = 200u,
			["k_before"] = 50u
		});
		var sut = CreateSut(hash);
		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		var actual = sut.GetNode("k_before");

		// Assert
		actual.Should().Be("n1");
	}

	[Fact]
	public void GetNode_WhenKeyHashIsBetweenTwoPoints_ReturnsNextClockwiseNode()
	{
		// Arrange
		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u, // next clockwise after 150
			["k_between"] = 150u
		});
		var sut = CreateSut(hash);
		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		var actual = sut.GetNode("k_between");

		// Assert
		actual.Should().Be("n2");
	}

	[Fact]
	public void GetNode_WhenKeyHashIsAfterLastPoint_WrapsToFirstPointNode()
	{
		// Arrange
		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 100u, // first point
			["n2#0"] = 200u,
			["k_after"] = 250u
		});
		var sut = CreateSut(hash);
		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		var actual = sut.GetNode("k_after");

		// Assert
		actual.Should().Be("n1");
	}

	[Fact]
	public void AddNode_WhenCalled_IncreasesPointCountByReplicas()
	{
		// Arrange
		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n1#1"] = 20u,
			["n1#2"] = 30u
		});
		var sut = CreateSut(hash);

		// Act
		sut.AddNode("n1", replicas: 3);

		// Assert
		sut.PointCount.Should().Be(3);
	}

	[Fact]
	public void RemoveNode_WhenCalled_DecreasesPointCountByNodeReplicas()
	{
		// Arrange
		var sut = CreateSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n1#1"] = 20u,
			["n1#2"] = 30u,
			["n2#0"] = 40u,
			["n2#1"] = 50u
		});

		sut.AddNode("n1", replicas: 3);
		sut.AddNode("n2", replicas: 2);

		// Act
		sut.RemoveNode("n1");

		// Assert
		sut.PointCount.Should().Be(2);
	}

	[Fact]
	public void AddNode_WhenPointCollides_ResolvesCollisionDeterministically()
	{
		// Arrange
		var sut = CreateSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 100u, // collision with n1#0
			["k100"] = 100u,
			["k101"] = 101u
		});

		sut.AddNode("n1", replicas: 1);

		// Act
		sut.AddNode("n2", replicas: 1);

		// Assert
		sut.GetNode("k100").Should().Be("n1");
		sut.GetNode("k101").Should().Be("n2");
	}

	[Fact]
	public void AddNode_WhenReplicasHashCollideWithinSameNode_AddsAllPoints()
	{
		// Arrange
		var sut = CreateSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n1#1"] = 100u, // collision inside the same node
			["k100"] = 100u,
			["k101"] = 101u
		});

		// Act
		sut.AddNode("n1", replicas: 2);

		// Assert
		sut.PointCount.Should().Be(2);
		sut.GetNode("k100").Should().Be("n1");
		sut.GetNode("k101").Should().Be("n1");
	}

	[Fact]
	public void RemoveNode_WhenCalled_RemovesAllVirtualPointsForNode()
	{
		// Arrange
		var sut = CreateSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n1#1"] = 300u,
			["n2#0"] = 200u,
			["n2#1"] = 400u,
			["k_before"] = 50u, // before first point => n1(100) until removed
			["k_between"] = 250u // between 200 and 300 => n1(300) until removed
		});

		sut.AddNode("n1", replicas: 2);
		sut.AddNode("n2", replicas: 2);

		sut.GetNode("k_before").Should().Be("n1");
		sut.GetNode("k_between").Should().Be("n1");

		// Act
		sut.RemoveNode("n1");

		// Assert
		sut.GetNode("k_before").Should().Be("n2");
		sut.GetNode("k_between").Should().Be("n2");
	}

	[Fact]
	public void GetNode_WhenSameKeyCalledTwice_ReturnsSameNode()
	{
		// Arrange
		var sut = CreateSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u,
			["k"] = 150u
		});

		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		var first = sut.GetNode("k");
		var second = sut.GetNode("k");

		// Assert
		first.Should().Be(second);
	}

	[Fact]
	public void NodeCount_WhenNodesAddedOrRemoved_ReturnsExpected()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n2#0"] = 20u
		});

		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		sut.RemoveNode("n1");

		// Assert
		sut.NodeCount.Should().Be(1);
	}

	[Fact]
	public void GetConfigurationSnapshot_WhenCalled_ReturnsStableDeterministicSnapshot()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n1#1"] = 11u,
			["n2#0"] = 20u
		});

		sut.AddNode("n1", replicas: 2);
		sut.AddNode("n2", replicas: 1);

		var expected = new[]
		{
			new RingNode("n1", 2),
			new RingNode("n2", 1)
		};

		// Act
		var first = sut.GetConfigurationSnapshot();
		var second = sut.GetConfigurationSnapshot();

		// Assert
		first.Should().Equal(expected);
		second.Should().Equal(expected);
	}

	[Fact]
	public void GetConfigurationSnapshot_WhenRingIsEmpty_ReturnsEmpty()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());

		// Act
		var actual = sut.GetConfigurationSnapshot();

		// Assert
		actual.Should().BeEmpty();
	}

	[Fact]
	public void GetConfigurationSnapshot_WhenNodesAddedInDifferentOrder_ProducesSameSnapshotOrder()
	{
		// Arrange
		var map = new Dictionary<string, uint>
		{
			["a#0"] = 10u,
			["b#0"] = 20u
		};

		var sut1 = CreateStringSutWithHashMap(map);
		var sut2 = CreateStringSutWithHashMap(map);

		sut1.AddNode("b", replicas: 1);
		sut1.AddNode("a", replicas: 1);

		sut2.AddNode("a", replicas: 1);
		sut2.AddNode("b", replicas: 1);

		var expected = new[]
		{
			new RingNode("a", 1),
			new RingNode("b", 1)
		};

		// Act
		var snapshot1 = sut1.GetConfigurationSnapshot();
		var snapshot2 = sut2.GetConfigurationSnapshot();

		// Assert
		snapshot1.Should().Equal(expected);
		snapshot2.Should().Equal(expected);
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenCalled_RestoresDeterminism()
	{
		// Arrange
		var map = new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u,
			["k"] = 150u
		};

		var source = CreateStringSutWithHashMap(map);
		source.AddNode("n1", replicas: 1);
		source.AddNode("n2", replicas: 1);

		var snapshot = source.GetConfigurationSnapshot();
		var expected = source.GetNode("k");

		var target = CreateStringSutWithHashMap(map);

		// Act
		target.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);
		var actual = target.GetNode("k");

		// Assert
		actual.Should().Be(expected);
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenSnapshotIsNull_ThrowsArgumentNullException()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());

		// Act
		var act = () => sut.LoadConfigurationSnapshot(null!, nodeResolver: static nodeKey => nodeKey);

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenNodeResolverIsNull_ThrowsArgumentNullException()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());
		var snapshot = new[] { new RingNode("n1", 1) };

		// Act
		var act = () => sut.LoadConfigurationSnapshot(snapshot, nodeResolver: null!);

		// Assert
		act.Should().Throw<ArgumentNullException>();
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenSnapshotIsEmpty_ClearsRing()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n2#0"] = 20u
		});

		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		var snapshot = Array.Empty<RingNode>();

		// Act
		sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		sut.NodeCount.Should().Be(0);
		sut.PointCount.Should().Be(0);
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenCalled_ReplacesRingAtomicallyAndRestoresDeterminism()
	{
		// Arrange
		var map = new Dictionary<string, uint>
		{
			["old#0"] = 100u,
			["new#0"] = 200u,
			["k_before"] = 50u
		};

		var sut = CreateStringSutWithHashMap(map);
		sut.AddNode("old", replicas: 1);

		sut.GetNode("k_before").Should().Be("old");

		var snapshot = new[]
		{
			new RingNode("new", 1)
		};

		// Act
		sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		sut.GetNode("k_before").Should().Be("new");
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenResolverCannotResolveNode_ThrowsInvalidOperationException()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());
		var snapshot = new[] { new RingNode("n1", 1) };

		// Act
		var act = () => sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static _ => null!);

		// Assert
		act.Should().Throw<InvalidOperationException>();
	}

	[Theory]
	[MemberData(nameof(InvalidSnapshotCases))]
	public void LoadConfigurationSnapshot_WhenSnapshotHasDuplicatesOrInvalidReplicas_Throws(
		IReadOnlyList<RingNode> snapshot,
		Type expectedExceptionType)
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());

		// Act
		var act = () => sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		act.Should().Throw<Exception>().Which.Should().BeOfType(expectedExceptionType);
	}

	[Fact]
	public void AddNode_WhenSameNodeKeyAddedWithSameReplicas_UpdatesNodeInstanceButDoesNotChangePoints()
	{
		// Arrange
		var sut = CreateTestNodeSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["k"] = 123u
		});

		var first = new TestNode("n1");
		var second = new TestNode("n1");

		sut.AddNode(first, replicas: 1);
		var pointCountBefore = sut.PointCount;
		var nodeCountBefore = sut.NodeCount;

		// Act
		sut.AddNode(second, replicas: 1);

		// Assert
		sut.PointCount.Should().Be(pointCountBefore);
		sut.NodeCount.Should().Be(nodeCountBefore);
		sut.GetNode("k").Should().BeSameAs(second);
	}

	[Fact]
	public void AddNode_WhenSameNodeKeyAddedWithDifferentReplicas_ThrowsInvalidOperationException()
	{
		// Arrange
		var sut = CreateTestNodeSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u
		});

		sut.AddNode(new TestNode("n1"), replicas: 1);

		// Act
		var act = () => sut.AddNode(new TestNode("n1"), replicas: 2);

		// Assert
		act.Should().Throw<InvalidOperationException>();
	}

	[Fact]
	public void RemoveNode_WhenDifferentInstanceWithSameNodeKey_ReturnsTrue()
	{
		// Arrange
		var sut = CreateTestNodeSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u
		});

		sut.AddNode(new TestNode("n1"), replicas: 1);

		// Act
		var actual = sut.RemoveNode(new TestNode("n1"));

		// Assert
		actual.Should().BeTrue();
		sut.NodeCount.Should().Be(0);
		sut.PointCount.Should().Be(0);
	}

	[Fact]
	public void AddNode_WhenNodeKeyIsEmpty_ThrowsArgumentException()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());

		// Act
		var act = () => sut.AddNode("", replicas: 1);

		// Assert
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenNodeKeyIsEmpty_ThrowsArgumentException()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>());
		var snapshot = new[] { new RingNode("", 1) };

		// Act
		var act = () => sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void GetConfigurationSnapshot_WhenCalled_ReturnsCopyNotBackedByInternalState()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 10u,
			["n2#0"] = 20u
		});

		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		// Act
		var first = sut.GetConfigurationSnapshot();
		var second = sut.GetConfigurationSnapshot();

		// Assert
		ReferenceEquals(first, second).Should().BeFalse();
		first.Should().Equal(second);
	}

	[Fact]
	public void AddNode_WhenCollisionAtUIntMaxValue_ProbesToZeroDeterministically()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = uint.MaxValue,
			["n2#0"] = uint.MaxValue, // collision, should probe to 0
			["k_max"] = uint.MaxValue,
			["k_zero"] = 0u
		});

		sut.AddNode("n1", replicas: 1);

		// Act
		sut.AddNode("n2", replicas: 1);

		// Assert
		sut.GetNode("k_max").Should().Be("n1");
		sut.GetNode("k_zero").Should().Be("n2");
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenCalled_RemovesNodesNotInSnapshot()
	{
		// Arrange
		var sut = CreateStringSutWithHashMap(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u,
			["k"] = 150u
		});

		sut.AddNode("n1", replicas: 1);
		sut.AddNode("n2", replicas: 1);

		sut.GetNode("k").Should().Be("n2");

		var snapshot = new[] { new RingNode("n1", 1) };

		// Act
		sut.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		sut.NodeCount.Should().Be(1);
		sut.GetNode("k").Should().Be("n1");
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenTwoRingsLoadedWithSameSnapshot_ProduceSameAssignments()
	{
		// Arrange
		var map = new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u,
			["k1"] = 50u,
			["k2"] = 150u,
			["k3"] = 250u
		};

		var snapshot = new[]
		{
			new RingNode("n1", 1),
			new RingNode("n2", 1)
		};

		var r1 = CreateStringSutWithHashMap(map);
		var r2 = CreateStringSutWithHashMap(map);

		// Act
		r1.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);
		r2.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		r1.GetNode("k1").Should().Be(r2.GetNode("k1"));
		r1.GetNode("k2").Should().Be(r2.GetNode("k2"));
		r1.GetNode("k3").Should().Be(r2.GetNode("k3"));
	}

	[Fact]
	public void LoadConfigurationSnapshot_WhenPointCollides_ProducesSameAssignmentsAcrossRings()
	{
		// Arrange
		var map = new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 100u, // collision, one of them will probe to 101
			["k100"] = 100u,
			["k101"] = 101u
		};

		var snapshot = new[]
		{
			new RingNode("n1", 1),
			new RingNode("n2", 1)
		};

		var r1 = CreateStringSutWithHashMap(map);
		var r2 = CreateStringSutWithHashMap(map);

		// Act
		r1.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);
		r2.LoadConfigurationSnapshot(snapshot, nodeResolver: static nodeKey => nodeKey);

		// Assert
		r1.GetNode("k100").Should().Be(r2.GetNode("k100"));
		r1.GetNode("k101").Should().Be(r2.GetNode("k101"));
	}


	// ---------------- helpers ----------------

	private static ConsistentHashRing<TestNode> CreateTestNodeSutWithHashMap(IReadOnlyDictionary<string, uint> map)
	{
		return new ConsistentHashRing<TestNode>(new FakeHash32(map), new TestNodeKeySelector());
	}

	private sealed class TestNode
	{
		public TestNode(string nodeKey) => NodeKey = nodeKey;
		public string NodeKey { get; }
	}

	private sealed class TestNodeKeySelector : INodeKeySelector<TestNode>
	{
		public string GetNodeKey(TestNode node) => node.NodeKey;
	}


	public static IEnumerable<object[]> InvalidSnapshotCases =>
		new[]
		{
			new object[]
			{
				(IReadOnlyList<RingNode>)new[]
				{
					new RingNode("n1", 1),
					new RingNode("n1", 1)
				},
				typeof(ArgumentException)
			},
			new object[]
			{
				(IReadOnlyList<RingNode>)new[]
				{
					new RingNode("n1", 0)
				},
				typeof(ArgumentOutOfRangeException)
			}
		};

	private static ConsistentHashRing<string> CreateStringSutWithHashMap(IReadOnlyDictionary<string, uint> map)
	{
		return new ConsistentHashRing<string>(new FakeHash32(map), new FakeStringNodeKeySelector());
	}

	private sealed class FakeHash32 : IHash32
	{
		private readonly IReadOnlyDictionary<string, uint> _map;

		public FakeHash32(IReadOnlyDictionary<string, uint> map) => _map = map;

		public uint Hash(string value)
		{
			if (!_map.TryGetValue(value, out var h))
				throw new InvalidOperationException($"Hash is not configured for '{value}'.");

			return h;
		}
	}

	private sealed class FakeStringNodeKeySelector : INodeKeySelector<string>
	{
		public string GetNodeKey(string node) => node;
	}

	private static ConsistentHashRing<string> CreateSutWithHashMap(IReadOnlyDictionary<string, uint> map)
	{
		return new ConsistentHashRing<string>(new FakeHash32(map), new FakeStringNodeKeySelector());
	}


	private static ConsistentHashRing<string> CreateSut(FakeHash32 hash)
	{
		return new ConsistentHashRing<string>(hash, new FakeStringNodeKeySelector());
	}

	private static ConsistentHashRing<string> CreateSutWithTwoNodes(out string n1, out string n2)
	{
		n1 = "n1";
		n2 = "n2";

		var hash = new FakeHash32(new Dictionary<string, uint>
		{
			["n1#0"] = 100u,
			["n2#0"] = 200u
		});

		var sut = CreateSut(hash);
		sut.AddNode(n1, replicas: 1);
		sut.AddNode(n2, replicas: 1);

		return sut;
	}


	private static ConsistentHashRing<TNode> CreateSut<TNode>()
	{
		var hash = Substitute.For<IHash32>();
		var selector = Substitute.For<INodeKeySelector<TNode>>();

		// defaults that won't accidentally throw
		hash.Hash(Arg.Any<string>()).Returns(0u);
		selector.GetNodeKey(Arg.Any<TNode>()).Returns("node");

		return new ConsistentHashRing<TNode>(hash, selector);
	}

	private static ConsistentHashRing<TNode> CreateSutWithNullNodeKeySelector<TNode>()
	{
		var hash = Substitute.For<IHash32>();
		var selector = Substitute.For<INodeKeySelector<TNode>>();

		hash.Hash(Arg.Any<string>()).Returns(0u);
		selector.GetNodeKey(Arg.Any<TNode>()).Returns((string)null!);

		return new ConsistentHashRing<TNode>(hash, selector);
	}
}

