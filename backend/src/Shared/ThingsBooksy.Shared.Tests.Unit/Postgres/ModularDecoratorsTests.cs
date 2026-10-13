using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.Probe.Core;
using ThingsBooksy.Shared.Abstractions.Commands;
using ThingsBooksy.Shared.Abstractions.Contexts;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure;
using ThingsBooksy.Shared.Infrastructure.Contexts;
using ThingsBooksy.Shared.Infrastructure.Messaging.Contexts;
using ThingsBooksy.Shared.Infrastructure.Postgres;

namespace ThingsBooksy.Shared.Tests.Unit.Postgres;

/// <summary>
/// Story 017, FR-001 / research.md R1 (T025): a module command handler registered before
/// <c>AddModularDecorators</c> — as every module does in <c>Register</c> — runs inside its module's unit of
/// work, also when it returns a value, and the scope knows the publishing module.
/// </summary>
public class ModularDecoratorsTests
{
    [Fact]
    [Trait("AC", "AC-1")]
    [Trait("AC", "AC-2")]
    public async Task HandleCommand_RegisteredByModuleBeforeDecorators_RunsInsideModuleUnitOfWork()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ProbeCommand>>();

        await handler.HandleAsync(new ProbeCommand());

        var probe = scope.ServiceProvider.GetRequiredService<ProbeUnitOfWork>();
        Assert.Equal(1, probe.Executions);
        Assert.Equal(new ProbeObservation(true, "probe"), probe.Observed);
    }

    [Fact]
    [Trait("AC", "AC-1")]
    [Trait("AC", "AC-2")]
    public async Task HandleCommandWithResult_RegisteredByModuleBeforeDecorators_RunsInsideModuleUnitOfWorkAndReturnsResult()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ProbeCommandWithResult, Guid>>();

        var result = await handler.HandleAsync(new ProbeCommandWithResult());

        var probe = scope.ServiceProvider.GetRequiredService<ProbeUnitOfWork>();
        Assert.Equal(ProbeCommandWithResultHandler.Result, result);
        Assert.Equal(1, probe.Executions);
        Assert.Equal(new ProbeObservation(true, "probe"), probe.Observed);
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IMessageContextProvider, MessageContextProvider>();
        services.AddTransient<IContext>(_ => Context.Empty);

        var registry = new UnitOfWorkTypeRegistry();
        registry.Register<ProbeUnitOfWork>();
        services.AddSingleton(registry);
        services.AddScoped<UnitOfWorkScope>();
        services.AddScoped<ProbeUnitOfWork>();

        // What a module does in Register(...), before the decorators are added.
        services.AddScoped<ICommandHandler<ProbeCommand>, ProbeCommandHandler>();
        services.AddScoped<ICommandHandler<ProbeCommandWithResult, Guid>, ProbeCommandWithResultHandler>();

        services.AddModularDecorators();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
