namespace ThingsBooksy.Shared.Infrastructure.Postgres;

/// <summary>
/// The module whose unit of work runs in the current DI scope (story 017, research.md R1). Set by the
/// transactional command decorator for the module of the handled command, and by the inbox delivery for
/// the receiving module. The outbox broker stores published events in this module's outbox, so they
/// commit in the same transaction as the change that produced them.
/// </summary>
public sealed class UnitOfWorkScope
{
    public string? Module { get; set; }
}
