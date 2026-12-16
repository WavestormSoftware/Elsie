namespace Elsie.Cli;

internal static class NewCommand
{
    public static int Run(
        NewCommandOptions options,
        string workingDirectory,
        TextWriter output,
        TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (!TemplateCatalog.TryGet(options.Template, out var template))
        {
            error.WriteLine($"Error: unknown template '{options.Template}'. Choose 'elsie' or 'elsie-api'.");
            return 1;
        }

        var targetDirectory = string.IsNullOrWhiteSpace(options.Output)
            ? Path.Combine(workingDirectory, options.Name)
            : Path.GetFullPath(options.Output, workingDirectory);

        if (File.Exists(targetDirectory))
        {
            error.WriteLine($"Error: output path '{targetDirectory}' is a file, not a folder.");
            return 1;
        }

        if (Directory.Exists(targetDirectory)
            && Directory.EnumerateFileSystemEntries(targetDirectory).Any()
            && !options.Force)
        {
            error.WriteLine(
                $"Error: folder '{targetDirectory}' is not empty. Use --force to write into it.");
            return 1;
        }

        Directory.CreateDirectory(targetDirectory);

        var written = new List<string>();
        foreach (var file in template.Files)
        {
            var relativePath = file.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ? options.Name + ".csproj"
                : file.RelativePath;
            var destination = Path.Combine(targetDirectory, relativePath);
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllBytes(destination, file.Content);
            written.Add(relativePath);
        }

        var relativeTarget = Path.GetRelativePath(workingDirectory, targetDirectory);
        output.WriteLine($"Created {options.Name} from the '{template.Name}' template.");
        output.WriteLine($"Location: {targetDirectory}");
        output.WriteLine();
        output.WriteLine("Next:");
        output.WriteLine($"  cd {relativeTarget}");
        output.WriteLine("  dotnet restore");
        output.WriteLine("  dotnet run");
        output.WriteLine();
        output.WriteLine("Or from the app folder:");
        output.WriteLine("  elsie dev");
        output.WriteLine("  elsie routes");
        output.WriteLine();
        output.WriteLine("The app listens on http://127.0.0.1:5000/ by default.");

        return 0;
    }
}
