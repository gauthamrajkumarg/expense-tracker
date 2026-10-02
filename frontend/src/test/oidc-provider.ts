import { createHash, generateKeyPairSync, sign } from "node:crypto";
import { authEnv } from "./auth-env";

// Real signed protocol fixtures; only the provider's external HTTP boundary is replaced.
const keys = generateKeyPairSync("rsa", { modulusLength: 2048 });
export function providerFixture() {
  const issuer = authEnv.OIDC_ISSUER;
  const prefix = `${issuer}/protocol/openid-connect`;
  const metadata = {
    issuer,
    authorization_endpoint: `${prefix}/auth`,
    token_endpoint: `${prefix}/token`,
    jwks_uri: `${prefix}/certs`,
    end_session_endpoint: `${prefix}/logout`,
    response_types_supported: ["code"],
    subject_types_supported: ["public"],
    id_token_signing_alg_values_supported: ["RS256"],
    code_challenge_methods_supported: ["S256"],
    token_endpoint_auth_methods_supported: ["client_secret_basic"],
    authorization_response_iss_parameter_supported: true,
  };
  const calls: { url: URL; init: RequestInit }[] = [];
  let nonce = "";
  let challenge = "";
  let claims: Record<string, unknown> = {};
  let tokenError = false;
  let logoutError = false;
  let refreshIdToken = false;
  let omitIdToken = false;
  let corruptSignature = false;
  const token = () => {
    const now = Math.floor(Date.now() / 1000);
    const header = Buffer.from(
      JSON.stringify({ alg: "RS256", kid: "test-signing-key" }),
    ).toString("base64url");
    const payload = Buffer.from(
      JSON.stringify({
        iss: issuer,
        sub: "user-a",
        aud: authEnv.OIDC_CLIENT_ID,
        iat: now,
        exp: now + 900,
        nonce,
        ...claims,
      }),
    ).toString("base64url");
    const content = `${header}.${payload}`;
    const signature = sign("RSA-SHA256", Buffer.from(content), keys.privateKey);
    if (corruptSignature) signature[0] ^= 1;
    return `${content}.${signature.toString("base64url")}`;
  };
  const fetcher: typeof fetch = async (input, init = {}) => {
    const url = new URL(input instanceof Request ? input.url : String(input));
    calls.push({ url, init });
    if (url.pathname.endsWith("/.well-known/openid-configuration"))
      return Response.json(metadata);
    if (url.pathname.endsWith("/certs"))
      return Response.json({
        keys: [
          {
            ...keys.publicKey.export({ format: "jwk" }),
            kid: "test-signing-key",
            alg: "RS256",
            use: "sig",
          },
        ],
      });
    if (url.pathname.endsWith("/logout"))
      return new Response(logoutError ? "private-provider-detail" : null, {
        status: logoutError ? 503 : 302,
        headers: logoutError ? {} : { location: "http://localhost:3000/" },
      });
    if (url.pathname.endsWith("/token")) {
      const body = new URLSearchParams(String(init.body));
      if (
        body.get("grant_type") === "authorization_code" &&
        createHash("sha256")
          .update(body.get("code_verifier") ?? "")
          .digest("base64url") !== challenge
      )
        return Response.json(
          {
            error: "invalid_grant",
            error_description: "private-provider-detail",
          },
          { status: 400 },
        );
      if (tokenError)
        return Response.json(
          {
            error: "invalid_grant",
            error_description: "private-provider-detail",
          },
          { status: 400 },
        );
      const refresh = body.get("grant_type") === "refresh_token";
      return Response.json({
        access_token: refresh ? "new-private-access" : "private-access",
        refresh_token: refresh ? "new-private-refresh" : "private-refresh",
        token_type: "Bearer",
        expires_in: 900,
        ...(!omitIdToken && (!refresh || refreshIdToken)
          ? { id_token: token() }
          : {}),
      });
    }
    throw new Error("unexpected provider URL");
  };
  return {
    metadata,
    calls,
    fetcher,
    token,
    setLogin: (url: URL) => {
      nonce = url.searchParams.get("nonce") ?? "";
      challenge = url.searchParams.get("code_challenge") ?? "";
    },
    setClaims: (value: Record<string, unknown>) => {
      claims = value;
    },
    failTokens: () => {
      tokenError = true;
    },
    failLogout: () => {
      logoutError = true;
    },
    returnRefreshIdToken: () => {
      refreshIdToken = true;
    },
    omitIdToken: () => {
      omitIdToken = true;
    },
    corruptSignature: () => {
      corruptSignature = true;
    },
  };
}
