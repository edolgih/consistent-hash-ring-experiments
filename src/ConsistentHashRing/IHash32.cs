namespace ConsistentHashRing;

/*
 Контракт 32-битного хэширования строковых значений.
 Используется кольцом для вычисления координат виртуальных точек и ключей.
 Позволяет подменять алгоритм хэширования без изменения логики маршрутизации.
 */
/// <summary>
/// Defines a 32-bit hash function used by the ring for deterministic placement.
/// </summary>
public interface IHash32
{
	/*
	 Вычисляет 32-битный хэш для заданной строки.
	 Результат должен быть детерминированным для одинакового входа.
	 */
	/// <summary>
	/// Computes a deterministic 32-bit hash for the provided value.
	/// </summary>
	uint Hash(string value);
}
