using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public interface IOutbox
{
    bool Enabled { get; }
    Task SaveAsync(params IMessage[] messages);
    Task PublishUnsentAsync();

    /// <summary>
    /// Removes completed messages created up to <paramref name="to"/>, except the ids that
    /// <paramref name="findParked"/> reports as parked by a receiving module.
    /// </summary>
    Task CleanupAsync(DateTime? to = null, Func<IReadOnlyCollection<Guid>, Task<IReadOnlyCollection<Guid>>>? findParked = null);
}
