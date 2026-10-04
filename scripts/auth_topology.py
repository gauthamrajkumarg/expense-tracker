"""Disposable real-provider protocol checks. Never print provider bodies or credentials."""
from __future__ import annotations

import base64
import hashlib
import http.client
import json
import math
import secrets
import socket
import sys
import time
import urllib.parse
from html.parser import HTMLParser
from http.cookies import SimpleCookie


class AuthSmokeFailure(RuntimeError):
    """Only fixed operation categories may escape a live check."""


def require(value: object, category: str) -> None:
    if not value:
        raise AuthSmokeFailure(category)


class LoginForm(HTMLParser):
    def __init__(self):
        super().__init__()
        self.action = ""
        self.fields = {}
        self.registration = False
        self.recovery = False

    def handle_starttag(self, tag, attrs):
        values = dict(attrs)
        if tag == "form" and values.get("id") == "kc-form-login":
            self.action = values.get("action", "")
        if tag == "input" and values.get("type") == "hidden" and values.get("name"):
            self.fields[values["name"]] = values.get("value", "")
        if tag == "a":
            href = values.get("href", "")
            self.registration |= "registration" in href
            self.recovery |= "reset-credentials" in href


class Browser:
    def __init__(self, deadline: float):
        self.deadline = deadline
        self.cookies: dict[str, dict[str, str]] = {}
        self.sensitive: set[str] = set()

    def request(self, url: str, method="GET", body=None, headers=None):
        """Manual redirects; an absolute deadline covers headers and every body read."""
        parsed = urllib.parse.urlsplit(url)
        require(parsed.scheme == "http" and parsed.hostname in ("localhost", "127.0.0.1") and parsed.port, "request-authority")
        remaining = min(5.0, self.deadline - time.monotonic())
        require(remaining > 0, "request-deadline")
        connection = http.client.HTTPConnection(parsed.hostname, parsed.port, timeout=remaining)
        operation_deadline = min(self.deadline, time.monotonic() + 5.0)
        request_headers = dict(headers or {})
        stored = self.cookies.get(parsed.hostname, {})
        if stored:
            request_headers["Cookie"] = "; ".join(f"{key}={value}" for key, value in stored.items())
        try:
            connection.request(method, urllib.parse.urlunsplit(("", "", parsed.path or "/", parsed.query, "")), body, request_headers)
            # Existing platform transport applies the absolute deadline even to
            # dripping headers, including read-ahead and body socket reads.
            from scripts.smoke_local_platform import _DeadlineSocket
            response = http.client.HTTPResponse(_DeadlineSocket(connection.sock, operation_deadline))
            response.begin()
            status, response_headers = response.status, response.getheaders()
            payload = bytearray()
            while True:
                require(time.monotonic() < operation_deadline, "request-deadline")
                chunk = response.read1(4096)
                if not chunk:
                    break
                payload.extend(chunk)
                require(len(payload) <= 262144, "response-size")
            for name, value in response_headers:
                if name.lower() == "set-cookie":
                    cookie = SimpleCookie()
                    cookie.load(value)
                    for key, morsel in cookie.items():
                        self.sensitive.add(morsel.value)
                        jar = self.cookies.setdefault(parsed.hostname, {})
                        if morsel["max-age"] == "0":
                            jar.pop(key, None)
                        else:
                            jar[key] = morsel.value
            return status, dict((name.lower(), value) for name, value in response_headers), bytes(payload)
        except AuthSmokeFailure:
            raise
        except Exception:
            raise AuthSmokeFailure("http-dependency") from None
        finally:
            connection.close()

    def json(self, url, method="GET", value=None, headers=None):
        payload = json.dumps(value) if value is not None else None
        status, response_headers, body = self.request(url, method, payload, {"Content-Type": "application/json", **(headers or {})})
        require(200 <= status < 300, "json-operation-status")
        try:
            return json.loads(body) if body else None
        except ValueError:
            raise AuthSmokeFailure("json-operation-body") from None

    def form(self, url, values):
        return self.request(url, "POST", urllib.parse.urlencode(values), {"Content-Type": "application/x-www-form-urlencoded"})


class Provider:
    def __init__(self, origin: str, admin_password: str, web_secret: str, deadline: float):
        self.origin = origin
        self.issuer = origin + "/realms/expense-tracker"
        self.web_secret = web_secret
        self.browser = Browser(deadline)
        self.browser.sensitive.update((admin_password, web_secret))
        # Disposable bootstrap password stays in process memory only. Do not
        # lengthen master/application token lifetimes to accommodate a smoke run.
        self._admin_password = admin_password
        self.invalidate_admin()
        self.users = []
        realm = self.admin_call("")
        require(realm.get("registrationAllowed") and realm.get("resetPasswordAllowed") and realm.get("accessTokenLifespan") == 900, "imported-realm-settings")
        for client_id, public, redirects in (("expense-tracker-mobile", True, ["expensetracker://auth/callback"]),
            ("expense-tracker-web", False, ["http://localhost:3000/auth/callback"]), ("expense-tracker-session-admin", False, [])):
            clients = self.admin_call("/clients?clientId=" + client_id)
            require(len(clients) == 1, "imported-client")
            client = clients[0]
            require(client.get("publicClient") == public and client.get("redirectUris") == redirects and not client.get("directAccessGrantsEnabled"), "imported-client-contract")
        metadata = self.browser.json(self.issuer + "/.well-known/openid-configuration")
        require(metadata.get("issuer") == self.issuer and metadata.get("jwks_uri") == self.issuer + "/protocol/openid-connect/certs", "imported-discovery")
        require(self.browser.json(metadata["jwks_uri"]).get("keys"), "imported-signing-keys")

    def invalidate_admin(self):
        self.admin = ""
        self._admin_expires_at = 0

    def _acquire_admin(self):
        self.invalidate_admin()
        started = time.monotonic()
        status, _, body = self.browser.form(self.origin + "/realms/master/protocol/openid-connect/token", {
            "grant_type": "password", "client_id": "admin-cli", "username": "admin", "password": self._admin_password,
        })
        require(status == 200, "bootstrap-admin")
        try:
            tokens = json.loads(body)
            self.browser.sensitive.update(tokens[key] for key in ("access_token", "refresh_token", "id_token")
                if isinstance(tokens.get(key), str) and tokens[key])
            token, lifetime = tokens["access_token"], tokens["expires_in"]
            require(isinstance(token, str) and token and type(lifetime) in (int, float)
                and math.isfinite(lifetime) and lifetime > 0, "bootstrap-admin")
            expiry = started + lifetime - min(5, lifetime / 10)
            require(time.monotonic() < expiry, "bootstrap-admin")
            self.admin, self._admin_expires_at = token, expiry
        except (ValueError, KeyError, TypeError, AttributeError, OverflowError):
            raise AuthSmokeFailure("bootstrap-admin") from None

    def admin_call(self, path, method="GET", value=None):
        require((path == "" or path.startswith("/")) and ".." not in path, "admin-path")
        for attempt in range(2):
            if not self.admin or time.monotonic() >= self._admin_expires_at:
                self._acquire_admin()
            status, _, body = self.browser.request(self.origin + "/admin/realms/expense-tracker" + path,
                method, json.dumps(value) if value is not None else None,
                {"Content-Type": "application/json", "Authorization": "Bearer " + self.admin})
            # A definite 401 means the authorization gate rejected the request;
            # retry once with a new grant. Never retry ambiguous I/O/5xx or 403.
            if status == 401:
                self.invalidate_admin()
                if attempt == 0:
                    continue
            require(200 <= status < 300, "admin-operation-status")
            try:
                return json.loads(body) if body else None
            except ValueError:
                raise AuthSmokeFailure("admin-operation-body") from None

    def create_user(self):
        username, password = "auth-smoke-" + secrets.token_hex(8), secrets.token_hex(24)
        self.browser.sensitive.update((username, password))
        self.admin_call("/users", "POST", {"username": username, "enabled": True,
            "firstName": "Disposable", "lastName": "Smoke", "email": username + "@example.invalid", "emailVerified": True,
            "credentials": [{"type": "password", "value": password, "temporary": False}]})
        users = self.admin_call("/users?username=" + username + "&exact=true")
        require(len(users) == 1, "user-provisioning")
        subject = users[0]["id"]
        self.users.append(subject)
        self.browser.sensitive.update((subject, username + "@example.invalid"))
        return {"username": username, "password": password, "subject": subject}

    def authenticate(self, browser: Browser, authorization_url: str, user: dict, redirect_uri: str):
        require(authorization_url.startswith(self.issuer + "/protocol/openid-connect/auth?"), "authorization-authority")
        status, _, body = browser.request(authorization_url)
        require(status == 200, "login-form")
        form = LoginForm()
        form.feed(body.decode("utf8"))
        require(form.registration and form.recovery, "self-service-links")
        require(form.action.startswith(self.origin + "/realms/expense-tracker/login-actions/authenticate?"), "login-form-authority")
        status, headers, _ = browser.form(form.action, {**form.fields, "username": user["username"], "password": user["password"], "credentialId": ""})
        callback = headers.get("location", "")
        require(status in (302, 303) and callback.startswith(redirect_uri + "?"), "authorization-callback")
        query = urllib.parse.parse_qs(urllib.parse.urlsplit(callback).query)
        require(len(query.get("code", [])) == 1 and len(query.get("state", [])) == 1 and "error" not in query, "authorization-response")
        browser.sensitive.update(query["code"] + query["state"])
        return callback

    def login_mobile(self, user: dict):
        browser = Browser(self.browser.deadline)
        verifier, state = secrets.token_urlsafe(32), secrets.token_urlsafe(32)
        browser.sensitive.update((verifier, state))
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
        redirect = "expensetracker://auth/callback"
        url = self.issuer + "/protocol/openid-connect/auth?" + urllib.parse.urlencode({"client_id": "expense-tracker-mobile",
            "response_type": "code", "scope": "openid", "redirect_uri": redirect, "state": state,
            "code_challenge": challenge, "code_challenge_method": "S256"})
        callback = self.authenticate(browser, url, user, redirect)
        query = urllib.parse.parse_qs(urllib.parse.urlsplit(callback).query)
        require(query["state"] == [state], "native-state")
        status, _, body = browser.form(self.issuer + "/protocol/openid-connect/token", {"grant_type": "authorization_code",
            "client_id": "expense-tracker-mobile", "code": query["code"][0], "code_verifier": verifier, "redirect_uri": redirect})
        require(status == 200, "native-token-exchange")
        tokens = json.loads(body)
        for name in ("access_token", "refresh_token", "id_token"):
            require(tokens.get(name), "native-token-response")
            self.browser.sensitive.add(tokens[name])
        self.browser.sensitive.update(browser.sensitive)
        return tokens

    def logout_mobile(self, refresh_token):
        status, _, _ = self.browser.form(self.issuer + "/protocol/openid-connect/logout", {
            "client_id": "expense-tracker-mobile", "refresh_token": refresh_token,
        })
        require(status == 204, "native-current-logout")

    def refresh(self, refresh_token):
        status, _, body = self.browser.form(self.issuer + "/protocol/openid-connect/token", {
            "grant_type": "refresh_token", "client_id": "expense-tracker-mobile", "refresh_token": refresh_token,
        })
        if status == 200:
            tokens = json.loads(body)
            self.browser.sensitive.update(tokens.get(key, "") for key in ("access_token", "refresh_token", "id_token"))
            return tokens
        require(status == 400 and json.loads(body).get("error") == "invalid_grant", "refresh-rejection")
        return None

    def cleanup(self):
        self.invalidate_admin()
        failures = 0
        for subject in self.users:
            try:
                self.admin_call("/users/" + subject, "DELETE")
            except Exception:
                failures += 1
        require(failures == 0, "disposable-user-cleanup")


class AuthTopologySmoke:
    def __init__(self, platform, credentials, deadline):
        self.platform, self.credentials, self.deadline = platform, credentials, deadline
        self.stage = "provider-bootstrap-stage"

    def redis(self, *args):
        result = self.platform._compose("exec", "-T", "redis", "sh", "-ec",
            'export REDISCLI_AUTH="$REDIS_PASSWORD"; exec redis-cli --raw "$@"', "auth-smoke", *args,
            timeout=min(5, self.platform._remaining(self.deadline)), capture=True)
        return result.stdout.strip()

    def wait(self, url, expected, category="dependency-recovery-deadline"):
        browser = Browser(self.deadline)
        while time.monotonic() < self.deadline:
            try:
                if browser.request(url)[0] == expected:
                    return
            except AuthSmokeFailure:
                pass
            time.sleep(min(0.5, max(0, self.deadline - time.monotonic())))
        raise AuthSmokeFailure(category)

    def _restore_dependency(self, service, primary_failure):
        try:
            self.platform._compose("start", service, timeout=min(30, self.platform._remaining(self.deadline)))
        except Exception:
            if primary_failure is None:
                raise

    def _check_private_logs(self, provider, browsers):
        # Capture privately, compare ephemeral values and JWT/query shapes,
        # then discard. Raw logs never become failure diagnostics/artifacts.
        provider.browser.sensitive.update(value for browser in browsers for value in browser.sensitive)
        provider.browser.sensitive.update(value for value in self.credentials.values()
            if isinstance(value, str) and value and value != "__SET_IN_IGNORED_DOT_ENV__")
        logs = self.platform._compose("logs", "--no-color", "--no-log-prefix", "--since", self.platform._run_started_at,
            "--tail", "1000", "web", "api", "otel-collector", timeout=min(5, self.platform._remaining(self.deadline)), capture=True).stdout
        require(not any(value and value in logs for value in provider.browser.sensitive), "telemetry-private-value")
        import re
        require(not re.search(r"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+|(?:code|state|code_verifier|refresh_token|id_token)=", logs), "telemetry-credential-shape")

    def run(self):
        try:
            self._run()
        except AuthSmokeFailure:
            raise
        except Exception:
            raise AuthSmokeFailure(self.stage) from None

    def _run(self):
        self.stage = "provider-bootstrap-stage"
        provider = Provider("http://localhost:8080", self.credentials["KEYCLOAK_ADMIN_PASSWORD"],
            self.credentials["KEYCLOAK_WEB_CLIENT_SECRET"], self.deadline)
        browsers = []
        try:
            self.stage = "user-provisioning-stage"
            user, other = provider.create_user(), provider.create_user()
            def login(person):
                browser = Browser(self.deadline)
                status, headers, _ = browser.request("http://localhost:3000/auth/login")
                require(status == 303, "web-login-start")
                callback = provider.authenticate(browser, headers.get("location", ""), person, "http://localhost:3000/auth/callback")
                status, _, _ = browser.request(callback)
                require(status == 303, "web-login-callback")
                require(browser.json("http://localhost:3000/auth/session") == {"authenticated": True}, "web-session")
                require(browser.request("http://localhost:3000/api/status")[0] == 200, "protected-proxy")
                browsers.append(browser)
                return browser
            # Short-lived tokens drive the real BFF refresh branch immediately.
            self.stage = "web-current-session-stage"
            provider.admin_call("", "PUT", {"accessTokenLifespan": 30})
            try:
                current = login(user)
            finally:
                provider.admin_call("", "PUT", {"accessTokenLifespan": 900})
            sid = current.cookies["localhost"].get("et_session", "")
            require(len(sid) == 43, "opaque-cookie")
            encrypted = self.redis("GET", "auth:expense-tracker:session:" + sid)
            require(encrypted.startswith("v1.") and "access_token" not in encrypted and user["subject"] not in encrypted, "encrypted-session")
            status, _, _ = current.request("http://localhost:3000/auth/logout", "POST", headers={"Origin": "http://localhost:3000"})
            require(status == 303 and self.redis("EXISTS", "auth:expense-tracker:session:" + sid) == "0", "current-logout")
            require(current.json("http://localhost:3000/auth/session") == {"authenticated": False}, "current-signed-out")
            self.stage = "native-current-session-stage"
            native_current = provider.login_mobile(other)
            provider.logout_mobile(native_current["refresh_token"])
            require(provider.refresh(native_current["refresh_token"]) is None, "native-current-refresh-invalidation")
            self.stage = "multi-session-stage"
            first, second, cross_user = login(user), login(user), login(other)
            tokens = provider.login_mobile(user)
            refreshed = provider.refresh(tokens["refresh_token"])
            require(refreshed, "live-refresh")
            # Restart the identity process without dropping PostgreSQL or volumes.
            self.stage = "keycloak-restart-stage"
            provider.invalidate_admin()
            self.platform._compose("restart", "keycloak", timeout=min(30, self.platform._remaining(self.deadline)))
            self.wait("http://localhost:3000/health/ready", 200, "keycloak-restart-readiness")
            persisted = provider.admin_call("/users/" + user["subject"])
            require(persisted["username"] == user["username"], "postgres-identity-persistence")
            # Fresh metadata readiness fails during an outage; liveness stays up.
            self.stage = "keycloak-outage-stage"
            self.platform._compose("stop", "keycloak", timeout=min(30, self.platform._remaining(self.deadline)))
            provider.invalidate_admin()
            try:
                self.wait("http://localhost:5000/health", 503, "api-keycloak-outage-readiness")
                self.wait("http://localhost:3000/health/ready", 503, "web-keycloak-outage-readiness")
                require(Browser(self.deadline).request("http://localhost:5000/alive")[0] == 200, "api-live-outage")
                require(Browser(self.deadline).request("http://localhost:3000/health/live")[0] == 200, "web-live-outage")
            finally:
                self._restore_dependency("keycloak", sys.exc_info()[1])
            self.stage = "keycloak-recovery-stage"
            self.wait("http://localhost:5000/health", 200, "api-keycloak-recovery-readiness")
            self.wait("http://localhost:3000/health/ready", 200, "web-keycloak-recovery-readiness")
            self.stage = "redis-outage-stage"
            self.platform._compose("stop", "redis", timeout=min(30, self.platform._remaining(self.deadline)))
            try:
                self.wait("http://localhost:3000/health/ready", 503, "web-redis-outage-readiness")
                require(Browser(self.deadline).request("http://localhost:5000/health")[0] == 200, "api-independent-of-redis")
                require(Browser(self.deadline).request("http://localhost:3000/health/live")[0] == 200, "web-live-redis-outage")
            finally:
                self._restore_dependency("redis", sys.exc_info()[1])
            self.stage = "redis-recovery-stage"
            self.wait("http://localhost:3000/health/ready", 200, "web-redis-recovery-readiness")
            self.stage = "global-logout-stage"
            status, _, _ = first.request("http://localhost:3000/auth/logout-all", "POST", headers={"Origin": "http://localhost:3000"})
            require(status == 303, "global-logout")
            require(self.redis("EXISTS", "auth:expense-tracker:user:" + user["subject"] + ":sessions") == "0", "global-index-cleanup")
            require(second.json("http://localhost:3000/auth/session") == {"authenticated": False}, "other-device-logout")
            require(cross_user.json("http://localhost:3000/auth/session") == {"authenticated": True}, "cross-user-preservation")
            require(provider.refresh(refreshed["refresh_token"]) is None, "global-refresh-invalidation")
            self.stage = "disabled-account-stage"
            disabled = provider.login_mobile(other)
            provider.admin_call("/users/" + other["subject"], "PUT", {"enabled": False})
            require(provider.refresh(disabled["refresh_token"]) is None, "disabled-account-refresh")
        finally:
            # Cleanup gets its own small deadline even after the check budget ends.
            primary_failure = sys.exc_info()[1]
            if primary_failure is None:
                self.stage = "disposable-user-cleanup-stage"
            provider.browser.deadline = time.monotonic() + 10
            try:
                provider.cleanup()
            except Exception:
                if primary_failure is None:
                    raise
        # Include credentials newly issued for cleanup in the successful run's
        # final private scan as well. Failed flows never report topology success.
        self.stage = "private-log-scan-stage"
        self._check_private_logs(provider, browsers)
