using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;

namespace ThingsBooksy.Shared.IntegrationTests.Data;

/// <summary>
/// Failure injection for the story 017 acceptance tests (ASM-18b, T011(e)(f)), done in the database so it
/// does not depend on how the application resolves or wraps its handlers: every row write (insert,
/// update, delete) in one module schema whose row content contains all of
/// <c>whenRowContainsAll</c> (and none of <c>unlessRowContainsAny</c>) raises an error — the first
/// <c>times</c> matching writes only, or always.
///
/// - A receiving module's event handling "fails on an attempt" because its write fails and its
///   transaction rolls back (AC-3, AC-5, AC-6, AC-7, AC-14, AC-15).
/// - A producing module's "save fails and nothing is stored" because the write of the change fails
///   (AC-2).
///
/// The delivery bookkeeping tables (inbox / outbox) and the migrations history are never affected.
/// The counter is a sequence, so it is not rolled back with the failing transaction.
/// Dispose the fault (await using) to remove the triggers.
/// </summary>
public sealed class DbWriteFault : IAsyncDisposable
{
    /// <summary>Text of the injected database error.</summary>
    public const string FailureMessage = "test-injected write failure";

    /// <summary>Fail every matching write.</summary>
    public const int Always = int.MaxValue;

    private readonly string _connectionString;
    private readonly string _schema;
    private readonly string _name;
    private readonly IReadOnlyList<string> _tables;

    private DbWriteFault(string connectionString, string schema, string name, IReadOnlyList<string> tables)
    {
        _connectionString = connectionString;
        _schema = schema;
        _name = name;
        _tables = tables;
    }

    /// <param name="connectionString">Database of the host under test.</param>
    /// <param name="schema">Module schema (e.g. "resources", "management_groups").</param>
    /// <param name="whenRowContainsAll">Values (ids, e-mails) that must all appear in the written row.</param>
    /// <param name="unlessRowContainsAny">Values that exempt a row when any of them appears.</param>
    /// <param name="times">Number of matching writes that fail; <see cref="Always"/> for every one.</param>
    public static async Task<DbWriteFault> FailWritesAsync(
        string connectionString,
        string schema,
        IReadOnlyCollection<string> whenRowContainsAll,
        IReadOnlyCollection<string>? unlessRowContainsAny = null,
        int times = Always)
    {
        if (whenRowContainsAll.Count == 0)
            throw new ArgumentException("At least one value is required.", nameof(whenRowContainsAll));

        var name = "tb_fault_" + Guid.CreateVersion7().ToString("N")[^16..];

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var tables = new List<string>();
        await using (var cmd = new NpgsqlCommand(
                         """
                         SELECT table_name FROM information_schema.tables
                          WHERE table_schema = @schema AND table_type = 'BASE TABLE'
                         """, connection))
        {
            cmd.Parameters.AddWithValue("schema", schema);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var table = reader.GetString(0);
                var lower = table.ToLowerInvariant();
                if (lower.Contains("inbox") || lower.Contains("outbox") || lower.StartsWith("__ef"))
                    continue;
                tables.Add(table);
            }
        }

        var include = string.Join(" AND ", whenRowContainsAll.Select(v => $"strpos(t, {Literal(v.ToLowerInvariant())}) > 0"));
        var exclude = unlessRowContainsAny is { Count: > 0 }
            ? " AND NOT (" + string.Join(" OR ", unlessRowContainsAny.Select(v => $"strpos(t, {Literal(v.ToLowerInvariant())}) > 0")) + ")"
            : string.Empty;

        var sql = $"""
                   CREATE SEQUENCE "{schema}"."{name}_seq";
                   CREATE FUNCTION "{schema}"."{name}_fn"() RETURNS trigger LANGUAGE plpgsql AS $fn$
                   DECLARE t text;
                   BEGIN
                     IF TG_OP = 'DELETE' THEN t := lower(to_jsonb(OLD)::text); ELSE t := lower(to_jsonb(NEW)::text); END IF;
                     IF {include}{exclude} THEN
                       IF nextval('"{schema}"."{name}_seq"') <= {times} THEN
                         RAISE EXCEPTION '{FailureMessage}';
                       END IF;
                     END IF;
                     IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                     RETURN NEW;
                   END
                   $fn$;
                   """ + string.Concat(tables.Select(table =>
                       $"""
                        CREATE TRIGGER "{name}" BEFORE INSERT OR UPDATE OR DELETE ON "{schema}"."{table}"
                          FOR EACH ROW EXECUTE FUNCTION "{schema}"."{name}_fn"();
                        """));

        await using (var cmd = new NpgsqlCommand(sql, connection))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        return new DbWriteFault(connectionString, schema, name, tables);
    }

    /// <summary>Number of writes that matched so far (failed ones and, after <c>times</c>, passed ones).</summary>
    public async Task<long> MatchedWritesAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            $"""SELECT CASE WHEN is_called THEN last_value ELSE 0 END FROM "{_schema}"."{_name}_seq" """, connection);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        var sql = string.Concat(_tables.Select(table => $"""DROP TRIGGER IF EXISTS "{_name}" ON "{_schema}"."{table}";"""))
                  + $"""
                     DROP FUNCTION IF EXISTS "{_schema}"."{_name}_fn"();
                     DROP SEQUENCE IF EXISTS "{_schema}"."{_name}_seq";
                     """;
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
}
