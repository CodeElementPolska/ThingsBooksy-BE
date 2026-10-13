namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>State of an event in one receiving module's inbox (story 017, data-model.md).</summary>
public enum InboxStatus
{
    /// <summary>Not processed yet: no attempt so far, or a failed attempt that will be retried.</summary>
    Pending,

    /// <summary>Processed; terminal.</summary>
    Processed,

    /// <summary>Set aside after the last failed attempt; terminal, never retried.</summary>
    Parked
}

/// <param name="Status">State after this delivery.</param>
/// <param name="Attempts">Attempts made so far.</param>
/// <param name="LastError">Reason of the last failure, if any.</param>
/// <param name="ParkedNow">True only for the delivery whose failure parked the event.</param>
public sealed record InboxResult(InboxStatus Status, int Attempts = 0, string? LastError = null, bool ParkedNow = false)
{
    /// <summary>The receiving module is done with the event (processed or parked).</summary>
    public bool IsCompleted => Status is InboxStatus.Processed or InboxStatus.Parked;
}
