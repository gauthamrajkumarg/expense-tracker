"""Execute bootstrap failure/readiness behavior without requiring Docker locally."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class MongoBootstrapTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.shell = shutil.which("sh") or shutil.which("bash")
        if not cls.shell and shutil.which("git"):
            candidate = Path(shutil.which("git")).parents[1] / "usr/bin/sh.exe"
            if candidate.is_file():
                cls.shell = str(candidate)
        if not cls.shell:
            raise unittest.SkipTest("POSIX shell unavailable locally; Ubuntu CI executes bootstrap checks")

    def test_placeholder_credentials_fail_before_starting_database(self):
        for key in ("MONGO_INITDB_ROOT_USERNAME", "MONGO_INITDB_ROOT_PASSWORD"):
            environment = {**os.environ, "MONGO_INITDB_ROOT_USERNAME": "test-user", "MONGO_INITDB_ROOT_PASSWORD": "test-password"}
            environment[key] = "__SET_IN_IGNORED_DOT_ENV__"
            result = subprocess.run([self.shell, str(ROOT / "deploy/mongodb/ledger-entrypoint.sh")], env=environment, capture_output=True, text=True)
            self.assertEqual(result.returncode, 1)
            self.assertEqual(result.stdout, "")
            self.assertIn("Set Mongo credentials", result.stderr)
            self.assertNotIn("test-password", result.stderr)

    def test_health_propagates_server_readiness_and_suppresses_raw_output(self):
        with tempfile.TemporaryDirectory() as directory:
            executable = Path(directory) / "mongosh"
            executable.write_text('#!/bin/sh\nprintf "private diagnostic" >&2\nexit "$MONGO_TEST_STATUS"\n', encoding="utf8")
            executable.chmod(0o755)
            environment = {**os.environ, "PATH": directory + os.pathsep + os.environ["PATH"],
                           "MONGO_INITDB_ROOT_USERNAME": "test-user", "MONGO_INITDB_ROOT_PASSWORD": "test-password"}
            for status in (0, 1):
                environment["MONGO_TEST_STATUS"] = str(status)
                result = subprocess.run([self.shell, str(ROOT / "deploy/mongodb/ledger-entrypoint.sh"), "health"],
                                        env=environment, capture_output=True, text=True)
                self.assertEqual(result.returncode, status)
                self.assertEqual(result.stdout, "")
                self.assertEqual(result.stderr, "")
