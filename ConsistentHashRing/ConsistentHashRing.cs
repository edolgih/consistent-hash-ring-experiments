namespace ConsistentHashRing;

//todo добавить use cases https://chatgpt.com/c/6978d1ac-80c0-838c-b1e7-71e686b5755d

/*
Consistent Hashing Ring (с виртуальными узлами) — учебный, но интегрируемый маршрутизатор ключей

Назначение

Consistent hashing ring распределяет ключи по узлам так, чтобы:
– при добавлении/удалении узла перемещалась только часть ключей (минимальная миграция)
– нагрузка балансировалась с помощью virtual nodes (replicas)
– выбор узла был детерминированным и воспроизводимым между процессами
– конфигурацию кольца можно было сериализовать/восстановить (snapshot/load) и “атомарно” обновлять

Идея реализации (слои)

1) Алгоритм кольца (ConsistentHashRing<TNode>)
– управляет узлами и виртуальными точками на [0..2^32)
– AddNode(node, replicas): добавляет nodeKey + replicas виртуальных точек
– RemoveNode(node): удаляет все виртуальные точки узла по его nodeKey
– GetNode(key): выбирает следующий clockwise узел относительно hash(key) (с wrap-around)

2) Инфраструктура через интерфейсы
– IHash32: как хэшировать строки (поставщик/алгоритм задаётся снаружи)
– INodeKeySelector<TNode>: как получить стабильный ключ узла (host:port, shardId, guid)
– nodeResolver в LoadConfigurationSnapshot: как из nodeKey получить реальный TNode

3) Политика коллизий (детерминированная)
– при совпадении hash для двух точек используется linear probing:
  desired, desired+1, desired+2 … (с переполнением uint -> 0)
– важно: одна и та же конфигурация + один и тот же IHash32 дают одинаковое кольцо на всех инстансах

Публичный API

– NodeCount: число уникальных nodeKey в кольце
– PointCount: число виртуальных точек (sum replicas)
– GetConfigurationSnapshot(): возвращает список RingNode(nodeKey, replicas) в детерминированном порядке
– LoadConfigurationSnapshot(snapshot, resolver): валидирует снапшот, собирает новое кольцо и заменяет состояние ring

Ключевые инварианты

1) Узел идентифицируется nodeKey (stable), а не ссылкой на объект
– RemoveNode удаляет по nodeKey, поэтому “другой объект с тем же ключом” корректно удалит узел

2) Кольцо хранит точки отсортированными по их uint-координате
– выбор узла: первый point >= hash(key), иначе wrap к первой точке

3) Коллизии разрешаются одинаково везде
– linear probing обеспечивает однозначное размещение точек даже при совпадениях
– при добавлении одной ноды учитываются коллизии как с уже существующими точками, так и между “новыми” точками этой ноды

Внутренние структуры данных (инкапсулированы в RingState)

– SortedList<uint, string> pointsByHash
  * key = координата точки (uint)
  * value = nodeKey
  * поддерживает бинарный поиск по Keys и упорядоченность

– Dictionary<string, NodeEntry> nodesByKey
  * nodeKey -> { Node, Replicas, Points }
  * Points = список всех uint-точек ноды (нужен для быстрого Remove)
  * Replicas хранится для снапшотов и NodeCount

Как работает AddNode

– validate: node != null, replicas >= 1, nodeKey != null/empty
– если nodeKey уже существует:
  * replicas должны совпадать (иначе throw) — гарантия совпадения кольца между процессами
  * объект узла можно обновить (entry.Node = node) без изменения точек
– иначе добавление двухфазное (prepare/commit):
  * для i=0..replicas-1: pointId = $"{nodeKey}#{i}"
  * desired = hash(pointId)
  * resolved = ResolveCollisionLinearProbing(desired), учитывая:
      – уже существующие точки в pointsByHash
      – зарезервированные “новые” точки этой ноды (reserved)
  * commit: добавляет все точки в pointsByHash, затем добавляет NodeEntry(node, replicas, points)
  * при исключении во время commit выполняется rollback (удаляются уже добавленные точки)

Как работает RemoveNode

– вычисляет nodeKey через selector
– если узла нет: false
– иначе удаляет все его точки из pointsByHash (по entry.Points) и удаляет запись из nodesByKey

Как работает GetNode

– validate: key != null, ring не пустой
– h = hash(key)
– idx = lower_bound(pointsByHash.Keys, h) (первый >= h)
– если idx == Count -> wrap (idx=0)
– возвращает nodesByKey[nodeKey].Node

Snapshot/Load и “атомарность”

GetConfigurationSnapshot:
– получает снапшот из состояния (nodeKey, replicas)
– возвращает список, отсортированный по nodeKey (Ordinal)
– одинаковый состав узлов -> одинаковый порядок -> стабильный JSON/Consul/etcd формат

LoadConfigurationSnapshot:
– валидирует: nodeKey non-empty, replicas >= 1, nodeKey уникальны
– сортирует snapshot по nodeKey для детерминизма
– строит новое состояние RingState вне lock (включая построение pointsByHash/nodesByKey)
– затем меняет ссылку на новое состояние внутри lock (swap) — без промежуточного состояния

Что делает реализацию похожей на продовую

– Стабильные идентификаторы узлов (nodeKey), независимые от объектов и процессов
– Полностью детерминированное построение и маршрутизация (при равных hash + snapshot)
– Virtual nodes (replicas) для балансировки
– Snapshot/load как контракт интеграции: конфиг можно хранить вне библиотеки и раздавать всем инстансам
– Предсказуемое разрешение коллизий (linear probing), критично для воспроизводимости
– Транзакционное добавление ноды (prepare/commit + rollback), чтобы не “сломать” инварианты при исключениях

Ограничения (по сравнению с большими распределёнными системами)

– Нет взвешивания (weighted nodes): replicas задаются вручную, но нет динамических весов/health-based adjustments
– Нет репликации ключа на N узлов (N-way replication / preference list)
– Нет “membership protocol”: получение снапшота/консенсус (etcd/consul) — вне библиотеки
– Нет конкурентной lock-free структуры: операции защищены lock, на высоких RPS может понадобиться copy-on-write на уровне клиента
– Нет криптостойкости хэша: качество распределения зависит от IHash32, в проде нужен стабильный и хорошо распределяющий хэш

Что покрыто тестами

Unit:
– guards: null node, replicas < 1, empty ring, missing remove
– routing: before first point, between points, after last point (wrap-around)
– deterministic: same key -> same node
– replicas: PointCount увеличивается/уменьшается правильно
– collision policy: коллизии разрешаются детерминированно, включая uint overflow
– snapshot/load: порядок стабильный, восстановление даёт те же решения, invalid snapshot -> throws

System:
– миграция ключей при добавлении узла (переназначается только часть)
– влияние replicas на баланс (больше replicas -> лучше выравнивание)

Ключевая мысль

Это consistent hashing ring не только “алгоритм выбора узла”,
а небольшой интеграционный компонент: стабильные nodeKey + deterministic build + snapshot/load,
который можно безопасно включать в реальную конфигурационную схему (Consul/etcd/JSON) и масштабировать между процессами.
*/


public sealed class ConsistentHashRing<TNode>
{
    private readonly IHash32 _hash;
    private readonly INodeKeySelector<TNode> _nodeKeySelector;

    private readonly object _sync = new();

    // Единая точка владения состоянием кольца (инкапсулируем коллекции и инварианты).
    private RingState _state = RingState.CreateEmpty();

    public ConsistentHashRing(IHash32 hash, INodeKeySelector<TNode> nodeKeySelector)
    {
        _hash = hash ?? throw new ArgumentNullException(nameof(hash));
        _nodeKeySelector = nodeKeySelector ?? throw new ArgumentNullException(nameof(nodeKeySelector));
    }

    public int NodeCount
    {
        get { lock (_sync) return _state.NodeCount; }
    }

    public int PointCount
    {
        get { lock (_sync) return _state.PointCount; }
    }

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

    public TNode GetNode(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_sync)
        {
            return _state.GetNodeByKey(key, _hash);
        }
    }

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

    // -------------------------
    // Внутреннее состояние кольца
    // -------------------------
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

        public int NodeCount => _nodesByKey.Count;
        public int PointCount => _pointsByHash.Count;

        public static RingState CreateEmpty()
        {
            return new RingState(
                new SortedList<uint, string>(),
                new Dictionary<string, NodeEntry>(StringComparer.Ordinal));
        }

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

        /// <summary>
        /// Сначала вычисляем все точки (учитывая и существующие, и новые),
        /// затем коммитим в состояние. Это снижает риск рассогласования инвариантов.
        /// </summary>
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

            public NodeEntry(TNode node, int replicas, List<uint> points)
            {
                Node = node;
                Replicas = replicas;
                Points = points;
            }
        }
    }

    // -------------------------
    // Алгоритмические утилиты
    // -------------------------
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

    private static string ValidateNodeKey(string? nodeKey, string paramName)
    {
        if (nodeKey is null)
            throw new ArgumentException("NodeKey cannot be null.", paramName);

        if (nodeKey.Length == 0)
            throw new ArgumentException("NodeKey cannot be empty.", paramName);

        return nodeKey;
    }
}
