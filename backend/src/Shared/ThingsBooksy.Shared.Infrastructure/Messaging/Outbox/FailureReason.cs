using System;
using System.Collections.Generic;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>Text kept as the last error of a failed event in the inbox and in the outbox.</summary>
internal static class FailureReason
{
    /// <summary>Messages of the exception and its inner exceptions, outermost first.</summary>
    public static string Describe(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" ---> ", messages);
    }
}
