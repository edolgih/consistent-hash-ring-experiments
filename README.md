# ConsistentHashRing

[Russian version](README.ru.md)

`ConsistentHashRing` is an educational but integration-friendly .NET library for deterministic key-to-node routing using consistent hashing and virtual nodes.

## Status

This project is suitable for learning, prototyping, and validating distribution behavior.
It is not positioned as a production-ready distributed system component yet.

## Features

- Deterministic key routing with clockwise lookup on a 32-bit ring.
- Virtual nodes (`replicas`) for smoother load distribution.
- Minimal key remapping when nodes are added or removed.
- Stable node identity via `INodeKeySelector<TNode>`.
- Pluggable hash strategy via `IHash32`.
- Deterministic collision handling using linear probing.
- Snapshot API for external config storage and deterministic restore:
  - `GetConfigurationSnapshot()`
  - `LoadConfigurationSnapshot(snapshot, nodeResolver)`

## Repository Layout

- `src/ConsistentHashRing` - library source.
- `tests/ConsistentHashRing.Tests` - unit + behavior/system tests.
- `.github/workflows/ci.yml` - CI pipeline.

## Requirements

- .NET SDK 9.x (see `global.json`).

## Build and Test

```bash
dotnet restore ConsistentHashRing.sln
dotnet build ConsistentHashRing.sln --configuration Release
dotnet test ConsistentHashRing.sln --configuration Release
```

## Usage

### Basic usage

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

### Snapshot and restore

```csharp
var snapshot = ring.GetConfigurationSnapshot();

// Example: resolving nodeKey to runtime node object.
ring.LoadConfigurationSnapshot(snapshot, nodeKey => nodeKey);
```

## Design Notes

- The ring stores points in sorted order and performs binary search for routing.
- Node identity is based on stable `nodeKey`, not object reference equality.
- Adding an existing `nodeKey` is idempotent only when `replicas` match.
- Snapshot loading is built as validate/build/swap to avoid partial state.

## Current Limitations

- No weighted nodes out of the box (weights can be approximated by replicas).
- No built-in multi-replica owner list per key.
- No built-in cluster membership/discovery protocol.

## License

MIT. See `LICENSE`.
