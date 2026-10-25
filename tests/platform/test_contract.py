"""Source contracts and an explicit Docker Compose rendering gate."""

from __future__ import annotations

import fnmatch
import json
import os
import re
import shutil
import subprocess
import unittest
from dataclasses import dataclass
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


@dataclass(frozen=True)
class ComposeContract:
    services: dict
    volumes: dict


def load_compose_contract(path: Path) -> ComposeContract:
    """Validate the source JSON/YAML subset without claiming Docker rendered it."""
    source = json.loads(path.read_text(encoding="utf-8"))
    return ComposeContract(source["services"], source["volumes"])


class PlatformContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.compose = load_compose_contract(ROOT / "compose.yaml")
        cls.raw = json.loads((ROOT / "compose.yaml").read_text(encoding="utf-8"))

    def test_live_mongo_gate_covers_ledger_and_import_persistence(self) -> None:
        workflow = (ROOT / ".github/workflows/platform-ci.yml").read_text(encoding="utf-8")
        selections = re.findall(r"dotnet test tests/ExpenseTracker.IntegrationTests --filter '([^']+)'", workflow)
        self.assertEqual(len(selections), 1, "Require one live Mongo union after Compose health")
        self.assertEqual(set(selections[0].split("|")), {
            "FullyQualifiedName~" + suite for suite in (
                "LedgerMongoIntegrationTests", "ExchangeRateMongoIntegrationTests",
                "TransactionNormalizationMongoTests", "DemoDataMongoTests",
                "ImportPreparationMongoTests", "ImportCommitMongoTests", "ImportJobsMongoTests",
            )
        })
        self.assertIn("--env LEDGER_LIVE_TESTS=1", workflow)
        self.assertIn("--env LEDGER_MONGO_CONNECTION_STRING", workflow)
        self.assertLess(workflow.index("Start transaction-capable Compose Mongo"), workflow.index(selections[0]))

    def test_docker_compose_renders_supplied_file(self) -> None:
        if not shutil.which("docker"):
            if os.getenv("CI"):
                self.fail("CI requires Docker Compose rendering")
            self.skipTest("Docker unavailable locally; CI requires this render test")
        path = ROOT / "compose.yaml"
        result = subprocess.run(
            ["docker", "compose", "--file", str(path), "--env-file", str(ROOT / ".env.example"), "config", "--format", "json"],
            cwd=ROOT,
            check=True,
            capture_output=True,
            text=True,
        )
        rendered = json.loads(result.stdout)
        self.assertEqual(set(rendered["services"]), {"web", "api", "mongodb", "otel-collector", "keycloak-postgres", "redis", "keycloak"})
        self.assertIn("mongodb-data", rendered["volumes"])

    def test_exact_default_services_and_persistence(self) -> None:
        self.assertEqual(set(self.compose.services), {"web", "api", "mongodb", "otel-collector", "keycloak-postgres", "redis", "keycloak"})
        self.assertIn("mongodb-data", self.compose.volumes)
        self.assertTrue(any("mongodb-data:/data/db" in str(m) for m in self.raw["services"]["mongodb"]["volumes"]))

    def test_mongo_authentication_and_health(self) -> None:
        mongo = self.raw["services"]["mongodb"]
        self.assertIn("MONGO_INITDB_ROOT_USERNAME", mongo["environment"])
        self.assertIn("MONGO_INITDB_ROOT_PASSWORD", mongo["environment"])
        self.assertIn("--auth", str(mongo.get("command", "")))
        self.assertEqual(mongo["healthcheck"]["test"], ["CMD", "/bin/sh", "/ledger-entrypoint.sh", "health"])
        health = (ROOT / "deploy/mongodb/ledger-entrypoint.sh").read_text(encoding="utf8")
        self.assertIn("mongosh", health)
        self.assertIn("--username", health)
        self.assertIn("--password", health)
        self.assertIn("ping", health)

    def test_health_gated_dependency_chain_with_fail_open_collector(self) -> None:
        services = self.raw["services"]
        self.assertIn("keycloak", services)
        self.assertEqual(services["keycloak"]["depends_on"], {"keycloak-postgres": {"condition": "service_healthy"}})
        self.assertEqual(services["api"]["depends_on"], {"mongodb": {"condition": "service_healthy"}, "keycloak": {"condition": "service_healthy"}})
        self.assertEqual(services["web"]["depends_on"], {"api": {"condition": "service_healthy"}, "keycloak": {"condition": "service_healthy"}, "redis": {"condition": "service_healthy"}})
        for name in ("api", "web"):
            self.assertNotIn("otel-collector", services[name].get("depends_on", {}))
            self.assertIn("healthcheck", services[name])

    def test_public_ports_and_health_paths(self) -> None:
        services = self.raw["services"]
        self.assertIn("3000:3000", services["web"]["ports"])
        self.assertIn("5000:5000", services["api"]["ports"])
        self.assertIn("/health", str(services["api"]["healthcheck"]["test"]))
        self.assertIn("http://127.0.0.1:3000/health/ready", str(services["web"]["healthcheck"]["test"]))
        collector = services["otel-collector"]
        self.assertIn("4317", str(collector["ports"]))
        self.assertIn("4318", str(collector["ports"]))

    def test_identity_storage_readiness_and_secret_guards(self) -> None:
        services = self.compose.services
        for name in ("keycloak-postgres", "redis", "keycloak"):
            self.assertIn(name, services)
        postgres = services["keycloak-postgres"]
        redis = services["redis"]
        keycloak = services["keycloak"]
        for name in ("keycloak-postgres", "redis"):
            self.assertNotIn("ports", services[name])
            self.assertIn(f"{name}-data", self.compose.volumes)
            self.assertIn("healthcheck", services[name])
        for service in (postgres, redis, keycloak):
            self.assertRegex(service["image"], r":\d+\.\d+(?:\.\d+)?(?:[-\w.]*)$")
            self.assertIn("__SET_IN_IGNORED_DOT_ENV__", str(service["command"]))
        self.assertEqual(postgres["environment"]["POSTGRES_DB"], "keycloak")
        self.assertIn("pg_isready", str(postgres["healthcheck"]["test"]))
        self.assertIn("redis-cli", str(redis["healthcheck"]["test"]))
        self.assertIn("--appendonly", str(redis["command"]))
        self.assertEqual(keycloak["environment"]["KC_DB"], "postgres")
        self.assertEqual(keycloak["environment"]["KC_DB_URL_HOST"], "keycloak-postgres")
        self.assertEqual(keycloak["environment"]["KC_HOSTNAME"], "http://localhost:8080")
        self.assertEqual(keycloak["environment"]["KC_HOSTNAME_BACKCHANNEL_DYNAMIC"], "true")
        self.assertEqual(keycloak["ports"], ["127.0.0.1:8080:8080"])
        self.assertIn("--import-realm", str(keycloak["command"]))
        self.assertIn("./deploy/keycloak/realms:/opt/keycloak/data/import:ro", keycloak["volumes"])
        self.assertIn("/health/ready", str(keycloak["healthcheck"]["test"]))
        self.assertIn("/dev/tcp/localhost/9000", str(keycloak["healthcheck"]["test"]))
        for key in ("KEYCLOAK_WEB_CLIENT_SECRET", "KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET"):
            self.assertIn("${" + key + ":?", keycloak["environment"][key])

    def test_identity_runtime_contract_is_private_and_issuer_is_browser_reachable(self) -> None:
        api = self.compose.services["api"]["environment"]
        web = self.compose.services["web"]["environment"]
        self.assertEqual(api.get("Authentication__Issuer"), "http://localhost:8080/realms/expense-tracker")
        self.assertEqual(api["Authentication__MetadataAddress"], "http://keycloak:8080/realms/expense-tracker/.well-known/openid-configuration")
        self.assertEqual(api["Authentication__Audience"], "expense-tracker-api")
        self.assertEqual(api["KeycloakAdmin__ClientId"], "expense-tracker-session-admin")
        self.assertIn("${KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET:?", api["KeycloakAdmin__ClientSecret"])
        self.assertNotIn("OIDC_CLIENT_SECRET", api)
        self.assertNotIn("REDIS_URL", api)
        self.assertEqual(api["ConnectionStrings__redis"], "redis:6379,password=${REDIS_PASSWORD:?Set REDIS_PASSWORD in ignored .env}")
        self.assertFalse(any("KEYCLOAK_WEB_CLIENT_SECRET" in value for value in api.values()))
        self.assertEqual(web["OIDC_ISSUER"], "http://localhost:8080/realms/expense-tracker")
        self.assertEqual(web["OIDC_DISCOVERY_URL"], "http://keycloak:8080/realms/expense-tracker/.well-known/openid-configuration")
        self.assertEqual(web["OIDC_CLIENT_ID"], "expense-tracker-web")
        self.assertEqual(web["OIDC_REDIRECT_URI"], "http://localhost:3000/auth/callback")
        self.assertIn("${KEYCLOAK_WEB_CLIENT_SECRET:?", web["OIDC_CLIENT_SECRET"])
        self.assertEqual(web["APP_ORIGIN"], "http://localhost:3000")
        self.assertIn("${SESSION_ENCRYPTION_KEY:?", web["SESSION_ENCRYPTION_KEY"])
        self.assertNotIn("SESSION_ENCRYPTION_KEY", api)
        self.assertIn("@redis:6379", web["REDIS_URL"])
        self.assertFalse(any(key.startswith("KeycloakAdmin__") for key in web))
        self.assertFalse(any("KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET" in value for value in web.values()))
        self.assertFalse(any(key.startswith("NEXT_PUBLIC_") for key in web))

    def test_local_compose_exposes_development_openapi_without_changing_image_default(self) -> None:
        self.assertEqual(self.raw["services"]["api"]["environment"].get("ASPNETCORE_ENVIRONMENT"), "Development")
        dockerfile = (ROOT / "backend" / "Dockerfile").read_text(encoding="utf-8")
        self.assertIn("ASPNETCORE_ENVIRONMENT=Production", dockerfile)

    def test_private_runtime_configuration_and_otlp(self) -> None:
        services = self.raw["services"]
        self.assertEqual(services["web"]["environment"]["API_BASE_URL"], "http://api:5000")
        self.assertNotIn("NEXT_PUBLIC_API_BASE_URL", services["web"]["environment"])
        api_env = services["api"]["environment"]
        self.assertIn("MongoDb__ConnectionString", api_env)
        self.assertEqual(api_env["MongoDb__DatabaseName"], "expense_tracker")
        for service in ("api", "web"):
            env = services[service]["environment"]
            self.assertIn("OTEL_SERVICE_NAME", env)
            self.assertEqual(env["OTEL_EXPORTER_OTLP_ENDPOINT"], "http://otel-collector:4318")
        self.assertEqual(services["web"]["environment"]["OTEL_EXPORTER_OTLP_PROTOCOL"], "http/json")

    def test_collector_pipeline_is_bounded_and_debug_only(self) -> None:
        content = (ROOT / "deploy" / "otel-collector.yaml").read_text(encoding="utf-8")
        self.assertTrue(content.lstrip().startswith("{"), "Collector must use structurally parseable JSON/YAML")
        collector = json.loads(content)
        protocols = collector["receivers"]["otlp"]["protocols"]
        self.assertEqual(protocols, {
            "grpc": {"endpoint": "0.0.0.0:4317"},
            "http": {"endpoint": "0.0.0.0:4318"},
        })
        self.assertEqual(set(collector["processors"]), {"memory_limiter", "batch"})
        self.assertGreater(collector["processors"]["memory_limiter"]["limit_mib"], 0)
        self.assertEqual(set(collector["exporters"]), {"debug"})
        pipelines = collector["service"]["pipelines"]
        self.assertEqual(set(pipelines), {"traces", "metrics", "logs"})
        for pipeline in pipelines.values():
            self.assertEqual(pipeline, {
                "receivers": ["otlp"],
                "processors": ["memory_limiter", "batch"],
                "exporters": ["debug"],
            })

    def test_images_are_multistage_nonroot_and_runtime_configured(self) -> None:
        for folder in ("backend", "frontend"):
            dockerfile = (ROOT / folder / "Dockerfile").read_text(encoding="utf-8")
            self.assertGreaterEqual(len(re.findall(r"(?m)^FROM ", dockerfile)), 2)
            self.assertRegex(dockerfile, r"(?m)^USER (?!root\b)\S+")
            self.assertIn("STOPSIGNAL SIGTERM", dockerfile)
            self.assertNotIn("COPY .env", dockerfile)
            self.assertNotIn("NEXT_PUBLIC_API_BASE_URL", dockerfile)
        ignore = (ROOT / ".dockerignore").read_text(encoding="utf-8")
        for entry in (".env", "**/node_modules", "**/bin", "**/obj", "**/appsettings.Local.json", "**/appsettings.Development.json", "**/appsettings.*.example.json"):
            self.assertIn(entry, ignore)

    def test_docker_context_excludes_nested_environment_files(self) -> None:
        rules = [line.strip() for line in (ROOT / ".dockerignore").read_text(encoding="utf-8").splitlines()
                 if line.strip() and not line.startswith("#")]
        self.assertIn("**/.env", rules)
        self.assertIn("**/.env.*", rules)
        self.assertFalse(any(rule.startswith("!") and ".env" in rule for rule in rules))

        def ignored(path: str) -> bool:
            return any(fnmatch.fnmatchcase(path, rule) for rule in rules)

        for path in (".env", ".env.example", "frontend/.env", "frontend/.env.local", "frontend/config/.env.production"):
            self.assertTrue(ignored(path), path)

    def test_committed_platform_config_has_no_literal_credentials(self) -> None:
        example = (ROOT / ".env.example").read_text(encoding="utf-8")
        self.assertRegex(example, r"(?m)^MONGO_ROOT_USERNAME=__SET_IN_IGNORED_DOT_ENV__$")
        self.assertRegex(example, r"(?m)^MONGO_ROOT_PASSWORD=__SET_IN_IGNORED_DOT_ENV__$")
        for path in (ROOT / "compose.yaml", ROOT / ".env.example", ROOT / "backend" / "Dockerfile", ROOT / "frontend" / "Dockerfile", ROOT / "deploy" / "otel-collector.yaml"):
            content = path.read_text(encoding="utf-8")
            for match in re.finditer(r"mongodb://([^\r\n\"']*)@", content):
                self.assertIn("${MONGO_ROOT_USERNAME", match.group(1), path)
                self.assertIn("${MONGO_ROOT_PASSWORD", match.group(1), path)

    def test_example_values_cannot_start_the_database(self) -> None:
        example = (ROOT / ".env.example").read_text(encoding="utf-8")
        self.assertIn("__SET_IN_IGNORED_DOT_ENV__", example)
        mongo = self.raw["services"]["mongodb"]
        self.assertEqual(mongo["entrypoint"], ["/bin/sh", "-ec"])
        self.assertIn("__SET_IN_IGNORED_DOT_ENV__", str(mongo["command"]))
        connection = self.raw["services"]["api"]["environment"]["MongoDb__ConnectionString"]
        self.assertIn("authSource=admin", connection)
        self.assertRegex(connection, r"\$\{MONGO_ROOT_PASSWORD")


class DemoComposeContractTests(unittest.TestCase):
    def test_private_opt_in_is_exposed_only_to_api(self):
        services = json.loads((ROOT / "compose.yaml").read_text(encoding="utf-8"))["services"]
        self.assertEqual("${DEMO_DATA_ENABLED:-false}", services["api"]["environment"].get("DemoData__Enabled"))
        for name, service in services.items():
            if name != "api":
                self.assertFalse(any("DEMO" in key.upper() for key in service.get("environment", {})))
            self.assertFalse(any(key.startswith("NEXT_PUBLIC_") and "DEMO" in key.upper() for key in service.get("environment", {})))

    def test_rendered_default_and_explicit_opt_in(self):
        if not shutil.which("docker"):
            self.skipTest("Docker unavailable locally; source contract checked separately")
        for flag, expected in [(None, "false"), ("true", "true")]:
            environment = dict(os.environ)
            environment.pop("DEMO_DATA_ENABLED", None)
            if flag is not None:
                environment["DEMO_DATA_ENABLED"] = flag
            result = subprocess.run(["docker", "compose", "--file", str(ROOT / "compose.yaml"),
                                     "--env-file", str(ROOT / ".env.example"), "config", "--format", "json"],
                                    cwd=ROOT, env=environment, capture_output=True, text=True, check=True)
            services = json.loads(result.stdout)["services"]
            self.assertEqual(expected, services["api"]["environment"]["DemoData__Enabled"])
            self.assertFalse(any("DEMO" in key.upper() for key in services["web"]["environment"]))


if __name__ == "__main__":
    unittest.main()
