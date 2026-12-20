using System;
using Microsoft.EntityFrameworkCore;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

[Index(nameof(SentAt), nameof(CreatedAt))]
public class OutboxMessage
{
    public Guid Id { get; set; }
    public Guid CorrelationId { get; set; }
    public Guid? UserId { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public string Data { get; set; }
    public string TraceId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? FailedAt { get; set; }
}
