namespace ConsistentHashRing;

/*
 Элемент конфигурационного снимка кольца.
 Содержит стабильный ключ узла и число его виртуальных точек.
 Используется для сериализации/восстановления конфигурации.
 */
/// <summary>
/// Snapshot entry describing a node key and its replica count in the ring.
/// </summary>
public sealed record RingNode(string NodeKey, int Replicas);
