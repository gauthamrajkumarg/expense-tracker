"""Behavioral tests for the project-scoped local topology smoke runner."""

from __future__ import annotations

import importlib
import io
import math
import subprocess
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest.mock import patch


class Clock:
    def __init__(self) -> None:
        self.now = 0.0
        self.sleeps: list[float] = []

    def monotonic(self) -> float:
        return self.now

    def sleep(self, seconds: float) -> None:
        self.sleeps.append(seconds)
        self.now += seconds


class SmokeRunnerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.module = importlib.import_module("scripts.smoke_local_platform")

    def harness(self, *, fail_url: str | None = None, collector: str = '2025-04-17T10:40:44 info Traces {"otelcol.component.id": "debug", "otelcol.signal": "traces", "resource spans": 1, "spans": 2}', historical_collector: bool = False, fail_down: bool = False, work_seconds: float = 0.0, drip_interval: float = 0.0, header_drip_interval: float = 0.0, cleanup_seconds: float = 0.0, collector_timings: list[tuple[float, float]] | None = None):
        module = self.module
        clock = Clock()
        commands: list[list[str]] = []
        urls: list[str] = []

        def run(args: list[str], **kwargs: object) -> subprocess.CompletedProcess[str]:
            commands.append(args)
            self.assertIsInstance(args, list)
            self.assertTrue(kwargs.get("timeout"), args)
            self.assertEqual(kwargs.get("cwd"), module.ROOT)
            if "down" in args:
                clock.now += cleanup_seconds
            if "down" in args and fail_down:
                raise subprocess.CalledProcessError(1, args)
            if "logs" in args:
                if "80" in args and collector_timings is not None:
                    collector_timings.append((clock.now, float(kwargs["timeout"])))
                value = "" if historical_collector and "--since" in args else collector
                return subprocess.CompletedProcess(args, 0, value, "")
            if "ps" in args:
                return subprocess.CompletedProcess(args, 0, "web running\napi running", "")
            return subprocess.CompletedProcess(args, 0, "", "")

        class FakeSocket:
            def __init__(self, host: str, port: int) -> None:
                self.host, self.port = host, port
                self.timeout = math.inf
                self.headers = b""
                self.body = b'{"service":"ExpenseTracker.Api","status":"running"}'
                self.position = 0

            def settimeout(self, seconds: float) -> None:
                self.timeout = seconds

            def sendall(self, request: bytes) -> None:
                path = request.split(b" ", 2)[1].decode("ascii")
                url = f"http://{self.host}:{self.port}{path}"
                urls.append(url)
                if url == fail_url:
                    raise OSError("connection refused")
                status = b"200 OK"
                if self.port == 3000 and path == "/api/status":
                    status = b"401 Unauthorized" if b"Host: localhost:3000\r\n" in request else b"403 Forbidden"
                self.headers = (b"HTTP/1.1 " + status + b"\r\nContent-Length: "
                                + str(len(self.body)).encode("ascii") + b"\r\nConnection: close\r\n\r\n")

            def recv_into(self, buffer: memoryview) -> int:
                if self.position < len(self.headers):
                    if header_drip_interval:
                        clock.now += min(header_drip_interval, self.timeout)
                        chunk = self.headers[self.position:self.position + 1]
                    else:
                        chunk = self.headers[self.position:self.position + len(buffer)]
                else:
                    body_position = self.position - len(self.headers)
                    if body_position >= len(self.body):
                        return 0
                    if drip_interval:
                        clock.now += min(drip_interval, self.timeout)
                        chunk = self.body[body_position:body_position + 1]
                    else:
                        chunk = self.body[body_position:body_position + len(buffer)]
                buffer[:len(chunk)] = chunk
                self.position += len(chunk)
                return len(chunk)

            def close(self) -> None:
                return None

        def connect(address: tuple[str, int], *, timeout: float) -> FakeSocket:
            self.assertGreater(timeout, 0)
            clock.now += work_seconds
            return FakeSocket(*address)

        patches = [
            patch.object(module.subprocess, "run", side_effect=run),
            patch.object(module.socket, "create_connection", side_effect=connect),
            patch.object(module.time, "monotonic", side_effect=clock.monotonic),
            patch.object(module.time, "sleep", side_effect=clock.sleep),
        ]
        return clock, commands, urls, patches

    def test_success_checks_application_and_openapi_paths_and_collector_export(self) -> None:
        clock, commands, urls, patches = self.harness()
        with patches[0], patches[1], patches[2], patches[3], redirect_stdout(io.StringIO()) as out:
            self.assertTrue(self.module.LocalPlatformSmoke("expense-tracker-ci").run(20))
        self.assertEqual(urls, [
            "http://localhost:3000/",
            "http://localhost:3000/health/live",
            "http://localhost:3000/health/ready",
            "http://127.0.0.1:5000/alive",
            "http://127.0.0.1:5000/health",
            "http://127.0.0.1:5000/openapi/v1.json",
            "http://127.0.0.1:5000/api/status",
            "http://localhost:3000/api/status",
        ])
        self.assertEqual(out.getvalue().count("PASS"), 9)
        self.assertEqual(clock.sleeps, [])
        self.assertIn("logs", commands[-2])
        self.assertIn("--since", commands[-2])
        since = commands[-2][commands[-2].index("--since") + 1]
        self.assertRegex(since, r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d+Z$")
        self.assertIn("down", commands[-1])

    def test_historical_collector_export_cannot_satisfy_current_run(self) -> None:
        _, commands, _, patches = self.harness(historical_collector=True)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()):
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(1))
        self.assertTrue(any("--since" in args for args in commands if "logs" in args))

    def test_deadline_reached_during_http_work_skips_collector_and_cannot_pass(self) -> None:
        clock, commands, _, patches = self.harness(work_seconds=0.2)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()) as out:
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(1))
        self.assertGreaterEqual(clock.now, 1)
        self.assertFalse(any("otel-collector" in args and "--tail" in args and "80" in args for args in commands))
        self.assertNotIn("PASS", out.getvalue())

    def test_dripping_http_body_cannot_extend_probe_past_deadline(self) -> None:
        clock, _, _, patches = self.harness(drip_interval=0.3)
        with patches[0], patches[1], patches[2], patches[3]:
            with self.assertRaises(TimeoutError):
                self.module.LocalPlatformSmoke("expense-tracker-ci")._probe("http://127.0.0.1:3000/", 1.0)
        self.assertLessEqual(clock.now, 1.0)

    def test_dripping_http_headers_cannot_extend_probe_past_deadline(self) -> None:
        clock, _, _, patches = self.harness(header_drip_interval=0.3)
        with patches[0], patches[1], patches[2], patches[3]:
            with self.assertRaises(TimeoutError):
                self.module.LocalPlatformSmoke("expense-tracker-ci")._probe("http://127.0.0.1:3000/", 1.0)
        self.assertLessEqual(clock.now, 1.0)

    def test_collector_command_timeout_never_exceeds_remaining_deadline(self) -> None:
        timings: list[tuple[float, float]] = []
        _, _, _, patches = self.harness(work_seconds=0.11, collector_timings=timings)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()):
            self.module.LocalPlatformSmoke("expense-tracker-ci").run(1)
        self.assertTrue(timings)
        for called_at, allowed in timings:
            self.assertLessEqual(allowed, 1 - called_at)

    def test_cleanup_that_finishes_after_deadline_cannot_report_pass(self) -> None:
        _, _, _, patches = self.harness(cleanup_seconds=2.0)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()) as out:
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(1))
        self.assertNotIn("PASS", out.getvalue())

    def test_successful_checks_with_failed_cleanup_return_failure(self) -> None:
        _, commands, _, patches = self.harness(fail_down=True)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()) as err, redirect_stdout(io.StringIO()) as out:
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(20))
        self.assertIn("down", commands[-1])
        self.assertIn("Cleanup", err.getvalue())
        self.assertNotIn("PASS", out.getvalue())

    def test_cli_returns_one_when_cleanup_fails(self) -> None:
        _, _, _, patches = self.harness(fail_down=True)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()):
            self.assertEqual(self.module.main(["--project-name", "expense-tracker-ci", "--timeout-seconds", "20"]), 1)

    def test_timeout_must_be_finite_and_positive(self) -> None:
        for timeout in (0.0, -1.0, math.inf, -math.inf, math.nan):
            with self.subTest(timeout=timeout), self.assertRaises(ValueError):
                self.module.LocalPlatformSmoke("expense-tracker-ci").run(timeout)

    def test_collector_parser_rejects_wrong_signal_component_and_counts(self) -> None:
        template = 'info Traces {{"otelcol.component.id": "{component}", "otelcol.signal": "{signal}", "spans": {count}}}'
        for component, signal, count in (("debug", "traces", 0), ("debug", "metrics", 2), ("otlp", "traces", 2), ("debug/other", "traces", 2), ("debug", "traces", -1), ("debug", "traces", True)):
            with self.subTest(component=component, signal=signal, count=count):
                self.assertFalse(self.module.LocalPlatformSmoke._accepted_trace(
                    template.format(component=component, signal=signal, count=str(count).lower())))
        for malformed in ('info Traces not-json', 'info Traces {"spans": 2', 'info Traces {}'):
            with self.subTest(malformed=malformed):
                self.assertFalse(self.module.LocalPlatformSmoke._accepted_trace(malformed))

    def test_polling_doubles_and_stops_at_deadline_with_bounded_diagnostics(self) -> None:
        clock, commands, _, patches = self.harness(fail_url="http://localhost:3000/")
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()) as err, redirect_stdout(io.StringIO()):
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(7.5))
        self.assertEqual(clock.sleeps, [0.5, 1.0, 2.0, 4.0])
        self.assertLessEqual(clock.now, 7.5)
        self.assertIn("web root", err.getvalue())
        self.assertTrue(any("ps" in args for args in commands))
        self.assertTrue(any("--tail" in args for args in commands))
        self.assertLessEqual(len(err.getvalue()), 12000)
        self.assertIn("down", commands[-1])

    def test_collector_startup_without_export_is_not_success(self) -> None:
        _, commands, _, patches = self.harness(collector="Everything is ready. Starting GRPC server")
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()) as err, redirect_stdout(io.StringIO()):
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(2))
        self.assertIn("Collector", err.getvalue())
        self.assertIn("down", commands[-1])

    def test_diagnostics_redact_connection_credentials_before_truncating(self) -> None:
        output = "x" * 3980 + "mongodb://secretvalue@mongodb:27017"
        _, _, _, patches = self.harness(fail_url="http://127.0.0.1:3000/", collector=output)
        with patches[0], patches[1], patches[2], patches[3], redirect_stderr(io.StringIO()) as err, redirect_stdout(io.StringIO()):
            self.assertFalse(self.module.LocalPlatformSmoke("expense-tracker-ci").run(0.5))
        self.assertNotIn("secret", err.getvalue())
        self.assertLessEqual(len(err.getvalue()), 12000)

    def test_cleanup_preserves_volumes_by_default_and_removes_only_when_selected(self) -> None:
        for remove_volumes in (False, True):
            with self.subTest(remove_volumes=remove_volumes):
                _, commands, _, patches = self.harness()
                with patches[0], patches[1], patches[2], patches[3], redirect_stdout(io.StringIO()):
                    self.module.LocalPlatformSmoke("expense-tracker-ci", remove_volumes).run(20)
                for args in commands:
                    self.assertEqual(args[:4], ["docker", "compose", "--project-name", "expense-tracker-ci"])
                self.assertEqual("--volumes" in commands[-1], remove_volumes)
                self.assertEqual(commands[-1][-2:] if remove_volumes else commands[-1][-1:],
                                 ["--remove-orphans", "--volumes"] if remove_volumes else ["--remove-orphans"])

    def test_failed_start_still_cleans_up_without_leaking_subprocess_output(self) -> None:
        module = self.module
        calls: list[list[str]] = []

        def run(args: list[str], **kwargs: object) -> subprocess.CompletedProcess[str]:
            calls.append(args)
            if "up" in args:
                raise subprocess.CalledProcessError(1, args, output="MONGO_ROOT_PASSWORD=secret", stderr="secret")
            return subprocess.CompletedProcess(args, 0, "", "")

        with patch.object(module.subprocess, "run", side_effect=run), redirect_stderr(io.StringIO()) as err:
            self.assertFalse(module.LocalPlatformSmoke("expense-tracker-ci").run(5))
        self.assertIn("down", calls[-1])
        self.assertNotIn("secret", err.getvalue())

    def test_rejects_project_names_that_could_change_command_scope(self) -> None:
        for name in ("", "../other", "-other", "other project", "Other"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.module.LocalPlatformSmoke(name)


if __name__ == "__main__":
    unittest.main()
