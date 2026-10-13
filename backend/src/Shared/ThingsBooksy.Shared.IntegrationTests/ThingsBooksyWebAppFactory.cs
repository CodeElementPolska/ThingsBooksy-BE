using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Respawn;
using Respawn.Graph;
using Testcontainers.PostgreSql;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.IntegrationTests.Logging;
using ThingsBooksy.Shared.IntegrationTests.Messaging;
using Xunit;

namespace ThingsBooksy.Shared.IntegrationTests;

public class ThingsBooksyWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilPortIsAvailable(5432))
        .Build();

    private Respawner _respawner = null!;

    /// <summary>Connection string of the shared test database (Testcontainers PostgreSQL).</summary>
    public string ConnectionString => _postgres.GetConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(AppDomain.CurrentDomain.BaseDirectory);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["postgres:connectionString"] = _postgres.GetConnectionString(),
                ["logger:console:enabled"] = "false",
                ["logger:file:enabled"] = "false",
                ["managementgroups:module:enabled"] = "true",
                ["resources:module:enabled"] = "true",
                // Story 017, AC-10 / T011(a): the integration-test host runs with reliable delivery on.
                ["outbox:enabled"] = "true",
            });
        });

        builder.ConfigureTestServices(services =>
        {
            DecorateMessageBrokerWithRecorder(services);
            AddLogCapture(services);
        });
    }

    /// <summary>
    /// Log events written by the application under test (story 017, AC-6), captured by
    /// <see cref="CapturingLoggerFactory"/>.
    /// </summary>
    public CapturedLogs CapturedLogs => Services.GetRequiredService<CapturedLogs>();

    /// <summary>
    /// Puts <see cref="CapturingLoggerFactory"/> around the host's own <see cref="ILoggerFactory"/>
    /// (same lifetime), so every application log event is also recorded in <see cref="CapturedLogs"/>.
    /// </summary>
    private static void AddLogCapture(IServiceCollection services)
    {
        services.AddSingleton<CapturedLogs>();

        var original = services.LastOrDefault(d => d.ServiceType == typeof(ILoggerFactory) && !d.IsKeyedService);
        if (original is null)
            return;

        services.RemoveAll<ILoggerFactory>();
        services.Add(new ServiceDescriptor(
            typeof(ILoggerFactory),
            sp => new CapturingLoggerFactory(CreateInner<ILoggerFactory>(sp, original), sp.GetRequiredService<CapturedLogs>()),
            original.Lifetime));
    }

    private static T CreateInner<T>(IServiceProvider sp, ServiceDescriptor original) where T : class
    {
        if (original.ImplementationInstance is T instance)
            return instance;

        if (original.ImplementationFactory is not null)
            return (T)original.ImplementationFactory(sp);

        return (T)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!);
    }

    /// <summary>
    /// Log of every message published through <see cref="IMessageBroker"/> by the application
    /// under test (recorded by <see cref="RecordingMessageBroker"/>). Call <c>Clear()</c> in Arrange.
    /// </summary>
    public PublishedMessageLog PublishedMessages => Services.GetRequiredService<PublishedMessageLog>();

    /// <summary>
    /// Replaces every <see cref="IMessageBroker"/> registration with a <see cref="RecordingMessageBroker"/>
    /// that wraps the originally registered broker (same lifetime), so tests can observe published
    /// messages without changing the application's messaging behaviour.
    /// </summary>
    private static void DecorateMessageBrokerWithRecorder(IServiceCollection services)
    {
        services.AddSingleton<PublishedMessageLog>();

        var original = services.LastOrDefault(d => d.ServiceType == typeof(IMessageBroker) && !d.IsKeyedService);
        if (original is null)
            return;

        services.RemoveAll<IMessageBroker>();
        services.Add(new ServiceDescriptor(
            typeof(IMessageBroker),
            sp => new RecordingMessageBroker(CreateInnerBroker(sp, original), sp.GetRequiredService<PublishedMessageLog>()),
            original.Lifetime));
    }

    private static IMessageBroker CreateInnerBroker(IServiceProvider sp, ServiceDescriptor original)
    {
        if (original.ImplementationInstance is IMessageBroker instance)
            return instance;

        if (original.ImplementationFactory is not null)
            return (IMessageBroker)original.ImplementationFactory(sp);

        return (IMessageBroker)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!);
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        await _postgres.StartAsync();
        _ = CreateClient();
        await ApplyMigrationsAsync();
        await InitializeRespawnerAsync();
    }

    private async Task ApplyMigrationsAsync()
    {
        using var scope = Services.CreateScope();
        var sp = scope.ServiceProvider;

        var dbContextTypes = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsSubclassOf(typeof(DbContext)) && !t.IsAbstract);

        foreach (var dbContextType in dbContextTypes)
        {
            if (sp.GetService(dbContextType) is DbContext context)
                await context.Database.MigrateAsync();
        }
    }

    private async Task InitializeRespawnerAsync()
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["users", "management_groups", "resources"],
            TablesToIgnore = [new Table("users", "Roles")],
        });
    }

    public async Task ResetDatabaseAsync()
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await _respawner.ResetAsync(connection);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }
}
