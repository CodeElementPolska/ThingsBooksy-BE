using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Shared.IntegrationTests.Tooling;

/// <summary>
/// Probes the test log sink seam the AC-6 tests rely on (story 017, ASM-18c, T011(d)): an entry the
/// host writes through its logging pipeline at Error level must reach
/// <see cref="ThingsBooksyWebAppFactory.CapturedLogs"/> exactly once, with its structured properties.
/// If this fails, the host does not hand its log events to services registered by the test host
/// (see the T011(d) note in the test-designer result).
/// </summary>
[Collection("IntegrationTestCollection")]
public class ProbeLogCaptureTests
{
    private readonly ThingsBooksyWebAppFactory _factory;

    public ProbeLogCaptureTests(ThingsBooksyWebAppFactory factory) => _factory = factory;

    [Fact]
    [Trait("AC", "AC-6")]
    public async Task WriteErrorLog_ThroughHostLogging_IsCapturedOnceWithProperties()
    {
        // Arrange
        var marker = Guid.CreateVersion7().ToString();
        var logger = _factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ThingsBooksy.Probe");

        // Act
        logger.LogError("Probe entry {ProbeMarker}", marker);

        // Assert
        var captured = await Eventually.WaitUntilAsync(() =>
            Task.FromResult(_factory.CapturedLogs.Entries.Any(e => e.FullText.Contains(marker))));
        Assert.True(captured, "An Error entry written through the host's logging did not reach the test log sink.");

        var entry = Assert.Single(_factory.CapturedLogs.AtLevel(LogLevel.Error), e => e.FullText.Contains(marker));
        Assert.Contains(marker, entry.Message);
        Assert.Contains(entry.Properties, p => p.Key == "ProbeMarker" && p.Value == marker);
    }
}
