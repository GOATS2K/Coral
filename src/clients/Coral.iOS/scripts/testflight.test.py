#!/usr/bin/env python3
"""Tests version.sh and testflight-notes.py in a scratch repo, without App Store Connect: python3 testflight.test.py"""
import importlib.util
import os
import shutil
import subprocess
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
IOS = "src/clients/Coral.iOS"
spec = importlib.util.spec_from_file_location("notes", os.path.join(HERE, "testflight-notes.py"))
notes = importlib.util.module_from_spec(spec)
spec.loader.exec_module(notes)

# From pull request 364: build 2.3.6 (915) went out with the lines below the list too.
PR_364 = """## Notes

**Changelog**
- Signing out on iOS now deletes the downloads on the phone, and asks first when there are any.
- Fixed downloads on iOS staying on the phone for the next account that signs in.

**Open question**
- The reports do not say whether the user has approved the picture of the Sign out question, in light and dark.

**Compatibility**
- No server change.
"""


def read(name):
    with open(os.path.join(HERE, name), encoding="utf-8") as f:
        return f.read()


class Changelog(unittest.TestCase):
    def test_only_the_list_under_changelog(self):
        self.assertEqual(notes.changelog(PR_364), [
            "Signing out on iOS now deletes the downloads on the phone, and asks first when there are any.",
            "Fixed downloads on iOS staying on the phone for the next account that signs in."])

    def test_an_empty_list_gives_nothing(self):
        self.assertEqual(notes.changelog("**Changelog**\n\n**Open question**\n- Internal\n"), [])
        self.assertEqual(notes.changelog("## Changelog\nNone.\n- Internal\n"), [])
        self.assertEqual(notes.changelog("No list\n- Internal\n"), [])
        self.assertEqual(notes.changelog(None), [])

    def test_headings_wrapped_lines_and_comments(self):
        self.assertEqual(notes.changelog("## Changelog\n\n- One\n  goes on\n\n* Two\n<!-- x -->\n- Internal\n"),
                         ["One goes on", "Two"])


class Repo(unittest.TestCase):
    def setUp(self):
        self.repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.repo)
        self.addCleanup(os.chdir, os.getcwd())
        os.chdir(self.repo)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.email", "test@example.invalid")
        self.git("config", "user.name", "test")
        self.number = 0
        self.save("VERSION", "1.0.0\n")
        self.save(f"{IOS}/scripts/version.sh", read("version.sh"))
        self.git("add", "-A")
        self.git("commit", "-qm", "start")

    def git(self, *args):
        subprocess.run(["git", *args], check=True, capture_output=True)

    def save(self, path, text):
        os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
        with open(path, "w") as f:
            f.write(text)

    def merge(self, path, text=None):
        """A pull request that changes `path`, merged as GitHub does it. Gives its subject."""
        self.number += 1
        self.git("checkout", "-qb", f"pr{self.number}")
        self.save(path, text or f"{self.number}\n")
        self.git("add", "-A")
        self.git("commit", "-qm", "work")
        self.git("checkout", "-q", "main")
        subject = f"Merge pull request #{self.number} from x"
        self.git("merge", "-q", "--no-ff", "-m", subject, f"pr{self.number}")
        return subject

    def merge_list(self):
        self.merge(f"{IOS}/scripts/app-paths.txt", read("app-paths.txt"))

    def version(self):
        return subprocess.run(["sh", f"{IOS}/scripts/version.sh"], check=True, capture_output=True, text=True).stdout.strip()

    def test_the_version_counts_app_changes_only(self):
        self.merge_list()
        self.merge("VERSION", "1.1.0\n")
        self.assertEqual(self.version(), "1.1.0 3")
        for path in ("CoralTests/A.swift", "CoralUITests/A.swift", "scripts/a.sh", "openapi/config.yaml", "README.md"):
            self.merge(f"{IOS}/{path}")
        self.merge("src/server/a.cs")
        self.assertEqual(self.version(), "1.1.0 9")
        for n, path in enumerate(("Coral/A.swift", "CoralIntents/A.swift", "CoralWidgets/A.swift", "Shared/A.swift", "project.yml"), 1):
            self.merge(f"{IOS}/{path}")
            self.assertEqual(self.version(), f"1.1.{n} {9 + n}")

    def test_the_version_never_goes_down_when_the_list_arrives(self):
        self.merge(f"{IOS}/scripts/a.sh")
        self.merge(f"{IOS}/Coral/A.swift")
        self.assertEqual(self.version(), "1.0.2 3")
        self.merge_list()
        self.assertEqual(self.version(), "1.0.3 4")
        self.merge(f"{IOS}/scripts/b.sh")
        self.assertEqual(self.version(), "1.0.3 5")
        self.merge(f"{IOS}/Coral/B.swift")
        self.assertEqual(self.version(), "1.0.4 6")

    def test_no_number_comes_twice_when_version_goes_back(self):
        self.merge_list()
        self.merge(f"{IOS}/Coral/A.swift")
        self.assertEqual(self.version(), "1.0.2 3")
        self.merge("VERSION", "1.1.0\n")
        self.merge(f"{IOS}/Coral/B.swift")
        self.assertEqual(self.version(), "1.1.1 5")
        self.merge("VERSION", "1.0.0\n")
        self.assertEqual(self.version(), "1.0.3 6")
        self.merge(f"{IOS}/Coral/C.swift")
        self.assertEqual(self.version(), "1.0.4 7")

    def test_what_changed_since_the_last_build(self):
        self.merge_list()
        app = self.merge(f"{IOS}/Coral/A.swift")  # build 3
        self.merge(f"{IOS}/CoralTests/A.swift")   # build 4
        # Merged together: the app change counts from the later commit too, until a build has it.
        self.assertEqual(notes.app_changes(2), [app])
        self.assertEqual(notes.app_changes(3), [])
        self.assertEqual(notes.app_changes(4), [])


class ThisRepo(unittest.TestCase):
    def test_the_paths_exist(self):
        root = os.path.abspath(os.path.join(HERE, "../../../.."))
        for path in notes.app_paths():
            self.assertTrue(path.startswith(":/") and os.path.exists(os.path.join(root, path[2:])), path)
            self.assertNotIn(" ", path)


if __name__ == "__main__":
    unittest.main()
