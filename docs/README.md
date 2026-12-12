# Documentation

**DotNetSolutionKit (dotskit)** generates a .NET solution to a team's needs - the frame for DDD and Clean Architecture, CI, deployment and tests, with modules and integrations with infrastructure services turned on by flags. `dotskit` adds services to the solution and flags to its services. The generated solution is an ordinary .NET solution the team owns.

Its layout is deliberately minimal and the entry threshold is low: with minimal flags it starts as a clean, nearly empty solution suitable even for a single monolith, without forcing deep git, DDD, or Clean Architecture ceremony. As requirements grow, modular capabilities (domain events, outbox, background jobs, gateway, audit, feature flags) snap in cleanly — scaffolded via `dotnet new` or `dotskit`, upgraded later with `dotskit upgrade`, or kept standalone with zero lock-in.

For the full single-page technical map of runtime invariants, capabilities, `dotskit` internals, and ADRs, start with [Architecture and mechanics at a glance](architecture/overview.md). Below is the two-level index: each section summarizes its area and links to its folder `README.md`, which holds a factual digest of every document inside.

```mermaid
mindmap
  root((DotNetSolutionKit))
    Generation
      Common once, a service per run
      Dotted names in every part
      Flags
        PostgreSQL or SQL Server
        Hangfire jobs
        Message bus with outbox or direct
        Secrets from Infisical or Vault
        S3 object storage
        ClickHouse
        MongoDB beside the main database
        Email with a sandbox
        Audit journal through the outbox
        Feature flags
        API diff on pull requests
        Access rules over a tenant tree
        API gateway on YARP
        CI on GitHub Actions
        Deploy with compose or Kubernetes
        NUnit or xUnit
        Rules and skills for an AI agent
    Architecture
      Layers with explicit references
      Domain events in three phases
      Repositories on specifications
      RFC 9457 problems
      Validation answers 422
      Permissions from the token
      One JSON format
    Operations
      One Dockerfile, unchanged images stay
      Health and readiness
      Migrations and schema guard under a lock
      Dependencies switched off in configuration
      Version set by hand
    Tests
      Sociable service tests
      A database per test
      Integration only for the real database
```

## Sections

### [Getting started](getting-started/README.md)

Installing the `DotNetSolutionKit` template and the `dotskit` CLI (`new`, `init`, `upgrade`), generating the first solution (`--solution`) and adding services or flags later. Covers dotted `-N`/`-P`/`-S` naming rules (namespaces vs C# identifiers vs lowercase `_` schemas/queues), solution folder layout (`src/common`, `src/framework`, `src/capabilities`, `src/services`, `gateway`, `.dotskit/`), creating the first EF Core migration, local secrets in `appsettings.Secrets.json`, git 3-way upgrade with Roslyn `using`/`ProjectReference` repair, complete parameter reference, and the 15 shipped AI agent skills (`--agent claude|opencode|none`).

### [Architecture](architecture/README.md)

Runtime architecture, project dependency rules (`DisableTransitiveProjectReferences=true`), and the `dotskit` upgrade engine:
- **Core & pipeline:** [overview](architecture/overview.md), inward-pointing layers, 3-phase EF Core domain events (`PreSave` up to 20 cascades, `PostCommit`, `Rollback`), specification repositories (`LinqSpecs` + sort allow-lists), fixed 10-step `UsePlatformPipeline` middleware order, `PlatformJson` defaults, SharpGrip 422 validation with `PlainText.Normalize`, composite JWT/cookie/`X-API-Key` auth with `X-CSRF` and `RemotePermissionService`, RFC 9457 `application/problem+json` errors, and reloadable vs startup-validated options.
- **Testing & engine:** unified NUnit/xUnit harness (`InMemoryTestExecutionContext` per-test Guid DB + real-server `[Integration]` via `tests/servers/up.sh`), formatter-owned `.editorconfig` style, and the 5-layer `L1–L5` upgrade planner + Strategy/Builder/Composite/Persistent Saga engine.

### [Features](features/README.md)

Opt-in capabilities isolated into their own projects and runtime `<Area>:Enabled` switches:
- **Platform & API:** YARP `--api-gateway` (JWT validation, header/CORS stripping, `X-Forwarded-Prefix`, pruned Swagger aggregation), `--diff-api` (`oasdiff` over `--schema-only` OpenAPI dumps with version-expiring ignores), `-FF` shared `features.json` with `Pinned` overrides and `[FeatureGate]`, `--hierarchy-rules` materialized `int[] Path` tree checks, `--code-style` union formatting on upgrades, and `--github-cicd` (`ci.yml`, `coverage.yml`, `gitleaks`).
- **Infrastructure & messaging:** Hangfire (`-H`) with actor/correlation propagation, `--messaging rabbitmq:outbox|direct`, `--audit` outbox entity/set-based journal with `AuditGuardTests`, `-I`/`--vault` secret stores, `--storage` S3/SeaweedFS, `-CH` ClickHouse with `ClickHouseSchemaGuard`, `--mongodb` beside primary DB, and `--notify email` (`Smtp`/`GraphApi` + non-Production sandbox).

### [Operations](operations/README.md)

Production readiness and lifecycle: fail-fast startup checks (options, connection strings, 30s schema guard retry, DI graph, secret store outside `Local`), `/health` (with manual `version`/`commit`/`releaseNotes`) and `/ready` probes, runtime dependency off-switches (`Database`, `RabbitMq`, `HangfireSettings`, `Infisical`, `S3`, `ClickHouse`, `MongoDB` returning 503 without socket calls), multi-stage read-only-root `Dockerfile` with per-service `GIT_SHA` digest preservation, and `bluegreen.sh` dual Compose stacks behind nginx (`KEEP_OLD=1`, `rollback`).

### [Decisions (ADR-001 to ADR-011)](adr/README.md)

Why the template departs from common defaults: 3-phase domain events (`001`), specification repositories (`002`), OpenAPI from `SchemaHost.Build` (`003`), manual `version.json` (`004`), sociable `InMemory` + `[Integration]` tests (`005`), JSON `_comment_`/`_note_` metadata keys (`006`), formatter-owned code style (`007`), zero AI attribution & fast-forward-only `trunk` (`008`), `common`/`framework`/`capabilities` split + `.dotskitignore` pins (`009`), wide-blast file registry & deterministic staging (`010`), and OIDC publishing + SHA-256 verification + 48h cooldown (`011`).

## [Roadmap](roadmap.md)

What is planned, and where the template ties a team to one technology.
