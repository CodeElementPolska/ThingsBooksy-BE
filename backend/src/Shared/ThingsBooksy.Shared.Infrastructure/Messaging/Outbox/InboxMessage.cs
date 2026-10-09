using System;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public class InboxMessage
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? FailedAt { get; set; }
}
