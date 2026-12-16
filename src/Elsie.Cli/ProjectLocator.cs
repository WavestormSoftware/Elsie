namespace Elsie.Cli;

internal sealed record ProjectLookupResult(string? ProjectFile, string? Error);

internal static class ProjectLocator
{
    public static ProjectLookupResult Find(string workingDirectory, string? explicitProject)
    {
        if (!string.IsNullOrWhiteSpace(explicitProject))
        {
            var path = Path.GetFullPath(explicitProject, workingDirectory);
            if (Directory.Exists(path))
            {
                return FindInDirectory(path, explicitProject);
            }

            if (File.Exists(path) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                return new ProjectLookupResult(path, null);
            }

            return new ProjectLookupResult(
                null,
                $"Project '{explicitProject}' was not found. Pass a .csproj file or a folder that contains one.");
        }

        if (!Directory.Exists(workingDirectory))
        {
            return new ProjectLookupResult(null, $"Folder '{workingDirectory}' does not exist.");
        }

        return FindInDirectory(workingDirectory, "the current folder");
    }

    private static ProjectLookupResult FindInDirectory(string directory, string displayName)
    {
        var projects = Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return projects.Length switch
        {
            1 => new ProjectLookupResult(projects[0], null),
            0 => new ProjectLookupResult(
                null,
                $"No .csproj file found in {displayName}. Run this command from an Elsie app folder or pass --project <path>."),
            _ => new ProjectLookupResult(
                null,
                $"More than one .csproj file found in {displayName}. Pass --project <path> to choose one.")
        };
    }
}
