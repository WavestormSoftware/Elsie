# The Elsie guide

## What you will learn

This guide takes you from an empty folder to a tested, deployed Elsie application. Each page is a
short, runnable step:

1. [Getting started](getting-started.md) — install the CLI, scaffold an app, and run it.
2. [Routing and handlers](routing-and-handlers.md) — modules, route templates, binding, results, and middleware.
3. [Views and templates](views-and-templates.md) — HTML pages with Fluid/Liquid layouts.
4. [Static files](static-files.md) — serve CSS, images, and other assets.
5. [JSON APIs and Problem Details](json-and-problem-details.md) — typed handlers, status codes, and RFC 9457 errors.
6. [Forms and antiforgery](forms-and-antiforgery.md) — form binding, validation, uploads, and CSRF protection.
7. [Sessions and flash](sessions-and-flash.md) — server-side sessions and one-shot flash messages.
8. [Security basics](security.md) — cookies, passwords, headers, and production-safe defaults.
9. [Data and migrations](data-and-migrations.md) — plain ADO.NET queries, transactions, and migrations with `Elsie.Data`.
10. [Caching](caching.md) — application cache, output cache, and tag invalidation.
11. [Background jobs](background-jobs.md) — a bounded queue with retries, delays, recurring work, and cron.
12. [Realtime](realtime.md) — WebSockets, rooms, and Server-Sent Events.
13. [Testing](testing.md) — fast in-memory tests and real loopback HTTP tests.
14. [Deploy to production](deploy-to-production.md) — environment variables, hardening, and the deployment checklist.

## Before you start

You need the **.NET 10 SDK**. Check it with:

```bash
dotnet --version
```

You should see a `10.x` version. You do not need ASP.NET, IIS, or any other web framework.

Every code sample uses the fluent host (`ElsieApp.Create(args)`) or an `ElsieModule` that works with
both the fluent host and the CLI templates. Modules are **singletons**: keep them stateless and
resolve request-scoped services from `ctx.Services` or handler parameters.

## How this guide relates to the reference docs

The guide is a linear tutorial. The existing Markdown files in `docs/` remain the detailed
reference. Each guide page links to the reference page for the same topic, so you can jump deeper
when you need the full option list.

The public API is documented separately in the generated API reference, built from the assemblies
and their XML documentation comments. If you want the exact signature and defaults for a type,
look it up there.

For performance, see [Benchmarks](../benchmarks.md) and the latest
[results](../../benchmarks/RESULTS.md).

## Next

Start with [Getting started](getting-started.md).
