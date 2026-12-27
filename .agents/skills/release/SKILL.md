---
name: release
description: Выпуск версии шаблона DotNetSolutionKit - проверка условий, чеклист текстов и метаданных, перемотка master := trunk через promote в конце спринта, тег, публикация, проверка по существу nuget.org, GitHub-релиза, GitHub Packages, сайта и Samples. Применять только когда Володя говорит выпустить, зарелизить или выложить в NuGet; перемотка master в trunk = релиз.
---

# Релиз шаблона

**Мерж в `master` = релиз.** Что пришло в `master`, публикуется: артефакты, GitHub-релиз, пакеты на nuget.org
и GitHub Packages, пересборка Samples. Версия в `master` без публикации - сломанное состояние: master называет
себя версией, которой нигде нет. Поэтому мерж в `master` - только этим скиллом и только по слову Володи
(память version-bump-is-release). Опубликованное не правится: nuget.org не перерендеривает readme и заметки,
метаданные версии не меняются - ошибку текста исправляет только следующая версия. Поэтому все проверки ниже -
ДО тега.

Схема версий (Володя 05.10; с 08.12 `trunk` - линия истины, `dev` - буфер, `master` - последний выпуск):

| Где | Версия | Заметки |
|---|---|---|
| `master` | последний выпуск | запись версии |
| `trunk` | следующий минор с меткой: `X.Y.0-alpha.1` -> `alpha.2` -> `beta.1` -> `beta.2` -> `rc` (стабилизация) | одна пре-релизная запись, каждое видимое изменение дописывает в неё пункт |
| выпуск | снять метку в `trunk`, перемотка `master := trunk` | запись переименовывается, сводить нечего |
| ломающее изменение | `X.0.0-alpha.1` (далее та же лестница до `rc`) | путь в upgrading |
| хотфикс, линию можно выпускать | фикс в `dev`, ff в `trunk`, выпуск | в запись линии |
| хотфикс, линию выпускать нельзя | фикс в `master`, патч, выпуск, затем `master` -> `trunk` (reconcile) | своя запись патча |

Минор при выпуске растёт ровно на один; патч - только хотфикс. Версии с меткой нигде не публикуются.

## 0. Условия выпуска - каждое проверено делом, иначе не начинать

- [ ] **template.yml зелёный на tip `trunk`.** Проверка: `gh run list --branch trunk --limit 1 --json workflowName,conclusion --jq '.[] | select(.workflowName=="Template")'`.
- [ ] **full-dev пересобран из tip `trunk`, его CI зелёный.** Проверка: `git show origin/full-dev:template-version` == `git rev-parse origin/trunk`; `gh run list -R sawking-tech/DotNetSolutionKit.Samples --branch full-dev --limit 3` все success. Если нет: `gh workflow run regenerate.yml -R sawking-tech/DotNetSolutionKit.Samples --ref full -f force=true` и дождаться.
- [ ] **Скилл шаблона в решении под выпуск**: `template/.claude/skills/scaffold-service/SKILL.md` сверен с этой версией (флаги, команды `dotskit`, шаги). Это единственное место в сгенерированном решении, которое знает про шаблон.
- [ ] **Пачка закончена**: пункты плана этого выпуска закрыты, в `trunk` нет начатого и недоделанного.
- [ ] **Флаги под версию**: `git diff v<прошлая>..trunk -- template/.template.config/template.json` - если появились новые флаги, у каждой ветки Samples, которой они нужны, запись `generate` в `.samples/variants.json` на ветке `full` с `since` не выше выпуска. Без записи ветка пересоберётся из новой версии со старыми флагами.
- [ ] **Чеклист раздела 1 проткнут целиком** - он и есть PR выпуска, и PR принимается только при всех [x].

## 1. Чеклист текстов и метаданных - проткнуть ДО мержа, каждый пункт командой

PR выпуска не принимать, пока не все пункты отмечены. Каждый пропуск здесь - опубликованная ошибка.

- [ ] **version.json**: `"version"` без суффикса (`-alpha`/`-beta`/`-rc`); запись `releaseNotes` с этой версией есть; `headline` и `highlights` на английском; `ru` с тем же числом пунктов.
      Проверка: `jq -r .version version.json` и `jq '.releaseNotes["X.Y.0"] | {en: (.highlights|length), ru: (.ru.highlights|length)}' version.json`.
- [ ] **Заметки - по разделу «Заметки к выпуску» ниже.** Сверить с `git log v<прошлая>..trunk`: всё, ради чего меняется номер, есть; остальное не перечисляется. Текст через `text-edit` + `text-edit-work`, показать Володе до коммита.
- [ ] **Все README пакетов**: пример установки называет выпуск, устаревших версий нет (`nuget/README.md` и `tool/README.md` для 4.0+; `nuget/README.legacy.md` только для 3.x): `grep -oE '::[0-9]+\.[0-9]+\.[0-9]+' nuget/README.md tool/README.md | sort -u` показывает только `::X.Y.Z` этой версии. (2.9.0 вышла со строкой `::2.8.0`; 3.0.0 вышла со строкой `::2.9.2` в legacy.)
- [ ] **index.html параметры**: таблица параметров соответствует `template.json` и `dotnetcli.host.json` этой версии (с 3.0 флаги строго в нижнем регистре `--[a-z][a-z0-9-]+`). Устаревшие PascalCase-параметры и `-M` / `--Minimal` отсутствуют.
- [ ] **tool/README.md и nuget/README.md**: актуальный `.NET` SDK (без акцента на снятые старые SDK), кросс-ссылки на `SawKing.DotsKit.Template` / `SawKing.DotsKit.Tool` и оба репозитория.
- [ ] **README.md**: прямая ссылка на `docs/roadmap.md`, актуальный `.NET` SDK и ссылки на оба пакета `SawKing.DotsKit.*`.
- [ ] **index.html, docs.html, samples.html, site/config.js**: `<meta name="description">`, og/twitter, JSON-LD, hero, ссылки в футере на `SawKing.DotsKit.Template`, валидный `defaultDoc` в `site/config.js` (проверить глазами и живым Playwright-смоком).
- [ ] **Страница пакета**: `Description` и `PackageTags` в `DotsKit.Template.csproj` и `tool/DotsKit/DotsKit.csproj` актуальны (сохраняют поисковые теги `DotNetSolutionKit`, `SawKing.DotNetSolutionKit`, `dotskit`, `net10`, `microservices`, `scaffold`, `project-template`).
- [ ] **roadmap.md и roadmap.ru.md**: строка версии переведена в `:done`, Mermaid валиден, таблица версий и `docs/architecture/benchmarks{,.ru}.md` не содержат `-beta`/`-rc`.
- [ ] **Пакеты собраны с `ReleaseNotesFile` и прочитаны изнутри ДО тега**:
      `bash scripts/release-notes.sh X.Y.0 plain > /c/t/rn.txt && rm -rf /c/t/pack-check && dotnet pack DotsKit.Template.csproj -c Release -o /c/t/pack-check -p:ReleaseNotesFile=/c/t/rn.txt && dotnet pack tool/DotsKit/DotsKit.csproj -c Release -o /c/t/pack-check -p:ReleaseNotesFile=/c/t/rn.txt`
      - в `.nuspec` обоих пакетов `<releaseNotes>` — текст заметок, не ссылка;
      - `README.md` внутри `SawKing.DotsKit.Template.X.Y.0.nupkg` и `SawKing.DotsKit.Tool.X.Y.0.nupkg` актуальный и содержит `::X.Y.0` (в шаблоне).
- [ ] **Заметки релиза прочитаны глазами**: `bash scripts/release-notes.sh X.Y.0 plain` и `... markdown` - обе строки футера на месте (upgrading и roadmap).
- [ ] **Сайт собирается и проходит смок**: `python scripts/build-site.py /c/t/site-check` без ошибок, в выводе новая версия; локальный HTTP + Playwright (desktop/mobile, dark/light, EN/RU, 0 JS-ошибок).
- [ ] **style и якоря**: `python scripts/check-style.py` и `dotnet run --file scripts/check-doc-anchors.cs` - чисто.
- [ ] **Samples automation готова к SDK выпуска**: `.github/workflows/{regenerate,lifecycle,canary,backfill}.yml` и `.samples/{generate.sh,lifecycle.sh}` в `DotNetSolutionKit.Samples` поддерживают нужный `.NET` SDK и `SawKing.DotsKit.Template`.

## 2. Мерж и выпуск

- PR выпуска зелёный (все проверки `template.yml`), история линейная (через `promote.yml`, не `gh pr merge`).
- Перед первым выпуском новой мажорной версии зафиксировать ветку поддержки предыдущей линии (например `3.x` от `origin/master` для `.NET 8`).
- Перемотка `master := tip trunk` через promote, fast-forward'ом, по слову Володи:
  `gh workflow run promote.yml -f source=trunk -f target=master`. `promote.yml` сам вызывает `release.yml` (который ставит тег `vX.Y.0`, создаёт GitHub Release и публикует пакеты) и `site.yml`. Прямой push не пройдёт: на `master` стоят `required_signatures` и обязательные проверки.
- После выпуска - коммит в `dev` и ff в `trunk`: следующий `-alpha.1` (`X.Y.0-alpha.1`) и пустая запись под него (далее лестница `alpha.1` -> `alpha.2` -> `beta.1` -> `beta.2` -> `rc` стабилизация -> релиз).
- Линии: `master` - текущая мажорная (`.NET 10`); `3.x` - линия поддержки `.NET 8` (релизы `3.*`, не помечаются `latest`).
- **Инвариант ветки поддержки (`3.x` -> `4.x`):** любой патч или минор на линии поддержки (`3.0.1`, `3.1.0` и т.д.) обязан сохранять бесконфликтный путь `dotskit upgrade` на текущую мажорную линию (`master`, `4.x`). Если правка затрагивает `template/`, те же изменения должны уже быть в `4.x`, а до тега обязателен живой прогон `dotskit upgrade --all-at-once` со стенда новой `3.x`-версии на актуальный `4.x` с `0` конфликтов и зелёной сборкой.
- Утверждение в заметках о поведении (обновление, совместимость) проверить делом до коммита: в том числе на стендах в отдельном каталоге шаблонов (`--debug:custom-hive`).

## 3. Проверка по существу, не по зелёному значку

Выпуск не закончен, пока всё ниже не подтверждено командами.

- [ ] `gh run list --workflow promote.yml --limit 1` (вызывает `release.yml`) - success; шаги «A short-lived key for nuget.org» и «Publish to nuget.org» выполнены.
- [ ] GitHub-релиз: заголовок `vX.Y.0: <headline>`; приложены ОБА `.nupkg` (`SawKing.DotsKit.Template`, `SawKing.DotsKit.Tool`) и их `.sha256` (`gh release view vX.Y.0 --json assets`), причём `.sha256` совпадает с подписанным байтами `nuget.org` (`.signature.p7s`, ADR-011).
- [ ] GitHub Packages: `gh api "orgs/sawking-tech/packages?package_type=nuget"` - оба пакета, видимость Public. Версия выпуска среди версий ОБОИХ пакетов: `gh api "orgs/sawking-tech/packages/nuget/SawKing.DotsKit.Template/versions" --jq '.[].name'` и `SawKing.DotsKit.Tool` содержат `X.Y.0`. (Страница пакетов орга врёт: «Published on» там — дата создания пакета, не последняя версия.) Если 403 у релиза: настройки пакета -> Manage Actions access -> DotNetSolutionKit с ролью Write (только UI).
- [ ] nuget.org после индексации (до получаса): `curl -s https://api.nuget.org/v3-flatcontainer/sawking.dotskit.template/index.json` и `.../sawking.dotskit.tool/index.json` содержат версию; `.../X.Y.0/readme` и `.../X.Y.0/icon` - 200; страница пакета показывает README и Release Notes с новым текстом.
- [ ] **Samples - идеальная чистота (витрина)**: в `DotNetSolutionKit.Samples` только ветки семплов (`full`, `single`, `gateway`, `full-alt`, `full-dev`, `lifecycle`) - ни одной влитой фиче-ветки: `gh api repos/sawking-tech/DotNetSolutionKit.Samples/branches --paginate -q '.[].name'`.
- [ ] Установка по ID в отдельном каталоге шаблонов заменяет прошлую версию: `dotnet new install SawKing.DotsKit.Template::X.Y.0 --debug:custom-hive /c/t/hive-check` и `dotnet new list DotNetSolutionKit --debug:custom-hive /c/t/hive-check` - один шаблон.
- [ ] Samples: `gh workflow run regenerate.yml -R sawking-tech/DotNetSolutionKit.Samples --ref full`; ветки пересобраны из новой версии, их CI и отчёты зелёные, страница `dotskit.sawking.tech/samples.html` показывает новую версию.
- [ ] Сайт: `curl -s https://dotskit.sawking.tech/version.json` - новая версия; главная называет выпуск.

### Публикация сайта с `trunk` без релиза `master`

Если нужно обновить тексты сайта, документацию или статику превью до выпуска новой версии в `master`, деплой идёт вручную с `trunk`:

```bash
gh workflow run site.yml --ref trunk -f publish=true
```

- Обычный `promote.yml` (`dev -> trunk`) запускает `site.yml` без `publish=true` - только сборка и проверки, без выкладки.
- В окружении `github-pages` ветка `trunk` должна быть разрешена в `deployment-branch-policies`.
- `build-site.py` при сборке с `trunk` оставляет pre-release записи (с суффиксом через `-` и непустым `headline`) в `.releases__list` и `#release-notes` с чипсом `Preview (trunk)`, оставляя JSON-LD на последней релизной версии; в браузере `releases.js` также подтягивает живой `trunk/version.json`.
- При выпуске в `master` `promote.yml` публикует сайт с `master` автоматически, как раньше.

## 4. Публикация на nuget.org

С 2.8 ключа в секретах нет: release.yml получает ключ на час через Trusted Publishing (`NuGet/login`, профиль
`sawking.tech`) после проверок и до тега. Политика на nuget.org - профиль `sawking.tech`, Trusted Publishing:
репозиторий `sawking-tech/DotNetSolutionKit`, файл `release.yml`, без environment, `SawKing.*`. Обмен не прошёл -
релиз встаёт до тега: сверить политику (статус Active, имя файла), затем запустить `promote.yml` заново. Если
nuget.org не принимает токен запуска по метке (`pull_request_target`) - запустить `promote.yml` руками
(`workflow_dispatch`).

## Если что-то пошло не так

- Тег не на том коммите и релиз не начался: переместить тег нельзя (ruleset `release-tags-are-immutable`) - только новый номер. Защита от этого - пункты чеклиста ДО тега.
- GitHub-релиз создан, а push на nuget.org упал: перезапустить упавший прогон release.yml (`gh run rerun <id> --failed`); `--skip-duplicate` пропустит уже выложенное.
- Заметки к выпуску на nuget.org - текст версии из version.json (после правки package-page; до неё там была только ссылка на GitHub-релиз). Проверить `unzip -p <nupkg> '*.nuspec'`: в `<releaseNotes>` текст, не ссылка.

## Заметки к выпуску: формат и принципы

Заметки к выпуску и «что нового» - одно и то же (Володя 05.10): `releaseNotes` в `version.json`, из них
GitHub-релиз и nuget.org. Это не аудит и не лог - полный список изменений даёт `git log`.

- Читатель - тот, кто решает обновиться: техлид, архитектор, менеджер продукта. Общепринятые термины
  (API-шлюз, CORS, секреты) - можно; детали реализации (имена классов, заголовков, методов) - нет. Понятно
  не инженеру не значит «для дурака».
- Только существенное - то, что реально меняло номер версии. Остальное - бонус, его не перечисляют.
- Пункт - заголовок изменения, без деталей: «Improved the API gateway.» Детали - в коммитах и доке, шаги
  обновления - в upgrading; кому надо, раскопает.
- Каждый пункт - одна фраза о пользе для того, кто обновляется, с позитивом: что теперь есть или работает,
  а не что убрали или чинили.
- `headline` - главное в версии, одной фразой. `highlights` по весу: можно пять и шесть, но каждый пункт
  должен этого стоить (Володя 05.10: «в этом смысл»).
- У каждой версии рядом с английскими `headline` и `highlights` - русские в `ru`, столько же пунктов: их
  показывает блок «Что нового» на сайте, когда страница по-русски. Без `ru` русская страница молча покажет
  английский. GitHub-релиз и nuget.org берут только английские.
- Несовместимое изменение называется прямо, одним пунктом со ссылкой на раздел в
  `docs/getting-started/upgrading.md`; шаги обновления живут там, не в заметках.

Образец - лента release notes Anthropic (platform.claude.com/docs/en/release-notes): один-пять пунктов на
дату, пункт начинается с того, что пользователь теперь может или что для него изменилось, мелких исправлений
нет, у несовместимого - что делать.
