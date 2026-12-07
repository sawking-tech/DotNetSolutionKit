# DotNetSolutionKit (`dotskit`)

> **Package moved:** starting with v3.0, this template is published under **`SawKing.DotsKit.Template`**,
> beside the tool's id `SawKing.DotsKit.Tool`. This legacy id receives the 3.x updates for compatibility
> and stops with the 4.0 move to .NET 10. New installs: [SawKing.DotsKit.Template](https://www.nuget.org/packages/SawKing.DotsKit.Template).

**A lifecycle system for .NET solutions - from initial scaffold to continuous evolution.**

**v3.x is the final major line for .NET 8.** It isolates external infrastructure into `Capabilities.*`
modules so each service carries only the drivers and packages it actually uses. The 3.x line receives
bug fixes, with no guarantee of new capabilities; the next major release (**v4.0**) moves to **.NET 10**.

`DotNetSolutionKit` scaffolds any configuration by flag: from a modular monolith with domain events and
DDD primitives to a set of microservices.

**Start with the `dotskit` CLI ([SawKing.DotsKit.Tool](https://www.nuget.org/packages/SawKing.DotsKit.Tool)).**
`dotskit` manages your solution throughout its life: it adds new services, wires capabilities into existing
ones on the fly, and merges template updates - the v4.0 upgrade to .NET 10 among them - into your repository
via a 3-way git merge while keeping your team's code. The output is a standard .NET solution you own,
with no runtime dependencies on the template.
```bash
dotnet tool install -g SawKing.DotsKit.Tool
```

## Example: a 7-service marketplace with an API gateway

```bash
# 1. Solution + Identity (Infisical, tenant hierarchy rules, feature flags, audit, CI)
dotskit new -N Shop -P Market -S Identity --infisical true --hierarchy-rules true --feature-flags true --audit true --notify email --messaging rabbitmq:outbox --github-cicd true

# git lets dotskit merge the template's later changes into yours
git init && git add -A && git commit -m "Initial scaffold"

# 2. Catalog (S3 object storage + MongoDB beside PostgreSQL)
dotskit new -S Catalog --storage true --mongodb true --messaging rabbitmq:outbox --yes

# 3. Orders (transactional outbox + audit + feature flags)
dotskit new -S Orders --messaging rabbitmq:outbox --audit true --feature-flags true --yes

# 4. Payments (transactional outbox + audit)
dotskit new -S Payments --messaging rabbitmq:outbox --audit true --yes

# 5. Fulfillment (Hangfire background jobs)
dotskit new -S Fulfillment --messaging rabbitmq:outbox --yes

# 6. Notifications (email with a sandbox outside Production)
dotskit new -S Notifications --notify email --messaging rabbitmq:direct --yes

# 7. Analytics (ClickHouse)
dotskit new -S Analytics --clickhouse true --messaging rabbitmq:direct --yes

# 8. YARP API gateway in place of a service
dotskit new -S Gateway --api-gateway true --yes

# 9. A capability for a service that already exists, any time
dotskit new -S Orders --mongodb true

# 10. Template updates (v4.0 on .NET 10 included), keeping your team's code
dotskit upgrade
```

Every command shows the files it will change and why, and asks before writing; `--yes` writes without
asking. An upgrade goes a part a run and merges by git, so where the team and the template changed the
same file, the conflict opens in the usual IDE windows with both sides kept. What the solution was made
from is kept in `.dotskit/manifest.json` - commit it with the solution.

## This package and the template alone

The 2.x line of this package generates .NET 8 solutions on .NET 8 itself. The template works without the
tool; `dotskit init` describes a solution the template made alone, and from then on `dotskit upgrade`
keeps it current like any other.

```bash
dotnet new install SawKing.DotNetSolutionKit
dotnet new dotskit -N Shop -P Market -S Orders --solution
```

The full parameter table of both lines, and the commands and options of `dotskit`:
[reference](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/reference.md).
Generated solutions, regenerated from every release with their CI running:
[DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples).

## Versions

To install a given version of this line:

```bash
dotnet new install SawKing.DotNetSolutionKit::2.9.2
```

A solution of any 2.x release moves to 3.0 by `dotskit upgrade` of the tool's 3.0; do not apply a newer
template over an older solution with `--force`. What each release brings:
[releases](https://github.com/sawking-tech/DotNetSolutionKit/releases). What a release asks by hand,
release by release: [upgrading](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/docs/getting-started/upgrading.md).

## Star the repositories - stars directly support the project and help other .NET teams discover it

- **[DotNetSolutionKit](https://github.com/sawking-tech/DotNetSolutionKit)** - the template and the `dotskit` CLI
- **[DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples)** - live solutions rebuilt from every release, their CI checked on every change

MIT License. By Vladimir Savkin ([sawking.tech](https://sawking.tech)).
