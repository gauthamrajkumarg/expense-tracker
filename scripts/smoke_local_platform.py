"""Bounded, project-scoped smoke test for the local Compose topology."""

from __future__ import annotations

import argparse
import http.client
import io
import json
import math
import os
import re
import socket
import subprocess
import sys
import time
import urllib.parse
from datetime import datetime, timezone
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))
PROJECT_NAME = re.compile(r"[a-z][a-z0-9_-]*\Z")
EXPORT_LINE = re.compile(r'\b(?:Traces|TracesExporter)\s+(\{[^\n]*\})')
CHECKS = (
    ("web root", "http://localhost:3000/"),
    ("web liveness", "http://localhost:3000/health/live"),
    ("web readiness", "http://localhost:3000/health/ready"),
    ("API liveness", "http://127.0.0.1:5000/alive"),
    ("API readiness", "http://127.0.0.1:5000/health"),
    ("API OpenAPI", "http://127.0.0.1:5000/openapi/v1.json"),
    ("direct API status", "http://127.0.0.1:5000/api/status"),
    ("signed-out web API proxy", "http://localhost:3000/api/status"),
)


class _DeadlineReader(io.RawIOBase):
    """Apply the same absolute deadline to every header and body socket read."""

    def __init__(self, connection: socket.socket, deadline: float) -> None:
        self.connection = connection
        self.deadline = deadline

    def readable(self) -> bool:
        return True

    def readinto(self, buffer: bytearray) -> int:
        remaining = self.deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError("smoke deadline reached")
        self.connection.settimeout(remaining)
        received = self.connection.recv_into(buffer)
        if time.monotonic() >= self.deadline:
            raise TimeoutError("smoke deadline reached")
        return received


class _DeadlineSocket:
    def __init__(self, connection: socket.socket, deadline: float) -> None:
        self.connection = connection
        self.deadline = deadline

    def makefile(self, mode: str) -> io.BufferedReader:
        if mode != "rb":
            raise ValueError("HTTP response must use binary reading")
        return io.BufferedReader(_DeadlineReader(self.connection, self.deadline))


class LocalPlatformSmoke:
    def __init__(self, project_name: str, remove_volumes: bool = False, *, authentication: bool = False) -> None:
        if not PROJECT_NAME.fullmatch(project_name):
            raise ValueError("Compose project name must start with a lowercase letter and contain only lowercase letters, digits, _ or -")
        self.project_name = project_name
        self.remove_volumes = remove_volumes
        self.authentication = authentication
        self._run_started_at = ""

    @staticmethod
    def _remaining(deadline: float) -> float:
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError("smoke deadline reached")
        return remaining

    def _compose(self, *args: str, timeout: float, capture: bool = False) -> subprocess.CompletedProcess[str]:
        if timeout <= 0:
            raise TimeoutError("smoke deadline reached")
        command = ["docker", "compose", "--project-name", self.project_name, *args]
        return subprocess.run(
            command,
            cwd=ROOT,
            timeout=timeout,
            check=True,
            text=True,
            stdout=subprocess.PIPE if capture else subprocess.DEVNULL,
            stderr=subprocess.PIPE if capture else subprocess.DEVNULL,
        )

    def _probe(self, url: str, deadline: float, expected_status: int = 200) -> bytes:
        parsed = urllib.parse.urlsplit(url)
        if parsed.scheme != "http" or not parsed.hostname or not parsed.port:
            raise ValueError("smoke probe requires a fixed HTTP host and port")
        connection = socket.create_connection((parsed.hostname, parsed.port), timeout=self._remaining(deadline))
        try:
            connection.settimeout(self._remaining(deadline))
            path = parsed.path or "/"
            request = (f"GET {path} HTTP/1.1\r\nHost: {parsed.hostname}:{parsed.port}\r\n"
                       "Connection: close\r\n\r\n").encode("ascii")
            connection.sendall(request)
            self._remaining(deadline)
            response = http.client.HTTPResponse(_DeadlineSocket(connection, deadline))
            response.begin()
            self._remaining(deadline)
            if response.status != expected_status:
                raise ValueError(f"HTTP {response.status}")
            body = bytearray()
            while len(body) < 4096:
                self._remaining(deadline)
                chunk = response.read1(min(1024, 4096 - len(body)))
                self._remaining(deadline)
                if not chunk:
                    break
                body.extend(chunk)
            return bytes(body)
        finally:
            connection.close()

    @staticmethod
    def _valid_status(body: bytes) -> bool:
        try:
            payload = json.loads(body)
        except (ValueError, UnicodeDecodeError):
            return False
        return isinstance(payload, dict) and payload.get("service") == "ExpenseTracker.Api" and payload.get("status") == "running"

    @staticmethod
    def _accepted_trace(logs: str) -> bool:
        for line in logs.splitlines():
            match = EXPORT_LINE.search(line)
            if not match:
                continue
            try:
                summary = json.loads(match.group(1))
            except ValueError:
                continue
            if (summary.get("otelcol.component.id") == "debug"
                    and summary.get("otelcol.signal") == "traces"
                    and type(summary.get("spans")) is int
                    and summary["spans"] > 0):
                return True
        return False

    def _check_once(self, deadline: float) -> tuple[bool, str]:
        statuses: dict[str, bytes] = {}
        for label, url in CHECKS:
            try:
                body = self._probe(url, deadline, 401 if label == "signed-out web API proxy" else 200)
                if label == "direct API status" and not self._valid_status(body):
                    raise ValueError("unexpected status payload")
                statuses[label] = body
            except (OSError, ValueError, http.client.HTTPException) as error:
                return False, f"{label}: {type(error).__name__}"

        try:
            logs = self._compose("logs", "--no-color", "--no-log-prefix", "--since", self._run_started_at,
                                 "--tail", "80", "otel-collector",
                                 timeout=min(5.0, self._remaining(deadline)), capture=True).stdout
            self._remaining(deadline)
        except (OSError, subprocess.SubprocessError):
            return False, "Collector: logs unavailable"
        if not self._accepted_trace(logs):
            return False, "Collector: no nonzero application trace export"
        return True, ""

    @staticmethod
    def _redact(output: str) -> str:
        output = re.sub(r"mongodb://[^\s@]+@", "mongodb://[REDACTED]@", output, flags=re.IGNORECASE)
        output = re.sub(r"MONGO_ROOT_(?:USERNAME|PASSWORD)\s*[=:]\s*[^\s]+", "MONGO_ROOT_[REDACTED]", output)
        secrets = [os.environ.get(key, "") for key in ("MONGO_ROOT_USERNAME", "MONGO_ROOT_PASSWORD")]
        env_file = ROOT / ".env"
        if env_file.is_file():
            try:
                for line in env_file.read_text(encoding="utf-8", errors="replace").splitlines():
                    key, sep, value = line.partition("=")
                    if sep and key.strip() in ("MONGO_ROOT_USERNAME", "MONGO_ROOT_PASSWORD"):
                        secrets.append(value.strip().strip('"\''))
            except OSError:
                pass
        for secret in secrets:
            if secret:
                output = output.replace(secret, "[REDACTED]")
        return output

    def _diagnostics(self) -> None:
        for label, args in (
            ("Compose status", ("ps",)),
            ("service logs", ("logs", "--no-color", "--no-log-prefix", "--tail", "40", "web", "api", "mongodb", "otel-collector")),
        ):
            try:
                result = self._compose(*args, timeout=10.0, capture=True)
                # Raw provider/framework logs can include new credential formats.
                # Diagnostics report categories only; live tests inspect privately.
                print(f"{label}: captured privately ({len((result.stdout or '').splitlines())} lines)", file=sys.stderr)
            except FileNotFoundError:
                print(f"{label}: Docker CLI unavailable", file=sys.stderr)
            except (OSError, subprocess.SubprocessError):
                print(f"{label}: unavailable", file=sys.stderr)

    def _check_static_authentication(self, deadline: float) -> None:
        # Installed dependency suites prove callback/CSRF/refresh-lock and native
        # stale-result/deep-link contracts. Their output remains private.
        for directory in ("frontend", "mobile"):
            executable = ROOT / directory / "node_modules/vitest/vitest.mjs"
            try:
                subprocess.run(["node", str(executable), "run"], cwd=ROOT / directory,
                    check=True, capture_output=True, text=True, timeout=self._remaining(deadline))
            except (OSError, subprocess.SubprocessError):
                raise RuntimeError("Static authentication checks failed") from None

    def _check_authentication(self, deadline: float) -> None:
        from scripts.auth_topology import AuthTopologySmoke
        self._check_static_authentication(deadline)
        credentials = {}
        path = ROOT / ".env"
        if path.is_file():
            for line in path.read_text(encoding="utf8").splitlines():
                key, separator, value = line.partition("=")
                if separator:
                    credentials[key.strip()] = value.strip().strip('\"\'')
        credentials.update({key: value for key, value in os.environ.items() if key.startswith("KEYCLOAK_")
            or key in ("MONGO_ROOT_USERNAME", "MONGO_ROOT_PASSWORD", "REDIS_PASSWORD", "SESSION_ENCRYPTION_KEY")})
        required = ("KEYCLOAK_ADMIN_PASSWORD", "KEYCLOAK_WEB_CLIENT_SECRET")
        if not all(credentials.get(key) and credentials[key] != "__SET_IN_IGNORED_DOT_ENV__" for key in required):
            raise ValueError("Authentication smoke requires disposable private settings")
        AuthTopologySmoke(self, credentials, deadline).run()

    def run(self, timeout_seconds: float = 600.0) -> bool:
        if not math.isfinite(timeout_seconds) or timeout_seconds <= 0:
            raise ValueError("timeout-seconds must be finite and positive")
        deadline = time.monotonic() + timeout_seconds
        self._run_started_at = datetime.now(timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")
        failed_check = "Compose startup"
        success = False
        cleanup_ok = True
        try:
            self._compose("up", "--build", "--detach", "--wait", timeout=self._remaining(deadline))
            delay = 0.5
            while time.monotonic() < deadline:
                success, failed_check = self._check_once(deadline)
                if success and time.monotonic() < deadline:
                    break
                success = False
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    break
                time.sleep(min(delay, remaining))
                delay = min(delay * 2, 5.0)
            if success and self.authentication:
                try:
                    self._check_authentication(deadline)
                except Exception as error:
                    success = False
                    from scripts.auth_topology import AuthSmokeFailure
                    failed_check = (f"authentication topology ({error})"
                        if isinstance(error, AuthSmokeFailure) else "authentication topology")
            if not success:
                print(f"FAIL {failed_check}: timeout after {timeout_seconds:g} seconds", file=sys.stderr)
                self._diagnostics()
        except FileNotFoundError:
            print("FAIL Compose startup: Docker CLI unavailable", file=sys.stderr)
            self._diagnostics()
            success = False
        except (OSError, subprocess.SubprocessError):
            print("FAIL Compose startup: Docker Compose command failed or timed out", file=sys.stderr)
            self._diagnostics()
            success = False
        finally:
            try:
                args = ["down", "--remove-orphans"]
                if self.remove_volumes:
                    args.append("--volumes")
                self._compose(*args, timeout=30.0)
            except (OSError, subprocess.SubprocessError):
                print("FAIL Cleanup unavailable or failed for the selected Compose project", file=sys.stderr)
                cleanup_ok = False
        if success and time.monotonic() >= deadline:
            print("FAIL smoke deadline reached before completion", file=sys.stderr)
            success = False
        if success and cleanup_ok:
            for label, _ in CHECKS:
                print(f"PASS {label}")
            print("PASS Collector application trace export")
            if self.authentication:
                print("PASS real-provider authentication topology (device acceptance remains manual)")
        return success and cleanup_ok


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project-name", required=True)
    parser.add_argument("--timeout-seconds", type=float, default=600.0)
    parser.add_argument("--remove-volumes", action="store_true")
    parser.add_argument("--platform-only", action="store_true", help="Skip provider flows explicitly; does not prove authentication")
    args = parser.parse_args(argv)
    try:
        smoke = LocalPlatformSmoke(args.project_name, args.remove_volumes, authentication=not args.platform_only)
        return 0 if smoke.run(args.timeout_seconds) else 1
    except ValueError as error:
        parser.error(str(error))


if __name__ == "__main__":
    raise SystemExit(main())
