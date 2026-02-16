namespace ConsistentHashRing;

/*
 Контракт получения стабильного ключа узла.
 Кольцо оперирует nodeKey, а не ссылкой на объект узла.
 Это обеспечивает предсказуемое поведение Add/Remove между процессами.
 */
/// <summary>
/// Provides a stable node key used by the ring to identify nodes.
/// </summary>
public interface INodeKeySelector<TNode>
{
	/*
	 Возвращает стабильный строковый идентификатор узла.
	 Одинаковый узел должен всегда давать одинаковый ключ.
	 */
	/// <summary>
	/// Returns a stable string key that identifies the specified node.
	/// </summary>
	string GetNodeKey(TNode node);
}
