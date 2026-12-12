# Architecture and mechanics at a glance

One dense map of what DotNetSolutionKit generates, how its runtime and `dotskit` mechanics work, and which invariants hold across the solution.

## 1. Solution structure and dependency rules

Dependencies point strictly inward (`DisableTransitiveProjectReferences=true`):

- **`src/common/`** (`Common`, `.Application`, `.Contracts`, `.Infrastructure`, `.Web`, `.Testing`, `.Tests`) — product core owned and adapted by the team: base entities, `DbContextBase`, repositories, RFC 9457 errors, auth pipeline, web host.
- **`src/framework/`** — template-owned platform modules updated with the template: `Auth`, `Audit`, `DomainEvents`, `FeatureFlags`, `Observability`, `OpenApi`, `Testing`, `Validation`.
- **`src/capabilities/`** — opt-in external systems (`Abstractions` + implementation + `Tests`); a service without a flag carries neither code nor NuGet drivers of that system:
  `Persistence` (`Postgres`, `Mssql`, `Mongo`, `S3`), `Messaging` (`RabbitMQ`, `Notifications`), `Analytics` (`ClickHouse`), `Background` (`Hangfire`), `Security` (`CredentialStore`).
- **`src/services/<Service>/`** — `Domain` (root `.csproj`) -> `Application` -> `Infrastructure` -> `API` + `Tests`, aggregated in `All.sln`.
- **`gateway/`** — YARP API gateway (`--api-gateway`, added without `--solution` to an existing solution).

## 2. Capabilities and runtime mechanics

| Area | Flag / Entry | Core mechanics & invariants | Runtime switch |
|---|---|---|---|
| Database | `--database postgres\|mssql` | Schema per service; `SchemaGuard` (`_service_metadata` row lock / `sp_getapplock`, 15x2s startup retry on `57P03`); `MigrationRunner` under advisory lock / `sp_getapplock`; `EntityFrameworkRepository` + `LinqSpecs`; `ICaseInsensitiveSearch` (`ILIKE` escaped vs `LIKE Latin1_General_100_CI_AS`); `IShortIdGenerator` (`nextval` / `sp_sequence_get_range`); `IUnitOfWork` maps unique/concurrency (`xmin`/`rowversion`) to 409; `IIdempotentExecutor` (16–128 char key, tenant/account scope, race resolved by unique index returning winner, `ExecuteOnceAsync` -> 409 `IDEMPOTENCY_ALREADY_CARRIED_OUT`). | `Database:Enabled` (off disables Hangfire & outbox; `DbContext` stays in DI, answers 503 before network) |
| Domain events | Built-in (`Common` + `Framework`) | `AggregateRoot<TId>` / `EventfulEntity<TId>`; 3 phases: `IDomainPreSaveHandler` (up to 20 cascade rounds in same transaction), `IDomainPostCommitHandler` & `IDomainRollbackHandler` (fresh scope per event). Registered via `AddDomainEvents` + `AddDbContext` (never pooled); `DomainEventScopeFilter` (bus) and `DomainEventJobActivator` (Hangfire). | — |
| Message bus | `--messaging rabbitmq:outbox\|direct` | `outbox` stores messages in service schema atomically with DB write; `direct` sends straight to RabbitMQ. `IBusEvent`/`IBusCommand` in `Common.Contracts` versioned (`OrderPlacedV1`); propagates actor, `traceparent`, `X-Correlation-Id`; `GET /api/v1/diagnostics/outbox-stats` outside Production. | `RabbitMq:Enabled` |
| Background jobs | `-H\|--hangfire` (`true`) | Hangfire per service (`<schema>_hangfire` in Postgres / SQL Server); `DomainEventJobActivator` scopes domain events. | `HangfireSettings:Enabled` |
| Secrets & config | `-I` (Infisical) / `--vault` (Vault) | Layer order: `appsettings*.json` -> env vars -> shared folder (`/` or `shared`) -> service folder (`/<svc>`). Reloads every `ReloadSeconds=300` in memory; optional in `Local` (`appsettings.Secrets.json`), required elsewhere; survives store outage while running. | `Infisical:Enabled` / `Vault` |
| Auth & permissions | Built-in (`Framework.Auth`) | Composite scheme: JWT Bearer or HttpOnly cookie when `Jwt:PublicKeyPath` is set, else `X-API-Key` (`InternalApi:ApiKey`, min 16 chars, optional). `[RequiredPermissions]` via `ClaimsPermissionService` or `RemotePermissionService` (`CacheSeconds=30`, 503 `PERMISSIONS_UNAVAILABLE` on outage). `AuthCookieExtensions` + `ResponseContractTests` forbid tokens in response bodies; `RequireCsrfHeader` enforces `X-CSRF` on cookie mutations (403 `CSRF_HEADER_MISSING`). | — |
| Errors & API | Built-in (`Common.Web` + `OpenApi`) | RFC 9457 `application/problem+json` (`code`, `traceId`, `correlationId`, camelCase `errors`); 2xx has no envelope; `OperationCanceledException` -> 499 `REQUEST_CANCELLED`; `ConfigurationException` never leaks message; custom `IExceptionMapping` runs first. OpenAPI dumped from built app via `--schema-only --dump-schema`. | — |
| Other flags | `--audit`, `-FF`, `--hierarchy-rules`, `--storage`, `-CH`, `--mongodb`, `--notify email`, `--diff-api`, `--github-cicd`, `--code-style`, `--deploy` | Audit publishes entity changes via outbox (`rabbitmq:outbox` only); email has non-Production sandbox; `--code-style` adds `.editorconfig` at `suggestion`; `--deploy` emits multi-stage read-only-root Dockerfiles + Compose/K8s + blue-green script. | `S3:Enabled`, `ClickHouse:Enabled`, `MongoDB:Enabled` |
| Testing | `--test-framework nunit\|xunit` | Unified attributes (`TestFramework.cs` + `TestSkip.Handler`) and `Shouldly`; `InMemoryTestExecutionContext` (Guid DB per test, isolated Arrange/Act/Assert scopes); real-server integration (`TestCategory=Integration`) via `tests/servers/up.sh` (`TEST_POSTGRES`, `TEST_SQLSERVER` backup/restore, `TEST_VAULT`, etc.). | — |

## 3. How `dotskit` works (`new`, `init`, `upgrade`)

`dotskit` (`SawKing.DotsKit.Tool`) owns `.dotskit/manifest.json` and installs `SawKing.DotsKit.Template` of its own version into an isolated hive (`DOTSKIT_TEMPLATE_PACKAGES` / `DOTSKIT_TEMPLATE_SOURCE` override).

- **Safety & atomicity:** `SolutionLock` allows one run per solution; tree cleanliness checked before plan and before write (`--allow-dirty` commits uncommitted work beside the run); atomic file swap (`*.dotskit-new` / `*.dotskit-old`); symlinks outside solution refused; git-ignored files (local secrets) never overwritten; `All.sln` updated only via `dotnet sln`, never text-merged.
- **3-way git merge (`dotskit/template`):** base adopted via `git commit-tree`/`update-ref` without firing team hooks; `StyleMergeDriver` normalizes line endings/BOM/trailing spaces and formats template code by the union of template + team `.editorconfig` before merge. `--force` applies `-X theirs` except where registry sets `allowForce: false`.
- **Upgrade engine (4 patterns):**
  1. *Strategy* — plan splitting, conflict resolution, repair, formatting, release source.
  2. *Builder* (`PlanBuilder`: `From` -> `To` -> `WithRegistry` -> `Split` -> `Covered` -> `Build`).
  3. *Composite Graph* — nodes ordered by `<ProjectReference>` (cycles refuse plan before write; `shared` with `Directory.Build.props` and `Directory.Packages.props` is always first).
  4. *Persistent Saga* — `Merging` -> `[Conflicted]` -> `Adapting` -> `Checking` -> `[Advising -> PausedOnGate]` -> `Committed`. Journal (`manifest.json` + `.dotskit/plans/<branch>.<hash4>.json`) survives crashes; `--continue` resumes `inConflict` or `pausedOnGate`.
- **Adaptation & supply chain:** Roslyn rewrites `ProjectReference` and `using` across moved types; `KeepReferenced` preserves versions still referenced by unmerged parts; `.dotskitignore` (root or subtrees) supports pins (`@2.9`, `@2`, `@major`); `IsMajorStep` resolves `"source"` to the tool's assembly major. Packages are verified against GitHub Release SHA-256 (or `LegacyPackageHashes` for `<3.0`) with a 48h quarantine (`--cooldown 0` bypass).

## 4. Architectural decisions (ADR-001 to ADR-011)

- **Code & tests:** `001` 3-phase domain events; `002` specification repositories (`LinqSpecs`); `003` OpenAPI dumped from built app; `004` manual product version in `version.json` + `GitCommit`; `005` InMemory unit tests + real-server integration tests.
- **Hygiene & CI:** `006` JSON `_comment_<Key>` / `_note_<Topic>` metadata keys; `007` formatter-owned code style (`AnalysisLevel 8.0` in `tool/`); `008` zero AI attribution in git history, fast-forward promotion only.
- **Template & tool:** `009` `common` / `framework` / `capabilities` split; `010` wide-blast file registry & saga engine; `011` SHA-256 verification + 48h cooldown.
