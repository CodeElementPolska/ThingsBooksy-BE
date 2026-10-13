using System.Collections.Generic;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Shared.Abstractions.Events;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public static class Extensions
{
    private const string SectionName = "outbox";

    public static IServiceCollection AddOutbox<T>(this IServiceCollection services, IConfiguration configuration) where T : DbContext
    {
        var outboxOptions = configuration.GetSection(SectionName).BindOptions<OutboxOptions>();
        if (!outboxOptions.Enabled)
        {
            return services;
        }

        services.AddTransient<IInbox, EfInbox<T>>();
        services.AddTransient<IOutbox, EfOutbox<T>>();
        services.AddTransient<EfInbox<T>>();
        services.AddTransient<EfOutbox<T>>();

        using var serviceProvider = services.BuildServiceProvider();
        serviceProvider.GetRequiredService<InboxTypeRegistry>().Register<EfInbox<T>>();
        serviceProvider.GetRequiredService<OutboxTypeRegistry>().Register<EfOutbox<T>>();

        return services;
    }

    public static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration,
        IEnumerable<Assembly> assemblies)
    {
        var section = configuration.GetSection(SectionName);
        var outboxOptions = section.BindOptions<OutboxOptions>();
        services.Configure<OutboxOptions>(section);

        services.AddSingleton(new InboxTypeRegistry());
        services.AddSingleton(new OutboxTypeRegistry());
        services.AddScoped<IOutboxBroker, OutboxBroker>();
        if (!outboxOptions.Enabled)
        {
            return services;
        }

        services.AddSingleton(EventReceiverRegistry.FromAssemblies(assemblies));
        services.AddSingleton<InboxDelivery>();
        services.AddHostedService<OutboxProcessor>();
        services.AddHostedService<InboxCleanupProcessor>();
        services.AddHostedService<OutboxCleanupProcessor>();

        return services;
    }

    /// <summary>
    /// The inbox receiver filter around every event handler registered so far; part of
    /// <c>AddModularDecorators</c>, which runs after the modules have registered their handlers.
    /// </summary>
    public static IServiceCollection AddInboxDecorators(this IServiceCollection services)
    {
        services.TryDecorate(typeof(IEventHandler<>), typeof(InboxEventHandlerDecorator<>));

        return services;
    }
}
