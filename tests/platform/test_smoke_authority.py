"""The committed smoke probes must survive the real packaged web Host guard."""

import json
import os
import shutil
import socket
import subprocess
import time
import unittest

from scripts.smoke_local_platform import CHECKS, ROOT, LocalPlatformSmoke


class PackagedSmokeAuthorityTests(unittest.TestCase):
    @unittest.skipUnless(
        (ROOT / "frontend/.next/standalone/standalone-bootstrap.mjs").is_file()
        and shutil.which("node"),
        "Build and package frontend before the runtime authority regression",
    )
    def test_smoke_public_authority_proceeds_and_ip_authority_is_rejected(self):
        configured = json.loads((ROOT / "compose.yaml").read_text())["services"]["web"]["environment"]["APP_ORIGIN"]
        with socket.socket() as reservation:
            reservation.bind(("127.0.0.1", 0))
            port = reservation.getsockname()[1]
        origin = configured.replace(":3000", f":{port}")
        environment = {
            **os.environ,
            "HOSTNAME": "0.0.0.0", "PORT": str(port),
            "APP_ORIGIN": origin, "OIDC_REDIRECT_URI": origin + "/auth/callback",
            "OIDC_ISSUER": "http://localhost:8080/realms/expense-tracker",
            "OIDC_DISCOVERY_URL": "http://localhost:59997/realms/expense-tracker/.well-known/openid-configuration",
            "OIDC_CLIENT_ID": "expense-tracker-web",
            "OIDC_CLIENT_SECRET": "synthetic-runtime-test-only",
            "REDIS_URL": "redis://localhost:59998/0",
            "SESSION_ENCRYPTION_KEY": "ab" * 32,
            "API_BASE_URL": "http://localhost:59999",
            "OTEL_EXPORTER_OTLP_ENDPOINT": "",
        }
        process = subprocess.Popen(
            [shutil.which("node"), ".next/standalone/standalone-bootstrap.mjs"],
            cwd=ROOT / "frontend", env=environment,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        )
        smoke = LocalPlatformSmoke("authority-regression")
        deadline = time.monotonic() + 15
        try:
            while True:
                try:
                    smoke._probe(origin + "/health/live", deadline)
                    break
                except OSError:
                    if process.poll() is not None or time.monotonic() >= deadline:
                        self.fail("Packaged web server did not start")
                    time.sleep(0.1)
            url = dict(CHECKS)["signed-out web API proxy"].replace(":3000", f":{port}")
            self.assertEqual(smoke._probe(url, deadline, 401), b'{"error":"Authentication required"}')
            with self.assertRaisesRegex(ValueError, "HTTP 403"):
                smoke._probe(f"http://127.0.0.1:{port}/api/status", deadline, 401)
        finally:
            process.terminate()
            try:
                process.wait(timeout=3)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=3)
