# Elsie CLI (`elsie`)

`Elsie.Cli` is a .NET global tool with three commands: scaffold an app (`elsie new`), run it with live reload (`elsie dev`), and list its routes (`elsie routes`). The tool has no third-party dependencies.

## Install

```bash
dotnet tool install -g Elsie.Cli
elsie --version
```

Update or uninstall with `dotnet tool update -g Elsie.Cli` and `dotnet tool uninstall -g Elsie.Cli`. If the tools folder is not on your `PATH`, add it or install with `--tool-path`.

## Create an app

```bash
elsie new HelloApp                 # minimal template (default)
elsie new TodosApi --api           # CRUD + cookie auth + OpenAPI
elsie new HelloApp -o src/HelloApp
```

Options:

| Option | Use |
|--------|-----|
| `-t`, `--template <name>` | `elsie` (minimal) or `elsie-api` (CRUD, auth, OpenAPI) |
| `--api` | Shortcut for `--template elsie-api` |
| `-o`, `--output <folder>` | Output folder (default: `./<name>`) |
| `-f`, `--force` | Write into a non-empty folder (overwrites template files, keeps other files) |
| `-h`, `--help` | Show command help |

The app name must start with a letter or underscore and contain only letters, digits, and underscores. The command copies the same template content as `Elsie.Templates`, renames the project file to `<Name>.csproj`, and prints the exact next commands:

```bash
cd HelloApp
dotnet restore
dotnet run
```

The project targets `net10.0` and references the `Elsie` (and for the API template, `Elsie.Auth`) package. `elsie new` does not run restore itself; run `dotnet restore` before the first start, or use `elsie dev` which restores as part of `dotnet run`.

## Run with live reload

```bash
elsie dev
elsie dev --no-watch
elsie dev -- --urls http://localhost:5001
```

`elsie dev` finds the single `.csproj` in the current folder (or uses `-p`/`--project <path>`), prints the project and environment, and runs `dotnet watch` with rebuild-on-change. Save a file and the CLI prints `Change detected. Rebuilding...` before the app restarts. `--no-watch` runs the app once with `dotnet run` instead.

When neither `DOTNET_ENVIRONMENT` nor `ELSIE_ENVIRONMENT` is set, `elsie dev` sets `DOTNET_ENVIRONMENT=Development` for the child process so development error pages and local defaults work. Extra arguments after `--` are passed through to the app; for example `-- --urls http://localhost:5001` changes the listening URL. The CLI prints the URL the app listens on, the environment, and stops the child process tree on Ctrl+C.

If the port is already in use, the command stops and prints:

```text
Error: port is already in use. Stop the other process, or pick another port with: elsie dev -- --urls http://127.0.0.1:5001
```

## List routes

```bash
elsie routes
elsie routes --json
elsie routes -p src/HelloApp
```

`elsie routes` runs the app in route-listing mode (`--elsie-routes` / `ELSIE_CLI_ROUTES=1`), reads the route table, prints method, path, handler name, and source file, and exits without opening a server listener. Routes are grouped by HTTP method and sorted by path. `--json` prints the same rows as a JSON array for scripts.

Example output:

```text
Routes (2)

GET (2)
  METHOD  PATH           HANDLER    FILE
  GET     /              AppModule  Program.cs
  GET     /hello/{name}  AppModule  Program.cs
```

The app prints its route table between protocol markers. The feature is built into `ElsieApp` (`RoutesOnly()` is also available on the builder). Apps using `ElsieApp.Run`, `ElsieWeb.Run`, or the Fluent host `ElsieApp.Create(...).Run()` work with no changes. Because route mode does not bind a port, it does not conflict with a running dev server.

## Errors and exit codes

All commands return `0` on success and non-zero on failure. Errors go to standard error as a single `Error: ...` line. Missing projects, invalid names, unknown templates, non-empty folders without `--force`, failed app builds, malformed route output, and port conflicts all produce a plain message instead of a stack trace.
