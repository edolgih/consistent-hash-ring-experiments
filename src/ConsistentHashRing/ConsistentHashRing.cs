namespace ConsistentHashRing;

/*
 Реализация consistent hashing ring с виртуальными узлами.
 Отвечает за детерминированный выбор узла по ключу и минимальную миграцию ключей при изменении состава нод.
 Поддерживает snapshot/load конфигурации для воспроизводимого состояния между инстансами.
 */
/// <summary>
/// Consistent hashing ring with virtual nodes, deterministic routing, and snapshot-based reconfiguration.
/// </summary>
public sealed class ConsistentHashRing<TNode>
{
	private readonly IHash32 _hash;
	private readonly INodeKeySelector<TNode> _nodeKeySelector;

	private readonly object _sync = new();

	// Единая точка владения состоянием кольца.
	private RingState _state = RingState.CreateEmpty();

	/*
	 Создает экземпляр кольца с заданными стратегиями хэширования и идентификации узла.
	 Эти зависимости определяют детерминизм маршрутизации и стабильность NodeKey.
	 */
	/// <summary>
	/// Initializes the ring with hash and node key selection strategies.
	/// </summary>
	public ConsistentHashRing(IHash32 hash, INodeKeySelector<TNode> nodeKeySelector)
	{
		_hash = hash ?? throw new ArgumentNullException(nameof(hash));
		_nodeKeySelector = nodeKeySelector ?? throw new ArgumentNullException(nameof(nodeKeySelector));
	}

	/*
	 Количество уникальных узлов в кольце.
	 Не зависит от числа виртуальных точек.
	 */
	/// <summary>
	/// Gets the number of unique nodes currently registered in the ring.
	/// </summary>
	public int NodeCount
	{
		get { lock (_sync) return _state.NodeCount; }
	}

	/*
	 Количество виртуальных точек в кольце.
	 Равно сумме replicas всех добавленных узлов.
	 */
	/// <summary>
	/// Gets the total number of virtual points currently present in the ring.
	/// </summary>
	public int PointCount
	{
		get { lock (_sync) return _state.PointCount; }
	}

	/*
	 Добавляет узел в кольцо с указанным числом виртуальных точек.
	 Если узел с тем же NodeKey уже есть и replicas совпадает, обновляет ссылку на объект.
	 */
	/// <summary>
	/// Adds a node with the specified replica count to the ring.
	/// </summary>
	public void AddNode(TNode node, int replicas = 100)
	{
		if (node is null)
			throw new ArgumentNullException(nameof(node));

		if (replicas < 1)
			throw new ArgumentOutOfRangeException(nameof(replicas), replicas, "Replicas must be >= 1.");

		var nodeKey = ValidateNodeKey(_nodeKeySelector.GetNodeKey(node), nameof(node));

		lock (_sync)
		{
			_state.AddOrUpdateNodeSameReplicas(nodeKey, node, replicas, _hash);
		}
	}

	/*
	 Удаляет узел из кольца по его стабильному NodeKey.
	 Возвращает false, если узел не найден.
	 */
	/// <summary>
	/// Removes a node identified by its stable node key.
	/// </summary>
	public bool RemoveNode(TNode node)
	{
		if (node is null)
			throw new ArgumentNullException(nameof(node));

		var nodeKey = ValidateNodeKey(_nodeKeySelector.GetNodeKey(node), nameof(node));

		lock (_sync)
		{
			return _state.RemoveNode(nodeKey);
		}
	}

	/*
	 Возвращает узел-владелец для пользовательского ключа.
	 Выбор делается по clockwise-переходу по кольцу с wrap-around.
	 */
	/// <summary>
	/// Resolves the node responsible for the specified key.
	/// </summary>
	public TNode GetNode(string key)
	{
		ArgumentNullException.ThrowIfNull(key);

		lock (_sync)
		{
			return _state.GetNodeByKey(key, _hash);
		}
	}

	/*
	 Возвращает снимок конфигурации кольца.
	 Список всегда отсортирован по NodeKey для детерминированной сериализации.
	 */
	/// <summary>
	/// Returns a deterministic snapshot of the current ring configuration.
	/// </summary>
	public IReadOnlyList<RingNode> GetConfigurationSnapshot()
	{
		lock (_sync)
		{
			return _state
				.GetSnapshot()
				.OrderBy(n => n.NodeKey, StringComparer.Ordinal)
				.ToArray();
		}
	}

	/*
	 Полностью заменяет текущее состояние кольца на состояние из snapshot.
	 Валидация выполняется до атомарной подмены состояния.
	 */
	/// <summary>
	/// Replaces ring state using the provided snapshot and node resolver.
	/// </summary>
	public void LoadConfigurationSnapshot(IReadOnlyList<RingNode> snapshot, Func<string, TNode> nodeResolver)
	{
		ArgumentNullException.ThrowIfNull(snapshot);
		ArgumentNullException.ThrowIfNull(nodeResolver);

		var seen = new HashSet<string>(StringComparer.Ordinal);

		// Валидация + сортировка для детерминизма между процессами.
		var ordered = snapshot
			.Select(n =>
			{
				var nk = ValidateNodeKey(n.NodeKey, nameof(snapshot));

				if (n.Replicas < 1)
					throw new ArgumentOutOfRangeException(nameof(snapshot), n.Replicas, "Replicas must be >= 1.");

				if (!seen.Add(nk))
					throw new ArgumentException($"Duplicate nodeKey '{nk}' in snapshot.", nameof(snapshot));

				return new RingNode(nk, n.Replicas);
			})
			.OrderBy(n => n.NodeKey, StringComparer.Ordinal)
			.ToArray();

		// Собираем новое состояние вне lock.
		var newState = RingState.BuildFromSnapshot(ordered, nodeResolver, _hash);

		lock (_sync)
		{
			// Атомарная замена состояния (swap ссылки).
			_state = newState;
		}
	}

	/*
	 Инкапсулированное состояние кольца.
	 Содержит индекс точек и данные узлов, поддерживая инварианты структуры.
	 */
	private sealed class RingState
	{
		private readonly SortedList<uint, string> _pointsByHash;
		private readonly Dictionary<string, NodeEntry> _nodesByKey;

		private RingState(
			SortedList<uint, string> pointsByHash,
			Dictionary<string, NodeEntry> nodesByKey)
		{
			_pointsByHash = pointsByHash;
			_nodesByKey = nodesByKey;
		}

		/*
		 Количество зарегистрированных узлов в текущем состоянии.
		 */
		/// <summary>
		/// Gets node count in the current ring state.
		/// </summary>
		public int NodeCount => _nodesByKey.Count;

		/*
		 Количество виртуальных точек в текущем состоянии.
		 */
		/// <summary>
		/// Gets point count in the current ring state.
		/// </summary>
		public int PointCount => _pointsByHash.Count;

		/*
		 Создает пустое состояние кольца без узлов и точек.
		 */
		/// <summary>
		/// Creates an empty ring state.
		/// </summary>
		public static RingState CreateEmpty()
		{
			return new RingState(
				new SortedList<uint, string>(),
				new Dictionary<string, NodeEntry>(StringComparer.Ordinal));
		}

		/*
		 Строит новое состояние на основе отсортированного snapshot.
		 Используется при атомарной загрузке конфигурации.
		 */
		/// <summary>
		/// Builds a new ring state from an ordered snapshot.
		/// </summary>
		public static RingState BuildFromSnapshot(
			IReadOnlyList<RingNode> ordered,
			Func<string, TNode> nodeResolver,
			IHash32 hash)
		{
			var pointsByHash = new SortedList<uint, string>();
			var nodesByKey = new Dictionary<string, NodeEntry>(StringComparer.Ordinal);

			for (var i = 0; i < ordered.Count; i++)
			{
				var rn = ordered[i];
				var node = nodeResolver(rn.NodeKey);

				if (node is null)
					throw new InvalidOperationException($"nodeResolver returned null for nodeKey '{rn.NodeKey}'.");

				AddNewNode(rn.NodeKey, node, rn.Replicas, hash, pointsByHash, nodesByKey);
			}

			return new RingState(pointsByHash, nodesByKey);
		}

		/*
		 Добавляет новый узел или обновляет ссылку на существующий узел
		 при условии, что replicas совпадает с уже зарегистрированным значением.
		 */
		/// <summary>
		/// Adds a new node or updates an existing node with the same replica count.
		/// </summary>
		public void AddOrUpdateNodeSameReplicas(string nodeKey, TNode node, int replicas, IHash32 hash)
		{
			// Идемпотентность по NodeKey: допускаем только обновление объекта при тех же replicas.
			if (_nodesByKey.TryGetValue(nodeKey, out var existing))
			{
				if (existing.Replicas != replicas)
					throw new InvalidOperationException(
						$"Node '{nodeKey}' already exists with replicas={existing.Replicas}. Cannot add with replicas={replicas}.");

				existing.Node = node;
				return;
			}

			AddNewNode(nodeKey, node, replicas, hash, _pointsByHash, _nodesByKey);
		}

		/*
		 Удаляет узел и все его виртуальные точки из индексов состояния.
		 */
		/// <summary>
		/// Removes the node and all its points from state indexes.
		/// </summary>
		public bool RemoveNode(string nodeKey)
		{
			if (!_nodesByKey.TryGetValue(nodeKey, out var entry))
				return false;

			// Удаляем все точки ноды из общего индекса.
			for (var i = 0; i < entry.Points.Count; i++)
				_pointsByHash.Remove(entry.Points[i]);

			_nodesByKey.Remove(nodeKey);
			return true;
		}

		/*
		 Выполняет выбор узла для ключа внутри текущего состояния кольца.
		 */
		/// <summary>
		/// Resolves node assignment for a key within the current state.
		/// </summary>
		public TNode GetNodeByKey(string key, IHash32 hash)
		{
			if (_pointsByHash.Count == 0)
				throw new InvalidOperationException("Ring is empty.");

			var h = hash.Hash(key);
			var keys = _pointsByHash.Keys;

			var idx = FindFirstGreaterOrEqual(keys, h);
			if (idx == keys.Count)
				idx = 0; // wrap-around

			var nodeKey = _pointsByHash.Values[idx];

			// Инвариант: любая точка указывает на существующую ноду.
			return _nodesByKey[nodeKey].Node;
		}

		/*
		 Возвращает snapshot текущего состояния в виде NodeKey + Replicas.
		 */
		/// <summary>
		/// Returns a snapshot of node keys and replica counts.
		/// </summary>
		public IReadOnlyList<RingNode> GetSnapshot()
		{
			if (_nodesByKey.Count == 0)
				return [];

			var result = new RingNode[_nodesByKey.Count];
			var i = 0;

			foreach (var kvp in _nodesByKey)
				result[i++] = new RingNode(kvp.Key, kvp.Value.Replicas);

			return result;
		}

		/*
		 Сначала вычисляет все точки (prepare), затем выполняет commit.
		 Такой порядок снижает риск частично примененного состояния при исключениях.
		 */
		private static void AddNewNode(
			string nodeKey,
			TNode node,
			int replicas,
			IHash32 hash,
			SortedList<uint, string> pointsByHash,
			Dictionary<string, NodeEntry> nodesByKey)
		{
			// 1) Prepare phase: вычисляем точки без модификации pointsByHash.
			var points = new List<uint>(capacity: replicas);
			var reserved = new HashSet<uint>();

			for (var i = 0; i < replicas; i++)
			{
				var pointId = $"{nodeKey}#{i}";
				var desired = hash.Hash(pointId);

				var resolved = ResolveCollisionLinearProbing(desired, pointsByHash, reserved);
				reserved.Add(resolved);
				points.Add(resolved);
			}

			// 2) Commit phase: применяем изменения. На всякий случай делаем rollback при исключении.
			var committedCount = 0;

			try
			{
				for (var i = 0; i < points.Count; i++)
				{
					pointsByHash.Add(points[i], nodeKey);
					committedCount++;
				}

				nodesByKey.Add(nodeKey, new NodeEntry(node, replicas, points));
			}
			catch
			{
				// rollback: удаляем только то, что успели добавить
				for (var i = 0; i < committedCount; i++)
					pointsByHash.Remove(points[i]);

				throw;
			}
		}

		private sealed class NodeEntry
		{
			public TNode Node { get; set; }
			public int Replicas { get; }
			public List<uint> Points { get; }

			/*
			 Создает запись узла во внутреннем состоянии кольца.
			 Хранит ссылку на узел, его replicas и список назначенных точек.
			 */
			public NodeEntry(TNode node, int replicas, List<uint> points)
			{
				Node = node;
				Replicas = replicas;
				Points = points;
			}
		}
	}

	/*
	 Разрешает коллизии координат точки линейным пробированием.
	 Алгоритм детерминирован и учитывает как существующие точки, так и временно зарезервированные.
	 */
	private static uint ResolveCollisionLinearProbing(
		uint desired,
		SortedList<uint, string> pointsByHash,
		HashSet<uint>? reserved = null)
	{
		var p = desired;

		while (pointsByHash.ContainsKey(p) || (reserved is not null && reserved.Contains(p)))
		{
			unchecked { p++; }
			if (p == desired)
				throw new InvalidOperationException("Ring is full (no free hash slots).");
		}

		return p;
	}

	/*
	 Возвращает индекс первого элемента >= value в отсортированном наборе ключей.
	 Используется при clockwise-поиске следующей точки на кольце.
	 */
	private static int FindFirstGreaterOrEqual(IList<uint> sortedKeys, uint value)
	{
		var lo = 0;
		var hi = sortedKeys.Count - 1;

		while (lo <= hi)
		{
			var mid = lo + ((hi - lo) / 2);
			var k = sortedKeys[mid];

			if (k < value)
				lo = mid + 1;
			else
				hi = mid - 1;
		}

		return lo;
	}

	/*
	 Проверяет корректность nodeKey для операций кольца.
	 Не допускает null/empty, чтобы сохранить инварианты адресации узлов.
	 */
	private static string ValidateNodeKey(string? nodeKey, string paramName)
	{
		if (nodeKey is null)
			throw new ArgumentException("NodeKey cannot be null.", paramName);

		if (nodeKey.Length == 0)
			throw new ArgumentException("NodeKey cannot be empty.", paramName);

		return nodeKey;
	}
}
