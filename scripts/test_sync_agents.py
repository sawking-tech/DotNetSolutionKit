#!/usr/bin/env python3
"""Unit tests for sync-agents.py filesystem safety and migration behavior."""

from __future__ import annotations

import importlib.util
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

SCRIPT_PATH = Path(__file__).resolve().parent / "sync-agents.py"
SPEC = importlib.util.spec_from_file_location("sync_agents", SCRIPT_PATH)
assert SPEC is not None and SPEC.loader is not None
sync_agents = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(sync_agents)


def _tree_snapshot(root: Path) -> dict[str, bytes | None]:
    """Capture relative paths and file contents under root for strict dry-run assertions."""
    snap: dict[str, bytes | None] = {}
    for path in sorted(root.rglob("*")):
        rel = path.relative_to(root).as_posix()
        snap[rel] = None if path.is_dir() else path.read_bytes()
    return snap


class SyncAgentsTests(unittest.TestCase):
    def test_dry_run_creates_no_directories_or_files(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")
            claude_skill = root / ".claude" / "skills" / "demo"
            claude_skill.mkdir(parents=True)
            (claude_skill / "SKILL.md").write_text("demo\n", encoding="utf-8")
            (root / "CLAUDE.md").write_text("old\n", encoding="utf-8")
            before = _tree_snapshot(root)

            argv = [
                str(SCRIPT_PATH),
                "--project",
                str(root),
                "--migrate",
                "--dry-run",
            ]
            with mock.patch.object(sys, "argv", argv):
                rc = sync_agents.main()

            self.assertEqual(rc, 0)
            self.assertEqual(_tree_snapshot(root), before)

    def test_project_migrate_without_canonical_skills_dir(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")
            skill = root / ".claude" / "skills" / "alpha"
            skill.mkdir(parents=True)
            (skill / "SKILL.md").write_text("alpha\n", encoding="utf-8")

            argv = [str(SCRIPT_PATH), "--project", str(root), "--migrate", "--no-backup"]
            with mock.patch.object(sys, "argv", argv):
                rc = sync_agents.main()

            self.assertEqual(rc, 0)
            self.assertTrue((root / ".agents" / "skills" / "alpha" / "SKILL.md").is_file())
            self.assertTrue(sync_agents.is_link(root / ".claude" / "skills"))
            self.assertEqual((root / "CLAUDE.md").read_text(encoding="utf-8"), "@AGENTS.md\n")

    def test_conflict_keeps_canonical_even_when_duplicate_is_newer(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills" / "my-skill"
            canon.mkdir(parents=True)
            (canon / "SKILL.md").write_text("canonical\n", encoding="utf-8")

            dup = root / ".claude" / "skills" / "my-skill"
            dup.mkdir(parents=True)
            dup_file = dup / "SKILL.md"
            dup_file.write_text("older-content-newer-mtime\n", encoding="utf-8")
            future = os.stat(canon / "SKILL.md").st_mtime + 1000
            os.utime(dup_file, (future, future))

            backup_root = root / ".agents" / ".backup"
            conflicts = sync_agents.migrate_into_canonical(
                root / ".agents" / "skills",
                {"claude": root / ".claude" / "skills"},
                backup_root,
            )

            self.assertEqual(len(conflicts), 1)
            self.assertEqual((canon / "SKILL.md").read_text(encoding="utf-8"), "canonical\n")
            backups = list((backup_root / "claude").iterdir())
            self.assertEqual(len(backups), 1)
            self.assertEqual((backups[0] / "SKILL.md").read_text(encoding="utf-8"), "older-content-newer-mtime\n")

    def test_unique_backup_preserves_previous_backups(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bak_root = root / "backup"
            first = sync_agents.unique_backup_path(bak_root / "skill")
            first.mkdir(parents=True)
            (first / "marker.txt").write_text("v1\n", encoding="utf-8")

            second = sync_agents.unique_backup_path(bak_root / "skill")
            self.assertNotEqual(first, second)
            self.assertTrue((first / "marker.txt").exists())

    def test_rewrite_wrappers_protects_hardlinked_agents_md(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            agents = root / "AGENTS.md"
            agents.write_text("# Canonical Rules\n", encoding="utf-8")
            claude = root / "CLAUDE.md"
            os.link(agents, claude)

            sync_agents.rewrite_prompt_wrappers(root, backup=False, force=True)

            self.assertEqual(agents.read_text(encoding="utf-8"), "# Canonical Rules\n")
            self.assertEqual(claude.read_text(encoding="utf-8"), "@AGENTS.md\n")
            self.assertNotEqual(agents.stat().st_ino, claude.stat().st_ino)

    def test_regular_file_at_skills_path_does_not_crash(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills"
            canon.mkdir(parents=True)
            claude_dir = root / ".claude"
            claude_dir.mkdir(parents=True)
            blocker = claude_dir / "skills"
            blocker.write_text("not a dir\n", encoding="utf-8")

            sync_agents.migrate_into_canonical(canon, {"claude": blocker}, root / ".agents" / ".backup")
            sync_agents.link_skills_root(canon, {"claude": blocker}, root / ".agents" / ".backup", force=False)
            self.assertTrue(blocker.is_file())

            sync_agents.link_skills_root(canon, {"claude": blocker}, root / ".agents" / ".backup", force=True)
            self.assertTrue(sync_agents.is_link(blocker))
            backups = list((root / ".agents" / ".backup").iterdir())
            self.assertEqual(len(backups), 1)

    def test_external_inner_link_is_preserved(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills"
            canon.mkdir(parents=True)
            external = root / "shared" / "ext-skill"
            external.mkdir(parents=True)
            claude_skills = root / ".claude" / "skills"
            claude_skills.mkdir(parents=True)
            ext_link = claude_skills / "ext-skill"
            sync_agents.make_dir_link(external, ext_link)

            sync_agents.migrate_into_canonical(canon, {"claude": claude_skills}, root / ".agents" / ".backup")
            self.assertTrue(sync_agents.is_link(ext_link))
            sync_agents.link_skills_root(
                canon,
                {"claude": claude_skills},
                root / ".agents" / ".backup",
                migrate=True,
                force=False,
            )
            self.assertFalse(sync_agents.is_link(claude_skills))
            self.assertTrue(sync_agents.is_link(ext_link))

    def test_existing_external_skills_root_link_preserved_without_force(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills"
            canon.mkdir(parents=True)
            other = root / "custom-skills"
            other.mkdir(parents=True)
            claude_skills = root / ".claude" / "skills"
            sync_agents.make_dir_link(other, claude_skills)

            sync_agents.link_skills_root(canon, {"claude": claude_skills}, root / ".agents" / ".backup")
            self.assertEqual(claude_skills.resolve(), other.resolve())

            sync_agents.link_skills_root(canon, {"claude": claude_skills}, root / ".agents" / ".backup", force=True)
            self.assertEqual(claude_skills.resolve(), canon.resolve())

    def test_explicit_harnesses_flag_limits_targets(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            (root / ".agents" / "skills").mkdir(parents=True)
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")

            argv = [
                str(SCRIPT_PATH),
                "--project",
                str(root),
                "--harnesses",
                "claude",
                "--force",
                "--no-backup",
            ]
            with mock.patch.object(sys, "argv", argv):
                rc = sync_agents.main()

            self.assertEqual(rc, 0)
            self.assertTrue(sync_agents.is_link(root / ".claude" / "skills"))
            self.assertFalse((root / ".gemini").exists())

    def test_detect_repo_root_ignores_home_directory(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_home = Path(tmp) / "home"
            (fake_home / ".agents").mkdir(parents=True)
            fake_script = fake_home / ".agents" / "sync-agents.py"
            fake_script.write_text("# stub\n", encoding="utf-8")

            with (
                mock.patch.object(Path, "home", return_value=fake_home),
                mock.patch.object(Path, "cwd", return_value=fake_home),
                mock.patch.object(sync_agents, "__file__", str(fake_script)),
            ):
                self.assertIsNone(sync_agents.detect_repo_root())

    def test_broken_symlink_in_global_prompts_handled(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            canon = root / ".agents" / "AGENTS.md"
            canon.parent.mkdir(parents=True)
            canon.write_text("# Global\n", encoding="utf-8")
            dst = root / ".claude" / "CLAUDE.md"
            dst.parent.mkdir(parents=True)

            try:
                os.symlink(root / "nonexistent.md", dst)
            except OSError:
                self.skipTest("Symlink creation requires elevated privileges on this host")

            sync_agents.link_global_prompts(canon, {"claude": dst}, root / ".backup", force=False)
            self.assertTrue(dst.is_symlink())

            sync_agents.link_global_prompts(canon, {"claude": dst}, root / ".backup", force=True)
            self.assertFalse(dst.is_symlink())
            self.assertEqual(dst.stat().st_ino, canon.stat().st_ino)

    def test_migrate_merges_multiple_prompts_linearly_with_agent_note(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            (root / "AGENTS.md").write_text("# Base rules\n", encoding="utf-8")
            (root / "CLAUDE.md").write_text("# Claude specific\n", encoding="utf-8")
            (root / "GEMINI.md").write_text("# Gemini specific\n", encoding="utf-8")

            merged = sync_agents.rewrite_prompt_wrappers(root, backup=True, adopt=True)
            self.assertEqual(merged, ["CLAUDE.md", "GEMINI.md"])

            text = (root / "AGENTS.md").read_text(encoding="utf-8")
            self.assertIn("AI AGENT NOTE:", text)
            self.assertIn("# Base rules", text)
            self.assertIn("<!-- Merged from CLAUDE.md -->", text)
            self.assertIn("# Claude specific", text)
            self.assertIn("<!-- Merged from GEMINI.md -->", text)
            self.assertIn("# Gemini specific", text)
            self.assertEqual((root / "CLAUDE.md").read_text(encoding="utf-8"), "@AGENTS.md\n")

            # Re-running migrate is idempotent and does not duplicate merged sections.
            second = sync_agents.rewrite_prompt_wrappers(root, backup=True, adopt=True)
            self.assertEqual(second, [])
            self.assertEqual((root / "AGENTS.md").read_text(encoding="utf-8"), text)

    def test_partial_migration_rolls_back_on_error(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills"
            s1 = root / ".claude" / "skills" / "alpha"
            s2 = root / ".claude" / "skills" / "beta"
            s1.mkdir(parents=True)
            s2.mkdir(parents=True)
            (s1 / "SKILL.md").write_text("alpha\n", encoding="utf-8")
            (s2 / "SKILL.md").write_text("beta\n", encoding="utf-8")

            real_move = sync_agents.shutil.move
            calls = 0

            def flaky_move(src: str, dst: str) -> str:
                nonlocal calls
                calls += 1
                if calls == 2:
                    raise OSError("simulated disk failure")
                return real_move(src, dst)

            with mock.patch.object(sync_agents.shutil, "move", side_effect=flaky_move):
                with self.assertRaises(OSError):
                    sync_agents.migrate_into_canonical(
                        canon,
                        {"claude": root / ".claude" / "skills"},
                        root / ".agents" / ".backup",
                    )

            self.assertTrue((s1 / "SKILL.md").is_file())
            self.assertTrue((s2 / "SKILL.md").is_file())
            self.assertFalse((canon / "alpha").exists())

    def test_wrapper_symlink_target_not_overwritten_with_force(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            outside = Path(tmp) / "outside.md"
            outside.write_text("# External secret\n", encoding="utf-8")
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")
            claude = root / "CLAUDE.md"

            try:
                os.symlink(outside, claude)
            except OSError:
                self.skipTest("Symlink creation requires elevated privileges on this host")

            sync_agents.rewrite_prompt_wrappers(root, backup=False, force=True)
            self.assertFalse(claude.is_symlink())
            self.assertEqual(claude.read_text(encoding="utf-8"), "@AGENTS.md\n")
            self.assertEqual(outside.read_text(encoding="utf-8"), "# External secret\n")

    def test_repeated_migration_preserves_prior_backups(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            canon = root / ".agents" / "skills" / "dup"
            canon.mkdir(parents=True)
            (canon / "SKILL.md").write_text("canonical\n", encoding="utf-8")
            backup_root = root / ".agents" / ".backup"

            for version in ("v1\n", "v2\n"):
                dup = root / ".claude" / "skills" / "dup"
                dup.mkdir(parents=True, exist_ok=True)
                (dup / "SKILL.md").write_text(version, encoding="utf-8")
                sync_agents.migrate_into_canonical(
                    root / ".agents" / "skills",
                    {"claude": root / ".claude" / "skills"},
                    backup_root,
                )

            saved = sorted((p / "SKILL.md").read_text(encoding="utf-8") for p in (backup_root / "claude").iterdir())
            self.assertEqual(saved, ["v1\n", "v2\n"])

    def test_paths_with_spaces_and_unicode_and_idempotent_resync(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "My Project \u03b1\u03b2"
            (root / ".agents" / "skills" / "hello").mkdir(parents=True)
            (root / ".agents" / "skills" / "hello" / "SKILL.md").write_text("hi\n", encoding="utf-8")
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")

            argv = [str(SCRIPT_PATH), "--project", str(root), "--no-backup"]
            with mock.patch.object(sys, "argv", argv):
                self.assertEqual(sync_agents.main(), 0)
                self.assertEqual(sync_agents.main(), 0)

            claude_skills = root / ".claude" / "skills"
            self.assertTrue(sync_agents.is_link(claude_skills))
            self.assertTrue((claude_skills / "hello" / "SKILL.md").is_file())
            sync_agents.remove_link(claude_skills)
            self.assertFalse(os.path.lexists(claude_skills))
            self.assertTrue((root / ".agents" / "skills" / "hello" / "SKILL.md").is_file())

    def test_custom_wrapper_preserved_without_migrate_or_force(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            root.mkdir()
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")
            claude = root / "CLAUDE.md"
            claude.write_text("# Custom Claude instructions\n", encoding="utf-8")

            sync_agents.rewrite_prompt_wrappers(root, backup=True, adopt=False, force=False)
            self.assertEqual(claude.read_text(encoding="utf-8"), "# Custom Claude instructions\n")
            self.assertFalse(list(root.glob("CLAUDE.md.bak*")))

            sync_agents.rewrite_prompt_wrappers(root, backup=True, adopt=False, force=True)
            self.assertEqual(claude.read_text(encoding="utf-8"), "@AGENTS.md\n")
            self.assertFalse(list(root.glob("CLAUDE.md.bak*")))
            backups = list((root / ".agents" / ".backup").glob("CLAUDE.md.*"))
            self.assertEqual(len(backups), 1)
            self.assertEqual(backups[0].read_text(encoding="utf-8"), "# Custom Claude instructions\n")

    def test_main_prints_one_line_error_without_traceback_on_link_failure(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "repo"
            (root / ".agents" / "skills").mkdir(parents=True)
            (root / "AGENTS.md").write_text("# Rules\n", encoding="utf-8")

            argv = [str(SCRIPT_PATH), "--project", str(root), "--no-backup"]
            with (
                mock.patch.object(sys, "argv", argv),
                mock.patch.object(sync_agents, "make_dir_link", side_effect=RuntimeError("mklink /J failed")),
            ):
                rc = sync_agents.main()

            self.assertEqual(rc, 1)

    def test_global_prompt_link_failure_returns_nonzero(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_home = Path(tmp) / "home"
            (fake_home / ".agents" / "skills").mkdir(parents=True)
            (fake_home / ".agents" / "AGENTS.md").write_text("# Global\n", encoding="utf-8")
            (fake_home / ".claude").mkdir(parents=True)

            argv = [str(SCRIPT_PATH), "--global"]
            with (
                mock.patch.object(sys, "argv", argv),
                mock.patch.object(Path, "home", return_value=fake_home),
                mock.patch.object(os, "link", side_effect=OSError("cross-device link")),
                mock.patch.object(os, "symlink", side_effect=OSError("privilege not held")),
            ):
                rc = sync_agents.main()

            self.assertEqual(rc, 1)


if __name__ == "__main__":
    unittest.main()
