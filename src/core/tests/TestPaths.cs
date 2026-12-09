using System.Reflection;

namespace RideBound.Tests;

internal static class TestPaths
{
    public static string Root()
    {
        var configured = typeof(TestPaths).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "RideBoundRepositoryRoot")
            ?.Value;

        if (configured is not null && File.Exists(Path.Combine(configured, "RideBound.slnx")))
        {
            return configured;
        }

        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "RideBound.slnx")))
            {
                return current.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not find the folder that holds RideBound.slnx.");
    }
}
