#!/usr/bin/env python3
# NOTE: Keep in Python stdlib (do not migrate to single-file .cs): preserves backward compatibility
# for consumers/environments without .NET 10 SDK and avoids cold-start compile overhead.
"""Cross-platform harness-agnostic skill and prompt linker.

Maintains a single canonical source of rules (AGENTS.md) and skills (.agents/skills/)
and links each harness's skills directory directly to it:
- Windows: NTFS Junctions (`mklink /J`, no admin privileges required)
- Linux / macOS: POSIX symlinks (`os.symlink`)

Default mode inside a repository adapts that repository. Global mode (--global) links
~/.agents/AGENTS.md via hardlinks and ~/.agents/skills/ across detected user harnesses.
"""

from __future__ import annotations

import argparse
import os
import platform
import shutil
import subprocess
import sys
import tempfile
from datetime import datetime
from pathlib import Path

IS_WINDOWS = platform.system() == "Windows"
DEFAULT_PROJECT_HARNESSES = ("claude", "gemini", "opencode")

PROJECT_HARNESS_RELPATHS: dict[str, tuple[str, ...]] = {
    "claude": (".claude", "skills"),
    "gemini": (".gemini", "skills"),
    "opencode": (".opencode", "skills"),
    "kimi": (".kimi", "skills"),
    "codex": (".codex", "skills"),
}

GLOBAL_HARNESS_RELPATHS: dict[str, tuple[str, ...]] = {
    "claude": (".claude", "skills"),
    "gemini": (".gemini", "config", "skills"),
    "antigravity-cli": (".gemini", "antigravity-cli", "skills"),
    "opencode": (".config", "opencode", "skills"),
    "codex": (".codex", "skills"),
    "kimi": (".kimi", "skills"),
    "config-agents": (".config", "agents", "skills"),
    "hermes": (".hermes", "skills"),
    "openclaw": (".openclaw", "workspace", "skills"),
}

GLOBAL_PROMPT_RELPATHS: dict[str, tuple[str, ...]] = {
    "claude": (".claude", "CLAUDE.md"),
    "gemini": (".gemini", "GEMINI.md"),
    "opencode": (".config", "opencode", "AGENTS.md"),
    "codex": (".codex", "AGENTS.md"),
    "kimi": (".kimi", "AGENTS.md"),
    "hermes": (".hermes", "AGENTS.md"),
}


# ---------------------------------------------------------------------------
# Filesystem primitives
# ---------------------------------------------------------------------------


def unique_backup_path(base: Path) -> Path:
    """Return a non-colliding timestamped path so prior backups are never overwritten."""
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    candidate = base.with_name(f"{base.name}.{stamp}")
    if not os.path.lexists(candidate):
        return candidate
    idx = 1
    while True:
        numbered = base.with_name(f"{base.name}.{stamp}-{idx}")
        if not os.path.lexists(numbered):
            return numbered
        idx += 1


def is_link(path: Path) -> bool:
    """Return True if path is a symlink or a Windows NTFS junction (even if broken)."""
    if path.is_symlink():
        return True
    if IS_WINDOWS and os.path.lexists(path):
        is_junc = getattr(os.path, "isjunction", None)
        if is_junc is not None and is_junc(path):
            return True
        try:
            return bool(getattr(os.lstat(path), "st_file_attributes", 0) & 0x400)
        except OSError:
            return False
    return False


def _same_inode(first: Path, second: Path) -> bool:
    """Return True if two existing paths refer to the same underlying file (hardlink or identical)."""
    try:
        a, b = first.stat(), second.stat()
        return a.st_dev == b.st_dev and a.st_ino == b.st_ino
    except OSError:
        return False


def _is_link_into(entry: Path, canonical_root: Path) -> bool:
    """Return True if entry resolves to canonical_root or a path inside it."""
    try:
        resolved = entry.resolve()
        canon_resolved = canonical_root.resolve()
        return resolved == canon_resolved or canon_resolved in resolved.parents
    except OSError:
        return False


def _backup_move(src: Path, backup_base: Path, label: str, dry_run: bool) -> Path:
    """Move src into a unique backup location and log the action."""
    bak = unique_backup_path(backup_base)
    print(f"[{label}] {src} -> {bak}")
    if not dry_run:
        bak.parent.mkdir(parents=True, exist_ok=True)
        shutil.move(str(src), str(bak))
    return bak


def _backup_copy(src: Path, backup_base: Path, dry_run: bool) -> Path:
    """Copy src into a unique backup location and log the action."""
    bak = unique_backup_path(backup_base)
    print(f"[backup] {src} -> {bak}")
    if not dry_run:
        bak.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, bak)
    return bak


def _atomic_write_utf8(path: Path, content: str) -> None:
    """Write UTF-8 LF text atomically via a temporary file in the same directory."""
    fd, tmp_name = tempfile.mkstemp(prefix=f".{path.name}.", suffix=".tmp", dir=path.parent)
    try:
        with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(content)
        os.replace(tmp_name, path)
    except Exception:
        if os.path.lexists(tmp_name):
            os.unlink(tmp_name)
        raise


def make_dir_link(target: Path, link_path: Path, dry_run: bool = False) -> None:
    """Create a directory link from link_path -> target (Junction on Windows, symlink on POSIX)."""
    if dry_run:
        kind = "junction" if IS_WINDOWS else "symlink"
        print(f"  [dry-run] {kind}: {link_path} -> {target}")
        return

    link_path.parent.mkdir(parents=True, exist_ok=True)
    if IS_WINDOWS:
        proc = subprocess.run(
            ["cmd", "/c", "mklink", "/J", str(link_path), str(target)],
            capture_output=True,
            text=True,
            check=False,
        )
        if proc.returncode != 0:
            raise RuntimeError(f"mklink /J failed for {link_path}: {proc.stderr or proc.stdout}")
    else:
        os.symlink(target, link_path, target_is_directory=True)


def remove_link(path: Path, dry_run: bool = False) -> None:
    """Remove an existing symlink or Windows junction without deleting target contents."""
    if dry_run:
        print(f"  [dry-run] unlink {path}")
        return
    if IS_WINDOWS and not path.is_symlink():
        os.rmdir(path)
    else:
        path.unlink()


# ---------------------------------------------------------------------------
# Skills migration and linking
# ---------------------------------------------------------------------------


def _rollback_moves(moved: list[tuple[Path, Path]]) -> None:
    """Best-effort reverse rollback of completed shutil.move operations."""
    for src, dst in reversed(moved):
        if os.path.lexists(dst) and not os.path.lexists(src):
            try:
                shutil.move(str(dst), str(src))
                print(f"[rollback] {dst} -> {src}")
            except OSError as exc:
                print(f"[rollback-failed] {dst} -> {src}: {exc}", file=sys.stderr)


def migrate_into_canonical(
    canonical_skills: Path,
    harness_dirs: dict[str, Path],
    backup_root: Path,
    dry_run: bool = False,
) -> list[str]:
    """Move non-link skill folders from harnesses into canonical_skills.

    Never overwrites existing canonical skills or prior backups; conflicts are moved to
    timestamped backups and returned for summary reporting. Rolls back completed moves
    if an unexpected error occurs mid-migration.
    """
    conflicts: list[str] = []
    moved: list[tuple[Path, Path]] = []
    if not dry_run:
        canonical_skills.mkdir(parents=True, exist_ok=True)

    try:
        for harness_name, h_dir in harness_dirs.items():
            if not os.path.lexists(h_dir) or is_link(h_dir) or not h_dir.is_dir():
                continue
            for entry in sorted(h_dir.iterdir()):
                if is_link(entry):
                    if _is_link_into(entry, canonical_skills):
                        print(f"[unlink-inner] {harness_name}/{entry.name}")
                        remove_link(entry, dry_run=dry_run)
                    else:
                        print(f"[warn] external link preserved (requires --force to backup dir): {harness_name}/{entry.name}")
                    continue
                if not entry.is_dir():
                    continue
                if entry.name.startswith(".") or entry.name == "synced":
                    bak = _backup_move(entry, backup_root / f"{harness_name}-extra" / entry.name, "backup-extra", dry_run)
                    if not dry_run:
                        moved.append((entry, bak))
                    continue

                dest = canonical_skills / entry.name
                if not os.path.lexists(dest):
                    print(f"[migrate] {harness_name}/{entry.name} -> {dest}")
                    if not dry_run:
                        shutil.move(str(entry), str(dest))
                        moved.append((entry, dest))
                else:
                    bak = _backup_move(entry, backup_root / harness_name / entry.name, "conflict", dry_run)
                    if not dry_run:
                        moved.append((entry, bak))
                    conflicts.append(f"{harness_name}/{entry.name} (kept canonical; duplicate backed up to {bak})")
    except Exception:
        if moved:
            _rollback_moves(moved)
        raise
    return conflicts


def _link_one_harness(
    harness_name: str,
    h_dir: Path,
    canonical_skills: Path,
    backup_root: Path,
    *,
    migrate: bool,
    force: bool,
    create_parents: bool,
    dry_run: bool,
) -> None:
    """Ensure a single harness skills path links directly to canonical_skills."""
    if not h_dir.parent.exists() and not create_parents:
        print(f"[skip] harness base not found: {h_dir.parent}")
        return

    if is_link(h_dir):
        try:
            if canonical_skills.exists() and h_dir.resolve() == canonical_skills.resolve():
                print(f"[ok] {harness_name}: {h_dir} -> {canonical_skills}")
                return
        except OSError:
            pass
        if not (migrate or force):
            print(f"[warn] existing link points elsewhere (use --migrate or --force): {h_dir}")
            return
        print(f"[relink] {h_dir} -> {canonical_skills}")
        remove_link(h_dir, dry_run=dry_run)
        make_dir_link(canonical_skills, h_dir, dry_run=dry_run)
        return

    if os.path.lexists(h_dir):
        if not h_dir.is_dir():
            if not force:
                print(f"[warn] regular file exists where skills dir expected (use --force): {h_dir}")
                return
            _backup_move(h_dir, backup_root / f"{harness_name}-file", "backup-file", dry_run)
        else:
            remaining = list(h_dir.iterdir())
            if remaining and any(is_link(p) for p in remaining) and not force:
                print(f"[warn] dir still contains external link(s) (use --force to backup dir): {h_dir}")
                return
            if remaining and not (migrate or force):
                print(f"[warn] non-empty dir exists (use --migrate or --force): {h_dir}")
                return
            if remaining:
                _backup_move(h_dir, backup_root / f"{harness_name}-dir", "backup-dir", dry_run)
            else:
                print(f"[rmdir-empty] {h_dir}")
                if not dry_run:
                    h_dir.rmdir()

    print(f"[link] {h_dir} -> {canonical_skills}")
    make_dir_link(canonical_skills, h_dir, dry_run=dry_run)


def link_skills_root(
    canonical_skills: Path,
    harness_dirs: dict[str, Path],
    backup_root: Path,
    migrate: bool = False,
    force: bool = False,
    create_parents: bool = False,
    dry_run: bool = False,
    allow_missing_canonical: bool = False,
) -> None:
    """Link each harness's skills folder directly to canonical_skills."""
    if not canonical_skills.exists() and not allow_missing_canonical:
        print(f"[warn] canonical skills folder does not exist: {canonical_skills}")
        return

    for harness_name, h_dir in harness_dirs.items():
        _link_one_harness(
            harness_name,
            h_dir,
            canonical_skills,
            backup_root,
            migrate=migrate,
            force=force,
            create_parents=create_parents,
            dry_run=dry_run,
        )


# ---------------------------------------------------------------------------
# Prompt wrappers (project) and hardlinks (global)
# ---------------------------------------------------------------------------


MERGE_AGENT_NOTE = (
    "<!--\n"
    "  sync-agents.py merged instructions from multiple harness prompt files.\n"
    "  AI AGENT NOTE: Ask the user whether to compact and deduplicate the merged sections\n"
    "  below into a clean AGENTS.md, then remove these merge comments.\n"
    "-->"
)

HELP_EPILOG = """\
Why this layout:
  - Single canonical AGENTS.md and .agents/skills/ eliminate copy-paste drift across harnesses.
  - Whole-directory links (NTFS Junction on Windows, symlink on Linux/macOS) mean any skill
    added by any harness lands directly in .agents/skills/ and is visible to all others.
  - Project wrappers use native @AGENTS.md (CLAUDE.md) and a pointer (GEMINI.md); global mode
    uses hardlinks to ~/.agents/AGENTS.md so every harness reads the exact same file.
  - With --migrate, differing prompt files are merged linearly into AGENTS.md with markers
    (originals are backed up) so no user instructions are lost.

Supported harnesses:
  Project (--project): claude, gemini, opencode, kimi, codex
  Global  (--global):  claude, gemini, antigravity-cli, opencode, codex, kimi,
                       config-agents, hermes, openclaw

Examples:
  python scripts/sync-agents.py --status
  python scripts/sync-agents.py --migrate --dry-run
  python scripts/sync-agents.py --migrate
  python scripts/sync-agents.py --global --migrate
"""


def _is_wrapper_text(text: str, agents_file_name: str) -> bool:
    """Return True if text is already a thin pointer wrapper to agents_file_name."""
    stripped = text.strip()
    if stripped == f"@{agents_file_name}":
        return True
    return f"({agents_file_name})" in stripped and len(stripped) < 250


def _merge_prompts_into_canonical(
    canonical_path: Path,
    sources: list[tuple[str, Path]],
    backup_root: Path,
    agents_file_name: str,
    dry_run: bool,
) -> list[str]:
    """Linearly append unique non-wrapper prompt files into canonical_path with review markers."""
    existing = canonical_path.read_text(encoding="utf-8") if canonical_path.exists() else ""
    appended_labels: list[str] = []
    chunks: list[str] = []

    for label, src in sources:
        if not src.exists() or src.is_dir():
            continue
        if canonical_path.exists() and _same_inode(src, canonical_path):
            continue
        text = src.read_text(encoding="utf-8").strip()
        if not text or _is_wrapper_text(text, agents_file_name):
            continue
        marker = f"<!-- Merged from {label} -->"
        if marker in existing or text in existing:
            continue
        chunks.append(f"{marker}\n\n{text}")
        appended_labels.append(label)

    if not appended_labels:
        return []

    print(f"[merge] {', '.join(appended_labels)} -> {canonical_path}")
    if dry_run:
        return appended_labels

    if canonical_path.exists():
        _backup_copy(canonical_path, backup_root / f"{canonical_path.name}.pre-merge", dry_run=False)
    else:
        canonical_path.parent.mkdir(parents=True, exist_ok=True)

    parts: list[str] = []
    if existing.strip():
        if MERGE_AGENT_NOTE not in existing and len(appended_labels) >= 1:
            parts.append(MERGE_AGENT_NOTE)
        parts.append(existing.rstrip())
    elif len(appended_labels) > 1:
        parts.append(MERGE_AGENT_NOTE)
    parts.extend(chunks)
    _atomic_write_utf8(canonical_path, "\n\n".join(parts) + "\n")
    return appended_labels


def _wrapper_stub(wrapper_name: str, title: str, agents_file_name: str) -> str:
    """Return canonical wrapper text pointing a harness to AGENTS.md."""
    if wrapper_name == "CLAUDE.md":
        return f"@{agents_file_name}\n"
    return (
        f"# {title}\n\n"
        f"Read [{agents_file_name}]({agents_file_name}) for all repository rules, architecture, "
        f"and workflow guidelines.\n"
    )


def rewrite_prompt_wrappers(
    root: Path,
    agents_file_name: str = "AGENTS.md",
    backup: bool = True,
    adopt: bool = False,
    force: bool = False,
    dry_run: bool = False,
) -> list[str]:
    """Ensure AGENTS.md exists (merging CLAUDE.md/GEMINI.md on adopt) and normalize wrappers."""
    agents_path = root / agents_file_name
    merged: list[str] = []
    if adopt:
        merged = _merge_prompts_into_canonical(
            agents_path,
            [(name, root / name) for name in ("CLAUDE.md", "GEMINI.md")],
            root / ".agents" / ".backup",
            agents_file_name,
            dry_run=dry_run,
        )

    if not agents_path.exists() and not (dry_run and merged):
        print(f"[skip] {agents_path} not found; skipping prompt wrappers")
        return merged

    for wrapper_name in ("CLAUDE.md", "GEMINI.md"):
        wrapper = root / wrapper_name
        stub = _wrapper_stub(wrapper_name, root.name, agents_file_name)

        if wrapper.is_symlink():
            if not force:
                print(f"[warn] symlink exists at {wrapper} (use --force to replace); skipping")
                continue
            print(f"[unlink-wrapper] {wrapper}")
            if not dry_run:
                wrapper.unlink()
        elif os.path.lexists(wrapper):
            if wrapper.is_dir():
                print(f"[warn] directory exists at {wrapper}; skipping")
                continue
            if agents_path.exists() and _same_inode(wrapper, agents_path):
                if not (force or adopt):
                    print(f"[warn] {wrapper} is hardlinked to {agents_file_name} (use --force to replace); skipping")
                    continue
                print(f"[unlink-hardlink] {wrapper}")
                if not dry_run:
                    wrapper.unlink()
            else:
                existing_text = wrapper.read_text(encoding="utf-8")
                if existing_text == stub:
                    print(f"[ok] {wrapper} already points to {agents_file_name}")
                    continue
                if not (adopt or force) and not _is_wrapper_text(existing_text, agents_file_name):
                    print(
                        f"[warn] {wrapper} has custom content "
                        f"(use --migrate to merge into {agents_file_name} or --force to overwrite); skipping"
                    )
                    continue
                if backup:
                    _backup_copy(wrapper, root / ".agents" / ".backup" / wrapper_name, dry_run)

        print(f"[write] {wrapper} -> points to {agents_file_name}")
        if not dry_run:
            _atomic_write_utf8(wrapper, stub)
    return merged


def link_global_prompts(
    canonical_agents: Path,
    targets: dict[str, Path],
    backup_root: Path,
    migrate: bool = False,
    force: bool = False,
    dry_run: bool = False,
    errors: list[str] | None = None,
) -> list[str]:
    """Hardlink (or symlink across filesystems) ~/.agents/AGENTS.md into each harness global prompt."""
    merged: list[str] = []
    if migrate:
        sources = [(f"{name}/{path.name}", path) for name, path in targets.items() if not path.is_symlink()]
        merged = _merge_prompts_into_canonical(
            canonical_agents,
            sources,
            backup_root,
            canonical_agents.name,
            dry_run=dry_run,
        )

    if not canonical_agents.exists() and not (dry_run and merged):
        print(f"[skip] canonical global prompt not found: {canonical_agents}")
        return merged

    for harness_name, dst in targets.items():
        if not dst.parent.exists():
            print(f"[skip] harness dir not found: {dst.parent}")
            continue
        if os.path.lexists(dst):
            if dst.is_dir() and not dst.is_symlink():
                print(f"[warn] directory exists where prompt file expected: {dst}; skipping")
                continue
            if canonical_agents.exists() and _same_inode(dst, canonical_agents):
                continue
            if not (migrate or force):
                print(f"[warn] existing global prompt differs or broken link (use --migrate or --force): {dst}")
                continue
            if dst.exists():
                _backup_copy(dst, backup_root / f"global-{harness_name}-{dst.name}", dry_run)
            else:
                print(f"[unlink-broken] {dst}")
            if not dry_run:
                dst.unlink()

        print(f"[hardlink] {harness_name}/{dst.name} <-> {canonical_agents}")
        if not dry_run:
            try:
                os.link(canonical_agents, dst)
            except OSError:
                try:
                    os.symlink(canonical_agents, dst)
                except OSError as exc:
                    msg = (
                        f"cannot link {dst} -> {canonical_agents} ({exc}); "
                        f"put both on the same filesystem or enable symlinks"
                    )
                    print(f"[error] {msg}", file=sys.stderr)
                    if errors is not None:
                        errors.append(msg)
    return merged


# ---------------------------------------------------------------------------
# Status, detection, and CLI orchestration
# ---------------------------------------------------------------------------


def show_status(canonical_skills: Path, harness_dirs: dict[str, Path]) -> None:
    """Print link status across harnesses."""
    skills = (
        [p.name for p in sorted(canonical_skills.iterdir()) if p.is_dir() and not p.name.startswith(".")]
        if canonical_skills.exists()
        else []
    )
    print(f"Canonical skills ({len(skills)}): {canonical_skills}")
    for harness_name, h_dir in harness_dirs.items():
        if is_link(h_dir):
            try:
                resolved = h_dir.resolve()
                ok = canonical_skills.exists() and resolved == canonical_skills.resolve()
                state = f"LINKED -> {resolved}" if ok else f"LINKED (other) -> {resolved}"
            except OSError:
                state = "BROKEN LINK"
            print(f"  {harness_name}: {state}")
        elif os.path.lexists(h_dir):
            kind = "REAL DIR" if h_dir.is_dir() else "FILE"
            flag = "--migrate" if h_dir.is_dir() else "--force"
            print(f"  {harness_name}: {kind} ({h_dir}) - run with {flag}")
        else:
            print(f"  {harness_name}: <missing {h_dir}>")


def detect_repo_root() -> Path | None:
    """Detect repository root if script lives in <repo>/scripts/ or cwd is a repo (never $HOME)."""
    home = Path.home().resolve()
    script_dir = Path(__file__).resolve().parent
    script_repo = script_dir.parent
    if script_dir.name == "scripts" and script_repo != home and (script_repo / "AGENTS.md").exists():
        return script_repo
    cwd = Path.cwd().resolve()
    if cwd != home and ((cwd / "AGENTS.md").exists() or (cwd / ".agents").exists()):
        return cwd
    return None


def _build_paths(root: Path, table: dict[str, tuple[str, ...]]) -> dict[str, Path]:
    """Expand a relative path table under root."""
    return {name: root.joinpath(*parts) for name, parts in table.items()}


def _sync_project(project_root: Path, args: argparse.Namespace) -> int:
    """Run repository-level prompt normalization and skills linking."""
    proj_skills = project_root / ".agents" / "skills"
    proj_harnesses = _build_paths(project_root, PROJECT_HARNESS_RELPATHS)
    backup_root = project_root / ".agents" / ".backup"

    if args.status:
        show_status(proj_skills, proj_harnesses)
        return 0

    suffix = " [dry-run]" if args.dry_run else ""
    print(f"Mode: project ({project_root}){suffix}")
    merged_prompts = rewrite_prompt_wrappers(
        project_root,
        backup=not args.no_backup,
        adopt=args.migrate,
        force=args.force,
        dry_run=args.dry_run,
    )
    if not (proj_skills.exists() or args.migrate):
        if merged_prompts:
            print(f"[summary] Merged {', '.join(merged_prompts)} into AGENTS.md; ask your AI agent to compact it.")
        return 0

    if args.harnesses:
        selected = {h.strip() for h in args.harnesses.split(",") if h.strip()}
        unknown = sorted(selected - set(proj_harnesses))
        if unknown:
            print(
                f"Unknown harness(es): {', '.join(unknown)}. Valid: {', '.join(sorted(proj_harnesses))}",
                file=sys.stderr,
            )
            return 2
        active = {k: v for k, v in proj_harnesses.items() if k in selected}
    else:
        selected = set(DEFAULT_PROJECT_HARNESSES)
        active = {k: v for k, v in proj_harnesses.items() if k in selected or v.parent.exists() or args.force}

    conflicts = (
        migrate_into_canonical(proj_skills, active, backup_root, dry_run=args.dry_run)
        if args.migrate
        else []
    )
    link_skills_root(
        proj_skills,
        active,
        backup_root,
        migrate=args.migrate,
        force=args.force,
        create_parents=True,
        dry_run=args.dry_run,
        allow_missing_canonical=args.dry_run and args.migrate,
    )
    show_status(proj_skills, proj_harnesses)
    if merged_prompts:
        print(f"[summary] Merged {', '.join(merged_prompts)} into AGENTS.md; ask your AI agent to compact it.")
    if conflicts:
        print(f"[summary] {len(conflicts)} skill conflict(s) preserved in backup; review manually.")
    return 0


def _sync_global(args: argparse.Namespace) -> int:
    """Run user-level ~/.agents/ prompt hardlinking and skills linking."""
    home = Path.home()
    canonical_root = home / ".agents"
    canonical_skills = canonical_root / "skills"
    canonical_agents = canonical_root / "AGENTS.md"
    harness_dirs = _build_paths(home, GLOBAL_HARNESS_RELPATHS)
    global_prompts = _build_paths(home, GLOBAL_PROMPT_RELPATHS)
    backup_root = canonical_root / ".backup"

    if args.status:
        show_status(canonical_skills, harness_dirs)
        return 0

    suffix = " [dry-run]" if args.dry_run else ""
    print(f"Mode: global ({canonical_root}){suffix}")
    conflicts = (
        migrate_into_canonical(canonical_skills, harness_dirs, backup_root, dry_run=args.dry_run)
        if args.migrate
        else []
    )
    link_errors: list[str] = []
    merged_prompts = link_global_prompts(
        canonical_agents,
        global_prompts,
        backup_root,
        migrate=args.migrate,
        force=args.force,
        dry_run=args.dry_run,
        errors=link_errors,
    )
    link_skills_root(
        canonical_skills,
        harness_dirs,
        backup_root,
        migrate=args.migrate,
        force=args.force,
        dry_run=args.dry_run,
        allow_missing_canonical=args.dry_run and args.migrate,
    )
    show_status(canonical_skills, harness_dirs)
    if merged_prompts:
        print(f"[summary] Merged {', '.join(merged_prompts)} into {canonical_agents}; ask your AI agent to compact it.")
    if conflicts:
        print(f"[summary] {len(conflicts)} skill conflict(s) preserved in backup; review manually.")
    return 1 if link_errors else 0


def _parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Harness-agnostic skill and AGENTS.md linker",
        epilog=HELP_EPILOG,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--project", type=Path, help="Project root to normalize CLAUDE.md/GEMINI.md and link .agents/skills")
    parser.add_argument("--global", dest="use_global", action="store_true", help="Force global ~/.agents/ sync even when run inside a repo")
    parser.add_argument("--harnesses", help="Comma-separated project harnesses to link (default: claude,gemini,opencode)")
    parser.add_argument("--migrate", action="store_true", help="Adopt existing CLAUDE.md/skills into canonical AGENTS.md and .agents/skills")
    parser.add_argument("--force", action="store_true", help="Backup real folders/files and replace with links")
    parser.add_argument("--no-backup", action="store_true", help="Do not write .bak when rewriting CLAUDE.md/GEMINI.md")
    parser.add_argument("--status", action="store_true", help="Show current link status and exit")
    parser.add_argument("--dry-run", action="store_true", help="Print actions without modifying filesystem")
    return parser.parse_args()


def main() -> int:
    args = _parse_args()
    project_root = None if args.use_global else (args.project.resolve() if args.project else detect_repo_root())
    try:
        return _sync_project(project_root, args) if project_root is not None else _sync_global(args)
    except (OSError, RuntimeError) as exc:
        print(f"[error] {exc}. Check permissions, filesystem link support, or re-run with --dry-run.", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
