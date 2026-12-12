# Operations

Startup validation, health probes, runtime dependency switches, containerization, and zero-downtime deployment.

- [Startup checks](startup-checks.md) — Fail-fast startup verification of options, connection strings, database schema guard (30s retry), DI container graph in every environment, and secret store outside `Local` — logging fatal and exiting 1 before serving traffic.
- [Health and readiness](health.md) — `/health` (liveness + manual `version`, `commit`, `releaseNotes`) and `/ready` (active database, RabbitMQ, Hangfire, ClickHouse, and 5s MongoDB ping probes), wired for Docker and Kubernetes.
- [Switching dependencies off](switching-dependencies-off.md) — Runtime `<Area>:Enabled=false` flags (`Database`, `RabbitMq`, `HangfireSettings`, `Infisical`, `S3`, `ClickHouse`, `MongoDB`) that keep DI intact, drop readiness probes, and answer 503 cleanly without touching network sockets.
- [Docker](docker.md) — Multi-stage `Dockerfile` (`common` -> `service` -> `runtime` uid 1000, port 8080) running with a read-only root filesystem and `/tmp` tmpfs; `GIT_SHA` computed from the last commit touching service inputs plus `--provenance=false` keeps unchanged service digests identical.
- [Deployment](deployment.md) — `compose.sh`, `build-images.sh`, and `bluegreen.sh` orchestrating dual blue/green Compose stacks behind an nginx edge alongside shared infrastructure, supporting `KEEP_OLD=1` and `rollback`.
