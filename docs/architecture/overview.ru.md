# Архитектура и механики вкратце

Плотная карта того, что генерирует DotNetSolutionKit, как работают его рантайм и механики `dotskit` и какие инварианты держатся по всему решению.

## 1. Структура решения и правила зависимостей

Зависимости направлены строго внутрь (`DisableTransitiveProjectReferences=true`):

- **`src/common/`** (`Common`, `.Application`, `.Contracts`, `.Infrastructure`, `.Web`, `.Testing`, `.Tests`) — ядро продукта под изменения команды: базовые сущности, `DbContextBase`, репозитории, ошибки RFC 9457, конвейер аутентификации, веб-хост.
- **`src/framework/`** — платформенные модули шаблона, обновляются с ним: `Auth`, `Audit`, `DomainEvents`, `FeatureFlags`, `Observability`, `OpenApi`, `Testing`, `Validation`.
- **`src/capabilities/`** — внешние системы по флагам (`Abstractions` + реализация + `Tests`); без флага сервис не несёт ни кода, ни NuGet-драйверов системы:
  `Persistence` (`Postgres`, `Mssql`, `Mongo`, `S3`), `Messaging` (`RabbitMQ`, `Notifications`), `Analytics` (`ClickHouse`), `Background` (`Hangfire`), `Security` (`CredentialStore`).
- **`src/services/<Service>/`** — `Domain` (корневой `.csproj`) -> `Application` -> `Infrastructure` -> `API` + `Tests`, собраны в `All.sln`.
- **`gateway/`** — YARP API-шлюз (`--api-gateway`, добавляется без `--solution` в существующее решение).

## 2. Возможности и механики рантайма

| Область | Флаг / точка входа | Ключевые механики и инварианты | Переключатель |
|---|---|---|---|
| База данных | `--database postgres\|mssql` | Схема на сервис; `SchemaGuard` (row lock в `_service_metadata` / `sp_getapplock`, ретраи 15x2с на `57P03`); `MigrationRunner` под advisory lock / `sp_getapplock`; `EntityFrameworkRepository` + `LinqSpecs`; `ICaseInsensitiveSearch` (экранированный `ILIKE` vs `LIKE Latin1_General_100_CI_AS`); `IShortIdGenerator` (`nextval` / `sp_sequence_get_range`); `IUnitOfWork` переводит unique/concurrency (`xmin`/`rowversion`) в 409; `IIdempotentExecutor` (ключ 16–128 символов, скоуп тенанта/аккаунта, гонка через unique index с возвратом результата победителя, `ExecuteOnceAsync` -> 409 `IDEMPOTENCY_ALREADY_CARRIED_OUT`). | `Database:Enabled` (отключает также Hangfire и outbox; `DbContext` остаётся в DI и даёт 503 до сети) |
| Доменные события | Встроено (`Common` + `Framework`) | `AggregateRoot<TId>` / `EventfulEntity<TId>`; 3 фазы: `IDomainPreSaveHandler` (до 20 каскадных раундов в той же транзакции), `IDomainPostCommitHandler` и `IDomainRollbackHandler` (свежий scope на событие). Регистрация через `AddDomainEvents` + `AddDbContext` (без пулинга); `DomainEventScopeFilter` (шина) и `DomainEventJobActivator` (Hangfire). | — |
| Шина сообщений | `--messaging rabbitmq:outbox\|direct` | `outbox` пишет сообщения в схему сервиса атомарно с БД; `direct` шлёт напрямую в RabbitMQ. Контракты `IBusEvent`/`IBusCommand` в `Common.Contracts` с версией (`OrderPlacedV1`); проброс actor, `traceparent`, `X-Correlation-Id`; `GET /api/v1/diagnostics/outbox-stats` вне Production. | `RabbitMq:Enabled` |
| Фоновые задачи | `-H\|--hangfire` (`true`) | Hangfire на сервис (`<schema>_hangfire` в Postgres / SQL Server); `DomainEventJobActivator` создаёт scope для событий. | `HangfireSettings:Enabled` |
| Секреты и конфиг | `-I` (Infisical) / `--vault` (Vault) | Порядок слоёв: `appsettings*.json` -> env vars -> общая папка (`/` или `shared`) -> папка сервиса (`/<svc>`). Перечитка каждые `ReloadSeconds=300` в памяти; опционально в `Local` (`appsettings.Secrets.json`), обязательно в остальных средах; переживает падение хранилища при работе. | `Infisical:Enabled` / `Vault` |
| Auth и права | Встроено (`Framework.Auth`) | Композитная схема: JWT Bearer или HttpOnly cookie при заданном `Jwt:PublicKeyPath`, иначе `X-API-Key` (`InternalApi:ApiKey`, мин. 16 символов, опционален). `[RequiredPermissions]` через `ClaimsPermissionService` или `RemotePermissionService` (`CacheSeconds=30`, при отказе 503 `PERMISSIONS_UNAVAILABLE`). `AuthCookieExtensions` + `ResponseContractTests` запрещают токены в теле ответа; `RequireCsrfHeader` требует `X-CSRF` на мутации по cookie (403 `CSRF_HEADER_MISSING`). | — |
| Ошибки и API | Встроено (`Common.Web` + `OpenApi`) | RFC 9457 `application/problem+json` (`code`, `traceId`, `correlationId`, camelCase `errors`); 2xx без обёртки; `OperationCanceledException` -> 499 `REQUEST_CANCELLED`; `ConfigurationException` не раскрывает сообщение; локальные правила `IExceptionMapping` идут первыми. OpenAPI дампится из собранного приложения через `--schema-only --dump-schema`. | — |
| Остальные флаги | `--audit`, `-FF`, `--hierarchy-rules`, `--storage`, `-CH`, `--mongodb`, `--notify email`, `--diff-api`, `--github-cicd`, `--code-style`, `--deploy` | Аудит шлёт изменения через outbox (только с `rabbitmq:outbox`); email имеет песочницу вне Production; `--code-style` кладёт `.editorconfig` в `suggestion`; `--deploy` даёт multi-stage Dockerfile с read-only root FS + Compose/K8s + blue-green скрипт. | `S3:Enabled`, `ClickHouse:Enabled`, `MongoDB:Enabled` |
| Тестирование | `--test-framework nunit\|xunit` | Единые атрибуты (`TestFramework.cs` + `TestSkip.Handler`) и `Shouldly`; `InMemoryTestExecutionContext` (Guid-БД на тест, раздельные scope Arrange/Act/Assert); интеграционные тесты (`TestCategory=Integration`) через `tests/servers/up.sh` (`TEST_POSTGRES`, `TEST_SQLSERVER` backup/restore, `TEST_VAULT` и др.). | — |

## 3. Как работает `dotskit` (`new`, `init`, `upgrade`)

`dotskit` (`SawKing.DotsKit.Tool`) ведёт `.dotskit/manifest.json` и ставит `SawKing.DotsKit.Template` своей версии в изолированный hive (переопределяется через `DOTSKIT_TEMPLATE_PACKAGES` / `DOTSKIT_TEMPLATE_SOURCE`).

- **Безопасность и атомарность:** `SolutionLock` (один запуск на решение); проверка чистоты дерева до плана и до записи (`--allow-dirty` коммитит незакоммиченное рядом с прогоном); атомарная подмена (`*.dotskit-new` / `*.dotskit-old`); отказ на симлинки за пределы решения; игнорируемые git файлы (локальные секреты) не перезаписываются; `All.sln` правится только через `dotnet sln`, никогда текстовым мержем.
- **3-way git merge (`dotskit/template`):** база усыновляется через `git commit-tree`/`update-ref` без запуска командных хуков; `StyleMergeDriver` нормализует концы строк/BOM/хвостовые пробелы и форматирует код шаблона по объединению `.editorconfig` шаблона и команды до мержа. `--force` применяет `-X theirs`, но останавливается на файлах с `allowForce: false` в реестре.
- **Движок обновления (4 паттерна):**
  1. *Strategy* — нарезка плана, разрешение конфликтов, починка, форматирование, источник релиза.
  2. *Builder* (`PlanBuilder`: `From` -> `To` -> `WithRegistry` -> `Split` -> `Covered` -> `Build`).
  3. *Composite Graph* — узлы упорядочены по `<ProjectReference>` (цикл отклоняет план до записи; `shared` с `Directory.Build.props` и `Directory.Packages.props` всегда первый).
  4. *Persistent Saga* — `Merging` -> `[Conflicted]` -> `Adapting` -> `Checking` -> `[Advising -> PausedOnGate]` -> `Committed`. Журнал (`manifest.json` + `.dotskit/plans/<branch>.<hash4>.json`) переживает падение процесса; `--continue` продолжает с `inConflict` или `pausedOnGate`.
- **Адаптация и цепочка поставки:** Roslyn переписывает `ProjectReference` и `using` при переносах типов; `KeepReferenced` держит версии пакетов, нужные ещё не слитым частям; `.dotskitignore` (корень и подпапки) поддерживает пины (`@2.9`, `@2`, `@major`); `IsMajorStep` для `"source"` берёт мажор сборки тулзы. Пакеты сверяются по SHA-256 с GitHub Release (или `LegacyPackageHashes` для `<3.0`) с карантином 48ч (обход `--cooldown 0`).

## 4. Архитектурные решения (ADR-001 — ADR-011)

- **Код и тесты:** `001` 3-фазные доменные события; `002` репозитории на спецификациях (`LinqSpecs`); `003` OpenAPI из собранного приложения; `004` версия вручную в `version.json` + `GitCommit`; `005` InMemory unit-тесты + интеграционные на реальных серверах.
- **Гигиена и CI:** `006` JSON-ключи метаданных `_comment_<Key>` / `_note_<Topic>`; `007` стиль во владении форматтеров (`AnalysisLevel 8.0` в `tool/`); `008` ноль AI-атрибуции в истории git, продвижение только fast-forward.
- **Шаблон и тулза:** `009` разделение `common` / `framework` / `capabilities`; `010` реестр wide-blast файлов и движок-сага; `011` сверка SHA-256 + карантин 48ч.
