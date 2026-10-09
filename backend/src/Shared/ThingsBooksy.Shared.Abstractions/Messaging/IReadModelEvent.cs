using System;

namespace ThingsBooksy.Shared.Abstractions.Messaging;

/// <summary>
/// An integration event that carries the full state (<typeparamref name="TData"/>) of a copied thing,
/// so a receiving module can keep a local read model of it. A copy only takes an event whose
/// <see cref="Version"/> is higher than its own.
/// </summary>
public interface IReadModelEvent<TData>
{
    Guid ReadModelId { get; }
    long Version { get; }
    TData Data { get; }
}
