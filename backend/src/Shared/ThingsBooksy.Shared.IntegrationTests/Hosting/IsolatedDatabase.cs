using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ThingsBooksy.Shared.IntegrationTests.Hosting;

/// <summary>
/// A separate, empty database in the shared PostgreSQL container, plus hosts of the application that
/// run on it (story 017, T011(c), research.md R6). Used where a test must control which host delivers
/// events — e.g. the restart test of AC-1 — because the shared fixture's host keeps polling the shared
/// database. Every host is created from the shared fixture (same configuration and test services) with
/// its connection string pointed at this database; the application's own startup migrates it.
/// Disposing drops the database.
/// </summary>
public sealed class IsolatedDatabase : IAsyncDisposable
{
    private readonly ThingsBooksyWebAppFactory _factory;
    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private IsolatedDatabase(ThingsBooksyWebAppFactory factory, string adminConnectionString, string databaseName, string connectionString)
    {
        _factory = factory;
        _adminConnectionString = adminConnectionString;
        _databaseName = databaseName;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<IsolatedDatabase> CreateAsync(ThingsBooksyWebAppFactory factory)
    {
        var admin = factory.ConnectionString;
        var databaseName = $"isolated_{Guid.CreateVersion7():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{databaseName}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = databaseName }.ConnectionString;
        return new IsolatedDatabase(factory, admin, databaseName, connectionString);
    }

    /// <summary>
    /// A host of the application on this database. <paramref name="overrides"/> are configuration
    /// values applied on top of the shared fixture's (e.g. <c>outbox:startDelay</c>).
    /// </summary>
    public WebApplicationFactory<Program> CreateHost(IDictionary<string, string?>? overrides = null)
        => _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
        {
            var values = new Dictionary<string, string?>(overrides ?? new Dictionary<string, string?>())
            {
                ["postgres:connectionString"] = ConnectionString,
            };
            config.AddInMemoryCollection(values);
        }));

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync();
    }
}
