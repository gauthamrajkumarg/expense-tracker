"""Static import contract; live Keycloak import is verified by integration tests."""

import json
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[2]
REALM_PATH = ROOT / "deploy/keycloak/realms/expense-tracker-realm.json"


class KeycloakRealmTests(unittest.TestCase):
    def setUp(self) -> None:
        self.assertTrue(REALM_PATH.is_file(), "Development realm export is missing")
        self.realm = json.loads(REALM_PATH.read_text(encoding="utf-8"))
        self.clients = {client["clientId"]: client for client in self.realm["clients"]}

    def test_realm_has_expected_clients_and_token_lifetime(self) -> None:
        self.assertEqual(self.realm["realm"], "expense-tracker")
        self.assertTrue(self.realm["enabled"])
        self.assertEqual(self.realm["accessTokenLifespan"], 900)
        self.assertEqual(set(self.clients), {
            "expense-tracker-web", "expense-tracker-mobile", "expense-tracker-session-admin",
        })
        self.assertEqual({role["name"] for role in self.realm["roles"]["realm"]}, {"user"})
        for name in ("expense-tracker-web", "expense-tracker-mobile"):
            client = self.clients[name]
            with self.subTest(client=name):
                self.assertEqual(client["protocol"], "openid-connect")
                self.assertTrue(client["enabled"])
                self.assertTrue(client["standardFlowEnabled"])
                self.assertFalse(client["implicitFlowEnabled"])
                self.assertFalse(client["directAccessGrantsEnabled"])
                audiences = [mapper for mapper in client["protocolMappers"]
                             if mapper["protocolMapper"] == "oidc-audience-mapper"]
                self.assertEqual(len(audiences), 1)
                self.assertEqual(audiences[0]["config"]["included.custom.audience"], "expense-tracker-api")
                self.assertEqual(audiences[0]["config"]["access.token.claim"], "true")
                self.assertEqual(audiences[0]["config"]["id.token.claim"], "false")
        web = self.clients["expense-tracker-web"]
        self.assertEqual(web["redirectUris"], ["http://localhost:3000/auth/callback"])
        self.assertEqual(web["webOrigins"], ["http://localhost:3000"])
        self.assertEqual(web["attributes"]["pkce.code.challenge.method"], "S256")

    def test_mobile_client_is_public_and_requires_pkce(self) -> None:
        mobile = self.clients["expense-tracker-mobile"]
        self.assertTrue(mobile["publicClient"])
        self.assertNotIn("secret", mobile)
        self.assertFalse(mobile["serviceAccountsEnabled"])
        self.assertEqual(mobile["attributes"]["pkce.code.challenge.method"], "S256")
        self.assertEqual(mobile["redirectUris"], ["expensetracker://auth/callback"])
        self.assertEqual(mobile["webOrigins"], [])

    def test_confidential_secrets_are_environment_placeholders(self) -> None:
        for name, secret in (
            ("expense-tracker-web", "${KEYCLOAK_WEB_CLIENT_SECRET}"),
            ("expense-tracker-session-admin", "${KEYCLOAK_SESSION_ADMIN_CLIENT_SECRET}"),
        ):
            client = self.clients[name]
            with self.subTest(client=name):
                self.assertFalse(client["publicClient"])
                self.assertEqual(client["clientAuthenticatorType"], "client-secret")
                self.assertEqual(client["secret"], secret)
        self.assertFalse(self.clients["expense-tracker-web"]["serviceAccountsEnabled"])
        admin = self.clients["expense-tracker-session-admin"]
        self.assertTrue(admin["serviceAccountsEnabled"])
        self.assertFalse(admin["standardFlowEnabled"])
        self.assertFalse(admin["implicitFlowEnabled"])
        self.assertFalse(admin["directAccessGrantsEnabled"])
        self.assertFalse(admin["fullScopeAllowed"])
        self.assertEqual(admin["redirectUris"], [])
        self.assertEqual(admin["webOrigins"], [])

    def test_session_admin_has_only_required_management_permission(self) -> None:
        self.assertEqual(self.realm.get("clientScopeMappings"), {
            "realm-management": [{
                "client": "expense-tracker-session-admin", "roles": ["manage-users"],
            }],
        })
        self.assertEqual(self.clients["expense-tracker-session-admin"]["defaultClientScopes"], ["roles"])

    def test_realm_enables_registration_and_password_recovery(self) -> None:
        self.assertTrue(self.realm["registrationAllowed"])
        self.assertTrue(self.realm["resetPasswordAllowed"])

    def test_realm_contains_no_human_seed_users(self) -> None:
        self.assertEqual(self.realm.get("users"), [{
            "username": "service-account-expense-tracker-session-admin",
            "enabled": True,
            "serviceAccountClientId": "expense-tracker-session-admin",
            "clientRoles": {"realm-management": ["manage-users"]},
        }])


if __name__ == "__main__":
    unittest.main()
