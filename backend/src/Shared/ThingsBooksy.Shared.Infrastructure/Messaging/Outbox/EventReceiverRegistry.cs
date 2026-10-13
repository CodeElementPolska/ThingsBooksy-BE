using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ThingsBooksy.Shared.Abstractions.Events;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>
/// The receiving modules of each event type: every module that has an <see cref="IEventHandler{TEvent}"/>
/// for it (story 017, research.md R2). A stored event is delivered to each of them through its inbox.
/// </summary>
public sealed class EventReceiverRegistry
{
    private readonly Dictionary<Type, IReadOnlyList<string>> _receivers;

    public EventReceiverRegistry(IEnumerable<Type> handlerTypes)
    {
        _receivers = handlerTypes
            .SelectMany(handler => handler.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventHandler<>))
                .Select(i => (Event: i.GetGenericArguments()[0], Module: handler.GetModuleName())))
            .Where(x => !string.IsNullOrWhiteSpace(x.Module))
            .GroupBy(x => x.Event)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Module).Distinct().OrderBy(m => m).ToList());
    }

    public static EventReceiverRegistry FromAssemblies(IEnumerable<Assembly> assemblies)
        => new(assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && !t.IsGenericTypeDefinition
                        && t.GetCustomAttribute<DecoratorAttribute>() is null));

    /// <summary>Names of the modules that receive <paramref name="eventType"/>; empty when none does.</summary>
    public IReadOnlyList<string> Resolve(Type eventType)
        => _receivers.TryGetValue(eventType, out var modules) ? modules : Array.Empty<string>();
}
