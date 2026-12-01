# DotNetSolutionKit (dotskit)

**DotNetSolutionKit (dotskit)** is a configurable `dotnet new` template and lifecycle toolkit for standardized .NET solutions.

It provides ready-to-use architectural building blocks, modules, and integrations with infrastructure services that can be combined through flags to create different solution variants tailored to a team's needs and infrastructure. It generates microservice solutions based on DDD and Clean Architecture, with CI, deployment, and testing, adds services, connects modules to them, and upgrades solutions to new template versions while preserving the team's code. The generated solution remains an ordinary .NET project owned by the team, allowing them to focus on the architecture of the solution they are building and its business logic.

**Site and documentation, in English and Russian: [dotskit.sawking.tech](https://dotskit.sawking.tech/)**

## Install and generate

The strongly recommended way is the template's command-line tool,
[SawKing.DotsKit.Tool](https://www.nuget.org/packages/SawKing.DotsKit.Tool): it generates a solution, adds
services and flags to it, and upgrades it to a newer version of the template, keeping the team's changes by
a three-way merge.

```bash
dotnet tool install -g SawKing.DotsKit.Tool
dotskit new -N MyCompany -P MyProduct -S Orders   # a solution with its first service
dotskit new -S Billing --Storage true              # one more service
dotskit init                                       # describe a solution made with the template alone
dotskit upgrade                                    # bring a solution to the tool's version
```

[dotskit](https://dotskit.sawking.tech/docs.html#dotskit) in the documentation.

## The template alone

Starting with the template alone is fine: if a solution was made with it, that is not a
problem — `dotskit init` describes it in a manifest, and from then on `dotskit upgrade` brings it to a new
version of the template like any other solution.

```bash
dotnet new install SawKing.DotNetSolutionKit

# the shared Common projects, the solution file and the first service
dotnet new DotNetSolutionKit -N MyCompany -P MyProduct -S Orders --Solution

# every further service; dotskit is the template's second short name
dotnet new dotskit -N MyCompany -P MyProduct -S Billing
```

Generated solutions, regenerated from every release with their CI running:
[DotNetSolutionKit.Samples](https://dotskit.sawking.tech/samples.html).

## Parameters

| Parameter | Default | What it does |
|---|---|---|
| `-N`, `--NamespaceRoot` | `MyCompany` | Organization name, the root namespace. May be dotted. |
| `-P`, `--ProductName` | `Product` | Product name. May be dotted. |
| `-S`, `--ServiceNameOrCustom` | `Service` | Service name. May be dotted. |
| `--Solution` | `false` | Generates the solution: `Common`, `All.sln` and the root files, with the first service. Without it, only the service folder, into a solution already there. |
| `--Database` | `postgres` | [Database](https://dotskit.sawking.tech/docs.html#persistence:sql-server): `postgres` or `mssql` (SQL Server). |
| `-H`, `--Hangfire` | `true` | [Background jobs](https://dotskit.sawking.tech/docs.html#jobs) on Hangfire. |
| `--Messaging` | `none` | [Message bus](https://dotskit.sawking.tech/docs.html#messaging): `rabbitmq:outbox` or `rabbitmq:direct`. |
| `-I`, `--Infisical` | `false` | [Secrets and settings from Infisical](https://dotskit.sawking.tech/docs.html#secrets). |
| `--Vault` | `false` | [Secrets and settings from HashiCorp Vault](https://dotskit.sawking.tech/docs.html#secrets:hashicorp-vault). |
| `--DiffApi` | `false` | [API contract diff](https://dotskit.sawking.tech/docs.html#api-diff) on pull requests. |
| `--GitHubCiCd` | `false` | [CI on GitHub Actions](https://dotskit.sawking.tech/docs.html#ci): build, tests on real servers, coverage on demand, secret scan. |
| `-FF`, `--FeatureFlags` | `false` | [Feature flags](https://dotskit.sawking.tech/docs.html#feature-flags). |
| `--HierarchyRules` | `false` | [Access rules over a tenant tree](https://dotskit.sawking.tech/docs.html#hierarchy-rules). |
| `--Storage` | `false` | [Object storage](https://dotskit.sawking.tech/docs.html#storage), S3-compatible. |
| `-CH`, `--ClickHouse` | `false` | [ClickHouse](https://dotskit.sawking.tech/docs.html#clickhouse): connections, schema check, readiness. |
| `--MongoDB` | `false` | [MongoDB](https://dotskit.sawking.tech/docs.html#mongodb) beside the main database: the client, the service's database, readiness. |
| `--Notify` | none | Channels of [notifications](https://dotskit.sawking.tech/docs.html#notifications): `email` - through SMTP or Graph API, with a sandbox outside Production; with `--Messaging` other services ask for it by a bus command. |
| `--TestFramework` | `nunit` | Test framework of the service's tests: `nunit` or `xunit` (v3). |
| `--Audit` | `false` | [Audit journal](https://dotskit.sawking.tech/docs.html#audit) of entity changes, through the outbox; with `--Messaging rabbitmq:outbox`. |
| `--ApiGateway` | `false` | An [API gateway](https://dotskit.sawking.tech/docs.html#gateway) on YARP in place of a service, into a solution already there (without `--Solution`). |
| `--Deploy` | `compose` | [Deployment files](https://dotskit.sawking.tech/docs.html#deployment): `compose`, `k8s` or `none`. |
| `--Agent` | `claude` | [Rules and skills for an AI agent](https://dotskit.sawking.tech/docs.html#agents): `claude`, `opencode` or `none`. |
| `--HttpPort` | free port | Port in `launchSettings.json` and on the host under compose. |

Dotted names, running locally and the rest of the details:
[generating a solution](https://dotskit.sawking.tech/docs.html#generating).

## Versions

Version 2 targets .NET 8. To install a given version:

```bash
dotnet new install SawKing.DotNetSolutionKit::2.9.1
```

Do not apply version 2 with `--force` over a solution generated from version 1: namespaces, project references,
package management and the shape of error responses changed. What changed and how to carry it over:
[versions of the template](https://dotskit.sawking.tech/docs.html#upgrading). What each release brings:
[releases](https://github.com/sawking-tech/DotNetSolutionKit/releases).

## Stay current

The template keeps moving: capabilities land in minor releases, and version 4 on .NET 10 is already on
[the roadmap](https://github.com/sawking-tech/DotNetSolutionKit/blob/dev/docs/roadmap.md). A generated
solution stays with it by one habit — `dotskit upgrade` after each release: the merge runs by git, and a
solution the team has not touched in the template's files upgrades without a single conflict. A solution
left behind upgrades the same way, from any release since 2.0.0 in one leap.

From 3.0 the upgrade goes by its own engine ([ADR-010](https://dotskit.sawking.tech/docs.html#adr-010)):
the route is derived from the two template outputs and a registry the team answers, the plan is written
beside the manifest before anything is merged, and a run the machine died in resumes where it stood - a
later run never merges a node the run already merged. Where a build fails on a reference the template's
change took away, the tool finds where the type lives in the solution and offers to wire it back, one
question per project, and every wiring that would make two projects depend on each other is dropped
before the question.

## Follow and support

Follow where the template goes: [the roadmap](https://github.com/sawking-tech/DotNetSolutionKit/blob/dev/docs/roadmap.md).
If the template saves you time, support it with a star — the
[template](https://github.com/sawking-tech/DotNetSolutionKit) and the
[Samples](https://github.com/sawking-tech/DotNetSolutionKit.Samples) repository that lives the life of a
product on it: both are checked by CI on every change.

## Source and license

[github.com/sawking-tech/DotNetSolutionKit](https://github.com/sawking-tech/DotNetSolutionKit), MIT.
Made by Vladimir Savkin at [sawking.tech](https://sawking.tech/).
