using System;
using System.Threading.Tasks;
using Npgsql;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;

/// <summary>
/// Failure injection for AC-17 (story 017): every write of one message's row in the Resources inbox fails.
/// Neither "processed" nor a failed attempt can then be recorded there, so the delivery fails outside the
/// receiving module's handler. No other message is affected. Raw SQL: it is another module's schema, and
/// EF has no model for triggers. Dispose to remove the trigger (repeated disposal is harmless).
/// </summary>
public sealed class ResourcesInboxFault : IAsyncDisposable
{
    /// <summary>Text of the injected database error.</summary>
    public const string FailureMessage = "test-injected inbox failure";

    private const string Table = "resources.\"Inbox\"";
    private const string Name = "tb_inbox_fault";

    private readonly string _connectionString;

    private ResourcesInboxFault(string connectionString) => _connectionString = connectionString;

    public static async Task<ResourcesInboxFault> FailWritesOfAsync(string connectionString, Guid messageId)
    {
        await ExecuteAsync(connectionString,
            $"""
             CREATE SEQUENCE resources.{Name}_seq;
             CREATE FUNCTION resources.{Name}_fn() RETURNS trigger LANGUAGE plpgsql AS $fn$
             BEGIN
               IF NEW."Id" = '{messageId}'::uuid THEN
                 PERFORM nextval('resources.{Name}_seq');
                 RAISE EXCEPTION '{FailureMessage}';
               END IF;
               RETURN NEW;
             END
             $fn$;
             CREATE TRIGGER {Name} BEFORE INSERT OR UPDATE ON {Table}
               FOR EACH ROW EXECUTE FUNCTION resources.{Name}_fn();
             """);
        return new ResourcesInboxFault(connectionString);
    }

    /// <summary>True once a delivery has hit the fault (the counter survives the rolled-back transaction).</summary>
    public async Task<bool> WasHitAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT is_called FROM resources.{Name}_seq", connection);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    public async ValueTask DisposeAsync()
        => await ExecuteAsync(_connectionString,
            $"""
             DROP TRIGGER IF EXISTS {Name} ON {Table};
             DROP FUNCTION IF EXISTS resources.{Name}_fn();
             DROP SEQUENCE IF EXISTS resources.{Name}_seq;
             """);

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync();
    }
}
