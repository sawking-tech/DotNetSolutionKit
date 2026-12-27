---
name: scaffold-service
description: Scaffold a new microservice of this solution, or add a flag to an existing service - by dotskit when the solution has its manifest, by the DotNetSolutionKit template otherwise.
---

Scaffold a new microservice, or add a flag to one, with dotskit or the DotNetSolutionKit template.

## Usage
`/scaffold-service <ServiceName>` - e.g. `/scaffold-service Notifications`

---

## What to do

1. Ask the user (in their language) for the service name and which optional parts it needs. Name the
   service after its area, not after its main aggregate: `-S Basket` with a class `Basket` makes `Basket`
   both a namespace and a type (CS0118); `Baskets` or `Shopping` avoid it.
2. With dotskit (`.dotskit/manifest.json` in the repository root): run `dotskit new` (Step 0); for a new
   service go on to the first migration (Step 4), for a flag add a migration only if the flag changed the
   model (`/ef-migration`).
3. Without it: find the flags the solution was generated with (Step 1) and generate the service from the
   repository root (Step 2); it adds itself to `All.sln`.
4. Add the first migration, restore and build.

---

## Step 0 - With dotskit

`dotskit` is the template's tool (`dotnet tool install -g SawKing.DotsKit.Tool`). With the solution's
manifest, `.dotskit/manifest.json`, it takes the names, the database and the deployment from it, adds to
`Common` what a flag of the service needs there, keeps the team's changes in files the template touches,
and builds the solution:

```bash
dotskit new -S <ServiceName> [flags]           # a new service
dotskit new -S <ExistingService> --mongodb true  # a flag for a service the solution has
```

It shows every file it will change and asks before writing. An agent's shell has no one to answer: run the
command first without `--yes` - it lists the files it would change and writes nothing (exit code 1) - show
that list to the user, and on their yes run the same command with `--yes`. The working tree must be clean:
commit first, and do not pass `--allow-dirty`. A conflict stops it with exit code 2, marked
`<<<<<<< solution` / `>>>>>>> template` for a person to resolve. A solution without a manifest gets one
from `dotskit init`, run the same way. Steps 1 to 3 are the template alone, without the tool.
[dotskit](https://dotskit.sawking.tech/docs.html#dotskit).

## Step 1 - The flags of the solution

Some flags hold one value for the whole solution and must be passed again, unchanged, to every service:

| Flag | Rule |
|------|------|
| `--database` | `postgres` or `mssql`: the value the solution was generated with |
| `--deploy` | `compose`, `k8s` or `none`: the same value |

Others add files to `Common` or a project to `src/capabilities` (`--mongodb`, `--clickhouse`,
`--notify`), and were chosen when the shared code was generated. A service that should use
them passes them again: `-I`, `--vault`, `--diff-api`, `--feature-flags`, `--storage`, `--clickhouse`,
`--mongodb`, `--notify`, `--audit`. A service generated without them leaves them out. Pass only the flags whose part the solution
already has, in `src/common`, `src/framework` or `src/capabilities`. With `--messaging`, `--notify email` also gives the service the consumer of `SendEmailCommandV1`;
keep it in the one service that owns notifications.

Per service, freely: `-H` (Hangfire), `--messaging` (`none`, `rabbitmq:outbox`, `rabbitmq:direct`), `--test-framework`
(`nunit`, `xunit`), `--http-port`.

Read what the solution has before choosing:

```bash
ls src/capabilities/*                                                  # Capabilities.Persistence.Mssql -> --database mssql; Capabilities.Persistence.Mongo -> --mongodb; Capabilities.Persistence.S3 -> --storage; Capabilities.Analytics.ClickHouse -> --clickhouse; Capabilities.Background.Hangfire -> -H; Capabilities.Messaging.Notifications -> --notify email; Capabilities.Messaging.RabbitMQ -> --messaging; Capabilities.Security.CredentialStore -> --infisical or --vault
ls src/framework                                                       # Framework.FeatureFlags -> --feature-flags; Framework.Audit -> --audit
ls deploy                                                              # compose or k8s
```

All parameters: [generating a solution](https://dotskit.sawking.tech/docs.html#template).

## Step 2 - Generate

```bash
# From the repository root; without --solution the template generates the service folder only, uses the Common already there,
# and adds the service's projects to All.sln (--allow-scripts yes runs that without asking)
dotnet new DotNetSolutionKit -N NamespaceRoot -P ProductName -S <ServiceName> --database <db> --deploy <deploy> [flags] --allow-scripts yes
```

`-N` and `-P` are this solution's namespace root and product name. An API gateway in place of a service
is `--api-gateway true`: [API gateway](https://dotskit.sawking.tech/docs.html#gateway).

## Step 3 - Package versions

Versions are declared once, in `src/Directory.Packages.props` or a flag's file in `src/package-versions/`
that it imports; a service's `.csproj` names packages without versions. In a solution generated by the
current template they already hold every version a service needs. In an older one the build stops with
`NU1010` and names the packages without a version: copy their `PackageVersion` lines from the template's
`src/Directory.Packages.props`, and for a flag from its file in `src/package-versions/`. Never put a
`Version` on a `PackageReference`.

## Step 4 - First migration, restore, build

A new service has a model and no migrations; its database starts without tables. Add the first migration
with `/ef-migration <ServiceName> Initial`, then:

```bash
dotnet build src/services/NamespaceRoot.ProductName.All.sln
dotnet test src/services/NamespaceRoot.ProductName.<ServiceName>/NamespaceRoot.ProductName.<ServiceName>.sln --filter "TestCategory!=Integration"
```

The build must be clean, without errors or new warnings, before anything is added to the service.

## Resulting structure

```
src/services/NamespaceRoot.ProductName.<ServiceName>/
  NamespaceRoot.ProductName.<ServiceName>/                  # Domain
  NamespaceRoot.ProductName.<ServiceName>.Application/      # Application
  NamespaceRoot.ProductName.<ServiceName>.Infrastructure/   # Infrastructure: DbContext, design-time factory, DI
  NamespaceRoot.ProductName.<ServiceName>.API/              # API: Program, Setup/
  NamespaceRoot.ProductName.<ServiceName>.Tests/            # Tests
  NamespaceRoot.ProductName.<ServiceName>.sln               # Service solution
  deploy/                                                   # the service's compose or k8s part
```

## After scaffolding - checklist

- [ ] The service's settings are filled in for local runs: `appsettings.Secrets.json` next to
      `appsettings.json` (kept out of git), see [settings](https://dotskit.sawking.tech/docs.html#settings).
- [ ] The first migration exists and the service starts: a misconfigured service stops at startup, see
      [startup checks](https://dotskit.sawking.tech/docs.html#startup-checks).
- [ ] With a gateway: a route and a cluster for the service in the gateway's `appsettings.json`.
- [ ] The service's projects are in `All.sln`; `All.sln` builds.

Then the service's own code: `/add-entity`, `/add-repository`, `/add-service-class`, `/add-controller`,
`/add-tests`.

---

Part of [DotNetSolutionKit](https://dotskit.sawking.tech/), MIT License, Copyright (c) 2025-2026 Vladimir Savkin.
