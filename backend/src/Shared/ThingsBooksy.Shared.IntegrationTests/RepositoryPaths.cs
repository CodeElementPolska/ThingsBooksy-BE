using System;
using System.IO;

namespace ThingsBooksy.Shared.IntegrationTests;

/// <summary>Locates files of the repository from the test assembly (walks up to the repository root).</summary>
public static class RepositoryPaths
{
    /// <summary>The directory that holds both <c>backend/</c> and <c>.specify/</c>.</summary>
    public static string Root
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "backend"))
                    && Directory.Exists(Path.Combine(dir.FullName, ".specify")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException(
                $"Repository root (with backend/ and .specify/) not found above {AppContext.BaseDirectory}.");
        }
    }

    /// <summary>The Bootstrapper project directory, which holds the shipped appsettings*.json.</summary>
    public static string Bootstrapper
        => Path.Combine(Root, "backend", "src", "Bootstrapper", "ThingsBooksy.Bootstrapper");
}
