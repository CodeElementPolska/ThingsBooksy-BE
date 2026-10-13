using System;
using System.Collections.Generic;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public class InboxTypeRegistry
{
    private readonly Dictionary<string, Type> _types = new();

    public void Register<T>() where T : IInbox => _types[GetKey<T>()] = typeof(T);

    public Type Resolve<T>() => _types.TryGetValue(GetKey<T>(), out var type) ? type : null;

    /// <summary>The inbox of a receiving module, by module name (e.g. "resources").</summary>
    public Type? Resolve(string module) => _types.TryGetValue(module, out var type) ? type : null;

    private static string GetKey<T>() => GetKey(typeof(T));

    private static string GetKey(Type type)
        => type.IsGenericType
            ? $"{type.GenericTypeArguments[0].GetModuleName()}"
            : $"{type.GetModuleName()}";
}
