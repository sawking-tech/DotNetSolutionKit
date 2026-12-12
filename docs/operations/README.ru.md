# Эксплуатация

Стартовые проверки, пробы здоровья, отключение зависимостей в рантайме, контейнеризация и деплой без простоя.

- [Стартовые проверки](startup-checks.ru.md) — Быстрый отказ при старте: проверка опций, строк подключения, schema guard (ретраи 30с), DI-контейнера в любой среде и хранилища секретов вне `Local` с фатальным логом и кодом выхода 1.
- [Проверки здоровья](health.ru.md) — `/health` (liveness + `version`, `commit`, `releaseNotes`) и `/ready` (активные проверки БД, RabbitMQ, Hangfire, ClickHouse и 5с ping MongoDB) для Docker и Kubernetes.
- [Отключение зависимостей](switching-dependencies-off.ru.md) — Флаги рантайма `<Area>:Enabled=false` (`Database`, `RabbitMq`, `HangfireSettings`, `Infisical`, `S3`, `ClickHouse`, `MongoDB`), сохраняющие DI, отключающие проверки готовности и отдающие 503 без сетевых вызовов.
- [Docker](docker.ru.md) — Многоэтапный `Dockerfile` (`common` -> `service` -> `runtime` uid 1000, порт 8080) с read-only корневой ФС и `/tmp` в памяти; `GIT_SHA` по последнему коммиту входов сервиса и `--provenance=false` сохраняют digest неизменённых образов.
- [Деплой](deployment.ru.md) — Скрипты `compose.sh`, `build-images.sh` и `bluegreen.sh` для двух цветовых стеков Compose за nginx-прокси с общей инфраструктурой, поддержкой `KEEP_OLD=1` и `rollback`.
