using System;
using System.Threading.Tasks;
using Npgsql;
using ThingsBooksy.Shared.IntegrationTests.Waiting;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;

/// <summary>
/// Makes a database race deterministic (story 017, AC-14): a test holds a row lock in its own transaction,
/// starts the competing work, and uses this probe to know that the work has reached the lock before the
/// test commits.
/// </summary>
public static class BlockedStatements
{
    /// <summary>Waits until at least <paramref name="count"/> sessions of the database wait for a lock.</summary>
    public static Task<bool> WaitForAsync(string connectionString, int count)
        => Eventually.WaitUntilAsync(async () => await CountAsync(connectionString) >= count);

    private static async Task<long> CountAsync(string connectionString)
    {
        // Raw SQL: PostgreSQL's own activity view has no EF mapping.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
            connection);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
