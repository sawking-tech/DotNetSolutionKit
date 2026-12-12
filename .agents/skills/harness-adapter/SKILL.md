---
name: harness-adapter
description: Адаптирует проект или глобальное окружение под harness-agnostic схему - единый канон в AGENTS.md и .agents/skills/, обёртки CLAUDE.md/GEMINI.md и кроссплатформенные ссылки (NTFS Junction / hardlink на Windows, symlink / hardlink на Linux и macOS) через ~/.agents/sync-agents.py. Триггерить, когда нужно перевести новый репозиторий или новый ПК/харнес на единые правила и скиллы без копипаста.
---

# Адаптация репозитория и окружения под харнесы

Держит один источник правды для правил и скиллов вместо копипаста между Claude Code, Gemini CLI / Antigravity (`agy`), Kimi Code, OpenCode, Codex, Hermes и OpenClaw. (DeepSeek отдельного формата не имеет и работает через OpenCode / Claude Code / Kimi / Cline.)

## Как читают харнесы (пути и приоритеты)

| Харнес | Глобальные правила | Проектные правила | Глобальные скиллы | Проектные скиллы |
|---|---|---|---|---|
| **Claude Code** | `~/.claude/CLAUDE.md` | `CLAUDE.md` (`@AGENTS.md` авто-импорт) | `~/.claude/skills/` | `.claude/skills/` |
| **Gemini CLI / Antigravity** | `~/.gemini/GEMINI.md` | `AGENTS.md` или `GEMINI.md` | `~/.agents/skills/`, `~/.gemini/config/skills/`, `~/.gemini/antigravity-cli/skills/` (высший в `agy`) | `.agents/skills/` > `.gemini/skills/` |
| **Kimi Code CLI** | `~/.kimi/AGENTS.md` | `AGENTS.md` | `~/.kimi/skills/` > `~/.claude/skills/` > `~/.codex/skills/`, а также `~/.config/agents/skills/` | `.kimi/skills/`, `.claude/skills/`, `.codex/skills/`, `.agents/skills/` |
| **OpenCode** | `~/.config/opencode/AGENTS.md` (fallback `~/.claude/CLAUDE.md`) | `AGENTS.md` вверх по дереву | `~/.config/opencode/skills/`, `~/.agents/skills/`, `~/.claude/skills/` | `.opencode/skills/` |
| **OpenAI Codex** | `~/.codex/AGENTS.md` | `AGENTS.md` (вложенные переопределяют) | `~/.codex/skills/`, `~/.agents/skills/` | `.agents/skills/`, `.codex/skills/` |
| **Hermes Agent** | `~/.hermes/AGENTS.md` (`SOUL.md`, `MEMORY.md`) | `AGENTS.md` | `~/.hermes/skills/` | `.agents/skills/` |
| **OpenClaw** | `~/.openclaw/workspace/AGENTS.md` | В workspace | `~/.openclaw/workspace/skills/` + `extraDirs` | В workspace |

Все харнесы читают скиллы через progressive disclosure: на старте берут только `name` и `description` из YAML frontmatter `SKILL.md`, а тело подгружают по вызову.

В Antigravity CLI (`agy`) глобальный каталог `~/.gemini/antigravity-cli/skills/` перекрывает проектный `.agents/skills/` при совпадении имени скилла - проектные скиллы (`ship`, `release` и т.п.) не должны дублироваться в `~/.agents/skills/`.

## Механики по платформам

- **Глобальные правила (`~/.agents/AGENTS.md`):** `os.link` (hardlink) в глобальные конфиги харнесов. На Windows работает без прав администратора в пределах одного тома; на POSIX при разных разделах делает fallback на symlink.
- **Глобальные и проектные скиллы (`~/.agents/skills/` и `<repo>/.agents/skills/`):** цельная ссылка на папку `skills` каждого харнеса — `cmd /c mklink /J` (NTFS Junction без прав администратора) на Windows и `os.symlink` на Linux/macOS. Любой новый скилл, созданный любым харнесом в «своей» папке, сразу попадает в `~/.agents/skills/`.
- **Проектные правила (`<repo>/AGENTS.md`):** `CLAUDE.md` переписывается в `@AGENTS.md` (нативный авто-импорт Claude Code), `GEMINI.md` — в короткий указатель `Read [AGENTS.md](AGENTS.md) ...`.

## Сценарий 1: Настройка после клонирования или адаптация нового репозитория

1. Убедись, что канонические правила лежат в `<repo>/AGENTS.md`, а скиллы — в `<repo>/.agents/skills/<name>/SKILL.md` (если в новом репо правила/скиллы ещё в `.claude/`, флаг `--migrate` перенесёт их автоматически).
2. Локальные папки харнесов (`.claude/skills`, `.gemini/skills`, `.opencode/skills`, `.kimi/skills`, `.codex/skills`) должны быть в `.gitignore`.
3. Прогони скрипт (внутри репозитория он сам определяет корень; по умолчанию связывает `claude`, `gemini`, `opencode` + уже установленные):
   ```bash
   python scripts/sync-agents.py --status
   python scripts/sync-agents.py --dry-run
   python scripts/sync-agents.py                 # или с --migrate для нового репо
   ```
4. Проверь `git status` в репозитории: `AGENTS.md`, `CLAUDE.md` и `GEMINI.md` чисты, а симлинки/junction'ы не попали как мусор в git.

## Сценарий 2: Установка глобального окружения на новом ПК

Скопируй `scripts/sync-agents.py` в `~/.agents/sync-agents.py` и выполни:

```bash
python ~/.agents/sync-agents.py --global --migrate   # переносит дубли из харнесов в ~/.agents/ и ставит ссылки
python ~/.agents/sync-agents.py --global --status    # проверка состояния всех харнесов
```
