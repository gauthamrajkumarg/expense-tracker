"""Guard the platform CI gates and fresh-clone instructions."""

from pathlib import Path
import os
import re
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest


ROOT = Path(__file__).resolve().parents[2]


class PlatformCiDocsTests(unittest.TestCase):
    def test_ci_disposable_credentials_cover_required_compose_inputs(self) -> None:
        workflow = (ROOT / ".github/workflows/platform-ci.yml").read_text(encoding="utf-8")
        step = workflow.split("      - name: Create disposable Compose credentials\n", 1)[1]
        step = step.split("      - name:", 1)[0]
        script = textwrap.dedent(step.split("        run: |\n", 1)[1])
        shell = shutil.which("bash") or shutil.which("sh")
        if not shell and os.name == "nt" and shutil.which("git"):
            candidate = Path(shutil.which("git")).parents[1] / "usr/bin/sh.exe"
            if candidate.is_file():
                shell = str(candidate)
        if not shell:
            self.skipTest("Workflow execution requires a POSIX shell; Ubuntu CI supplies one")

        # Portable Git on Windows supplies sh but omits openssl. Use Python's
        # real cryptographic RNG only for that absent command; execute the
        # workflow's actual formatting, redirects, and file permissions.
        if not shutil.which("openssl"):
            script = """openssl() {
              "$CI_TEST_PYTHON" -c 'import secrets,sys; assert sys.argv[1:3] == ["rand", "-hex"]; print(secrets.token_hex(int(sys.argv[3])))' "$@"
            }
            """ + script
        environment = {**os.environ, "CI_TEST_PYTHON": sys.executable}
        with tempfile.TemporaryDirectory() as directory:
            subprocess.run([shell, "-ec", script], cwd=directory, env=environment,
                           check=True, capture_output=True, text=True)
            path = Path(directory) / ".env"
            values = dict(line.split("=", 1) for line in path.read_text(encoding="utf-8").splitlines())
            required = set(re.findall(r"\$\{([A-Z][A-Z0-9_]*):\?", (ROOT / "compose.yaml").read_text(encoding="utf-8")))
            self.assertEqual(set(values), required)
            self.assertEqual(values["MONGO_ROOT_USERNAME"], "ci_user")
            for name in required - {"MONGO_ROOT_USERNAME"}:
                expected_length = 64 if name == "SESSION_ENCRYPTION_KEY" else 48
                self.assertTrue(re.fullmatch(r"[0-9a-f]{" + str(expected_length) + r"}", values[name]), name)
            secrets = [values[name] for name in required - {"MONGO_ROOT_USERNAME"}]
            self.assertEqual(len(secrets), len(set(secrets)), "CI credentials must be independent")
            if os.name != "nt":
                self.assertEqual(path.stat().st_mode & 0o777, 0o600)

    def test_generated_contract_has_stable_checkout_line_endings(self) -> None:
        attributes = (ROOT / ".gitattributes").read_text(encoding="utf-8")
        self.assertRegex(
            attributes,
            r"(?m)^frontend/src/lib/api/generated/schema\.d\.ts text eol=lf$",
        )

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
            "--timeout-seconds 900",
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

    def test_frontend_ci_checks_generated_contract_before_consumers(self) -> None:
        workflow = (ROOT / ".github/workflows/frontend-ci.yml").read_text(encoding="utf-8")
        self.assertRegex(
            workflow,
            r"(?s)actions/setup-dotnet@v4.*?global-json-file: backend/global\.json",
        )
        commands = (
            "dotnet restore src/ExpenseTracker.Api/ExpenseTracker.Api.csproj",
            "npm --prefix frontend ci",
            "npm --prefix frontend run api:check",
            "npm --prefix frontend run lint",
            "npm --prefix frontend run typecheck",
            "npm --prefix frontend run build",
        )
        for command in commands:
            self.assertIn(command, workflow)
        self.assertEqual(
            [workflow.index(command) for command in commands],
            sorted(workflow.index(command) for command in commands),
        )
        self.assertIn("id: api_contract", workflow)
        self.assertRegex(
            workflow,
            r"(?m)^      - run: dotnet restore src/ExpenseTracker\.Api/ExpenseTracker\.Api\.csproj\n        working-directory: backend$",
        )
        self.assertIn("if: failure() && steps.api_contract.outcome == 'failure'", workflow)
        self.assertIn("git diff -- frontend/src/lib/api/generated/schema.d.ts", workflow)
        self.assertIn("timeout-minutes: 20", workflow)
        pull_paths = workflow.split("  pull_request:\n", 1)[1].split("  push:\n", 1)[0]
        push_paths = workflow.split("  push:\n", 1)[1].split("permissions:\n", 1)[0]
        for trigger in (pull_paths, push_paths):
            self.assertIn('"backend/**"', trigger)
            self.assertIn('"frontend/**"', trigger)
            self.assertIn('".github/workflows/frontend-ci.yml"', trigger)

    def test_pre_commit_checks_contract_for_backend_and_generated_inputs(self) -> None:
        config = (ROOT / ".pre-commit-config.yaml").read_text(encoding="utf-8")
        self.assertIn("      - id: api-contract\n", config)
        hook = config.split("      - id: api-contract\n", 1)[1].split("\n      - id:", 1)[0]
        self.assertIn("entry: npm --prefix frontend run api:check", hook)
        self.assertIn("pass_filenames: false", hook)
        self.assertNotIn("api:generate", hook)
        self.assertNotIn("always_run: true", hook)
        match = re.search(r"(?m)^        files: '([^']+)'$", hook)
        self.assertIsNotNone(match)
        pattern = re.compile(match.group(1))
        for path in (
            "backend/global.json",
            "backend/src/ExpenseTracker.Api/Program.cs",
            "backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj",
            "frontend/package.json",
            "frontend/package-lock.json",
            "frontend/scripts/generate-api-client.mjs",
            "frontend/src/lib/api/generated/schema.d.ts",
            "frontend/src/lib/api/client.ts",
        ):
            with self.subTest(path=path):
                self.assertIsNotNone(pattern.search(path))

    def test_api_contract_workflow_is_documented_for_fresh_clones(self) -> None:
        root_readme = (ROOT / "README.md").read_text(encoding="utf-8")
        development = (ROOT / "docs/development.md").read_text(encoding="utf-8")
        frontend_readme = (ROOT / "frontend/README.md").read_text(encoding="utf-8")

        for name, document in (
            ("README", root_readme),
            ("development guide", development),
            ("frontend README", frontend_readme),
        ):
            with self.subTest(document=name):
                self.assertIn("ASP.NET Core OpenAPI", document)
                self.assertIn("api:generate", document)
                self.assertIn("api:check", document)
                self.assertIn("frontend/src/lib/api/generated/schema.d.ts", document)

        self.assertIn("npm --prefix frontend ci", development)
        self.assertIn(
            "cd backend\ndotnet restore src/ExpenseTracker.Api/ExpenseTracker.Api.csproj",
            development,
        )
        self.assertNotRegex(development, r"(?m)^dotnet (?:restore|build|format|test) backend/")
        self.assertIn("npm --prefix frontend run api:generate", development)
        self.assertIn("npm --prefix frontend run api:check", development)
        self.assertIn("npm run api:generate", frontend_readme)
        self.assertIn("npm run api:check", frontend_readme)
        self.assertIn("OpenAPI JSON", development)
        self.assertIn("temporary", development)
        self.assertIn("ordinary", development)
        self.assertIn("same-origin", development)
        self.assertIn("/api/status", development)
        self.assertIn("same pull request", development)
        for stage in ("dotnet build", "OpenAPI document", "openapi-typescript", "stale"):
            with self.subTest(stage=stage):
                self.assertIn(stage, development)

    def test_architecture_documents_generated_path_and_client_boundary(self) -> None:
        architecture = (ROOT / "docs/architecture.md").read_text(encoding="utf-8")
        self.assertIn("ASP.NET Core OpenAPI", architecture)
        self.assertIn("frontend/src/lib/api/generated/schema.d.ts", architecture)
        self.assertIn("frontend/src/lib/api/client.ts", architecture)
        self.assertIn('baseUrl: ""', architecture)
        self.assertIn("/api/status", architecture)
        self.assertIn("same-origin", architecture)
        self.assertIn("handwritten transport DTOs", architecture)
        self.assertIn("raw fetch", architecture)

    def test_agent_guidance_assigns_api_contract_ownership(self) -> None:
        root_guidance = (ROOT / "AGENTS.md").read_text(encoding="utf-8")
        backend_guidance = (ROOT / "backend/AGENTS.md").read_text(encoding="utf-8")
        frontend_guidance = (ROOT / "frontend/AGENTS.md").read_text(encoding="utf-8")
        self.assertIn("api:check", root_guidance)
        self.assertIn("CI", root_guidance)
        self.assertIn("same pull request", root_guidance)
        self.assertIn("api:generate", backend_guidance)
        for change in ("endpoint", "DTO", "response"):
            self.assertIn(change, backend_guidance)
        self.assertIn("frontend/src/lib/api/client.ts", frontend_guidance)
        self.assertIn("handwritten transport DTOs", frontend_guidance)
        self.assertIn("raw fetch", frontend_guidance)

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
        self.assertRegex(runbook, r"\|\s*Compose service\s*\|\s*Host port\s*\|\s*Purpose\s*\|")
        for port in ("3000", "5000", "4317", "4318"):
            self.assertRegex(runbook, rf"(?m)^\|[^\n]*\b{port}\b[^\n]*\|$")


if __name__ == "__main__":
    unittest.main()
