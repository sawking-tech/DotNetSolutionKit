#!/usr/bin/env python3
"""The rules of check-protected-files.py on a registry and a list of files, with no template: python3 scripts/test_check_protected_files.py"""

import importlib.util
import os
import unittest

spec = importlib.util.spec_from_file_location("check_protected", os.path.join(os.path.dirname(__file__), "check-protected-files.py"))
check = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check)


class Matching(unittest.TestCase):
    def test_a_path_is_matched_by_its_own_pattern_or_by_a_folder_above_it(self):
        self.assertTrue(check.matches("Dockerfile", ["Dockerfile"]))
        self.assertTrue(check.matches("deploy/compose/infra/rabbitmq.yml", ["deploy/**"]))
        self.assertTrue(check.matches("deploy/compose/x.yml", ["deploy"]), "a folder takes its subtree, as gitignore reads it")
        self.assertFalse(check.matches("deployed/x.yml", ["deploy"]), "a folder is matched at a segment, not a prefix of a name")

    def test_a_mask_answers_a_generated_name(self):
        self.assertTrue(check.matches("src/common/ST.Demo.Common.sln", ["src/common/*.sln"]))

    def test_a_star_stops_at_a_slash_and_a_globstar_crosses_it(self):
        # git's own reading: `*` is one path part, `**` is any number of them. The two differ exactly where a
        # per-service solution sits, one folder below src/services.
        self.assertFalse(check.matches("src/services/Orders/Orders.sln", ["src/services/*.sln"]), "a star does not cross a folder")
        self.assertTrue(check.matches("src/services/Orders/Orders.sln", ["src/services/**/*.sln"]))
        self.assertTrue(check.matches("src/services/All.sln", ["src/services/**/*.sln"]), "a globstar with a slash takes the folder itself too")

    def test_the_agents_own_files_are_watched(self):
        # The template ships the skills of .claude; a strict derivation stops on a path neither the tree nor the
        # registry names, so the checker has to look at them.
        self.assertIn(".claude", check.ROOTS)
        self.assertTrue(check.matches(".claude/skills/plan-and-iterate/plan.mjs", [".claude/**"]))


class Templates(unittest.TestCase):
    def test_the_template_renames_two_files_and_the_registry_names_the_solution_s_own(self):
        self.assertEqual(check.RENAMED[".editorconfig.template"], ".editorconfig")
        self.assertEqual(check.RENAMED[".gitignore.template"], ".gitignore")


if __name__ == "__main__":
    unittest.main()
