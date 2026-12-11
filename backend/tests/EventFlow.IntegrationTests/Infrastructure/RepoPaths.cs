namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>Finds files in the repository (scripts/sql, docs/db) from the test output folder.</summary>
public static class RepoPaths
{
    private static readonly Lazy<string> Root = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (System.IO.File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    });

    public static string File(params string[] parts) => Path.Combine([Root.Value, .. parts]);
}
