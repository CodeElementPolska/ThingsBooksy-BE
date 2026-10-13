using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace ThingsBooksy.Shared.IntegrationTests.Logging;

/// <summary>One log event written by the application under test.</summary>
public sealed record CapturedLogEntry(
    DateTimeOffset At,
    LogLevel Level,
    string Category,
    string Message,
    IReadOnlyDictionary<string, string?> Properties,
    string? Exception)
{
    /// <summary>Category, rendered message, every structured property value and the exception text.</summary>
    public string FullText =>
        string.Join(" | ", new[] { Category, Message }
            .Concat(Properties.Select(p => $"{p.Key}={p.Value}"))
            .Append(Exception ?? string.Empty));
}

/// <summary>
/// Test log sink (story 017, ASM-18c, T011(d)): every log event the application writes through its
/// <see cref="ILoggerFactory"/> (and so through every <c>ILogger&lt;T&gt;</c>) is also recorded here, so a
/// test can assert the error entry of AC-6. Filled by <see cref="CapturingLoggerFactory"/>, which
/// <see cref="ThingsBooksyWebAppFactory"/> puts around the host's own logger factory; the host's own
/// logging (Serilog) keeps working unchanged.
/// </summary>
public sealed class CapturedLogs
{
    private readonly object _lock = new();
    private readonly List<CapturedLogEntry> _entries = new();

    public IReadOnlyList<CapturedLogEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return _entries.ToList();
            }
        }
    }

    public IReadOnlyList<CapturedLogEntry> AtLevel(LogLevel level)
        => Entries.Where(e => e.Level == level).ToList();

    internal void Add(CapturedLogEntry entry)
    {
        lock (_lock)
        {
            _entries.Add(entry);
        }
    }
}

/// <summary>
/// Test-only <see cref="ILoggerFactory"/> decorator: every logger it creates writes to the original
/// factory's logger (unchanged application logging) and to <see cref="CapturedLogs"/>.
/// </summary>
public sealed class CapturingLoggerFactory : ILoggerFactory
{
    private readonly ILoggerFactory _inner;
    private readonly CapturedLogs _logs;

    public CapturingLoggerFactory(ILoggerFactory inner, CapturedLogs logs)
    {
        _inner = inner;
        _logs = logs;
    }

    public ILogger CreateLogger(string categoryName)
        => new TeeLogger(_inner.CreateLogger(categoryName), new CapturingLogger(categoryName, _logs));

    public void AddProvider(ILoggerProvider provider) => _inner.AddProvider(provider);

    public void Dispose() => _inner.Dispose();

    private sealed class TeeLogger : ILogger
    {
        private readonly ILogger _application;
        private readonly ILogger _capture;

        public TeeLogger(ILogger application, ILogger capture)
        {
            _application = application;
            _capture = capture;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => _application.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => _application.IsEnabled(logLevel) || _capture.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (_application.IsEnabled(logLevel))
                _application.Log(logLevel, eventId, state, exception, formatter);
            _capture.Log(logLevel, eventId, state, exception, formatter);
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        private readonly string _category;
        private readonly CapturedLogs _logs;

        public CapturingLogger(string category, CapturedLogs logs)
        {
            _category = category;
            _logs = logs;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        // Debug and below are not needed by any assertion and would only grow the log.
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var properties = new Dictionary<string, string?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                    properties[pair.Key] = pair.Value?.ToString();
            }

            _logs.Add(new CapturedLogEntry(
                DateTimeOffset.UtcNow,
                logLevel,
                _category,
                formatter(state, exception),
                properties,
                exception?.ToString()));
        }
    }
}
