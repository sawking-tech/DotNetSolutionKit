# The layout of a solution

What a generated solution looks like on disk, which file matters and where the team's code goes. The names below
come from the generation: `-N ST -P Demo -S Orders` gives `ST.Demo.Common`, `ST.Demo.Orders` and
`src/services/ST.Demo.All.sln`.

## The folders

```
ST-Demo/
├── .dotskit/manifest.json         what the solution was generated from; dotskit reads it on every run
├── .dotskit/protected-files.json  the files a merge reaches further from: a kind, a gate and whether --force may take it
├── Directory.Build.props          the properties of every project, and DotNetSolutionKitVersion
├── Dockerfile                     one image for every service
├── version.json                   the product's version, set by hand
├── src/
│   ├── Directory.Packages.props   the version of every package, declared once
│   ├── package-versions/*.props   the versions a flag brings, a file per flag
│   ├── common/                    what the services share
│   │   ├── ST.Demo.Common/                  the domain's primitives: entities, aggregates, events, Money
│   │   ├── ST.Demo.Common.Contracts/        what crosses the boundary: requests, responses, bus messages
│   │   ├── ST.Demo.Common.Application/      use cases over the domain, the ports they need
│   │   ├── ST.Demo.Common.Infrastructure/   EF Core, the bus, the configuration store, the outside world
│   │   ├── ST.Demo.Common.Web/              the host: pipeline, errors, Swagger, authentication
│   │   ├── ST.Demo.Common.Testing/          the test harness, with no test framework
│   │   └── ST.Demo.Common.Tests/            the tests of Common
│   ├── framework/                  the template's own modules: Auth, OpenApi, Validation, Observability, DomainEvents, Testing, and FeatureFlags with --feature-flags
│   ├── capabilities/              a project per flag, grouped by system: Persistence (the database, Mongo, S3), Analytics (ClickHouse), Messaging (Notifications), Security (CredentialStore), each with .Abstractions and .Tests beside it
│   └── services/
│       ├── ST.Demo.All.sln      every project of the solution
│       └── ST.Demo.Orders/      one service, four projects (below)
├── gateway/                       the API gateway, with --api-gateway
├── deploy/
│   ├── compose/                   docker compose: the services, and infra/ a file per part
│   ├── k8s/                       the manifests, with --deploy k8s
│   └── build-images.sh            builds the image of every service
├── tests/servers/                 the test servers: start, ready, logs, down; up.sh starts them all
├── scripts/                       the checks and the schemas of the solution
├── tools/                         the development tools of the solution
├── .github/workflows/             CI, with --github-cicd
└── CLAUDE.md                      the rules an AI agent of this solution works by
```

## One service

A service is four projects, and the dependencies between them point inward: nothing in the domain knows the
web, and nothing in the application layer knows EF Core.

```mermaid
flowchart TD
    API["Orders.API<br/>controllers, Program, appsettings"] --> App["Orders.Application<br/>use cases, ports"]
    API --> Infra["Orders.Infrastructure<br/>EF Core, the bus, the outside"]
    App --> Dom["Orders<br/>the domain: entities, aggregates, events"]
    Infra --> App
    Tests["Orders.Tests"] --> App
    Tests --> Infra
    App --> CApp["Common.Application"]
    Dom --> CDom["Common"]
    Infra --> CInfra["Common.Infrastructure"]
    API --> CWeb["Common.Web"]
```

| Project | What is in it | What the team writes here |
|---|---|---|
| `ST.Demo.Orders` | the domain: entities, aggregates, domain events, specifications | the model of the product |
| `ST.Demo.Orders.Application` | use cases, the ports they call | what the product does, step by step |
| `ST.Demo.Orders.Infrastructure` | the `DbContext`, repositories, the bus, integrations | how it reaches the outside |
| `ST.Demo.Orders.API` | controllers, `Program.cs`, the settings | the endpoints |
| `ST.Demo.Orders.Tests` | the tests of this service | what proves the above |

## The template and a solution

The template generates `Common` and the root once, and a service per run; `dotskit` keeps a manifest of what
was generated and merges a newer version of the template into the solution later.

```mermaid
flowchart LR
    T["The template<br/>dotnet new DotNetSolutionKit"] -->|"--solution"| Root["The root and Common<br/>src/common, deploy, scripts, CI"]
    T -->|"-S Orders"| S1["A service<br/>src/services/ST.Demo.Orders"]
    T -->|"-S Billing"| S2["One more service"]
    Root --> M[".dotskit/manifest.json"]
    S1 --> M
    S2 --> M
    M -->|"dotskit upgrade"| U["The template of a newer version,<br/>merged into the solution"]
```

A flag adds its own project under `src/capabilities` and its versions under `src/package-versions`, and the
services that use it reference it - so a service carries only the packages of its own flags.
