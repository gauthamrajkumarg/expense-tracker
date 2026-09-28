"""Guard the platform CI gates and fresh-clone instructions."""

from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[2]


class PlatformCiDocsTests(unittest.TestCase):
    def test_required_jobs_and_cross_stack_paths(self) -> None:
        backend = (ROOT / ".github/workflows/backend-ci.yml").read_text(encoding="utf-8")
        frontend = (ROOT / ".github/workflows/frontend-ci.yml").read_text(encoding="utf-8")
        platform = (ROOT / ".github/workflows/platform-ci.yml").read_text(encoding="utf-8")
        self.assertRegex(backend, r"(?m)^  backend:\s*$")
        self.assertRegex(frontend, r"(?m)^  frontend:\s*$")
        for job in ("platform-contract", "container-build", "compose-smoke"):
            self.assertRegex(platform, rf"(?m)^  {job}:\s*$")
            self.assertRegex(platform, rf"(?ms)^  {job}:.*?timeout-minutes:")
        for source in (backend, frontend, platform):
            for path in ("backend/**", "frontend/**", "compose.yaml", ".env.example", "deploy/**", "scripts/smoke_local_platform.py", "tests/platform/**"):
                self.assertIn(path, source)
        self.assertIn("docs/runbooks/local-platform.md", platform)

        pull_paths = frontend.split("  pull_request:\n", 1)[1].split("  push:\n", 1)[0]
        push = frontend.split("  push:\n", 1)[1].split("permissions:\n", 1)[0]
        self.assertIn("      - develop", push)
        self.assertIn("      - main", push)
        self.assertEqual(re.findall(r'"([^"]+)"', pull_paths), re.findall(r'"([^"]+)"', push))
        self.assertIn("github.event.pull_request.number || github.ref", frontend)

    def test_platform_gates_build_both_images_and_scope_cleanup(self) -> None:
        platform = (ROOT / ".github/workflows/platform-ci.yml").read_text(encoding="utf-8")
        for fragment in (
            "python -m unittest discover tests/platform -v",
            "docker compose --env-file .env.example config --quiet",
            "docker build -f backend/Dockerfile",
            "docker build -f frontend/Dockerfile",
            "--entrypoint id",
            "--timeout-seconds 180",
            "--remove-volumes",
            "--project-name expense-tracker-ci",
            "down --remove-orphans --volumes",
            "if: failure()",
            "actions/upload-artifact@v4",
            "retention-days:",
        ):
            self.assertIn(fragment, platform)
        self.assertNotIn("auto-merge", platform)
        self.assertNotIn("pull-requests: write", platform)

    def test_local_runbook_has_safe_workflows(self) -> None:
        runbook = (ROOT / "docs/runbooks/local-platform.md").read_text(encoding="utf-8")
        for fragment in (
            "dotnet run --project backend/src/ExpenseTracker.AppHost",
            "dotnet user-secrets set",
            "http://localhost:3000",
            "http://localhost:5000/health",
            "docker compose up --build",
            "docker compose down",
            "docker compose down --volumes",
            "otel-collector",
            "mongodb-data",
        ):
            self.assertIn(fragment, runbook)
        self.assertRegex(runbook, r"(?i)destructive.*--volumes|--volumes.*destructive")
        self.assertIn("| Compose service | Host port | Purpose |", runbook)
        for port in ("3000", "5000", "4317", "4318"):
            self.assertRegex(runbook, rf"(?m)^\|[^\n]*\b{port}\b[^\n]*\|$")


if __name__ == "__main__":
    unittest.main()
