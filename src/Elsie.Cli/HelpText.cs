namespace Elsie.Cli;

internal static class HelpText
{
    public static string Full =>
        """
        Elsie CLI — scaffold apps, run with live reload, list routes, and install the agent skill.

        Usage:
          elsie new <name> [options]
          elsie dev [options] [-- <app arguments>...]
          elsie routes [options]
          elsie skill [target] [options]
          elsie help [command]
          elsie --version

        Commands:
          new <name>    Create an Elsie app from a template (default: elsie).
          dev           Run the app in the current folder with live reload.
          routes        List the routes the app declares (use --json for scripting).
          skill         Copy the Elsie coding-agent skill to .claude/skills/elsie (or a target folder).

        Run 'elsie help <command>' for command options.
        """;

    public static string For(string? topic) => topic?.ToLowerInvariant() switch
    {
        "new" =>
            """
            Usage: elsie new <name> [options]

            Options:
              -t, --template <name>   Template: elsie (minimal) or elsie-api (CRUD + auth + OpenAPI).
                  --api               Shortcut for --template elsie-api.
              -o, --output <folder>   Output folder (default: ./<name>).
              -f, --force             Write into a non-empty folder.
              -h, --help              Show this help.

            Examples:
              elsie new HelloApp
              elsie new TodosApi --api
              elsie new HelloApp -o src/HelloApp --force
            """,
        "dev" =>
            """
            Usage: elsie dev [options] [-- <app arguments>...]

            Options:
              --no-watch             Run once without file watching.
              -p, --project <path>   Project file or folder (default: current folder).
              -h, --help             Show this help.

            Extra arguments after '--' go to the app:
              elsie dev -- --urls http://localhost:5001

            Sets DOTNET_ENVIRONMENT=Development when no environment is configured.
            """,
        "routes" =>
            """
            Usage: elsie routes [options]

            Options:
              --json                 Output the route table as JSON.
              -p, --project <path>   Project file or folder (default: current folder).
              -h, --help             Show this help.

            The app runs in route-listing mode, prints its routes, and exits without
            opening a server listener.
            """,
        "skill" =>
            """
            Usage: elsie skill [target] [options]

            Copies the self-contained Elsie coding-agent skill (SKILL.md, references/,
            and checklist.md) into a target folder.

            Options:
              -o, --output <folder>   Target folder (default: ./.claude/skills/elsie).
                  --target <folder>   Alias for --output.
              -f, --force             Overwrite an existing non-empty target folder.
              -h, --help              Show this help.

            Examples:
              elsie skill
              elsie skill ./my-agent/skills/elsie
              elsie skill --force
            """,
        _ => Full
    };
}
