"""Private stdin/stdout protocol for the .NET disposable identity fixture.

stdout contains ephemeral credentials for the parent test process. Never run
this helper interactively or publish its output. All failures are fixed labels.
"""
from __future__ import annotations
import json
import os
import secrets
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from scripts.auth_topology import Browser, Provider, require


def port():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


def prerequisites():
    if not shutil.which("docker"):
        return "Docker CLI unavailable"
    try:
        subprocess.run(["docker", "info"], check=True, capture_output=True, timeout=10)
        subprocess.run(["docker", "compose", "version"], check=True, capture_output=True, timeout=10)
        if os.environ.get("AUTH_LIVE_TESTS") != "1":
            for image in ("quay.io/keycloak/keycloak:26.6.3", "postgres:17.11-bookworm", "redis:8.2.7-alpine"):
                subprocess.run(["docker", "image", "inspect", image], check=True, capture_output=True, timeout=5)
    except Exception:
        return "Docker engine/Compose or cached pinned identity images unavailable; AUTH_LIVE_TESTS=1 requires live startup"
    return None


def serve():
    project = os.environ.get("AUTH_FIXTURE_PROJECT", "et-auth-" + secrets.token_hex(8))
    require(re.fullmatch(r"et-auth-[a-f0-9]{32}", project) is not None if "AUTH_FIXTURE_PROJECT" in os.environ else True, "fixture-project")
    keycloak_port, redis_port = port(), port()
    values = {key: secrets.token_hex(24) for key in ("KEYCLOAK_DB_PASSWORD", "KEYCLOAK_ADMIN_PASSWORD", "KEYCLOAK_WEB_CLIENT_SECRET", "KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET", "REDIS_PASSWORD")}
    temporary = tempfile.TemporaryDirectory(prefix="expense-tracker-auth-")
    compose_path = Path(temporary.name) / "compose.json"
    source = json.loads((ROOT / "compose.yaml").read_text(encoding="utf8"))
    services = {key: source["services"][key] for key in ("keycloak-postgres", "redis", "keycloak")}
    services["keycloak"]["ports"] = [f"127.0.0.1:{keycloak_port}:8080"]
    services["keycloak"]["environment"]["KC_HOSTNAME"] = f"http://localhost:{keycloak_port}"
    services["keycloak"]["volumes"] = [{"type": "bind", "source": str(ROOT / "deploy/keycloak/realms"), "target": "/opt/keycloak/data/import", "read_only": True}]
    services["redis"]["ports"] = [f"127.0.0.1:{redis_port}:6379"]
    compose_path.write_text(json.dumps({"services": services, "volumes": {"keycloak-postgres-data": {}, "redis-data": {}}}), encoding="utf8")
    if os.name != "nt":
        compose_path.chmod(0o600)
    environment = {**os.environ, **values}
    def compose(*args, timeout=30):
        return subprocess.run(["docker", "compose", "--file", str(compose_path), "--project-name", project, *args],
            cwd=ROOT, env=environment, check=True, capture_output=True, text=True, timeout=timeout)
    origin = f"http://localhost:{keycloak_port}"
    def wait():
        deadline = time.monotonic() + 45
        while time.monotonic() < deadline:
            try:
                if Browser(deadline).request(origin + "/realms/expense-tracker/.well-known/openid-configuration")[0] == 200:
                    return
            except Exception:
                pass
            time.sleep(0.5)
        raise RuntimeError("provider-startup")
    provider = None
    try:
        compose("up", "--detach", "--wait", timeout=120)
        wait()
        provider = Provider(origin, values["KEYCLOAK_ADMIN_PASSWORD"], values["KEYCLOAK_WEB_CLIENT_SECRET"], time.monotonic() + 20)
        configuration = {
            "Authentication:Issuer": provider.issuer,
            "Authentication:MetadataAddress": provider.issuer + "/.well-known/openid-configuration",
            "Authentication:Audience": "expense-tracker-api",
            "KeycloakAdmin:BaseUrl": origin, "KeycloakAdmin:Realm": "expense-tracker",
            "KeycloakAdmin:ClientId": "expense-tracker-session-admin", "KeycloakAdmin:ClientSecret": values["KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET"],
            "ConnectionStrings:redis": f"localhost:{redis_port},password={values['REDIS_PASSWORD']},connectTimeout=5000,syncTimeout=5000,asyncTimeout=5000,abortConnect=false",
            "MongoDb:ConnectionString": "mongodb://localhost:27017", "MongoDb:DatabaseName": "auth_fixture",
        }
        print(json.dumps({"configuration": configuration}), flush=True)
        user = None
        for line in sys.stdin:
            command = json.loads(line)
            name = command["command"]
            provider.browser.deadline = time.monotonic() + 30
            if name == "stop":
                break
            if name == "login":
                user = provider.create_user()
                response = {"user": user, "tokens": provider.login_mobile(user)}
            elif name == "refresh":
                response = {"valid": provider.refresh(command["value"]) is not None}
            elif name == "logout":
                provider.logout_mobile(command["value"])
                response = {}
            elif name == "disable":
                provider.admin_call("/users/" + user["subject"], "PUT", {"enabled": False})
                response = {}
            elif name == "restart":
                provider.invalidate_admin()
                compose("restart", "keycloak")
                wait()
                response = {}
            elif name == "persisted":
                record = provider.admin_call("/users/" + user["subject"])
                response = {"persisted": record["username"] == user["username"]}
            elif name == "stop-provider":
                provider.invalidate_admin()
                compose("stop", "keycloak")
                response = {}
            elif name == "start-provider":
                compose("start", "keycloak")
                wait()
                response = {}
            elif name == "expired":
                provider.admin_call("", "PUT", {"accessTokenLifespan": 2})
                try:
                    expiry_user = provider.create_user()
                    response = {"access_token": provider.login_mobile(expiry_user)["access_token"]}
                    time.sleep(3)
                finally:
                    provider.admin_call("", "PUT", {"accessTokenLifespan": 900})
            else:
                raise RuntimeError("fixture-command")
            print(json.dumps(response), flush=True)
    except Exception:
        print(json.dumps({"error": "Live identity fixture failed"}), flush=True)
        return 1
    finally:
        try:
            compose("down", "--remove-orphans", "--volumes", timeout=30)
        except Exception:
            print(json.dumps({"error": "Disposable identity cleanup failed"}), flush=True)
            return 1
        finally:
            temporary.cleanup()
    return 0


if __name__ == "__main__":
    if len(sys.argv) == 2 and sys.argv[1] == "--prerequisites":
        reason = prerequisites()
        print(reason or "available")
        raise SystemExit(1 if reason else 0)
    raise SystemExit(serve())
