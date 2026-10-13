using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public interface IInbox
{
    public bool Enabled { get; }

    /// <summary>
    /// One delivery attempt of the event <paramref name="messageId"/> to this module: skipped when the event
    /// is already processed or parked, or its next attempt is not due yet; otherwise <paramref name="handler"/>
    /// runs in one transaction with the "processed" mark, and a failure is recorded for retry or parking.
    /// </summary>
    Task<InboxResult> HandleAsync(Guid messageId, string name, Func<Task> handler);

    /// <summary>The ids among <paramref name="messageIds"/> that are parked in this module.</summary>
    Task<IReadOnlyCollection<Guid>> FindParkedAsync(IReadOnlyCollection<Guid> messageIds);

    Task CleanupAsync(DateTime? to = null);
}
