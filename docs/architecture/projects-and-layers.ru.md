# Проекты и слои

Сгенерированное решение состоит из четырёх частей: общих проектов `Common` в `src/common`, которые
генерируются один раз; собственных модулей шаблона в `src/framework`, которыми пользуются внешние слои `Common` и
которые шаблон ведёт как свои; проекта на каждую возможность, которую приносит флаг, в `src/capabilities`; и папки
на каждый сервис в `src/services`.

Кто на кого ссылается; стрелка указывает на проект, на который ссылаются:

```mermaid
flowchart BT
    subgraph common [src/common]
        C[Common]
        CC[Common.Contracts] --> C
        CA[Common.Application] --> C
        CI[Common.Infrastructure] --> C
        CI --> CA
        CI --> CC
        CW[Common.Web] --> C
        CW --> CC
        CW --> CA
        CW --> CI
    end
    subgraph framework [src/framework]
        FDE[Framework.DomainEvents] --> C
        FDE --> CI
        FDET[Framework.DomainEvents.Tests] --> FDE
        FDET --> FTE
        FOB[Framework.Observability]
        FAU["Framework.Audit, with --audit"] --> C
        FAU --> CI
        FAU --> FOB
        FTE[Framework.Testing] --> C
        FTE --> CI
        FTE --> FDE
    end
    subgraph capabilities [src/capabilities]
        CN["Capabilities.Messaging.Notifications, with --notify email"]
        CM["Capabilities.Persistence.Mongo, with --mongodb"] --> C
        CM --> CC
        CCH["Capabilities.Analytics.ClickHouse, with --clickhouse"] --> C
        CCH --> CC
        CS["Capabilities.Persistence.S3, with --storage"] --> C
    end
    subgraph service ["src/services/#lt;Service#gt;"]
        D["#lt;Service#gt;"] --> C
        A["#lt;Service#gt;.Application"] --> D
        A --> CA
        A --> C
        A --> CC
        I["#lt;Service#gt;.Infrastructure"] --> D
        I --> A
        I --> C
        I --> CA
        I --> CI
        I --> CC
        I --> FDE
        I -.-> CN
        I -.-> CM
        API["#lt;Service#gt;.API"] --> A
        API --> I
        API --> CW
    end
    subgraph gateway ["src/services/#lt;Gateway#gt;, with --api-gateway"]
        G["#lt;Gateway#gt;.API"] --> CW
    end
```

## Common

| Проект | Что содержит | Ссылается на |
|---|---|---|
| `Common` | Доменное ядро: `Entity`, `AggregateRoot`, доменные события, `IUnitOfWork`, спецификации, пользователь и контекст выполнения, исключения | ни на что |
| `Common.Contracts` | То, что пересекает границу сервиса: маршруты, модели запросов и ответов, константы проверок здоровья | `Common` |
| `Common.Application` | Абстракции приложения: идемпотентность, интерфейсы сообщений и персистенса (`IMessageBus`, `IInternalApiConfiguration`), сериализация | `Common` |
| `Common.Infrastructure` | Базовые классы EF Core (`DbContextBase` с `IDbContextLifecycleHook`), `DomainEventScopeContext`, репозитории, миграции, модель актора (`IUserContext`, `JobActorContext`), внутренний межсервисный протокол | `Common`, `Common.Application`, `Common.Contracts`, `Capabilities.Persistence.Abstractions`, `Framework.Observability` |
| `Common.Web` | Веб-слой сервиса: настройка хоста, ошибки, пагинация, здоровье, проброс гейтвея | `Common`, `Common.Contracts`, `Common.Application`, `Common.Infrastructure`, `Framework.Auth`, `Framework.OpenApi`, `Framework.Validation`, `Framework.Observability` |
| `Common.Testing` | `TestCategories` и импорт `Shouldly` для тестовых проектов; без тестового фреймворка | все перечисленные выше, `Framework.Testing` |
| `Framework.DomainEvents` | Модуль трёхфазных доменных событий: интерфейсы обработчиков фаз, диспетчер, хранилище событий и конвейер EF Core (`EntityFramework/`), подключаемый к `DbContextBase` через `IDbContextLifecycleHook` | `Common`, `Common.Infrastructure` |
| `Framework.DomainEvents.Tests` | Тесты доменных событий: диспетчеризация, каскадный сбор, защита от реентерабельности, разрешение области, захват ошибок, очистка хранилища и фазы на реальной БД | `Common`, `Common.Infrastructure`, `Common.Testing`, `Capabilities.Persistence.Abstractions`, `Framework.DomainEvents`, `Framework.Testing` |
| `Framework.Testing` | Переносимая тестовая система: тестовые контексты, тестовые серверы реальных СУБД решения (`PostgresDbTestExecutionContext`, `SqlServerDbTestExecutionContext`), `TestDatabase`, заглушки, проверки правил; без тестового фреймворка | `Common`, `Common.Application`, `Common.Infrastructure`, `Framework.DomainEvents`, модуль провайдера |
| `Common.Tests` | Тесты `Common` (ядро, application, infrastructure, web и `DomainEventScopeContext`) | все проекты `Common`, `Capabilities.Persistence.Abstractions`, `Common.Testing`, `Framework.Testing`, `Framework.OpenApi`, `Framework.Validation`, `Framework.Observability` |
| `Framework.Auth` | Аутентификация и авторизация платформы над JwtBearer: составная схема API-ключа или JWT, cookie токена с CSRF-контрактом, проверка прав | `Common`, `Common.Application`, `Common.Infrastructure` |
| `Framework.Auth.Tests` | Тесты аутентификации и прав | `Framework.Auth` |
| `Framework.OpenApi` | Стек Swagger: настройка документа, фильтры, дамп схемы `--diff-api` | `Common`, `Common.Contracts`, `Common.Application`, `Common.Infrastructure`, `Framework.Auth`, `Framework.FeatureFlags` (флаг) |
| `Framework.OpenApi.Tests` | Тесты стека Swagger | `Framework.OpenApi` |
| `Framework.Validation` | Обвязка FluentValidation над SharpGrip: валидаторы сборки сервиса и ответ 422 | ничего из `Common` |
| `Framework.Validation.Tests` | Тесты обвязки валидации | `Framework.Validation` |
| `Framework.Observability` | Идентификатор корреляции: ambient-значение, имя заголовка, middleware, который читает или создаёт его на запрос, и обработчик, кладущий его в исходящий вызов | ничего из `Common` |
| `Framework.Observability.Tests` | Тесты идентификатора корреляции | `Framework.Observability` |
| `Framework.FeatureFlags`, с `--feature-flags` | Платформенные фича-флаги: общий каталог `features.json`, обвязка Microsoft.FeatureManagement, `GET /api/v1/features`, Swagger-фильтры для `[FeatureGate]`. На него ссылается сервис с флагом | ничего из `Common` |
| `Framework.FeatureFlags.Tests` | Тесты фича-флагов | `Framework.FeatureFlags` |
| `Capabilities.Messaging.Notifications` | Почта `--notify email`: порт, транспорты SMTP и Graph, песочница. На него ссылается сервис с флагом, поэтому MailKit и Graph SDK есть только у этого сервиса | ничего из `Common` |
| `Capabilities.Messaging.Notifications.Tests` | Тесты почты | `Capabilities.Messaging.Notifications`, `Common.Testing` |
| `Capabilities.Persistence.Mongo` | MongoDB `--mongodb`: хранилище, его настройки, проверка здоровья. На него ссылается сервис с флагом, поэтому драйвер есть только у этого сервиса | `Common`, `Common.Contracts` |
| `Capabilities.Persistence.Mongo.Tests` | Тесты MongoDB | `Capabilities.Persistence.Mongo`, `Common`, `Common.Testing` |
| `Capabilities.Analytics.ClickHouse` | ClickHouse флага `--clickhouse`: подключения, страж схемы, проверка готовности. На него ссылается сервис с флагом, поэтому драйвер есть только у этого сервиса | `Common`, `Common.Contracts` |
| `Capabilities.Analytics.ClickHouse.Tests` | Тесты ClickHouse | `Capabilities.Analytics.ClickHouse`, `Common`, `Common.Testing` |
| `Capabilities.Persistence.Abstractions` | Контракты персистенции, общие для ядра и провайдеров: `IDbErrorClassifier`, `IMigrationLock`, `IShortIdGenerator`, `IOutboxStatsDialect`, `MigrationLockKey` | ни на что |
| `Capabilities.Persistence.S3` | Объектное хранилище флага `--storage`: `IS3ObjectStorage`, его настройки, null-заглушка. На него ссылается сервис с флагом, поэтому AWS SDK есть только у этого сервиса | `Common` |
| `Capabilities.Persistence.S3.Tests` | Тесты объектного хранилища | `Capabilities.Persistence.S3`, `Common`, `Common.Testing` |
| `Capabilities.Messaging.RabbitMQ` | Шина сообщений `--messaging rabbitmq:outbox` или `rabbitmq:direct`: транспорт MassTransit на RabbitMQ, транзакционный outbox и его diagnostics-эндпоинт, консюмеры. На неё ссылается сервис с флагом, поэтому пакеты брокера есть только у этого сервиса | `Common`, `Common.Application`, `Common.Contracts`, `Common.Infrastructure`, `Capabilities.Persistence.Abstractions`, `Framework.Observability` |
| `Capabilities.Messaging.RabbitMQ.Tests` | Тесты шины: перенос актора и трейса, имена эндпоинтов, диагностика outbox | `Capabilities.Messaging.RabbitMQ`, `Common`, `Common.Infrastructure`, `Framework.Testing` |
| `Capabilities.Background.Hangfire` | Фоновые задачи `--hangfire`: хранилище в схеме сервиса, дашборд, фильтры, переносящие актора и область доменных событий в задачу | `Common`, `Common.Infrastructure`, `Capabilities.Persistence.Abstractions`, `Capabilities.Persistence.Postgres` или `.Mssql`, `Framework.Observability` |
| `Capabilities.Background.Hangfire.Tests` | Тесты фоновых задач: область доменных событий задачи и переносимый актор | `Capabilities.Background.Hangfire`, `Common`, `Framework.Testing` |

## Форма модуля

У модуля обоих семейств один скелет: свой каталог, проекты внутри него и проект, названный по
модулю. Контракт, пересекающий границу модуля, получает `.Abstractions`; тесты получают
`.Tests`, когда модулю есть что тестировать; модуль, владеющий механизмом, несёт `README.md`.
Версии пакетов, нужные модулю, объявлены в `src/package-versions/<module>.props` и импортируются
`src/Directory.Packages.props`, поэтому флаг, включающий модуль, приносит их с собой. Разводка -
`template.json`, `All.sln` и доки - называет модуль так же. Отличие от скелета допустимо, но
записывается рядом с модулем вместе с причиной.

## Сервис

| Проект | Что содержит | Ссылается на |
|---|---|---|
| `<Service>` | Домен сервиса: сущности, агрегаты, доменные события, политики | `Common` |
| `<Service>.Application` | Use case'ы, обработчики доменных событий, порты, которые реализует инфраструктура | `Common`, `Common.Application`, `Common.Contracts`, домен |
| `<Service>.Infrastructure` | `DbContext`, конфигурации сущностей, репозитории, фоновые задачи, консьюмеры | домен, `Common`, `Common.Application`, `Common.Contracts`, `Common.Infrastructure`, `Capabilities.Persistence.Postgres` или `.Mssql`, `Framework.DomainEvents`, приложение |
| `<Service>.API` | Контроллеры, `Program`, настройка хоста | проекты `Common`, приложение, инфраструктура |
| `<Service>.Tests` | Тесты сервиса | `Framework.Testing`, `Common.Testing`, проекты `Common`, проекты сервиса |

Проект API не ссылается на домен: он работает с доменом через слой приложения, который регистрирует и
доменные сервисы. Слой приложения отвечает типами запросов и ответов из `Common.Contracts` и бросает
исключения из `Common`, поэтому ссылается на оба; инфраструктура ссылается на `Common.Contracts` ради
сообщений шины, которые принимают её консьюмеры. Инфраструктура ссылается на домен напрямую, потому что EF Core маппит сущности домена и
отдельных моделей хранения, которые пришлось бы переводить, нет.

## Каждая ссылка явная

`Directory.Build.props` включает `DisableTransitiveProjectReferences`. Проект видит только те проекты,
на которые ссылается сам, а не проекты, на которые ссылаются они. Без этого проект API мог бы
использовать доменный тип через проект приложения, и описанные выше слои держались бы, только пока никто
не попробовал. С этим пересечение слоя - ошибка компиляции, а новая зависимость - видимая строка в
`.csproj`.

Пакеты по-прежнему подтягиваются транзитивно; отрезаны только ссылки на проекты.

## Пакеты и версии

Версии пакетов объявлены один раз, в `src/Directory.Packages.props` или в файле, который он подключает;
`.csproj` называет пакет без версии. Все пакеты остаются на линейке .NET 10: ни один не тянет библиотеку новее, ни напрямую, ни
транзитивно, поэтому часть пакетов держится ниже последней версии.

Версии, которые приносит флаг - база данных, `--api-gateway` (`api-gateway.props`), `--notify`,
`--mongodb` и остальные, - лежат в отдельном файле `src/package-versions/<флаг>.props`, а
`Directory.Packages.props` подключает такие файлы по маске: флаг добавляет файл и общий не трогает.
