# Документация

**DotNetSolutionKit (dotskit)** генерирует решение .NET под нужды команды - каркас под DDD и чистую архитектуру, CI, развёртывание и тесты, а модули и интеграции с инфраструктурными сервисами включаются флагами. `dotskit` добавляет в решение сервисы, а в сервисы - флаги. Созданное решение - обычное .NET-решение, которое принадлежит команде.

`dotskit upgrade` приносит в сгенерированное решение поздние изменения шаблона под контролем команды: слияние
через git, где несовпавшее остаётся конфликтом, который команда разрешает сама; IDE показывает строки команды,
строки шаблона и базу, а взять обе правки - один клик.

Что шаблон даёт решению, на одной схеме:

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

## Начало работы

- [dotskit](getting-started/dotskit.md): оглавление проекта - что такое dotskit и какую страницу открыть
- [Что даёт шаблон](getting-started/what-it-gives.md): что получает решение, принципы, цена и риски
- [Генерация решения](getting-started/template.md): установка, параметры, имена с точками, локальный запуск
- [Устройство решения](getting-started/layout.md): папки, проекты одного сервиса, как встречаются шаблон и инструмент
- [Инструмент dotskit](getting-started/tool.md): создаёт решение, добавляет в него сервисы и флаги,
  описывает решение, сделанное без него, и обновляет решение, сохраняя правки команды
- [Справочник](getting-started/reference.md): команды и опции `dotskit` и параметры шаблона в одном месте
- [Обновление решения](getting-started/upgrading.md): ход обновления, починки, какие версии закрыты, что просит выпуск руками
- [Работа с ИИ-агентами](getting-started/agents.md): правила и скиллы, которые получает решение

## Архитектура

- [Архитектура и механики вкратце](architecture/overview.ru.md): плотная карта всех возможностей, механик `dotskit`, инвариантов и ADR
- [Проекты и слои](architecture/projects-and-layers.ru.md)
- [Веб-слой](architecture/web-layer.md): хост и конвейер, общие для всех сервисов
- [Ошибки](architecture/errors.md): problem details по RFC 9457
- [Валидация и пагинация](architecture/validation-and-pagination.md)
- [Аутентификация и права](architecture/authentication-and-permissions.md)
- [Хранение данных](architecture/persistence.md): схемы, миграции, репозитории, поиск
- [Настройки](architecture/settings.md): откуда берутся и что меняется, пока сервис работает
- [Доменные события](architecture/domain-events.md)
- [Тестирование](architecture/testing.md)
- [Стиль кода](architecture/code-style.md): правила каждого файла и как CI их держит
- [Движок обновления](architecture/upgrade-engine.md): план, прогон состояний, части обновления

## Возможности

- [Фоновые задачи](features/background-jobs.md): Hangfire, `--hangfire`
- [Шина сообщений](features/messaging.md): MassTransit, `--messaging`
- [Секреты из Infisical или Vault](features/secrets.md): `-I`, `--vault`
- [Фича-флаги](features/feature-flags.md): `--feature-flags`
- [Сравнение API](features/api-diff.md): `--diff-api`
- [CI на GitHub Actions](features/ci.md): `--github-cicd`
- [Стиль кода сгенерированного решения](features/code-style.md): расширенный стиль, который решение берёт флагом `--CodeStyle`
- [Правила доступа по дереву тенантов](features/hierarchy-rules.md): `--hierarchy-rules`
- [Объектное хранилище](features/object-storage.md): совместимое с S3, `--storage`
- [ClickHouse](features/clickhouse.md): `--clickhouse`
- [MongoDB](features/mongodb.md): `--mongodb`
- [Уведомления](features/notifications.md): почта, `--notify`
- [Журнал аудита](features/audit.md): `--audit`, вместе с `--messaging rabbitmq:outbox`
- [API-шлюз](features/api-gateway.md): YARP, `--api-gateway`

## Эксплуатация

- [Docker](operations/docker.md): один Dockerfile, пересобираются только изменённые сервисы
- [Развёртывание](operations/deployment.md): docker compose или Kubernetes, `--deploy`
- [Здоровье](operations/health.md): `/health` и `/ready`
- [Проверки при старте](operations/startup-checks.md)
- [Отключение зависимостей](operations/switching-dependencies-off.md): запуск без базы данных, фоновых
  задач, шины или хранилища конфигурации с последующим включением

## Решения

Где шаблон расходится с распространённой практикой и почему.

- [ADR-001: Доменные события выполняются в три фазы, привязанные к транзакции](adr/001-three-phase-domain-events.md)
- [ADR-002: Репозитории принимают запросы как спецификации](adr/002-repositories-on-specifications.md)
- [ADR-003: Документ API читается из собранного приложения](adr/003-api-schema-generation.md)
- [ADR-004: Версия продукта задаётся вручную](adr/004-product-version-by-hand.md)
- [ADR-005: Как тестируется сервис](adr/005-testing-a-service.md)
- [ADR-006: ключи метаданных в JSON](adr/006-json-metadata-key-convention.md)
- [ADR-007: единый стиль кода, за который отвечают форматтеры](adr/007-code-style.md)
- [ADR-008: нет атрибуции ИИ в коммите — нигде и никогда](adr/008-no-ai-attribution-in-history.md)
- [ADR-009: где живёт capability](adr/009-the-structure-of-the-template.md)
- [ADR-010: файлы с широким радиусом действия](adr/010-high-blast-radius-files.md)
- [ADR-011: цепочка поставок](adr/011-supply-chain-security.md)

## [Дорожная карта](roadmap.md)

Что запланировано и где шаблон привязывает команду к одной технологии.
