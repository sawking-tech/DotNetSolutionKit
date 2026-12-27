/* ==== THE SAMPLES PAGE =========================================================================
   Shows a repository of generated samples, one branch per sample: an explorer of the open sample's
   files in the panel, and on the sheet how its CI ran, day by day and release by release, or one file.

   Everything is read from raw.githubusercontent.com: the list of samples (SITE.samples.variants on the
   home branch), each branch's reports/<branch>/index.json and the reports it lists, and the files. The GitHub API
   would allow a visitor 60 requests an hour; raw files have no such limit.

   The address names what is open: #<branch> is a sample's overview, #<branch>/<path> one of its files,
   so either can be shared as a link.

   The page is one module: its names cannot meet those of panel.js, which shares the window. The blocks
   below go from the data to what draws it: settings, constants, strings, state, data, the copy in the
   browser, the panel, the grid of days, the card of a day, the overview, a file, the code theme,
   routing, the start. */

/* ==== SETTINGS AND HELPERS ==== */
const S_CFG = window.SITE.samples;
const SAMPLES_GH = `https://github.com/${S_CFG.repo}`;
const TEMPLATE_GH = window.SITE.repo.split("/blob/")[0];
const raw = (branch, path) =>
  `https://raw.githubusercontent.com/${S_CFG.repo}/${encodeURIComponent(branch)}/${path.split("/").map(encodeURIComponent).join("/")}`;

/* ==== CONSTANTS ====
   Every number the page decides by. Sizes and timings the stylesheet sets are read from it (cssMs), so
   the two cannot drift apart. */
const DAY_MS = 86400000, WEEK = 7, YEAR_DAYS = 365;
const ISO_DAY = "YYYY-MM-DD".length;
const GRID = {
  fadeDays: 30,        // a pass cools to blue and a failure darkens over this many quiet days
  pastWeeks: 52,       // a year back
  futureWeeks: 0,      // end the calendar strictly at today, no trailing future columns
  aheadInView: 0,      // scroll right to today on narrow screens
};
const CARD = {
  gap: 10,             // px between a day and its card
  margin: 8,           // px the card keeps from the edges of the window
  waitMs: 400,         // a hover card waits this long after the pointer leaves before it fades
};
// The samples change at most once a day, when they are regenerated; a copy younger than this is drawn without
// asking the network, an older one is drawn and checked behind it.
const HIGHLIGHT_MAX_CHARS = 300000;   // a larger file is shown plain: highlighting it holds up a phone
const HLJS = "https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.12.0";
const SPARK = { w: 100, h: 24, pad: 2 };
// the strokes of the frame, each the size of the value that will take its place
const FRAME = {
  about: "85%", origin: "3.5rem", runHead: "15rem", meter: "4.5rem",
  summary: ["9rem", "11rem", "7rem"],
  row: ["3rem", "3.5rem", "4.5rem", "3rem", "3rem", "1rem", "5.5rem"],
};

const el = (id) => document.getElementById(id);
const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
const safeDecode = (s) => { try { return decodeURIComponent(s); } catch { return s; } };
// Days are the reader's own, as on a GitHub profile: a run at 22:53 UTC is the next day in Omsk.
const pad2 = (n) => String(n).padStart(2, "0");
const localDay = (date) => `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())}`;
// the local day of a timestamp; a day key is already one
const day = (iso) => (iso.length === ISO_DAY ? iso : localDay(new Date(iso)));
const keyDate = (key) => { const [y, m, d] = key.split("-").map(Number); return new Date(y, m - 1, d); };
const daysBetween = (a, b) => Math.round((Date.parse(b) - Date.parse(a)) / DAY_MS);
const mondayIndex = (date) => (date.getDay() + WEEK - 1) % WEEK;   // Monday 0 ... Sunday 6
// a duration the stylesheet sets, in milliseconds
const cssMs = (node, prop) => parseFloat(getComputedStyle(node)[prop]) * 1000 || 0;

/* ==== STRINGS ====
   Both languages go into the node and the stylesheet shows one, as on the other pages. */
const T = (en, ru) => `<span lang="en">${en}</span><span lang="ru">${ru}</span>`;

// Russian picks one of three forms by the number: 1 день, 2 дня, 5 дней.
function plural(n, one, few, many) {
  const m10 = n % 10, m100 = n % 100;
  if (m10 === 1 && m100 !== 11) return one;
  if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
  return many;
}
const days = (n) => T(n === 1 ? "day" : "days", plural(n, "день", "дня", "дней"));

const ABOUT_RU = {
  single: "Один сервис с настройками по умолчанию: PostgreSQL, Hangfire, Docker Compose и GitHub Actions CI.",
  gateway: "Два сервиса за YARP API-шлюзом, который проверяет JWT-токен один раз и прокидывает пользователя дальше.",
  full: "Полный набор флагов (3 сервиса: Orders, Billing, Notifications): шина RabbitMQ с transactional outbox, Infisical, фича-флаги, API-diff, иерархия прав тенантов, S3-хранилище, ClickHouse, MongoDB и почта.",
  "full-alt": "Альтернативный стек (2 сервиса): SQL Server, xUnit, секреты из HashiCorp Vault, манифесты Kubernetes и журнал аудита поверх outbox.",
  "full-dev": "Конфигурация full, пересобираемая напрямую из ветки разработки dev при каждом изменении шаблона.",
  lifecycle: "Проверка обновлений на живом решении: ветка стартует с раннего релиза шаблона (ещё без dotskit), получает коммит с кодом команды в Orders, переходит под dotskit, обновляется до текущей версии и получает новый сервис и флаги. Каждый шаг идёт отдельным коммитом со сборкой и тестами - правки команды остаются на месте.",
};

const ABOUT_EN = {
  lifecycle: "Upgrade proof on a live solution: starts from an earlier template release (before dotskit), adds a team commit in Orders, adopts dotskit, upgrades to the current release, and adds a service and flags. Every step is a separate commit that builds and passes tests while keeping the team's code.",
};

const LIFECYCLE_CMDS = {
  en: [
    "# 1. Solution created on an older template release (without dotskit)",
    "dotnet new DotNetSolutionKit -N ST -P DotNetSolutionKit.Samples -S Orders --solution --github-cicd true --messaging rabbitmq:outbox --storage true",
    "dotnet new DotNetSolutionKit -N ST -P DotNetSolutionKit.Samples -S Billing --messaging rabbitmq:outbox --storage true",
    "# 2. Team commits custom code, then dotskit adopts and upgrades the solution to the new version (preserving team edits)",
    "dotskit init --template-version 3.0.0 --yes",
    "dotskit upgrade --all-at-once --yes",
    "# 3. Extend the upgraded solution with a new service and flags",
    "dotskit new -S Catalog --mongodb true --notify email --yes",
    "dotskit new -S Orders --clickhouse true --yes",
    "dotskit new -S Billing --feature-flags true --force --yes",
    "dotskit new -S Orders --code-style true --yes",
  ],
  ru: [
    "# 1. Исходное решение создано на более старом релизе шаблона (без dotskit)",
    "dotnet new DotNetSolutionKit -N ST -P DotNetSolutionKit.Samples -S Orders --solution --github-cicd true --messaging rabbitmq:outbox --storage true",
    "dotnet new DotNetSolutionKit -N ST -P DotNetSolutionKit.Samples -S Billing --messaging rabbitmq:outbox --storage true",
    "# 2. Команда коммитит свой код; dotskit берёт решение под контроль и обновляет до новой версии (сохраняя правки команды)",
    "dotskit init --template-version 3.0.0 --yes",
    "dotskit upgrade --all-at-once --yes",
    "# 3. Обновлённое решение расширяется новым сервисом и дополнительными флагами",
    "dotskit new -S Catalog --mongodb true --notify email --yes",
    "dotskit new -S Orders --clickhouse true --yes",
    "dotskit new -S Billing --feature-flags true --force --yes",
    "dotskit new -S Orders --code-style true --yes",
  ],
};

const visibleVariants = (list) => (Array.isArray(list) ? list.filter((v) => v && v.branch && v.branch !== "canary") : []);

function localizedAbout(variant) {
  if (!variant) return "";
  const en = ABOUT_EN[variant.branch] || variant.about;
  const ru = ABOUT_RU[variant.branch] || variant.about;
  return T(esc(en || ""), esc(ru || ""));
}

function generationCommands(variant) {
  const gens = variant?.generate;
  if (!Array.isArray(gens) || !gens.length) return [];
  const latest = gens[gens.length - 1];
  if (!Array.isArray(latest?.commands)) return [];
  return latest.commands.map((cmd) => (cmd.startsWith("dotskit ") ? cmd : `dotnet new DotNetSolutionKit ${cmd}`));
}

function formatShellLines(lines) {
  return lines.map((line) => {
    if (line.startsWith("#")) return `<span class="c">${esc(line)}</span>`;
    const m = line.match(/^((?:dotnet\s+new\s+\S+|dotskit\s+\S+))(.*)$/);
    return m ? `<b>${esc(m[1])}</b>${esc(m[2])}` : esc(line);
  }).join("\n");
}

function renderCommandsBlock(variant) {
  if (variant?.branch === "lifecycle") {
    return `<div class="sample-cmds"><p class="sample-cmds__label">${STR.lifecycleSteps}</p>`
      + `<pre lang="en"><code>${formatShellLines(LIFECYCLE_CMDS.en)}</code></pre>`
      + `<pre lang="ru"><code>${formatShellLines(LIFECYCLE_CMDS.ru)}</code></pre></div>`;
  }
  const cmds = generationCommands(variant);
  if (!cmds.length) return "";
  return `<div class="sample-cmds"><p class="sample-cmds__label">${STR.generatedWith}</p><pre><code>${formatShellLines(cmds)}</code></pre></div>`;
}

const STR = {
  failed: T("The samples did not load. They are on GitHub:", "Примеры не загрузились. Они есть на GitHub:"),
  fileFailed: T("This file did not load. Open it on GitHub:", "Файл не загрузился. Откройте его на GitHub:"),
  title: T("Generated samples", "Сгенерированные примеры"),
  intro: T(
    `Ready-to-run .NET 10 solutions generated by <a href="${TEMPLATE_GH}">DotNetSolutionKit</a> for different flag combinations (<a href="${SAMPLES_GH}">${S_CFG.repo.split("/")[1]}</a>). Pick a configuration below to browse its folder hierarchy, generation commands, and source files.`,
    `Готовые .NET 10 решения, сгенерированные шаблоном <a href="${TEMPLATE_GH}">DotNetSolutionKit</a> под разные сочетания флагов (репозиторий <a href="${SAMPLES_GH}">${S_CFG.repo.split("/")[1]}</a>). Выберите вариант ниже, чтобы посмотреть структуру папок, команды генерации и исходный код.`),
  openOnGitHub: T("Open on GitHub ↗", "Открыть на GitHub ↗"),
  generatedWith: T("Generation commands", "Команды генерации"),
  lifecycleSteps: T("Steps built and tested in this branch", "Шаги, проверенные сборкой и тестами в этой ветке"),
  filesTitle: T("Repository files", "Файлы и структура решения"),
  folderKind: T("folder", "папка"),
  fileKind: T("file", "файл"),
  filesCount: (n) => `${n} ${T(n === 1 ? "file" : "files", plural(n, "файл", "файла", "файлов"))}`,
  ciSection: T("CI verification", "Проверка в CI"),
  ciNote: T(
    "Every sample branch builds and runs integration tests in GitHub Actions. Vivid green is a fresh run; while the code stays unchanged, no rerun is needed and the cell gradually cools to blue.",
    "Каждая ветка примеров собирается и проходит интеграционные тесты в GitHub Actions. Ярко-зелёная клетка - свежий прогон; пока код не меняется, перезапуск не нужен, и клетка постепенно синеет."),
  days: T("CI of the branch by day", "CI ветки по дням"),
  streak: (n) => `${T("green for", "зелёная")} ${n} ${days(n)} ${T("in a row", "подряд")}`,
  sinceRun: (n) => n === 0 ? T("last run today", "последний прогон сегодня")
    : `${T("last run", "последний прогон")} ${n} ${days(n)} ${T("ago", "назад")}`,
  runsYear: (n) => `${n} ${T(n === 1 ? "run" : "runs", plural(n, "прогон", "прогона", "прогонов"))} ${T("in a year", "за год")}`,
  unchanged: (n) => n === 0 ? T("regenerated that day", "пересобрана в этот день")
    : `${n} ${days(n)} ${T("without changes", "без изменений")}`,
  noRunOk: T("CI green, no rerun needed", "CI зелёный, перезапуск не нужен"),
  noRunBad: T("CI red, no changes since", "CI красный, правок не было"),
  newRelease: T("regenerated from a new version", "пересобрана из новой версии"),
  run: T("run in Actions", "прогон в Actions"),
  passed: T("passed", "прошёл"),
  failedRun: T("failed", "упал"),
  from: T("generated from", "собрана из"),
  lastRun: T("Last run", "Последний прогон"),
  coverageTitle: T("Coverage", "Покрытие"),
  testsTitle: T("Tests", "Тесты"),
  linesTitle: T("Line coverage", "Покрытие строк"),
  branchesTitle: T("Branch coverage", "Покрытие ветвей"),
  of: T("of", "из"),
  allPassed: T("100% passed · 0 failed", "100 % прошли · 0 упало"),
  failedTests: (n) => `${n} ${T("failed", plural(n, "упал", "упали", "упало"))}`,
  sincePrevious: "since the previous release / к прошлому релизу",
  releases: T("By release", "По релизам"),
  release: T("Generated from", "Собрана из"),
  runs: T("Runs", "Прогонов"),
  result: T("Result", "Итог"),
  tests: T("Tests", "Тесты"),
  lines: T("Lines", "Строки"),
  branches: T("Branches", "Ветви"),
  date: T("Date", "Дата"),
  noReports: T("No CI reports in this branch yet.", "В этой ветке ещё нет отчётов CI."),
  onGitHub: T("on GitHub", "на GitHub"),
  rawFile: T("raw", "исходный текст"),
  back: T("Back to the branch", "К ветке"),
  up: T("up", "выше"),
};

/* ==== FORMATS AND SMALL MARKUP ====
   Numbers, dates and durations are written in each language's own way: 63.6% and 63,6 %. */
const fmtPct = (v) => (v == null ? "-" : T(`${v}%`, `${String(v).replace(".", ",")} %`));
const fmtDelta = (d) => {
  const n = Math.round(d * 10) / 10;
  const sign = n > 0 ? "+" : n < 0 ? "−" : "±";
  const abs = Math.abs(n);
  return T(`${sign}${abs}`, `${sign}${String(abs).replace(".", ",")}`);
};
const fmtDate = (iso) => {
  const d = iso.length === ISO_DAY ? keyDate(iso) : new Date(iso);
  const o = { day: "numeric", month: "short", year: "numeric" };
  return T(d.toLocaleDateString("en-GB", o), d.toLocaleDateString("ru-RU", o).replace(" г.", ""));
};
const fmtDuration = (s) => {
  const m = Math.floor(s / 60), r = s % 60;
  return m ? T(`${m} min ${r} s`, `${m} мин ${r} с`) : T(`${r} s`, `${r} с`);
};

// a release links to its page, a commit of the template's master to the commit, a version a commit
// works toward - 2.10.0-rc between releases - is plain text: no page names it yet
const versionLink = (version) => /^v\d/.test(version)
  ? `<a href="${TEMPLATE_GH}/releases/tag/${esc(version)}">${esc(version)}</a>`
  : /^[0-9a-f]{7,40}$/.test(version)
    ? `<a href="${TEMPLATE_GH}/commit/${esc(version)}">${esc(version.slice(0, 7))}</a>`
    : esc(version);
const result = (run) => `<span class="result ${run.conclusion === "success" ? "ok" : "bad"}">${run.conclusion === "success" ? STR.passed : STR.failedRun}</span>`;
// a stroke the size of a value that is not here yet, inside the element that will hold it
const ph = (w) => `<i class="sk sk-t" style="width:${w}"></i>`;

/* ==== STATE ====
   What the page knows and what it shows: the samples, the loaded branches by name, the open branch, the
   folder in the explorer, the open file, and the cells of the grid on the sheet. */
const state = { variants: [], data: new Map(), branch: null, dir: "", file: null, days: [], filled: new Set() };

/* ==== DATA ====
   The list of samples first, then the open branch, then the others: the sheet needs one branch, the
   panel's dots need all of them. A branch asked for before it is here waits for its own load only. */
async function getJson(url) {
  // revalidated every time: a branch changes on GitHub without this page changing
  const response = await fetch(url, { cache: "no-cache" });
  if (!response.ok) {
    const err = new Error(`${response.status} ${url}`);
    err.status = response.status;
    throw err;
  }
  return response.json();
}

const lastRun = (report) => report.runs[report.runs.length - 1];

async function loadBranch(variant) {
  const out = { variant, reports: [], files: [], complete: true };
  if (!variant?.branch) return out;
  try {
    // each branch keeps its reports in a folder of its own name, so merged branches keep both
    const dir = `reports/${variant.branch}`;
    const index = await getJson(raw(variant.branch, `${dir}/index.json`));
    let missed = false;
    const loaded = await Promise.all(index.map((entry) =>
      getJson(raw(variant.branch, `${dir}/${entry.file}`)).catch(() => { missed = true; return null; })));
    out.reports = loaded.filter(Boolean);
    out.complete = !missed;
    // the newest report lists the files the branch has now
    out.reports.sort((a, b) => lastRun(b).started.localeCompare(lastRun(a).started));
    out.files = out.reports[0]?.files ?? [];
  } catch (err) {
    // 404 means a branch has no reports yet; any other error marks the snapshot incomplete so cache is kept.
    out.complete = err?.status === 404;
  }
  return out;
}

const loading = new Map();
function ensureBranch(name) {
  if (!loading.has(name)) {
    const variant = state.variants.find((v) => v.branch === name);
    if (!variant) return Promise.resolve({ variant: { branch: name, about: "" }, reports: [], files: [], complete: false });
    loading.set(name, loadBranch(variant).then((branch) => { state.data.set(name, branch); return branch; }));
  }
  return loading.get(name);
}

async function loadVariants() {
  state.variants = visibleVariants(await getJson(raw(S_CFG.home, S_CFG.variants)));
}

/* ==== THE COPY IN THE BROWSER ====
   The samples and their reports as last loaded, under the site's own key. Storage can be missing or
   refused (a private window, blocked site data); then the page simply loads as it would the first time. */
const CACHE_KEY = `${(window.SITE && SITE.key) || "site"}.samples`;

function readCache() {
  try {
    const copy = JSON.parse(localStorage.getItem(CACHE_KEY));
    return copy && Array.isArray(copy.variants) && copy.branches ? copy : null;
  } catch { return null; }
}

function writeCache(copy) {
  try { localStorage.setItem(CACHE_KEY, JSON.stringify(copy)); } catch { /* full or refused */ }
}
// the copy of what is on the page now
function currentCopy() {
  return { at: Date.now(), variants: state.variants, branches: Object.fromEntries([...state.data].map(([name, b]) => [name, b.reports])) };
}

// The copy becomes the page's state; its days are marked filled, so a refresh draws them without the wave.
function useCache(copy) {
  state.variants = visibleVariants(copy.variants);
  for (const variant of state.variants) {
    const reports = copy.branches[variant.branch];
    if (!reports) continue;
    state.data.set(variant.branch, { variant, reports, files: reports[0]?.files ?? [] });
    loading.set(variant.branch, Promise.resolve(state.data.get(variant.branch)));
    state.filled.add(variant.branch);
  }
}

// What the network has now, as a copy of the same shape, preserving cached branches on partial failures.
async function fetchCopy(fallback) {
  const variants = visibleVariants(await getJson(raw(S_CFG.home, S_CFG.variants)));
  const loaded = await Promise.all(variants.map(loadBranch));
  let complete = true;
  const branches = {};
  for (const b of loaded) {
    const name = b.variant.branch;
    if (b.complete) {
      branches[name] = b.reports;
    } else {
      complete = false;
      branches[name] = fallback?.branches?.[name] ?? b.reports;
    }
  }
  return { at: Date.now(), variants, branches, complete };
}
const sameData = (a, b) => JSON.stringify([a.variants, a.branches]) === JSON.stringify([b.variants, b.branches]);

/* How far a day has cooled from its run, 0 to 1, by the days since the run.
   A day with an actual passing run stays vivid green (0). Quiet days immediately step toward
   blue (0.30 on day 1) and keep cooling into full blue by day 30 so fresh runs always stand out. */
function fadeOf(ok, age) {
  if (age <= 0) return 0;
  if (!ok) return Math.min(age / GRID.fadeDays, 1);
  return Math.min(1, 0.30 + 0.70 * Math.sqrt((age - 1) / Math.max(1, GRID.fadeDays - 1)));
}

// The dot has the colour today's cell of the sample's grid has: its last result, faded by the days since.
function resultDot(run) {
  const ok = run.conclusion === "success";
  const fade = fadeOf(ok, daysBetween(day(run.started), localDay(new Date())));
  return `<i class="dot ${ok ? "ok" : "bad"}" style="--fade:${(fade * 100).toFixed(0)}%"></i>`;
}

/* ==== THE PANEL: SAMPLES ====
   The list of samples, each with the result of its last run as a dot, or a turning ring while it loads. */
function renderBranches() {
  el("branches").innerHTML = state.variants.map(({ branch }) => {
    const last = state.data.get(branch)?.reports[0];
    const run = last && lastRun(last);
    // a sample still loading shows a ring of the same size, so the names do not move when it comes
    const mark = !state.data.has(branch) ? `<i class="dot wait"></i>` : run ? resultDot(run) : `<i class="dot none"></i>`;
    const current = branch === state.branch ? ' aria-current="page"' : "";
    return `<li><a href="#${esc(branch)}"${current}>${mark}${esc(branch)}</a></li>`;
  }).join("");
}

/* ==== THE PANEL: THE EXPLORER ====
   One folder at a time, as a file manager on a phone shows it: the path on top, then its folders and
   files. Folders change only the panel; a file is a page with an address. */

// the entries of one folder: its folders first, then its files, each sorted by name
function entriesOf(files, dir) {
  const prefix = dir ? dir + "/" : "";
  const folders = new Set(), names = [];
  for (const path of files) {
    if (!path.startsWith(prefix)) continue;
    const rest = path.slice(prefix.length);
    const slash = rest.indexOf("/");
    if (slash >= 0) folders.add(rest.slice(0, slash));
    else names.push(rest);
  }
  const byName = (a, b) => a.localeCompare(b, "en", { sensitivity: "base" });
  return { folders: [...folders].sort(byName), files: names.sort(byName) };
}

// In the path, a folder named after the one it sits in plus a suffix, as projects in a .NET solution are
// (Demo.Orders / Demo.Orders.Tests), is shown as "…" and the suffix; the full name stays in the title.
// The list of a folder keeps full names: there the suffixes alone would all read the same.
function shortName(name, parent) {
  return parent && name.startsWith(parent + ".") && name.length > parent.length + 1 ? "…" + name.slice(parent.length) : name;
}

// the path in one line, scrolled to its end, the folder itself; the start is a swipe away
function renderCrumbs(parts) {
  const crumbs = el("crumbs");
  const crumb = (label, dir, cls = "", full = label) =>
    `<button type="button" class="${cls}" data-dir="${esc(dir)}" title="${esc(full)}">${esc(label)}</button>`;
  const items = [crumb(state.branch, "", "root")].concat(parts.map((part, i) =>
    crumb(shortName(part, parts[i - 1]), parts.slice(0, i + 1).join("/"), i === parts.length - 1 ? "here" : "", part)));
  crumbs.innerHTML = items.join('<span class="sep">/</span>');
  crumbs.scrollLeft = crumbs.scrollWidth;
  crumbs.classList.toggle("cut", crumbs.scrollWidth > crumbs.clientWidth);
}

function renderExplorer() {
  const branch = state.data.get(state.branch);
  const list = el("files");
  if (!branch || !branch.files.length) {
    el("crumbs").innerHTML = "";
    list.innerHTML = branch ? `<li class="state">${STR.noReports}</li>` : "";
    return;
  }
  const parts = state.dir ? state.dir.split("/") : [];
  renderCrumbs(parts);
  const { folders, files } = entriesOf(branch.files, state.dir);
  const prefix = state.dir ? state.dir + "/" : "";
  const up = state.dir
    ? [`<li><button type="button" class="dir up" data-dir="${esc(parts.slice(0, -1).join("/"))}">..<span class="hint">${STR.up}</span></button></li>`]
    : [];
  list.innerHTML = up.concat(
    folders.map((name) => `<li><button type="button" class="dir" data-dir="${esc(prefix + name)}">${esc(name)}/</button></li>`),
    files.map((name) => {
      const path = prefix + name;
      const current = path === state.file ? ' aria-current="page"' : "";
      return `<li><a class="file" href="#${esc(state.branch)}/${esc(path)}"${current}>${esc(name)}</a></li>`;
    }),
  ).join("");
}

function setDir(nextDir) {
  state.dir = nextDir;
  renderExplorer();
  const inlineTree = document.getElementById("inline-tree");
  if (inlineTree) inlineTree.outerHTML = renderInlineTree(state.data.get(state.branch));
}

el("explorer").addEventListener("click", (event) => {
  const button = event.target.closest("button[data-dir]");
  if (!button) return;
  setDir(button.dataset.dir);
  el("files").querySelector("button, a")?.focus();
});

el("doc").addEventListener("click", (event) => {
  const button = event.target.closest("#inline-tree button[data-dir]");
  if (!button) return;
  setDir(button.dataset.dir);
});

/* ==== THE GRID OF DAYS: THE MODEL ====
   The year of the open branch, a column per week, like the contribution grid of a GitHub profile,
   running on past today into weeks that fade out. A day keeps the branch's last result: a pass turns to
   ice a step every two days and a failure rots to dark red, over 30 days without a run (fadeOf), so a
   branch nobody regenerates, or one left broken, shows as one. This block only counts; the next one
   draws. */
function dayCells(branch) {
  const runs = [];
  for (const report of branch?.reports ?? []) for (const run of report.runs) runs.push({ ...run, version: report.version });
  runs.sort((a, b) => a.started.localeCompare(b.started));
  // the day a version first ran is the day the branch was regenerated from it
  const since = new Map();
  for (const run of runs) if (!since.has(run.version)) since.set(run.version, day(run.started));

  const today = new Date(); today.setHours(0, 0, 0, 0);
  const todayKey = localDay(today);
  const start = new Date(today); start.setDate(start.getDate() - WEEK * GRID.pastWeeks - mondayIndex(today));
  const end = new Date(today); end.setDate(end.getDate() + WEEK * GRID.futureWeeks);
  const cells = [];
  let last = null, lastCi = null, i = 0, n = 0;
  for (let d = new Date(start); d <= end; d.setDate(d.getDate() + 1), n++) {
    const key = localDay(d);
    const cell = { key, week: Math.floor(n / WEEK), weekday: n % WEEK };
    if (key > todayKey) break;
    const ran = [];
    while (i < runs.length && day(runs[i].started) <= key) {
      last = runs[i];
      // the last CI up to the day: the numbers the card shows when the day's own last record is a
      // rebuild or a scan without tests
      if (last.workflow === "CI") lastCi = last;
      if (day(runs[i].started) === key) ran.push(runs[i]);
      i++;
    }
    if (!last) { cells.push({ ...cell, empty: true }); continue; }
    cells.push({
      ...cell, run: last, ci: lastCi, ran, today: key === todayKey,
      ok: last.conclusion === "success",
      age: daysBetween(day(last.started), key),
      unchanged: daysBetween(since.get(last.version), key),
      release: since.get(last.version) === key,
    });
  }
  return { cells, runs, todayKey };
}

// over the grid: how long the branch has been green, when it last ran, how often
function daysSummary({ cells, runs, todayKey }) {
  const past = cells.filter((c) => !c.future && !c.empty);
  let streak = 0;
  for (let k = past.length - 1; k >= 0 && past[k].ok; k--) streak++;
  const yearAgo = keyDate(todayKey); yearAgo.setDate(yearAgo.getDate() - YEAR_DAYS);
  const yearAgoKey = localDay(yearAgo);
  const inYear = runs.filter((r) => day(r.started) >= yearAgoKey).length;
  const lastAge = past.length ? past[past.length - 1].age : 0;
  return [streak ? STR.streak(streak) : "", STR.sinceRun(lastAge), STR.runsYear(inYear)].filter(Boolean);
}

/* ==== THE GRID OF DAYS: THE MARKUP ====
   Row 1 holds the months, column 1 the weekdays. A day with a run behind it is a button: hovering shows
   its card, a click or a tap pins it. Without data every past day is empty, so the grid stands at once. */
const MONTHS = [["Jan", "янв"], ["Feb", "фев"], ["Mar", "мар"], ["Apr", "апр"], ["May", "май"], ["Jun", "июн"],
  ["Jul", "июл"], ["Aug", "авг"], ["Sep", "сен"], ["Oct", "окт"], ["Nov", "ноя"], ["Dec", "дек"]];
const WEEKDAYS = [["Mon", "пн"], null, ["Wed", "ср"], null, ["Fri", "пт"], null, ["Sun", "вс"]];

function gridLabels(cells) {
  const labels = [];
  let month = -1;
  let lastWeek = -10;
  // a month is named over its first whole week, skipping a 1-2 week stub that would collide with the next month
  for (const c of cells) {
    if (c.weekday !== 0) continue;
    const m = Number(c.key.slice(5, 7)) - 1;
    if (m !== month) {
      if (c.week - lastWeek >= 3) {
        labels.push(`<span class="m" style="grid-column:${c.week + 2}">${T(...MONTHS[m])}</span>`);
        lastWeek = c.week;
      }
      month = m;
    }
  }
  WEEKDAYS.forEach((name, w) => { if (name) labels.push(`<span class="w" style="grid-row:${w + 2}">${T(...name)}</span>`); });
  return labels.join("");
}

function dayCell(c, idx) {
  const place = `grid-column:${c.week + 2};grid-row:${c.weekday + 2};--n:${c.week}`;
  if (c.future) return `<i class="day future" style="${place};--far:${Math.min(c.future / (WEEK * GRID.futureWeeks), 1).toFixed(2)}"></i>`;
  if (c.empty) return `<i class="day empty" style="${place}"></i>`;
  const fade = fadeOf(c.ok, c.age);
  const cls = ["day", c.ok ? "ok" : "bad", c.ran.length ? "ran" : "quiet-day", c.today ? "today" : ""].filter(Boolean).join(" ");
  return `<button type="button" class="${cls}" style="${place};--fade:${(fade * 100).toFixed(0)}%" data-i="${idx}" aria-label="${c.key}"></button>`;
}

// The colours of a sample's days come in as a wave the first time its data is drawn; the cells keep their
// size and place, only their colour changes. Drawn again, the grid stands still.
function renderDays(branch) {
  const grid = dayCells(branch);
  state.days = grid.cells;
  const name = branch?.variant.branch;
  const fill = name && grid.runs.length && !state.filled.has(name);
  if (fill) state.filled.add(name);
  const summary = grid.runs.length ? daysSummary(grid) : FRAME.summary.map(ph);
  const weeks = grid.cells[grid.cells.length - 1].week + 1;
  return `<h3>${STR.days}</h3>
    <p class="days-summary">${summary.map((s) => `<span>${s}</span>`).join("")}</p>
    <div class="days-scroll"><div class="days-wrap">
      <div class="days${fill ? " fill" : ""}" style="--weeks:${weeks}">${gridLabels(grid.cells)}${grid.cells.map(dayCell).join("")}</div>
    </div></div>`;
}

// The grid opens with today in view and a few weeks ahead, when it is wider than the screen; a week's
// width is the cell and the gap the stylesheet gives the grid.
function scrollDaysToToday(root) {
  const box = root.querySelector(".days-scroll"), today = root.querySelector(".day.today");
  if (!box || !today) return;
  const week = today.offsetWidth + parseFloat(getComputedStyle(today.parentElement).columnGap);
  box.scrollLeft = Math.max(0, today.offsetLeft - box.clientWidth + GRID.aheadInView * week);
}

/* ==== THE CARD OF A DAY ====
   What ran that day, or the run the day still shows, with how long the branch has stood on its version
   and since its last run. The card lives over the whole page, not inside the grid's scrolling box, which
   would clip it. Hovering shows it; a card shown by hovering waits a moment after the pointer leaves and
   then fades, so the pointer can reach it; reaching it, clicking or tapping a day pins it. */
function dayCard(c) {
  const r = c.run;
  const head = c.ran.length
    ? `<b class="result ${c.ok ? "ok" : "bad"}">${c.ok ? STR.passed : STR.failedRun}</b>`
    : `<b class="quiet">${c.ok ? STR.noRunOk : STR.noRunBad}</b>`;
  // the day the file's last record is a failed Regenerate behind a passed CI, the card speaks for the
  // CI: the grid's colour keeps the failure, the numbers keep the CI's
  const shown = r.tests ? r : c.ci;
  const tests = shown?.tests ? `${shown.tests.passed} ${STR.of} ${shown.tests.total}` : "-";
  return `<div class="dc-date">${fmtDate(c.key)}</div>
    <div class="dc-head">${head}</div>
    <dl>
      <dt>${STR.from}</dt><dd>${versionLink(r.version)}${c.release ? ` <span class="dc-new">${STR.newRelease}</span>` : ""}</dd>
      <dt>${STR.testsTitle}</dt><dd>${tests}</dd>
      <dt>${STR.linesTitle}</dt><dd>${fmtPct(shown?.coverage?.line)}</dd>
      <dt>${STR.branchesTitle}</dt><dd>${fmtPct(shown?.coverage?.branch)}</dd>
    </dl>
    <div class="dc-ages"><span>${STR.unchanged(c.unchanged)}</span><span>${STR.sinceRun(c.age)}</span></div>
    <a class="dc-run" href="${esc(r.url)}">${STR.run} · ${fmtDate(r.started)} · ${fmtDuration(r.seconds)}</a>`;
}

const card = document.createElement("div");
card.className = "day-card";
card.hidden = true;
document.body.append(card);

let pinned = null, leaving = 0;

// over the day, kept inside the window; under the day when there is no room above
function placeCard(button) {
  const at = button.getBoundingClientRect(), w = card.offsetWidth, h = card.offsetHeight;
  const vw = document.documentElement.clientWidth, vh = innerHeight;
  const above = at.top - h - CARD.gap;
  card.style.left = Math.max(CARD.margin, Math.min(at.left + at.width / 2 - w / 2, vw - w - CARD.margin)) + "px";
  card.style.top = (above >= CARD.margin ? above : Math.min(at.bottom + CARD.gap, vh - h - CARD.margin)) + "px";
}

function showCard(button, pin) {
  keepCard();
  const c = state.days[Number(button.dataset.i)];
  card.innerHTML = dayCard(c);
  card.hidden = false;
  card.classList.toggle("pinned", pin);
  for (const b of document.querySelectorAll(".day.on")) b.classList.remove("on");
  button.classList.add("on");
  placeCard(button);
  if (pin) {
    pinned = button;
    if (c.release) markRelease(c.run.version);
  }
}

function hideCard() {
  clearTimeout(leaving);
  card.classList.remove("fading");
  card.hidden = true;
  pinned = null;
  for (const b of document.querySelectorAll(".day.on")) b.classList.remove("on");
}

function keepCard() {
  clearTimeout(leaving);
  card.classList.remove("fading");
}

function leaveCard() {
  if (pinned) return;
  clearTimeout(leaving);
  leaving = setTimeout(() => {
    card.classList.add("fading");
    leaving = setTimeout(hideCard, cssMs(card, "transitionDuration"));
  }, CARD.waitMs);
}

// a day the branch was regenerated on turns the window of releases to its version and lights its row
function markRelease(version) {
  const key = version.replace(/^v/, "");
  const item = document.querySelector(`#doc .releases__item[data-version="${CSS.escape(key)}"]`);
  if (!item || !releaseView) return;
  releaseView.to(item, true);
  const row = item.querySelector("tbody tr");
  if (!row) return;
  row.classList.remove("lit"); void row.offsetWidth; row.classList.add("lit");
}

const HOVER = matchMedia("(hover: hover)");
const dayOf = (event) => event.target.closest?.(".days button.day");
// reaching the card pins it: selecting and copying from it must not close it
card.addEventListener("pointerenter", () => {
  keepCard();
  if (!pinned) { pinned = document.querySelector(".days .day.on"); card.classList.add("pinned"); }
});
card.addEventListener("pointerleave", leaveCard);
el("doc").addEventListener("pointerover", (event) => {
  const button = dayOf(event);
  if (button && HOVER.matches && !pinned) showCard(button, false);
});
el("doc").addEventListener("pointerout", (event) => {
  const button = dayOf(event);
  if (button && !pinned && !button.contains(event.relatedTarget) && !card.contains(event.relatedTarget)) leaveCard();
});
document.addEventListener("click", (event) => {
  const button = dayOf(event);
  if (button) { if (pinned === button) hideCard(); else showCard(button, true); return; }
  if (pinned && !card.contains(event.target)) hideCard();
});
addEventListener("keydown", (event) => { if (event.key === "Escape") hideCard(); });
// a pinned card follows its day as the page or the grid scrolls; a hover card just goes
addEventListener("scroll", () => { if (pinned) placeCard(pinned); else if (!card.hidden) hideCard(); }, { capture: true, passive: true });
addEventListener("resize", () => { if (pinned) placeCard(pinned); });

/* ==== THE OVERVIEW: THE FRAME ====
   The overview of a sample before its data: its own headings, the empty grid, the measures with their
   titles and the window of releases with its head. The values are strokes until they come, so nothing
   moves when they do. */
const ICO_DIR = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"><path d="M1.8 4.2A1.2 1.2 0 0 1 3 3h3l1.4 1.5H13A1.2 1.2 0 0 1 14.2 5.7v6.1A1.2 1.2 0 0 1 13 13H3a1.2 1.2 0 0 1-1.2-1.2z"/></svg>';
const ICO_FILE = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round"><path d="M4 2.2h5.2L12.5 5.5v8.3H4z"/><path d="M9.2 2.2v3.3h3.3"/></svg>';
const ICO_UP = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><path d="M11 11V7.5a2 2 0 0 0-2-2H4.2"/><path d="M6.8 3 4.2 5.5 6.8 8"/></svg>';
function renderBranchTabs() {
  if (!state.variants.length) return "";
  return `<nav class="sample-tabs" aria-label="Sample configurations">${state.variants.map(({ branch }) => {
    const last = state.data.get(branch)?.reports[0];
    const run = last && lastRun(last);
    const mark = !state.data.has(branch) ? `<i class="dot wait"></i>` : run ? resultDot(run) : `<i class="dot none"></i>`;
    const current = branch === state.branch ? ' aria-current="page"' : "";
    return `<a class="sample-tab" href="#${esc(branch)}"${current}>${mark}${esc(branch)}</a>`;
  }).join("")}</nav>`;
}

function renderInlineTree(branch) {
  const name = branch?.variant?.branch || state.branch;
  if (!branch || !branch.files.length) {
    return `<div id="inline-tree" class="sample-tree"><div class="sample-tree__head"><span class="sample-tree__crumbs">${esc(name)}</span></div><ul class="sample-tree__list"><li class="sample-tree__row state">${branch ? STR.noReports : ph("45%")}</li></ul></div>`;
  }
  const parts = state.dir ? state.dir.split("/") : [];
  const crumbs = [`<button type="button" class="${parts.length ? "" : "here"}" data-dir="">${esc(name)}</button>`]
    .concat(parts.map((part, i) => {
      const dir = parts.slice(0, i + 1).join("/");
      const cls = i === parts.length - 1 ? "here" : "";
      return `<button type="button" class="${cls}" data-dir="${esc(dir)}">${esc(part)}</button>`;
    }))
    .join('<span class="sep">/</span>');
  const { folders, files } = entriesOf(branch.files, state.dir);
  const prefix = state.dir ? state.dir + "/" : "";
  const up = state.dir
    ? [`<li><button type="button" class="sample-tree__row sample-tree__row--up" data-dir="${esc(parts.slice(0, -1).join("/"))}"><span class="sample-tree__ico" aria-hidden="true">${ICO_UP}</span><span class="sample-tree__name">..</span><span class="sample-tree__kind">${STR.up}</span></button></li>`]
    : [];
  const rows = up.concat(
    folders.map((folder) => `<li><button type="button" class="sample-tree__row" data-dir="${esc(prefix + folder)}"><span class="sample-tree__ico sample-tree__ico--dir" aria-hidden="true">${ICO_DIR}</span><span class="sample-tree__name">${esc(folder)}/</span><span class="sample-tree__kind">${STR.folderKind}</span></button></li>`),
    files.map((file) => `<li><a class="sample-tree__row" href="#${esc(name)}/${esc(prefix + file)}"><span class="sample-tree__ico" aria-hidden="true">${ICO_FILE}</span><span class="sample-tree__name">${esc(file)}</span><span class="sample-tree__kind">${STR.fileKind}</span></a></li>`),
  );
  return `<div id="inline-tree" class="sample-tree">
    <div class="sample-tree__head">
      <div class="sample-tree__crumbs">${crumbs}</div>
      <span class="sample-tree__count">${STR.filesCount(branch.files.length)}</span>
    </div>
    <ul class="sample-tree__list">${rows.join("")}</ul>
  </div>`;
}

function renderSampleHero(variant, versionHtml) {
  const name = variant?.branch || state.branch;
  const aboutHtml = variant ? localizedAbout(variant) : ph(FRAME.about);
  const cmdsHtml = renderCommandsBlock(variant);
  return `<section class="sample-hero">
    <div class="sample-hero__top">
      <h2 id="branch">${esc(name)}</h2>
      ${versionHtml ? `<span class="sample-hero__badge">${STR.from} ${versionHtml}</span>` : ""}
      <div class="sample-hero__actions">
        <a class="sample-btn" href="${SAMPLES_GH}/tree/${esc(name)}" target="_blank" rel="noopener">${STR.openOnGitHub}</a>
      </div>
    </div>
    <p class="sample-hero__about">${aboutHtml}</p>
    ${cmdsHtml}
  </section>`;
}

function renderFrame(name) {
  const meterFrame = (title) => `<div class="meter"><div class="meter-title">${title}</div>
    <div class="meter-value">${ph(FRAME.meter)}</div><div class="meter-bar"></div></div>`;
  const variant = state.variants.find((v) => v.branch === name);
  return `${renderBranchTabs()}
    ${renderSampleHero(variant || { branch: name, about: "" }, ph(FRAME.origin))}
    <h3>${STR.filesTitle}</h3>
    ${renderInlineTree(null)}
    <div class="sample-ci-section">
      <h2>${STR.ciSection}</h2>
      <p class="sample-ci-note">${STR.ciNote}</p>
      <div class="sample-ci-grid">
        <div class="ci-days">${renderDays(null)}</div>
        <div class="ci-run">
          <div class="ci-run__meta">
            <h3>${STR.lastRun}</h3>
            <div class="run-head">${ph(FRAME.runHead)}</div>
            <span class="run-link">${ph(FRAME.origin)}</span>
          </div>
          ${meterFrame(STR.testsTitle)}
        </div>
        <div class="ci-releases">
          ${releaseWindow(`<table class="releases__item"><tbody><tr>${FRAME.row.map((w) => `<td>${ph(w)}</td>`).join("")}</tr></tbody></table>`)}
        </div>
        <div class="ci-coverage">
          <h3 class="ci-coverage__title">${STR.coverageTitle}</h3>
          <div class="ci-coverage__cards">${meterFrame(STR.linesTitle)}${meterFrame(STR.branchesTitle)}</div>
        </div>
      </div>
    </div>`;
}

/* ==== THE OVERVIEW: THE MEASURES ====
   One measure of the last run: its title over the value, a bar, the change since the previous release
   and, once there are two releases, a line of the value across them. */
function sparkline(values) {
  const v = values.filter((x) => x != null);
  if (v.length < 2) return "";
  const lo = Math.min(...v), hi = Math.max(...v), span = hi - lo || 1;
  const top = SPARK.pad, bottom = SPARK.h - SPARK.pad;
  const pts = v.map((x, k) => `${(k / (v.length - 1) * SPARK.w).toFixed(1)},${(bottom - (x - lo) / span * (bottom - top)).toFixed(1)}`).join(" ");
  return `<svg class="spark" viewBox="0 0 ${SPARK.w} ${SPARK.h}" preserveAspectRatio="none" aria-hidden="true"><polyline points="${pts}"/></svg>`;
}

function meter(title, value, share, delta, history, failed = 0, sub = "", okBar = false) {
  const bar = failed
    ? `<i class="ok" style="width:${(share * 100).toFixed(1)}%"></i><i class="bad" style="width:${(failed * 100).toFixed(1)}%"></i>`
    : `<i class="${okBar ? "ok" : "fill"}" style="width:${(share * 100).toFixed(1)}%"></i>`;
  const change = delta == null ? "" : `<span class="delta ${delta > 0 ? "up" : delta < 0 ? "down" : ""}" title="${STR.sincePrevious}">${fmtDelta(delta)}</span>`;
  const foot = history.length >= 2 ? sparkline(history) : sub ? `<div class="meter-sub">${sub}</div>` : "";
  return `<div class="meter"><div class="meter-title">${title}</div>
    <div class="meter-value">${value}${change}</div>
    <div class="meter-bar">${bar}</div>${foot}</div>`;
}

function buildMeters(reports) {
  const run = lastRun(reports[0]), before = reports[1] && lastRun(reports[1]);
  const history = [...reports].reverse().map(lastRun);
  const delta = (pick) => (before && pick(run) != null && pick(before) != null ? pick(run) - pick(before) : null);
  // a failed Regenerate or Secret scan of old reports has no tests or coverage, only its red conclusion
  const t = run.tests ?? { passed: 0, total: 0, failed: 0 };
  const tests = `${t.passed} <small>${STR.of} ${t.total}</small>${t.failed ? ` <small class="bad">${STR.failedTests(t.failed)}</small>` : ""}`;
  const testSub = t.total ? (t.failed ? STR.failedTests(t.failed) : STR.allPassed) : "";
  return {
    testsCard: meter(STR.testsTitle, tests, t.total ? t.passed / t.total : 0, null, [], t.total ? t.failed / t.total : 0, testSub, t.total > 0 && !t.failed),
    linesCard: meter(STR.linesTitle, fmtPct(run.coverage?.line), (run.coverage?.line ?? 0) / 100, delta((r) => r.coverage?.line), history.map((r) => r.coverage?.line)),
    branchesCard: meter(STR.branchesTitle, fmtPct(run.coverage?.branch), (run.coverage?.branch ?? 0) / 100, delta((r) => r.coverage?.branch), history.map((r) => r.coverage?.branch)),
  };
}

/* ==== THE OVERVIEW: THE WINDOW OF RELEASES ====
   The same window the home page keeps its release notes in (site/version-window.js): a version at the
   top, the next one blurred at the edge, the buttons step one version, the fields move the window to
   a key that exists. Here a version is a row of the sheet - generated from, result, tests, lines,
   branches, runs, last run - with the head of the columns over it, so the version in focus labels
   itself. Keys are the versions of the template's reports: "v2.9.0", a commit of master (a hash),
   "2.10.0-rc" between releases. Two fields share the one mask, each for its alphabet: the version
   field takes the numeric form, without the "v"; beside it the commit field takes a hash part by
   part, for the branches a commit works toward (full-dev, the lifecycle of a tag branch). A row is
   of one kind, so while nothing is typed the field of the top row's kind holds its key and the
   other stands empty. */
const releaseColumns = () => [STR.release, STR.result, STR.tests, STR.lines, STR.branches, STR.runs, STR.date];
// a report key of a commit the template was built from, as resolved from a tag by the samples' report
const SHA_KEY = /^[0-9a-f]{7,40}$/;

function releaseWindow(body, hashes = null) {
  const commit = hashes ? `
    <div class="releases__find releases__commit" role="group" aria-label="Commit">
      <p class="releases__hint" role="status"></p>
      <span aria-hidden="true">#</span><input type="text" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="7" aria-label="Commit" disabled>
    </div>` : "";
  return `<div class="releases">
    <h3>${STR.releases}</h3>
    <div class="releases__find" role="group" aria-label="Version">
      <p class="releases__hint" role="status"></p>
      <span aria-hidden="true">v</span><input type="text" inputmode="decimal" autocomplete="off" aria-label="Major" disabled><span aria-hidden="true">.</span><input type="text" inputmode="decimal" autocomplete="off" aria-label="Minor" disabled><span aria-hidden="true">.</span><input type="text" inputmode="decimal" autocomplete="off" aria-label="Patch" disabled>
    </div>${commit}
    <button class="releases__up" type="button" disabled><span aria-hidden="true">▲</span><span class="releases__say">${T("Newer", "Новее")}</span></button>
    <button class="releases__down" type="button" disabled><span aria-hidden="true">▼</span><span class="releases__say">${T("Older", "Старше")}</span></button>
    <div class="releases__list" tabindex="0" aria-label="Versions">${body}</div>
  </div>`;
}

// the last run of the checking workflow the row is about: a release row speaks for the CI that built
// it, not for the last record of the file - a failed Regenerate behind a green CI is the branch's
// trouble, not the release's (the v2.9.1 row of full read "failed, - tests" over a passed CI)
const lastCiRun = (report) => {
  const ci = [...report.runs].reverse().find((run) => run.workflow === "CI");
  return ci ?? lastRun(report);
};

function releaseItem(report) {
  const r = lastCiRun(report);
  const key = report.version.replace(/^v/, "");
  // the commit a release's tag was cut from, resolved by the samples' report; the field's form is 7 hex
  const from = SHA_KEY.test(report.templateCommit ?? "") ? report.templateCommit.slice(0, 7) : "";
  const tests = r.tests ? `${r.tests.passed} / ${r.tests.total}` : "-";
  const cols = releaseColumns();
  const values = [
    versionLink(report.version),
    result(r),
    tests,
    fmtPct(r.coverage?.line),
    fmtPct(r.coverage?.branch),
    String(report.runs.length),
    `<a href="${esc(r.url)}">${fmtDate(r.started)}</a>`,
  ];
  return `<table class="releases__item" data-version="${esc(key)}"${from ? ` data-commit="${esc(from)}"` : ""}>
      <thead><tr>${cols.map((title) => `<th>${title}</th>`).join("")}</tr></thead>
      <tbody><tr>${values.map((val, i) => `<td><span class="cell-label">${cols[i]}</span><span>${val}</span></td>`).join("")}</tr></tbody>
    </table>`;
}

function renderReleases(reports) {
  const hashes = reports.map((report) => report.version).filter((version) => SHA_KEY.test(version));
  return releaseWindow(reports.map(releaseItem).join(""), hashes.length ? hashes : null);
}

// the window of the sheet now, for markRelease to turn to a version
let releaseView = null;

// the shared mechanics wired to the drawn items: the buttons and a scroll keep the fields, the
// fields and the buttons move the window. Both fields are the one mask with its alphabet: the
// version field takes v-releases and -rc as typed, the commit field - hashes in their 7-hex form,
// never more. A row at the top fills its own kind's field; the other stands empty, except that a
// release row carries the commit its tag was cut from (the report's templateCommit) and a row
// between releases greys the nearest previous version into the version field's placeholders - a
// hint, not a value, so a teleport or a focus never takes it
function mountReleases(root, reports) {
  const box = root.querySelector(".releases");
  if (!box || !reports.length) return;
  const list = box.querySelector(".releases__list");
  const { scrollWindow, versionField } = window.VersionWindow;
  const numeric = (version) => /^\d+\.\d+\.\d+/.test(version);
  const typed = reports.map((report) => report.version.replace(/^v/, "")).filter(numeric);
  const hashes = reports.map((report) => report.version).filter((version) => SHA_KEY.test(version));
  const newestParts = typed[0]?.split(".") ?? ["0", "0", "0"];
  const fieldParts = [...box.querySelectorAll('.releases__find:not(.releases__commit) input')];
  const fillPlaceholders = (key) => key.split(".").forEach((value, i) => { if (fieldParts[i]) fieldParts[i].placeholder = value; });
  let field, commit;
  releaseView = scrollWindow(list, box.querySelector(".releases__up"), box.querySelector(".releases__down"), (version) => {
    const item = [...list.children].find((own) => own.dataset.version === version);
    if (SHA_KEY.test(version)) {
      commit.show(version);
      field.clear();
      // the nearest release before this commit: where the branch stood when it moved to it
      let prev = item?.previousElementSibling;
      while (prev && !numeric(prev.dataset.version)) prev = prev.previousElementSibling;
      fillPlaceholders(prev?.dataset.version ?? newestParts.join("."));
    } else if (numeric(version)) {
      field.show(version);
      fillPlaceholders(newestParts.join("."));
      commit.show(item?.dataset.commit ?? "");
    }
  });
  field = versionField(fieldParts, list, typed, releaseView.to, { cut: (key) => key.split("-")[0].split(".") });
  commit = hashes.length
    ? versionField([...box.querySelectorAll(".releases__commit input")], list, hashes, releaseView.to,
        { strip: /[^0-9a-f]/g, cut: (key) => [key.slice(0, 7)], spell: (key) => key[0].slice(0, 7) })
    : { show() {}, clear() {} };
  releaseView.edges();
}

function renderBranch(branch) {
  const { variant, reports } = branch;
  const versionHtml = reports.length ? versionLink(reports[0].version) : "";
  const top = `${renderBranchTabs()}
    ${renderSampleHero(variant, versionHtml)}
    <h3>${STR.filesTitle}</h3>
    ${renderInlineTree(branch)}`;
  if (!reports.length) return top + `<p class="state">${STR.noReports}</p>`;
  const run = lastRun(reports[0]);
  const { testsCard, linesCard, branchesCard } = buildMeters(reports);
  return `${top}
    <div class="sample-ci-section">
      <h2>${STR.ciSection}</h2>
      <p class="sample-ci-note">${STR.ciNote}</p>
      <div class="sample-ci-grid">
        <div class="ci-days">${renderDays(branch)}</div>
        <div class="ci-run">
          <div class="ci-run__meta">
            <h3>${STR.lastRun}</h3>
            <div class="run-head">${result(run)}<span>${fmtDate(run.started)}</span><span>${fmtDuration(run.seconds)}</span></div>
            <a class="run-link" href="${esc(run.url)}">${STR.run}</a>
          </div>
          ${testsCard}
        </div>
        <div class="ci-releases">${renderReleases(reports)}</div>
        <div class="ci-coverage">
          <h3 class="ci-coverage__title">${STR.coverageTitle}</h3>
          <div class="ci-coverage__cards">${linesCard}${branchesCard}</div>
        </div>
      </div>
    </div>`;
}

function renderOverview() {
  const doc = el("doc"), branch = state.data.get(state.branch);
  doc.classList.remove("busy");
  hideCard();
  doc.innerHTML = `<h1>${STR.title}</h1><p>${STR.intro}</p>${branch ? renderBranch(branch) : renderFrame(state.branch)}`;
  window.DOTSKIT_COPY?.enhance(doc);
  mountReleases(doc, branch?.reports ?? []);
  scrollDaysToToday(doc);
  document.title = `${state.branch} - samples - ${window.SITE.name}`;
}

/* ==== A FILE ====
   Highlighted by highlight.js, the language picked from the file's name. The file opens on the sheet on
   every screen, as a document does on the documentation page; its code scrolls sideways in its box. */
const LANG_BY_EXT = {
  cs: "csharp", csproj: "xml", props: "xml", targets: "xml", xml: "xml", config: "xml", slnx: "xml", html: "xml",
  json: "json", yml: "yaml", yaml: "yaml", sh: "bash", md: "markdown", toml: "ini", editorconfig: "ini",
  sql: "sql", ps1: "powershell", js: "javascript", ts: "typescript", css: "css", http: "http",
};

function languageOf(path) {
  const name = path.split("/").pop();
  if (/^Dockerfile/i.test(name)) return "dockerfile";
  const ext = name.includes(".") ? name.split(".").pop().toLowerCase() : "";
  const lang = LANG_BY_EXT[ext];
  return lang && window.hljs?.getLanguage(lang) ? lang : "plaintext";
}

// highlight.js and its Dockerfile grammar, fetched the first time a file is opened
let highlighter = null;
function loadHighlighter() {
  const script = (src) => new Promise((done) => {
    const tag = document.createElement("script");
    tag.src = src; tag.onload = done; tag.onerror = done;
    document.head.append(tag);
  });
  highlighter ??= script(`${HLJS}/highlight.min.js`).then(() => script(`${HLJS}/languages/dockerfile.min.js`));
  return highlighter;
}

function highlight(code, text, path) {
  code.textContent = text;
  code.className = `language-${languageOf(path)}`;
  if (window.hljs && text.length < HIGHLIGHT_MAX_CHARS) hljs.highlightElement(code);
}

async function showFile() {
  const doc = el("doc"), path = state.file, branch = state.branch;
  hideCard();
  releaseView = null;
  const encodedPath = path.split("/").map(encodeURIComponent).join("/");
  const github = `${SAMPLES_GH}/blob/${encodeURIComponent(branch)}/${encodedPath}`;
  // The sheet keeps what it shows until the file is here, dimmed: replacing it with one line would
  // collapse the page for a moment and jump it back.
  doc.classList.add("busy");
  let text;
  try {
    const [response] = await Promise.all([fetch(raw(branch, path), { cache: "no-cache" }), loadHighlighter()]);
    if (!response.ok) throw new Error(String(response.status));
    text = await response.text();
  } catch {
    if (state.file !== path || state.branch !== branch) return;
    doc.classList.remove("busy");
    doc.innerHTML = `<p class="state">${STR.fileFailed} <a href="${esc(github)}">${esc(path)}</a></p>`;
    return;
  }
  if (state.file !== path || state.branch !== branch) return;   // the reader moved on while it loaded
  doc.classList.remove("busy");
  doc.innerHTML = `<p class="meta"><a href="#${esc(branch)}">← ${STR.back}</a>
      <span>${esc(branch)}/${esc(path)}</span>
      <a href="${esc(github)}">${STR.onGitHub}</a> <a href="${esc(raw(branch, path))}">${STR.rawFile}</a></p>
    <pre class="code"><code></code></pre>`;
  highlight(doc.querySelector("pre.code code"), text, path);
  document.title = `${path.split("/").pop()} - ${branch} - ${window.SITE.name}`;
}

/* ==== THE CODE THEME ====
   The highlighting follows the page's theme: the light or the dark stylesheet is switched on with it. */
function syncCodeTheme() {
  const theme = document.documentElement.getAttribute("data-theme");
  const dark = theme === "dark" || (theme !== "light" && matchMedia("(prefers-color-scheme: dark)").matches);
  el("hl-light").disabled = dark;
  el("hl-dark").disabled = !dark;
}
new MutationObserver(syncCodeTheme).observe(document.documentElement, { attributes: true, attributeFilter: ["data-theme"] });
matchMedia("(prefers-color-scheme: dark)").addEventListener("change", syncCodeTheme);
syncCodeTheme();

/* ==== ROUTING ====
   The address decides the sample, the folder and the file; a sample not loaded yet gets its frame and
   is drawn again when it comes. */
function readAddress() {
  const hash = safeDecode(location.hash.slice(1));
  const slash = hash.indexOf("/");
  const name = slash >= 0 ? hash.slice(0, slash) : hash;
  const known = state.variants.some((v) => v.branch === name);
  return { branch: known ? name : S_CFG.home, path: known && slash >= 0 ? hash.slice(slash + 1) : null };
}

function updateBranchTabs() {
  const nav = el("doc").querySelector(".sample-tabs");
  if (nav) nav.outerHTML = renderBranchTabs();
}

function route() {
  if (!state.variants.length) return;
  const { branch, path } = readAddress();
  state.branch = branch;
  const data = state.data.get(branch);
  if (!data) {
    renderBranches();
    renderExplorer();
    renderOverview();
    const asked = location.hash;
    ensureBranch(branch).then(() => { if (location.hash === asked) route(); });
    return;
  }
  state.file = path && data.files.includes(path) ? path : null;
  if (state.file) state.dir = state.file.split("/").slice(0, -1).join("/");
  else if (!path) state.dir = state.dir && data.files.some((f) => f.startsWith(state.dir + "/")) ? state.dir : "";
  renderBranches();
  renderExplorer();
  if (state.file) showFile();
  else renderOverview();
}

async function start() {
  const copy = readCache();
  if (copy) {
    useCache(copy);
    addEventListener("hashchange", route);
    route();
    try {
      const fresh = await fetchCopy(copy);
      if (fresh.complete) writeCache({ at: fresh.at, variants: fresh.variants, branches: fresh.branches });
      if (!sameData(fresh, copy)) {
        state.data.clear(); loading.clear(); state.filled.clear();
        useCache(fresh);
        route();
      }
    } catch { /* offline: the copy stays on the page */ }
    return;
  }
  const first = safeDecode(location.hash.slice(1)).split("/")[0] || S_CFG.home;
  el("doc").innerHTML = `<h1>${STR.title}</h1><p>${STR.intro}</p>${renderFrame(first)}`;
  try {
    await loadVariants();
  } catch {
    el("doc").insertAdjacentHTML("afterbegin", `<p class="state">${STR.failed} <a href="${SAMPLES_GH}">${S_CFG.repo}</a></p>`);
    return;
  }
  addEventListener("hashchange", route);
  const open = readAddress().branch;
  el("doc").innerHTML = `<h1>${STR.title}</h1><p>${STR.intro}</p>${renderFrame(open)}`;
  await ensureBranch(open);
  route();
  await Promise.all(state.variants.map((v) => ensureBranch(v.branch)));
  renderBranches();
  updateBranchTabs();
  if ([...state.data.values()].every((b) => b.complete)) writeCache(currentCopy());
}
start();

