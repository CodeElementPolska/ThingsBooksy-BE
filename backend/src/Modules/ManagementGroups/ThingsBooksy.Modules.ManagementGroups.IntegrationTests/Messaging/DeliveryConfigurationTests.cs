using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Shared.IntegrationTests;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-10: every environment configuration shipped in the repository starts the application
/// with reliable delivery switched on (<c>outbox:enabled</c> = true), and no shipped configuration
/// switches it off.
///
/// Each shipped <c>appsettings*.json</c> of the Bootstrapper is loaded the way the host loads it for its
/// environment: <c>appsettings.json</c>, then <c>appsettings.{Environment}.json</c>, then environment
/// variables. For the Docker environment the variables set by the shipped compose files are applied on
/// top (spec AC-10: "the Docker compose environment").
/// </summary>
[Collection("IntegrationTestCollection")]
public class DeliveryConfigurationTests
{
    private const string EnabledKey = "outbox:enabled";

    // Environments named by the spec (AC-10); every further appsettings.{Environment}.json shipped in
    // the Bootstrapper is added by ShippedEnvironments.
    private static readonly string[] NamedEnvironments = ["Production", "Development", "Docker"];

    private readonly ThingsBooksyWebAppFactory _factory;

    public DeliveryConfigurationTests(ThingsBooksyWebAppFactory factory) => _factory = factory;

    public static TheoryData<string> ShippedEnvironments()
    {
        var environments = new SortedSet<string>(NamedEnvironments, StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(RepositoryPaths.Bootstrapper, "appsettings.*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file)["appsettings.".Length..];
            if (!string.IsNullOrWhiteSpace(name))
                environments.Add(name);
        }

        var data = new TheoryData<string>();
        foreach (var environment in environments)
            data.Add(environment);
        return data;
    }

    [Theory]
    [MemberData(nameof(ShippedEnvironments))]
    [Trait("AC", "AC-10")]
    public void LoadShippedConfiguration_ForEnvironment_HasReliableDeliveryEnabled(string environment)
    {
        // Arrange
        var builder = new ConfigurationBuilder()
            .SetBasePath(RepositoryPaths.Bootstrapper)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true);

        if (string.Equals(environment, "Docker", StringComparison.OrdinalIgnoreCase))
            builder.AddInMemoryCollection(ComposeOverrides());

        // Act
        var configuration = builder.Build();

        // Assert
        var value = configuration[EnabledKey];
        Assert.True(bool.TryParse(value, out var enabled) && enabled,
            $"Environment '{environment}' resolves '{EnabledKey}' to '{value ?? "<not set>"}'; reliable delivery must be switched on (AC-10).");
    }

    [Fact]
    public void StartTestHost_WithItsConfiguration_HasReliableDeliveryEnabled()
    {
        // Arrange / Act — the integration-test host is one of the shipped configurations (spec AC-10).
        var configuration = _factory.Services.GetRequiredService<IConfiguration>();

        // Assert
        var value = configuration[EnabledKey];
        Assert.True(bool.TryParse(value, out var enabled) && enabled,
            $"The integration-test host resolves '{EnabledKey}' to '{value ?? "<not set>"}'.");
    }

    /// <summary>
    /// Values of <c>outbox__enabled</c> set as environment variables in the shipped compose files
    /// (repository root and <c>backend/</c>), as configuration keys.
    /// </summary>
    private static Dictionary<string, string?> ComposeOverrides()
    {
        var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var assignment = new Regex(@"outbox__enabled[""']?\s*[:=]\s*[""']?(?<value>[A-Za-z0-9]+)", RegexOptions.IgnoreCase);

        foreach (var file in ComposeFiles())
        {
            foreach (Match match in assignment.Matches(File.ReadAllText(file)))
                overrides[EnabledKey] = match.Groups["value"].Value;
        }

        return overrides;
    }

    private static IEnumerable<string> ComposeFiles()
    {
        var directories = new[] { RepositoryPaths.Root, Path.Combine(RepositoryPaths.Root, "backend") };
        var patterns = new[] { "docker-compose*.yml", "docker-compose*.yaml", "compose*.yml", "compose*.yaml" };

        return directories
            .Where(Directory.Exists)
            .SelectMany(d => patterns.SelectMany(p => Directory.GetFiles(d, p)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }
}
