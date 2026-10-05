"""Authentication topology contracts plus executable provider smoke seams."""
import json
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]


class AuthenticationTopologyTests(unittest.TestCase):
    def test_public_client_logout_has_no_secret_or_redirect_and_sanitizes_failure(self):
        from scripts.auth_topology import Provider, Browser, AuthSmokeFailure
        provider = Provider.__new__(Provider)
        provider.issuer = "http://localhost:8080/realms/expense-tracker"
        provider.browser = Browser(__import__("time").monotonic() + 5)
        with patch.object(provider.browser, "form", return_value=(204, {}, b"")) as form:
            provider.logout_mobile("private-refresh")
        self.assertEqual(form.call_args.args[1], {"client_id": "expense-tracker-mobile", "refresh_token": "private-refresh"})
        with patch.object(provider.browser, "form", return_value=(400, {}, b"private-provider-detail")):
            with self.assertRaisesRegex(AuthSmokeFailure, "native-current-logout"):
                provider.logout_mobile("private-refresh")
    def test_startup_precedence_harness_supplies_non_live_auth_settings(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location("verify_local_config", ROOT / "backend/tests/verify_local_config.py")
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        with patch.object(module.subprocess, "Popen") as process:
            process.return_value.communicate.return_value = ("", None)
            module.run_api()
        settings = process.call_args.kwargs["env"]
        self.assertEqual(settings.get("Authentication__Issuer"), "https://identity.example.invalid/realms/expense-tracker")
        self.assertEqual(settings.get("KeycloakAdmin__ClientId"), "expense-tracker-session-admin")
        self.assertIn("localhost", settings.get("ConnectionStrings__redis", ""))
    def test_static_auth_failure_is_bounded_and_not_published(self):
        from scripts import smoke_local_platform as module
        import subprocess
        with patch.object(module.subprocess, "run", side_effect=subprocess.CalledProcessError(1, ["node"], output="private-code-token")) as runner:
            with self.assertRaisesRegex(RuntimeError, "Static authentication checks failed") as failure:
                module.LocalPlatformSmoke("auth-ci")._check_static_authentication(__import__("time").monotonic() + 20)
        self.assertNotIn("private", str(failure.exception))
        self.assertTrue(runner.call_args.kwargs["timeout"] <= 20)
    def test_web_container_health_gates_dependencies_instead_of_ui_rendering(self):
        compose = json.loads((ROOT / "compose.yaml").read_text())
        self.assertIn("/health/ready", str(compose["services"]["web"]["healthcheck"]["test"]))

    def test_smoke_treats_signed_out_proxy_as_protected(self):
        from scripts.smoke_local_platform import CHECKS
        urls = dict(CHECKS)
        self.assertEqual(urls.get("web liveness"), "http://localhost:3000/health/live")
        self.assertEqual(urls.get("web readiness"), "http://localhost:3000/health/ready")

    def test_auth_smoke_failure_cannot_report_success_and_still_cleans_up(self):
        from scripts import smoke_local_platform as module
        from scripts.auth_topology import AuthSmokeFailure
        import io
        from contextlib import redirect_stderr
        calls = []
        def compose(*args, **kwargs):
            import subprocess
            calls.append(args)
            return subprocess.CompletedProcess([], 0, "", "")
        with patch.object(module.LocalPlatformSmoke, "_compose", side_effect=compose), \
             patch.object(module.LocalPlatformSmoke, "_check_once", return_value=(True, "")), \
             patch.object(module.LocalPlatformSmoke, "_check_authentication", side_effect=AuthSmokeFailure("dependency-recovery-deadline"), create=True), \
             redirect_stderr(io.StringIO()) as output:
            self.assertFalse(module.LocalPlatformSmoke("auth-ci", authentication=True).run(5))
        self.assertIn("authentication topology (dependency-recovery-deadline)", output.getvalue())
        self.assertIn("down", calls[-1])

    def test_unclassified_auth_failure_does_not_publish_exception_detail(self):
        from scripts import smoke_local_platform as module
        import io
        from contextlib import redirect_stderr
        import subprocess

        with patch.object(module.LocalPlatformSmoke, "_compose", return_value=subprocess.CompletedProcess([], 0, "", "")), \
             patch.object(module.LocalPlatformSmoke, "_check_once", return_value=(True, "")), \
             patch.object(module.LocalPlatformSmoke, "_check_authentication", side_effect=ValueError("private-token"), create=True), \
             redirect_stderr(io.StringIO()) as output:
            self.assertFalse(module.LocalPlatformSmoke("auth-ci", authentication=True).run(5))
        self.assertIn("FAIL authentication topology:", output.getvalue())
        self.assertNotIn("private-token", output.getvalue())

    def test_dependency_wait_reports_its_fixed_operation_category(self):
        from scripts.auth_topology import AuthSmokeFailure, AuthTopologySmoke
        import time

        smoke = AuthTopologySmoke(object(), {}, time.monotonic() - 1)
        try:
            with self.assertRaisesRegex(AuthSmokeFailure, "keycloak-restart-readiness"):
                smoke.wait("http://localhost:3000/health/ready", 200, "keycloak-restart-readiness")
        except TypeError:
            self.fail("dependency wait must accept a fixed operation category")

    def test_cleanup_failure_does_not_mask_primary_topology_failure(self):
        from scripts.auth_topology import AuthSmokeFailure, AuthTopologySmoke
        from types import SimpleNamespace
        import time

        class FailingProvider:
            def __init__(self):
                self.browser = SimpleNamespace(deadline=0)

            def create_user(self):
                raise AuthSmokeFailure("primary-operation")

            def cleanup(self):
                raise AuthSmokeFailure("disposable-user-cleanup")

        provider = FailingProvider()
        credentials = {"KEYCLOAK_ADMIN_PASSWORD": "private", "KEYCLOAK_WEB_CLIENT_SECRET": "private"}
        with patch("scripts.auth_topology.Provider", return_value=provider):
            with self.assertRaisesRegex(AuthSmokeFailure, "primary-operation"):
                AuthTopologySmoke(object(), credentials, time.monotonic() + 5).run()

    def test_unexpected_topology_error_is_mapped_to_fixed_stage(self):
        from scripts.auth_topology import AuthSmokeFailure, AuthTopologySmoke
        from types import SimpleNamespace
        import time

        class FailingProvider:
            def __init__(self):
                self.browser = SimpleNamespace(deadline=0)

            def create_user(self):
                raise TimeoutError("private infrastructure detail")

            def cleanup(self):
                return None

        credentials = {"KEYCLOAK_ADMIN_PASSWORD": "private", "KEYCLOAK_WEB_CLIENT_SECRET": "private"}
        with patch("scripts.auth_topology.Provider", return_value=FailingProvider()):
            with self.assertRaisesRegex(AuthSmokeFailure, "user-provisioning-stage") as failure:
                AuthTopologySmoke(object(), credentials, time.monotonic() + 5).run()
        self.assertNotIn("private infrastructure detail", str(failure.exception))

    def test_dependency_restore_does_not_mask_primary_readiness_failure(self):
        from scripts.auth_topology import AuthSmokeFailure, AuthTopologySmoke

        class ExpiredPlatform:
            @staticmethod
            def _remaining(_deadline):
                raise TimeoutError("private deadline detail")

            @staticmethod
            def _compose(*_args, **_kwargs):
                raise AssertionError("compose must not run after deadline calculation fails")

        smoke = AuthTopologySmoke(ExpiredPlatform(), {}, 0)
        try:
            smoke._restore_dependency("keycloak", AuthSmokeFailure("api-keycloak-outage-readiness"))
        except AttributeError:
            self.fail("topology smoke must preserve a primary failure during dependency restoration")
        with self.assertRaises(TimeoutError):
            smoke._restore_dependency("keycloak", None)

    def test_smoke_browser_receives_readiness_result_after_provider_timeout(self):
        from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
        from scripts.auth_topology import AuthSmokeFailure, Browser
        import threading
        import time

        class SlowUnavailableHandler(BaseHTTPRequestHandler):
            def do_GET(self):
                time.sleep(5.2)
                self.send_response(503)
                self.end_headers()

            def log_message(self, _format, *_args):
                pass

        server = ThreadingHTTPServer(("127.0.0.1", 0), SlowUnavailableHandler)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            try:
                status, _, _ = Browser(time.monotonic() + 7).request(
                    f"http://127.0.0.1:{server.server_port}/health/ready"
                )
            except AuthSmokeFailure:
                self.fail("smoke client timed out before bounded readiness returned")
            self.assertEqual(status, 503)
        finally:
            server.shutdown()
            server.server_close()
            thread.join(timeout=2)

    def test_mobile_callback_contract_agrees_with_imported_realm(self):
        realm = json.loads((ROOT / "deploy/keycloak/realms/expense-tracker-realm.json").read_text())
        app = json.loads((ROOT / "mobile/app.json").read_text())["expo"]
        mobile = next(c for c in realm["clients"] if c["clientId"] == "expense-tracker-mobile")
        self.assertEqual(mobile["redirectUris"], [app["scheme"] + "://auth/callback"])
        self.assertTrue(mobile["publicClient"])
        self.assertNotIn("secret", mobile)
        self.assertEqual(mobile["attributes"]["pkce.code.challenge.method"], "S256")

    def test_auth_diagnostics_never_print_raw_service_output(self):
        from scripts import smoke_local_platform as module
        import subprocess, io
        from contextlib import redirect_stderr
        with patch.object(module.LocalPlatformSmoke, "_compose", return_value=subprocess.CompletedProcess([], 0, "raw-subject code=secret email=user@test Cookie=session", "")), redirect_stderr(io.StringIO()) as output:
            module.LocalPlatformSmoke("auth-ci")._diagnostics()
        self.assertNotIn("raw-subject", output.getvalue())
        self.assertNotIn("secret", output.getvalue())


if __name__ == "__main__":
    unittest.main()
