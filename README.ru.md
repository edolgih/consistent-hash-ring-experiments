# ConsistentHashRing

[English version](README.md)

`ConsistentHashRing` - учебная, но пригодная для интеграции .NET-библиотека для детерминированной маршрутизации ключей на основе consistent hashing и виртуальных узлов.

## Статус

Проект подходит для изучения, прототипирования и проверки поведения распределения.
На текущем этапе не позиционируется как полноценный production-компонент распределенной системы.

## Возможности

- Детерминированная маршрутизация ключа с clockwise-поиском на 32-битном кольце.
- Виртуальные узлы (`replicas`) для более ровного баланса нагрузки.
- Минимальная миграция ключей при добавлении/удалении узлов.
- Стабильная идентификация узла через `INodeKeySelector<TNode>`.
- Подключаемая стратегия хэширования через `IHash32`.
- Детерминированное разрешение коллизий через linear probing.
- Snapshot API для внешнего хранения конфигурации и воспроизводимого восстановления:
  - `GetConfigurationSnapshot()`
  - `LoadConfigurationSnapshot(snapshot, nodeResolver)`

## Структура репозитория

- `src/ConsistentHashRing` - исходники библиотеки.
- `tests/ConsistentHashRing.Tests` - unit + behavior/system тесты.
- `.github/workflows/ci.yml` - CI pipeline.

## Требования

- .NET SDK 9.x (см. `global.json`).

## Сборка и тесты

```bash
dotnet restore ConsistentHashRing.sln
dotnet build ConsistentHashRing.sln --configuration Release
dotnet test ConsistentHashRing.sln --configuration Release
```

## Использование

### Базовый пример

```csharp
using ConsistentHashRing;

var ring = new ConsistentHashRing<string>(
    hash: new Fnv1aHash32(),
    nodeKeySelector: new StringNodeKeySelector());

ring.AddNode("10.0.0.1:5432", replicas: 200);
ring.AddNode("10.0.0.2:5432", replicas: 200);

var node = ring.GetNode("user:42");
```

```csharp
using ConsistentHashRing;

public sealed class StringNodeKeySelector : INodeKeySelector<string>
{
    public string GetNodeKey(string node) => node;
}

public sealed class Fnv1aHash32 : IHash32
{
    public uint Hash(string value)
    {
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
```

### Snapshot и восстановление

```csharp
var snapshot = ring.GetConfigurationSnapshot();

// Пример: nodeKey резолвится в runtime-объект узла.
ring.LoadConfigurationSnapshot(snapshot, nodeKey => nodeKey);
```

## Дизайн-заметки

- Кольцо хранит точки в отсортированном виде и использует бинарный поиск при маршрутизации.
- Идентичность узла основана на стабильном `nodeKey`, а не на ссылочном равенстве объекта.
- Повторное добавление того же `nodeKey` идемпотентно только при совпадающем `replicas`.
- Загрузка snapshot построена как validate/build/swap, чтобы исключить частичное состояние.

## Текущие ограничения

- Нет встроенной поддержки weighted nodes (вес можно приблизить через replicas).
- Нет встроенного списка N-владельцев для одного ключа.
- Нет встроенного протокола discovery/membership.

## Лицензия

MIT, см. `LICENSE`.
