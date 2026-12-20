using System;
using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Shared.Infrastructure.ReadModels;

/// <summary>
/// Local copy of something owned by another module, fed by <see cref="IReadModelEvent{TData}"/> events.
/// Each module declares its copy as an <c>internal sealed</c> subclass with a private constructor and an
/// <c>internal static Upsert(TEvent)</c> factory. <see cref="Data"/> is stored as one jsonb column.
/// </summary>
public abstract class ReadModel<TData> where TData : class
{
    public Guid Id { get; protected set; }
    public long Version { get; protected set; }
    public TData Data { get; protected set; } = null!;

    protected ReadModel() { }

    /// <summary>
    /// Takes the version and data of <paramref name="event"/> when its version is higher than the copy's;
    /// an event with a lower or equal version changes nothing.
    /// </summary>
    /// <returns>True when the event was taken.</returns>
    public bool Apply(IReadModelEvent<TData> @event)
    {
        if (@event.Version <= Version)
        {
            return false;
        }

        Version = @event.Version;
        Data = @event.Data;
        return true;
    }
}
