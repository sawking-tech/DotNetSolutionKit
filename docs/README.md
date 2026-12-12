# Documentation

**DotNetSolutionKit (dotskit)** generates a .NET solution to a team's needs - the frame for DDD and Clean Architecture, CI, deployment and tests, with modules and integrations with infrastructure services turned on by flags. `dotskit` adds services to the solution and flags to its services. The generated solution is an ordinary .NET solution the team owns.

`dotskit upgrade` brings the template's later changes into a generated solution under the team's control:
a merge by git, where what does not merge is a conflict for the team to resolve; the IDE shows the team's
lines, the template's and the base, and taking both changes is one click.

What the template gives a solution, at a glance:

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

## Getting started

- [dotskit](getting-started/dotskit.md): the contents of the project - what dotskit is and which page to open
- [What the template gives](getting-started/what-it-gives.md): what a solution gets, the principles, the cost and the risks
- [Generating a solution](getting-started/template.md): install, parameters, dotted names, running locally
- [The layout of a solution](getting-started/layout.md): the folders, the projects of one service, how the template and the tool meet
- [The dotskit tool](getting-started/tool.md): the tool that makes a solution, adds services and flags to it,
  describes a solution made without it and upgrades a solution, keeping the team's changes
- [Reference](getting-started/reference.md): the commands and options of `dotskit` and the parameters of the
  template, in one place
- [Upgrading a solution](getting-started/upgrading.md): the course of an upgrade, its repairs, the versions it covers, what a release asks by hand
- [Working with AI agents](getting-started/agents.md): the rules and skills a solution gets

## Architecture

- [Architecture and mechanics at a glance](architecture/overview.md): one dense map of all capabilities, `dotskit` mechanics, invariants and ADRs
- [Projects and layers](architecture/projects-and-layers.md)
- [Web layer](architecture/web-layer.md): the host and the pipeline every service shares
- [Errors](architecture/errors.md): RFC 9457 problems
- [Validation and pagination](architecture/validation-and-pagination.md)
- [Authentication and permissions](architecture/authentication-and-permissions.md)
- [Persistence](architecture/persistence.md): schemas, migrations, repositories, search
- [Settings](architecture/settings.md): their sources, and what changes while a service runs
- [Domain events](architecture/domain-events.md)
- [Testing](architecture/testing.md)
- [Code style](architecture/code-style.md): the rules of every file and how CI holds them
- [The upgrade engine](architecture/upgrade-engine.md): the plan, the run of states, the parts of an upgrade

## Features

The docs call them *features*; in a generated solution the same units are *capabilities* —
functional modules under `src/capabilities` and `src/framework`. It is one thing seen from two
sides: the template ships a feature, the solution carries a module, and the consumer works with
modules and names them that way.

- [Background jobs](features/background-jobs.md): Hangfire, `--hangfire`
- [Message bus](features/messaging.md): MassTransit, `--messaging`
- [Secrets from Infisical or Vault](features/secrets.md): `-I`, `--vault`
- [Feature flags](features/feature-flags.md): `--feature-flags`
- [API diff](features/api-diff.md): `--diff-api`
- [CI on GitHub Actions](features/ci.md): `--github-cicd`
- [Code style of the generated solution](features/code-style.md): the extended style a solution opts into with `--CodeStyle`
- [Access rules over a tenant tree](features/hierarchy-rules.md): `--hierarchy-rules`
- [Object storage](features/object-storage.md): S3-compatible, `--storage`
- [ClickHouse](features/clickhouse.md): `--clickhouse`
- [MongoDB](features/mongodb.md): `--mongodb`
- [Notifications](features/notifications.md): email, `--notify`
- [Audit journal](features/audit.md): `--audit`, with `--messaging rabbitmq:outbox`
- [API gateway](features/api-gateway.md): YARP, `--api-gateway`

## Operations

- [Docker](operations/docker.md): one Dockerfile, only changed services rebuilt
- [Deployment](operations/deployment.md): docker compose or Kubernetes, `--deploy`
- [Health](operations/health.md): `/health` and `/ready`
- [Startup checks](operations/startup-checks.md)
- [Switching dependencies off](operations/switching-dependencies-off.md): run without the database, the
  jobs, the bus or the configuration store, and turn them on later

## Decisions

Where the template departs from a common practice, and why.

- [ADR-001: Domain events run in three phases tied to the transaction](adr/001-three-phase-domain-events.md)
- [ADR-002: Repositories take queries as specifications](adr/002-repositories-on-specifications.md)
- [ADR-003: The API document is read from the built application](adr/003-api-schema-generation.md)
- [ADR-004: The product version is set by hand](adr/004-product-version-by-hand.md)
- [ADR-005: How a service is tested](adr/005-testing-a-service.md)
- [ADR-006: JSON metadata keys](adr/006-json-metadata-key-convention.md)
- [ADR-007: One code style, owned by the formatters](adr/007-code-style.md)
- [ADR-008: No AI attribution in a commit — anywhere, ever](adr/008-no-ai-attribution-in-history.md)
- [ADR-009: Where a capability lives](adr/009-the-structure-of-the-template.md)
- [ADR-010: Files with a wide blast radius](adr/010-high-blast-radius-files.md)
- [ADR-011: The supply chain](adr/011-supply-chain-security.md)

## [Roadmap](roadmap.md)

What is planned, and where the template ties a team to one technology.
