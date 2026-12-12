# Документация

**DotNetSolutionKit (dotskit)** генерирует решение .NET под нужды команды — каркас для DDD и чистой архитектуры, CI, развёртывание и тесты, а модули и интеграции с инфраструктурными сервисами включаются флагами. `dotskit` добавляет в решение сервисы, а в сервисы — флаги. Созданное решение — обычное .NET-решение, которое принадлежит команде.

Структура решения намеренно минимальна, а порог входа — низкий: с минимальным набором флагов это почти пустой, простой проект, подходящий даже для одного монолита, без требования в совершенстве знать git, DDD или чистую архитектуру. По мере роста нужные модули (доменные события, outbox, фоновые задачи, шлюз, аудит, фича-флаги) подключаются по одному — через `dotnet new` или `dotskit`, с возможностью обновляться через `dotskit upgrade` или вообще не обновляться и жить как с обычным кодом.

Плотная техническая карта инвариантов рантайма, возможностей, механик `dotskit` и ADR на одной странице — в [Архитектуре и механиках вкратце](architecture/overview.ru.md). Ниже — двухуровневый индекс: каждый раздел суммирует свою область и ведёт на `README.ru.md` каталога с фактической выжимкой каждого документа.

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

## Разделы

### [Начало работы](getting-started/README.ru.md)

Установка шаблона `DotNetSolutionKit` и CLI `dotskit` (`new`, `init`, `upgrade`), генерация первого решения (`--solution`) и добавление сервисов или флагов позже. Правила имён с точками `-N`/`-P`/`-S` (namespace vs C#-идентификатор vs схема/очередь в нижнем регистре с `_`), структура каталогов (`src/common`, `src/framework`, `src/capabilities`, `src/services`, `gateway`, `.dotskit/`), первая миграция EF Core, локальные секреты в `appsettings.Secrets.json`, 3-way git-обновление с Roslyn-ремонтом `using`/`ProjectReference`, полный справочник параметров и 15 навыков для ИИ-агентов (`--agent claude|opencode|none`).

### [Архитектура](architecture/README.ru.md)

Архитектура рантайма, правила зависимостей (`DisableTransitiveProjectReferences=true`) и движок обновления `dotskit`:
- **Ядро и конвейер:** [обзор](architecture/overview.ru.md), слои внутрь, трёхфазные доменные события EF Core (`PreSave` до 20 каскадных раундов, `PostCommit`, `Rollback`), репозитории на спецификациях (`LinqSpecs` + белые списки сортировки), фиксированный 10-шаговый `UsePlatformPipeline`, настройки `PlatformJson`, автовалидация SharpGrip (422) с `PlainText.Normalize`, композитная аутентификация JWT/cookie/`X-API-Key` с `X-CSRF` и `RemotePermissionService`, ошибки RFC 9457 `application/problem+json` и перечитываемые vs фиксированные опции.
- **Тесты и движок:** единый каркас NUnit/xUnit (`InMemoryTestExecutionContext` с Guid-БД на тест + интеграционные `[Integration]` через `tests/servers/up.sh`), стиль кода под управлением форматтеров, 5-слойный вывод плана `L1–L5` и движок Strategy/Builder/Composite/Persistent Saga.

### [Возможности](features/README.ru.md)

Опциональные модули, изолированные по проектам и переключателям рантайма `<Area>:Enabled`:
- **Платформа и API:** YARP `--api-gateway` (валидация JWT, очистка клиентских заголовков/CORS, `X-Forwarded-Prefix`, обрезанный Swagger), `--diff-api` (`oasdiff` по `--schema-only` дампам с истекающими по версии исключениями), `-FF` общий `features.json` с пинами `Pinned` и `[FeatureGate]`, `--hierarchy-rules` на материализованном пути `int[] Path`, `--code-style` с объединением стилей при обновлении и `--github-cicd` (`ci.yml`, `coverage.yml`, `gitleaks`).
- **Инфраструктура и шина:** Hangfire (`-H`) с переносом актора и корреляции, `--messaging rabbitmq:outbox|direct`, `--audit` через outbox (сущности + массовые записи и `AuditGuardTests`), хранилища секретов `-I`/`--vault`, S3/SeaweedFS `--storage`, ClickHouse `-CH` с `ClickHouseSchemaGuard`, `--mongodb` рядом с основной БД и `--notify email` (`Smtp`/`GraphApi` + песочница вне Production).

### [Эксплуатация](operations/README.ru.md)

Готовность к продакшену и жизненный цикл: быстрый отказ при старте (опции, строки подключения, ретраи schema guard 30с, DI-граф, хранилище секретов вне `Local`), пробы `/health` (с `version`/`commit`/`releaseNotes`) и `/ready`, отключение зависимостей в рантайме (`Database`, `RabbitMq`, `HangfireSettings`, `Infisical`, `S3`, `ClickHouse`, `MongoDB` с ответом 503 без сокетов), многоэтапный `Dockerfile` с read-only root FS и сохранением digest по `GIT_SHA`, и `bluegreen.sh` с двумя цветами Compose за nginx (`KEEP_OLD=1`, `rollback`).

### [Решения (ADR-001 — ADR-011)](adr/README.ru.md)

Почему шаблон отходит от привычных практик: трёхфазные доменные события (`001`), репозитории на спецификациях (`002`), OpenAPI из `SchemaHost.Build` (`003`), версия вручную в `version.json` (`004`), социабельные `InMemory` + `[Integration]` тесты (`005`), JSON-ключи метаданных `_comment_`/`_note_` (`006`), стиль кода под форматтерами (`007`), ноль ИИ-атрибуции и `trunk` только fast-forward (`008`), разделение `common`/`framework`/`capabilities` и пины `.dotskitignore` (`009`), реестр wide-blast файлов и детерминированные этапы (`010`), OIDC-публикация + SHA-256 + карантин 48ч (`011`).

## [Дорожная карта](roadmap.md)

Что запланировано и где шаблон привязывает команду к одной технологии.
