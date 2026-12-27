# Дорожная карта

Выпущенные релизы, текущий шаг и запланированные шаги по порядку. Ось считает шаги, а не даты: чем длиннее полоса, тем больше шаг. Полосы, стоящие рядом, можно делать параллельно.

```mermaid
gantt
    dateFormat X
    axisFormat %s
    tickInterval 1second

    section Done
    v1.0 the template before 2026                         :done, s1, 0, 3000ms
    v2.0 layered services, shared host, flags             :done, s2, after s1, 3000ms
    v2.1 deployment, API gateway, CI, correlation         :done, s3, after s2, 2000ms
    v2.2 idempotent commands                              :done, s4, after s3, 500ms
    v2.3 surviving a secret store outage                  :done, s5, after s4, 500ms
    v2.4 tokens in cookies, CSRF                          :done, s6, after s5, 500ms
    v2.5 audit journal                                    :done, s7, after s6, 1000ms
    v2.6 NUnit or xUnit                                   :done, s8, after s7, 1000ms
    v2.7 site, samples, nuget.org, major check, gateway (#5), Vault, settings reloaded, SQL Server :done, s9, after s8, 4000ms
    v2.8 dotskit new, init and upgrade; a service adds itself to All.sln; MongoDB, email, read-only containers, coverage on demand :done, s10, after s9, 4000ms
    v2.9 reference and using repair, git 3-way merge, part-by-part upgrades (#117) :done, s11, after s10, 2000ms
    v3.0 modular capabilities and framework, lowercase flags, plan-file engine, cooldown (#101, #105, #106, #269) :done, s15, after s11, 3000ms
    v4.0 .NET 10, optional startup migrations (--migrate-only), DB pool backpressure, streaming S3, GHSA checks, faster upgrades :done, s31, after s15, 3000ms

    section Next
    v4.1 format-aware planner (#270, #274), flag compatibility table (#113), live service health checks in CI (#107) :s35, after s31, 2000ms
```

Что принёс каждый релиз: [version.json](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/version.json).
Работа идёт в `dev`, продвигается в `trunk` и выходит из `master` ([CONTRIBUTING](https://github.com/sawking-tech/DotNetSolutionKit/blob/master/CONTRIBUTING.md)).
С 2.8 `dotskit` ведёт решение вслед за шаблоном всё время, пока решение живёт: `dotskit new` добавляет в него
сервисы и флаги, `dotskit init` описывает решение, созданное без инструмента, а `dotskit upgrade` обновляет его
до новой версии, сливая изменения шаблона с правками команды. Версия 4.0 работает на .NET 10 и публикуется под
`SawKing.DotsKit.Template` и `SawKing.DotsKit.Tool`. Поддержка старых решений на .NET 8 остаётся в ветке `3.x`.

| Версия | Что меняется для решения |
|---|---|
| 2.8 | `dotskit` держит решение в ногу с шаблоном: `dotskit new` добавляет сервис или флаг и сохраняет правки команды, `dotskit init` описывает решение, сделанное без него, `dotskit upgrade` обновляет решение до своей версии; сервис, добавленный одним шаблоном, сам встаёт в `All.sln`, без скрипта; MongoDB и почта по флагу, у каждой свой проект в `src/capabilities`; контейнеры с файловой системой только для чтения; тестовые серверы запускаются одной командой, локально так же, как в CI; покрытие по запросу; `--Solution` вместо `-M false`; шаблон отвечает и на короткое имя `dotskit` (`dotnet new dotskit`) |
| 2.9 | `dotskit upgrade` собирает решение после слияния и добавляет ссылки на проекты и строки `using`, которые нужны перенесённому типу, по индексу того, где лежит каждый тип шаблона; что осталось, перечисляется по проектам; обновляется решение любого выпуска 2.x, выпуски до nuget.org берутся из тегов, а решение 1.x сначала руками приводится к 2.0.0, `--to` ведёт по выпуску за шаг (#117); он называет минорные версии, через которые проходит, и даёт ссылку на `upgrading.md` на GitHub; `dotskit init` сверяет решение, которое не называет свою версию, с каждым минором до 2.7 и называет ближайший; `dotskit new` даёт каждому сервису Infisical или Vault решения (#184), а добавляемый флаг приносит версии зависимостей, нужные его коду; `dotskit new` и `dotskit upgrade` сливают через git по ветке `dotskit/template`, конфликт решается в IDE; `--conflict-style zdiff3` помечает его с его базой; файл, добавленный обеими сторонами, получает сторону решения как базу, и IDE открывает его со своим окном слияния; `bluegreen.sh` говорит, чего не хватает, когда разворачивать нечего (#103); в доке есть таблица того, что флаг требует, исключает или даёт вместе с другим (#113); файлы шаблона в UTF-8 с концами строк LF, переводом строки в конце и без пробелов в конце строк, BOM только у файла решения; `dotskit upgrade` приносит это в решение, сначала приводя к стилю все три стороны файла, поэтому одна смена стиля не конфликтует ни с чем, что написала команда; проект, который команда убрала из `All.sln`, не возвращается, файл, который игнорирует git решения, не пишется, новый такой файл шаблона пишется, а упавшее обновление через git не оставляет ни коммита, ни ветки; слиянию нужно решение в корне своего git-репозитория; `dotskit upgrade` идёт по части за запуск: сначала общие файлы, затем сервис за шагом, каждая часть чинит `using` во всех проектах и собирается, а `--all-at-once` сливает все части за один запуск; части идут по умолчанию, вывод шаблона генерируется один раз на версию, а часть чинит полные имена перенесённых типов по синтаксису C#, ссылки между проектами шаблона и центральные версии пакетов; обновление сохраняет байты команды при `--allow-dirty` - незакоммиченные изменения коммитятся рядом с запуском и берутся в слияние - а также при файле, который git не видит, тексте не в UTF-8 и починке, сокращённой на полпути, никогда не откатывает решение и отклоняет некорректную версию или значение репозитория; шаблон пишет `.dotskit/manifest.json` при генерации решения, поэтому `dotskit` работает с первого запуска, а `dotskit init` принимает сервис, добавленный в решение шаблоном позже; документация - страница на предмет, а обновление описано от начала до конца |
| 3.0 | Общий код раскладывается по назначению. `src/framework` - системы шаблона, которые решение использует как есть (трёхфазные доменные события [ADR-001](adr/001-three-phase-domain-events.ru.md), журнал аудита, система тестирования [ADR-005](adr/005-testing-a-service.ru.md)). `src/capabilities` - внешние системы по флагам, отдельный проект на флаг (MongoDB, почта, ClickHouse, объектное хранилище): сервис без флага не несёт её драйвер и SDK. `src/common` - ядро продукта под изменения команды: контракты, базовый контекст базы, веб-конвейер. Пространство имён называет вид (`NamespaceRoot.ProductName.Capabilities.Mongo`). Хранилище секретов становится хранилищем конфигурации. `-M` уходит (`--solution` с 2.8), флаги пишутся в нижнем регистре (`--api-gateway`), пакет называется `SawKing.DotsKit.Template`. На неё решение 2.x переводит `dotskit upgrade`, добавляя ссылки и `using` для переехавших типов; файлы, которые нужно уберечь от обновления, перечисляются в `.dotskitignore` с пинами `@2.9`, `@2` или `@major` |
| 4.0 | .NET 10 (`net10.0`) во всех генерируемых проектах, Dockerfile, CI и в самом `dotskit`; опциональные миграции на старте (`Database:Migrations`), read-only `SchemaGuard` для DML-only ролей и режим `--migrate-only`; бюджет пулов БД (`shared`/`dedicated`) с HTTP 503 backpressure и метриками; потоковый S3 (`PutAsync(Stream)` / `GetStreamAsync`); отвязка `DbContextBase` от `Framework.DomainEvents` и провайдеров БД за `IDbErrorClassifier`; preflight-проверка .NET SDK, JSONL-логи в `.dotskit/logs/`, проверки GHSA для релизов и ускорение холодного многосервисного обновления на 38% |

## Меньше привязки к технологиям

Технологии по умолчанию выбраны по вкусу автора. Команда со своим стандартом должна иметь возможность их заменить.

| Технология | Где шаблон от неё зависит сейчас |
|---|---|
| PostgreSQL | нет: `--database mssql` генерирует решение на SQL Server, каждая из этих частей за тем же швом, см. [хранение](architecture/persistence.ru.md#sql-server) |
| Infisical | нет: `--vault` читает так же из HashiCorp Vault, через тот же порт `ISecretStore`, см. [секреты](features/secrets.ru.md#hashicorp-vault) |
| GitHub CI | только сгенерированный workflow; проверки - это скрипты, которые вызовет любой CI |
