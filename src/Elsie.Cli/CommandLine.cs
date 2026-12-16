namespace Elsie.Cli;

internal abstract record CliCommand;

internal sealed record HelpCommand(string? Topic = null) : CliCommand;

internal sealed record VersionCommand : CliCommand;

internal sealed record NewCommandOptions(
    string Name,
    string Template,
    string? Output,
    bool Force) : CliCommand;

internal sealed record DevCommandOptions(
    bool Watch,
    string? Project,
    IReadOnlyList<string> AppArguments) : CliCommand;

internal sealed record RoutesCommandOptions(bool Json, string? Project) : CliCommand;

internal sealed record SkillCommandOptions(string? Output, bool Force) : CliCommand;

internal sealed record ParseResult(CliCommand? Command, string? Error);

internal static class CommandLine
{
    public const string DefaultTemplate = "elsie";

    public static ParseResult Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return new ParseResult(new HelpCommand(), null);
        }

        var first = args[0];
        if (IsHelp(first))
        {
            return new ParseResult(new HelpCommand(args.Length > 1 ? args[1] : null), null);
        }

        if (first is "--version" or "-v")
        {
            return new ParseResult(new VersionCommand(), null);
        }

        if (first.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            return new ParseResult(new HelpCommand(args.Length > 1 ? args[1] : null), null);
        }

        return first.ToLowerInvariant() switch
        {
            "new" => ParseNew(args),
            "dev" => ParseDev(args),
            "routes" => ParseRoutes(args),
            "skill" => ParseSkill(args),
            _ => new ParseResult(null, $"Unknown command '{first}'. Run 'elsie --help' to see available commands.")
        };
    }

    private static ParseResult ParseNew(string[] args)
    {
        string? name = null;
        string template = DefaultTemplate;
        string? output = null;
        var force = false;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help" or "-h" or "-?":
                    return new ParseResult(new HelpCommand("new"), null);
                case "--api":
                    template = "elsie-api";
                    break;
                case "--force" or "-f":
                    force = true;
                    break;
                case "--template" or "-t":
                    if (!TryTakeValue(args, ref i, arg, out var templateValue, out var templateError))
                    {
                        return new ParseResult(null, templateError);
                    }

                    template = templateValue;
                    break;
                case "--output" or "-o":
                    if (!TryTakeValue(args, ref i, arg, out var outputValue, out var outputError))
                    {
                        return new ParseResult(null, outputError);
                    }

                    output = outputValue;
                    break;
                case "--":
                    return new ParseResult(null, "Unexpected argument '--' for 'elsie new'.");
                default:
                    if (arg.StartsWith("--template=", StringComparison.Ordinal))
                    {
                        template = arg["--template=".Length..];
                        if (string.IsNullOrWhiteSpace(template))
                        {
                            return new ParseResult(null, "Option '--template' needs a value (elsie or elsie-api).");
                        }
                    }
                    else if (arg.StartsWith("--output=", StringComparison.Ordinal))
                    {
                        output = arg["--output=".Length..];
                        if (string.IsNullOrWhiteSpace(output))
                        {
                            return new ParseResult(null, "Option '--output' needs a folder.");
                        }
                    }
                    else if (arg.StartsWith('-'))
                    {
                        return new ParseResult(null, $"Unknown option '{arg}' for 'elsie new'.");
                    }
                    else if (name is not null)
                    {
                        return new ParseResult(null, $"Unexpected argument '{arg}' for 'elsie new'.");
                    }
                    else
                    {
                        name = arg;
                    }

                    break;
            }
        }

        if (name is null)
        {
            return new ParseResult(null, "Missing app name. Use: elsie new <name>");
        }

        if (NameValidator.Validate(name) is { } nameError)
        {
            return new ParseResult(null, nameError);
        }

        var normalizedTemplate = NormalizeTemplate(template);
        if (normalizedTemplate is null)
        {
            return new ParseResult(null, $"Unknown template '{template}'. Choose 'elsie' or 'elsie-api'.");
        }

        return new ParseResult(new NewCommandOptions(name, normalizedTemplate, output, force), null);
    }

    private static ParseResult ParseSkill(string[] args)
    {
        string? output = null;
        var force = false;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help" or "-h" or "-?":
                    return new ParseResult(new HelpCommand("skill"), null);
                case "--force" or "-f":
                    force = true;
                    break;
                case "--output" or "-o" or "--target" or "-t":
                    if (!TryTakeValue(args, ref i, arg, out var targetValue, out var targetError))
                    {
                        return new ParseResult(null, targetError);
                    }

                    output = targetValue;
                    break;
                case "--":
                    return new ParseResult(null, "Unexpected argument '--' for 'elsie skill'.");
                default:
                    if (arg.StartsWith("--output=", StringComparison.Ordinal))
                    {
                        output = arg["--output=".Length..];
                        if (string.IsNullOrWhiteSpace(output))
                        {
                            return new ParseResult(null, "Option '--output' needs a folder.");
                        }
                    }
                    else if (arg.StartsWith("--target=", StringComparison.Ordinal))
                    {
                        output = arg["--target=".Length..];
                        if (string.IsNullOrWhiteSpace(output))
                        {
                            return new ParseResult(null, "Option '--target' needs a folder.");
                        }
                    }
                    else if (arg.StartsWith('-'))
                    {
                        return new ParseResult(null, $"Unknown option '{arg}' for 'elsie skill'.");
                    }
                    else if (output is not null)
                    {
                        return new ParseResult(null, $"Unexpected argument '{arg}' for 'elsie skill'.");
                    }
                    else
                    {
                        output = arg;
                    }

                    break;
            }
        }

        return new ParseResult(new SkillCommandOptions(output, force), null);
    }

    private static ParseResult ParseDev(string[] args)
    {
        var watch = true;
        string? project = null;
        List<string>? appArguments = null;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                appArguments = args[(i + 1)..].ToList();
                break;
            }

            switch (arg)
            {
                case "--help" or "-h" or "-?":
                    return new ParseResult(new HelpCommand("dev"), null);
                case "--no-watch":
                    watch = false;
                    break;
                case "--project" or "-p":
                    if (!TryTakeValue(args, ref i, arg, out var projectValue, out var projectError))
                    {
                        return new ParseResult(null, projectError);
                    }

                    project = projectValue;
                    break;
                default:
                    if (arg.StartsWith("--project=", StringComparison.Ordinal))
                    {
                        project = arg["--project=".Length..];
                        if (string.IsNullOrWhiteSpace(project))
                        {
                            return new ParseResult(null, "Option '--project' needs a project path.");
                        }
                    }
                    else if (arg.StartsWith('-'))
                    {
                        return new ParseResult(null, $"Unknown option '{arg}' for 'elsie dev'.");
                    }
                    else
                    {
                        return new ParseResult(
                            null,
                            $"Unexpected argument '{arg}' for 'elsie dev'. Pass app arguments after '--'.");
                    }

                    break;
            }
        }

        return new ParseResult(new DevCommandOptions(watch, project, appArguments ?? []), null);
    }

    private static ParseResult ParseRoutes(string[] args)
    {
        var json = false;
        string? project = null;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--help" or "-h" or "-?":
                    return new ParseResult(new HelpCommand("routes"), null);
                case "--json":
                    json = true;
                    break;
                case "--project" or "-p":
                    if (!TryTakeValue(args, ref i, arg, out var projectValue, out var projectError))
                    {
                        return new ParseResult(null, projectError);
                    }

                    project = projectValue;
                    break;
                default:
                    if (arg.StartsWith("--project=", StringComparison.Ordinal))
                    {
                        project = arg["--project=".Length..];
                        if (string.IsNullOrWhiteSpace(project))
                        {
                            return new ParseResult(null, "Option '--project' needs a project path.");
                        }
                    }
                    else if (arg.StartsWith('-'))
                    {
                        return new ParseResult(null, $"Unknown option '{arg}' for 'elsie routes'.");
                    }
                    else
                    {
                        return new ParseResult(null, $"Unexpected argument '{arg}' for 'elsie routes'.");
                    }

                    break;
            }
        }

        return new ParseResult(new RoutesCommandOptions(json, project), null);
    }

    private static bool TryTakeValue(
        string[] args,
        ref int index,
        string option,
        out string value,
        out string error)
    {
        if (index + 1 >= args.Length)
        {
            value = string.Empty;
            error = $"Option '{option}' needs a value.";
            return false;
        }

        index++;
        value = args[index];
        if (string.IsNullOrWhiteSpace(value))
        {
            error = $"Option '{option}' needs a value.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string? NormalizeTemplate(string template)
    {
        var normalized = template.Trim().ToLowerInvariant();
        return normalized switch
        {
            "elsie" => "elsie",
            "elsie-api" or "api" => "elsie-api",
            _ => null
        };
    }

    private static bool IsHelp(string arg) => arg is "--help" or "-h" or "-?";
}

internal static class NameValidator
{
    public static string? Validate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Missing app name. Use: elsie new <name>";
        }

        if (name.Length > 100)
        {
            return $"Invalid app name '{name}'. Use at most 100 characters.";
        }

        if (!(char.IsAsciiLetter(name[0]) || name[0] == '_'))
        {
            return $"Invalid app name '{name}'. Start with a letter or underscore.";
        }

        foreach (var ch in name)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch == '_'))
            {
                return $"Invalid app name '{name}'. Use only letters, digits, and underscores.";
            }
        }

        return null;
    }
}
