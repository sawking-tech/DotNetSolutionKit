# DotNetSolutionKit (dotskit)

[![NuGet](https://img.shields.io/nuget/v/SawKing.DotsKit.Template?label=nuget&color=1f9d4c)](https://www.nuget.org/packages/SawKing.DotsKit.Template)

**A lifecycle system for .NET solutions - from initial scaffold to continuous evolution.**

`DotNetSolutionKit` generates a .NET solution to a team's needs: the frame for DDD and Clean Architecture, CI,
deployment and tests, with infrastructure turned on by flags. **Start with the `dotskit` CLI**
([SawKing.DotsKit.Tool](https://www.nuget.org/packages/SawKing.DotsKit.Tool)) - it manages the solution
throughout its life: it adds services, wires capabilities into existing ones, and merges template updates into your
repository through a 3-way git merge while keeping your team's code. The output is an ordinary .NET solution you
own, with no runtime dependency on the template.

```bash
dotnet tool install -g SawKing.DotsKit.Tool
```

## Example: a marketplace of three services and a gateway

```bash
# 1. Solution + Identity (Infisical, tenant hierarchy rules, feature flags, audit, CI)
dotskit new -N Shop -P Market -S Identity --infisical true --hierarchy-rules true --feature-flags true --audit true --messaging rabbitmq:outbox --github-cicd true

# git lets dotskit merge the template's later changes into yours
git init && git add -A && git commit -m "Initial scaffold"

# 2. Catalog (S3 object storage + MongoDB beside PostgreSQL)
dotskit new -S Catalog --storage true --mongodb true --messaging rabbitmq:outbox --yes
git add -A && git commit -m "Catalog"

# 3. Orders (transactional outbox + audit)
dotskit new -S Orders --messaging rabbitmq:outbox --audit true --yes
git add -A && git commit -m "Orders"

# 4. YARP API gateway in place of a service
dotskit new -S Gateway --api-gateway true --yes
git add -A && git commit -m "Gateway"

# 5. A capability for a service that already exists, any time
dotskit new -S Orders --mongodb true

# 6. Template updates, keeping your team's code
dotskit upgrade
```

Every command shows the files it will change and why, and asks before writing; `--yes` writes without asking. An
upgrade goes a part a run and merges by git, so where the team and the template changed the same file, the conflict
opens in the usual IDE windows with both sides kept. What the solution was made from is kept in
`.dotskit/manifest.json` - commit it with the solution.

## The template alone

The template works without the tool; `dotskit init` describes a solution the template made alone, and from then on
`dotskit upgrade` keeps it current like any other.

```bash
dotnet new install SawKing.DotsKit.Template
dotnet new dotskit -N Shop -P Market -S Orders --solution
```

## Where the rest is

- parameters, commands and options: [reference](docs/getting-started/reference.md)
- generating a solution, dotted names, running locally: [template](docs/getting-started/template.md)
- the tool and the course of an upgrade: [tool](docs/getting-started/tool.md), [upgrading](docs/getting-started/upgrading.md)
- the architecture, each feature and the decisions behind them: [docs](docs/README.md)
- what the template gives a solution, and what it costs: [what it gives](docs/getting-started/what-it-gives.md)
- where it goes next: [roadmap](docs/roadmap.md) - version 4 moves to .NET 10
- generated solutions, rebuilt from every release with their CI running:
  [DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples), and the
  [samples page](https://dotskit.sawking.tech/samples.html) that shows their files and their CI runs

The packages are [SawKing.DotsKit.Tool](https://www.nuget.org/packages/SawKing.DotsKit.Tool) and
[SawKing.DotsKit.Template](https://www.nuget.org/packages/SawKing.DotsKit.Template); every
[release](https://github.com/sawking-tech/DotNetSolutionKit/releases) also carries them as `.nupkg` files with
their SHA-256.

The documentation, in English and Russian, with a menu and rendered diagrams:
[dotskit.sawking.tech/docs.html](https://dotskit.sawking.tech/docs.html).

## Star the repositories - stars directly support the project and help other .NET teams discover it

- **[DotNetSolutionKit](https://github.com/sawking-tech/DotNetSolutionKit)** - the template and the `dotskit` CLI
- **[DotNetSolutionKit.Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples)** - live solutions rebuilt from every release, their CI checked on every change

## License

[![MIT License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

MIT. By Vladimir Savkin at [sawking.tech](https://sawking.tech/).
