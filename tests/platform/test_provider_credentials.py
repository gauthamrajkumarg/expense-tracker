"""Real Provider expiry/cleanup behavior with only external HTTP substituted."""
import json
import io
from contextlib import redirect_stdout, redirect_stderr
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from scripts.auth_topology import Provider, Browser, AuthSmokeFailure, AuthTopologySmoke


class ProviderCredentialsTests(unittest.TestCase):
    def setUp(self):
        self.now = 0
        self.grants = 0
        self.admin_requests = 0
        self.reject = 0
        self.rejection_status = 401
        self.grant_status = 200
        self.ttl = 60
        self.clock = patch("scripts.auth_topology.time.monotonic", side_effect=lambda: self.now)
        self.http = patch.object(Browser, "request", side_effect=self.request)
        self.clock.start()
        self.http.start()
        self.addCleanup(self.clock.stop)
        self.addCleanup(self.http.stop)
        self.provider = Provider("http://localhost:8080", "synthetic-admin-password", "synthetic-web-secret", 600)
        self.admin_requests = 0

    def request(self, url, method="GET", body=None, headers=None):
        origin = "http://localhost:8080"
        if "/realms/master/" in url:
            self.grants += 1
            self.issued = self.now
            payload = {"access_token": f"synthetic-admin-{self.grants}", "expires_in": self.ttl, "refresh_token": f"synthetic-refresh-{self.grants}"}
            return self.grant_status, {}, json.dumps(payload).encode()
        if "/admin/" in url:
            self.admin_requests += 1
            if self.reject:
                self.reject -= 1
                return self.rejection_status, {}, b"private-provider-body"
            if self.now >= self.issued + 60:
                return 401, {}, b"private-expired-token"
            if headers.get("Authorization") != f"Bearer synthetic-admin-{self.grants}":
                return 401, {}, b"private-stale-token"
            if "/clients?clientId=" in url:
                name = url.split("=")[-1]
                redirects = {"expense-tracker-mobile": ["expensetracker://auth/callback"], "expense-tracker-web": ["http://localhost:3000/auth/callback"], "expense-tracker-session-admin": []}
                payload = [{"publicClient": name.endswith("mobile"), "redirectUris": redirects[name], "directAccessGrantsEnabled": False}]
            elif "/users/" in url:
                return 204, {}, b""
            else:
                payload = {"registrationAllowed": True, "resetPasswordAllowed": True, "accessTokenLifespan": 900}
        elif "openid-configuration" in url:
            payload = {"issuer": origin + "/realms/expense-tracker", "jwks_uri": origin + "/realms/expense-tracker/protocol/openid-connect/certs"}
        else:
            payload = {"keys": [{"kty": "RSA"}]}
        return 200, {}, json.dumps(payload).encode()

    def test_renews_before_expiry_and_after_expiry_without_extending_lifetime(self):
        self.now = 54
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])
        self.assertEqual(self.grants, 1)
        self.now = 55
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])
        self.assertEqual(self.grants, 2)
        self.now = 116
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])
        self.assertEqual(self.grants, 3)
        self.assertIn("synthetic-refresh-3", self.provider.browser.sensitive)

    def test_unauthorized_admin_operation_reacquires_at_most_once(self):
        self.reject = 1
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])
        self.assertEqual((self.grants, self.admin_requests), (2, 2))
        self.reject = 2
        with self.assertRaisesRegex(AuthSmokeFailure, "admin-operation-status"):
            self.provider.admin_call("")
        self.assertEqual((self.grants, self.admin_requests), (3, 4))

    def test_forbidden_is_not_retried_and_does_not_publish_provider_body(self):
        self.reject = 1
        self.rejection_status = 403
        with self.assertRaises(AuthSmokeFailure) as failure:
            self.provider.admin_call("/users/synthetic-user", "DELETE")
        self.assertNotIn("private", str(failure.exception))
        self.assertEqual((self.grants, self.admin_requests), (1, 1))

    def test_cleanup_reacquires_expired_credentials_with_its_new_budget(self):
        self.provider.users = ["synthetic-user"]
        self.now = 601
        self.provider.browser.deadline = self.now + 10
        self.provider.cleanup()
        self.assertEqual((self.grants, self.admin_requests), (2, 1))

    def test_bad_grant_expiry_is_sanitized_and_later_healthy_grant_recovers(self):
        self.now = 61
        for lifetime in (0, -1, True, "60", None, float("nan"), float("inf"), 10 ** 400):
            self.ttl = lifetime
            with self.subTest(lifetime_type=type(lifetime).__name__):
                with self.assertRaisesRegex(AuthSmokeFailure, "bootstrap-admin"):
                    self.provider.admin_call("")
        self.ttl = 60
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])

    def test_restart_invalidation_does_not_reuse_an_unexpired_admin_token(self):
        self.now = 20
        self.provider.invalidate_admin()
        self.assertTrue(self.provider.admin_call("")["registrationAllowed"])
        self.assertEqual(self.grants, 2)

    def test_private_scan_rejects_every_deployment_secret_without_printing_it(self):
        credentials = {name: "synthetic-private-" + name for name in ("MONGO_ROOT_PASSWORD", "KEYCLOAK_DB_PASSWORD",
            "KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET", "REDIS_PASSWORD", "SESSION_ENCRYPTION_KEY")}
        for value in credentials.values():
            with self.subTest(credential=value.split("-")[-1]):
                platform = SimpleNamespace(_run_started_at="2026-10-04T00:00:00Z", _remaining=lambda _: 5,
                    _compose=lambda *args, **kwargs: SimpleNamespace(stdout="log leak " + value))
                output = io.StringIO()
                with redirect_stdout(output), redirect_stderr(output):
                    with self.assertRaisesRegex(AuthSmokeFailure, "telemetry-private-value"):
                        AuthTopologySmoke(platform, credentials, 600)._check_private_logs(self.provider, [])
                self.assertEqual(output.getvalue(), "")
