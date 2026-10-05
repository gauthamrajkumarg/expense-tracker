import { test } from "node:test";
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { createServer } from "node:net";
import { request as httpRequest } from "node:http";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import { authEnv } from "../src/test/auth-env.ts";

// Run explicitly after packaging: node --test scripts/auth-standalone.integration.mjs.
// This exercises the real Next Node adapter, not browser-origin Request fixtures.
test(
  "wildcard standalone listener validates the configured public authority",
  { timeout: 20_000 },
  async () => {
    const reservation = createServer();
    await new Promise((resolve) => reservation.listen(0, "127.0.0.1", resolve));
    const port = reservation.address().port;
    await new Promise((resolve) => reservation.close(resolve));
    const origin = `http://localhost:${port}`;
    const child = spawn(
      process.execPath,
      [".next/standalone/standalone-bootstrap.mjs"],
      {
        cwd: fileURLToPath(new URL("../", import.meta.url)),
        windowsHide: true,
        env: {
          ...process.env,
          ...authEnv,
          HOSTNAME: "0.0.0.0",
          PORT: String(port),
          APP_ORIGIN: origin,
          OIDC_REDIRECT_URI: `${origin}/auth/callback`,
          API_BASE_URL: "http://127.0.0.1:59999",
          REDIS_URL: "redis://localhost:59998",
          OTEL_EXPORTER_OTLP_ENDPOINT: "",
        },
        stdio: ["ignore", "pipe", "pipe"],
      },
    );
    let ready = false;
    let exited = false;
    child.stdout.on("data", (chunk) => {
      if (String(chunk).includes("Ready")) ready = true;
    });
    child.stderr.resume();
    child.on("exit", () => {
      exited = true;
    });
    try {
      for (let attempt = 0; attempt < 100 && !ready && !exited; attempt++)
        await delay(100);
      assert.ok(ready, "standalone server must become ready");
      const live = await fetch(`${origin}/health/live`);
      assert.equal(live.status, 200);
      assert.deepEqual(await live.json(), { status: "live" });
      assert.equal(live.headers.get("cache-control"), "no-store");
      const started = Date.now();
      const dependencies = await fetch(`${origin}/health/ready`);
      assert.equal(dependencies.status, 503);
      assert.deepEqual(await dependencies.json(), { status: "unavailable" });
      assert.equal(dependencies.headers.get("cache-control"), "no-store");
      assert.ok(
        Date.now() - started < 7_000,
        "dependency failure must be bounded",
      );
      const session = await fetch(`${origin}/auth/session`);
      assert.equal(session.status, 200);
      assert.deepEqual(await session.json(), { authenticated: false });
      const page = await fetch(origin);
      assert.equal(page.status, 200);
      const html = await page.text();
      assert.ok(
        html.includes("Checking account"),
        "page includes the account controls without private session props",
      );
      assert.ok(
        !/synthetic-test-only|private-api|et_session=|accessToken|refreshToken/.test(
          html,
        ),
      );
      const proxy = await fetch(`${origin}/api/status`, {
        headers: {
          authorization: "synthetic-forged-bearer",
          "x-user-id": "another-user",
        },
      });
      assert.equal(proxy.status, 401);
      assert.deepEqual(await proxy.json(), {
        error: "Authentication required",
      });
      assert.equal(proxy.headers.get("cache-control"), "no-store");
      const stale = await fetch(`${origin}/api/status`, {
        headers: { cookie: "et_session=malformed" },
      });
      assert.equal(stale.status, 401);
      assert.ok(stale.headers.get("set-cookie").includes("Max-Age=0"));
      for (const method of ["POST", "PUT", "PATCH", "DELETE"]) {
        const hostile = await fetch(`${origin}/api/status`, {
          method,
          headers: { origin: "http://evil.test" },
        });
        assert.equal(hostile.status, 403);
        const legitimate = await fetch(`${origin}/api/status`, {
          method,
          headers: { origin, "sec-fetch-site": "same-origin" },
        });
        assert.equal(legitimate.status, 401);
      }
      const logout = await fetch(`${origin}/auth/logout`, {
        method: "POST",
        redirect: "manual",
        headers: { origin, "sec-fetch-site": "same-origin" },
      });
      assert.equal(logout.status, 303);
      assert.equal(logout.headers.get("location"), `${origin}/`);
      const crossOrigin = await fetch(`${origin}/auth/logout`, {
        method: "POST",
        redirect: "manual",
        headers: {
          origin: "http://evil.test",
          "sec-fetch-site": "same-origin",
        },
      });
      assert.equal(crossOrigin.status, 403);
      // Fetch normalizes Host to the destination authority. Raw HTTP must carry
      // the adversarial Host unchanged to exercise this security boundary.
      const forgedStatus = await new Promise((resolve, reject) => {
        const forged = httpRequest(
          `${origin}/auth/session`,
          {
            headers: {
              host: "evil.test",
              "x-forwarded-host": `localhost:${port}`,
              "x-forwarded-proto": "http",
            },
          },
          (response) => {
            response.resume();
            response.on("end", () => resolve(response.statusCode));
          },
        );
        forged.on("error", reject);
        forged.end();
      });
      assert.equal(forgedStatus, 403);
    } finally {
      const closed = new Promise((resolve) => child.once("close", resolve));
      child.kill();
      await Promise.race([closed, delay(3_000)]);
      if (!exited) child.kill("SIGKILL");
    }
  },
);
