import { spawn } from "node:child_process";
import { mkdir, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { describe, expect, it } from "vitest";

import { packageStandalone } from "./package-standalone.mjs";
import { authEnv } from "../src/test/auth-env.ts";

describe("standalone packaging", () => {
  it("includes browser scripts/styles and public assets in the runnable package", async () => {
    const directory = await mkdtemp(join(tmpdir(), "standalone-assets-"));
    const output = join(directory, "output");
    try {
      await mkdir(output);
      await mkdir(join(directory, ".next/static"), { recursive: true });
      await mkdir(join(directory, "public"));
      await writeFile(join(output, "package.json"), '{"type":"module"}');
      await writeFile(join(output, "server.js"), "");
      await writeFile(
        join(directory, ".next/static/browser.js"),
        "synthetic browser asset",
      );
      await writeFile(
        join(directory, "public/icon.svg"),
        "synthetic public asset",
      );
      await packageStandalone(output, directory);
      expect(
        await readFile(join(output, ".next/static/browser.js"), "utf8"),
      ).toBe("synthetic browser asset");
      expect(await readFile(join(output, "public/icon.svg"), "utf8")).toBe(
        "synthetic public asset",
      );
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });
  it.each(["API_BASE_URL", "OIDC_CLIENT_SECRET", "SESSION_ENCRYPTION_KEY"])(
    "rejects missing %s before importing the packaged server",
    async (setting) => {
      const outputDirectory = await mkdtemp(
        join(tmpdir(), "standalone-config-"),
      );
      let child;
      try {
        await writeFile(
          join(outputDirectory, "package.json"),
          JSON.stringify({ type: "module" }),
        );
        await writeFile(
          join(outputDirectory, "server.js"),
          'console.log("server imported");',
        );
        await packageStandalone(outputDirectory);
        const env = {
          ...process.env,
          ...authEnv,
          API_BASE_URL: "http://api:5000",
        };
        delete env[setting];
        child = spawn(process.execPath, ["standalone-bootstrap.mjs"], {
          cwd: outputDirectory,
          env,
        });
        let output = "";
        child.stdout.on("data", (data) => {
          output += data;
        });
        child.stderr.on("data", (data) => {
          output += data;
        });
        const code = await new Promise((resolve) =>
          child.once("close", resolve),
        );
        expect(code).not.toBe(0);
        expect(output).toContain(setting);
        expect(output).not.toContain("server imported");
      } finally {
        if (child && child.exitCode === null) child.kill("SIGKILL");
        await rm(outputDirectory, { recursive: true, force: true });
      }
    },
  );

  it("runs the packaged start contract with manual signal mode before import and shutdown", async () => {
    const outputDirectory = await mkdtemp(join(tmpdir(), "standalone-only-"));
    const eventFile = join(outputDirectory, "events.log");
    let child;

    try {
      await writeFile(
        join(outputDirectory, "package.json"),
        JSON.stringify({ type: "module", scripts: { start: "next start" } }),
      );
      await writeFile(
        join(outputDirectory, "server.js"),
        `import { appendFileSync } from "node:fs";
const append = (entry) => appendFileSync(process.env.STANDALONE_TEST_EVENTS, entry + "\\n");
append("import:" + process.env.NEXT_MANUAL_SIG_HANDLE);
if (process.env.NEXT_MANUAL_SIG_HANDLE !== "true") process.exit(7);
process.on("SIGTERM", () => {
  append("shutdown:start");
  setTimeout(() => { append("shutdown:done"); process.exit(143); }, 25);
});
process.on("message", (message) => {
  if (message === "stop") {
    append("shutdown:start");
    setTimeout(() => { append("shutdown:done"); process.exit(0); }, 25);
  }
});
`,
      );

      await packageStandalone(outputDirectory);
      const bundlePackage = JSON.parse(
        await readFile(join(outputDirectory, "package.json"), "utf8"),
      );
      const [runtime, ...args] = bundlePackage.scripts.start.split(/\s+/);
      child = spawn(runtime, args, {
        cwd: outputDirectory,
        env: {
          ...process.env,
          ...authEnv,
          API_BASE_URL: "http://api:5000",
          STANDALONE_TEST_EVENTS: eventFile,
        },
        stdio: ["ignore", "ignore", "ignore", "ipc"],
      });

      const deadline = Date.now() + 5_000;
      let events = "";
      while (Date.now() < deadline) {
        try {
          events = await readFile(eventFile, "utf8");
          if (events.includes("import:true")) break;
        } catch {
          // The server import has not written its startup event yet.
        }
        await delay(20);
      }
      expect(events).toContain("import:true");
      child.send("stop");
      await new Promise((resolve) => child.once("exit", resolve));

      events = await readFile(eventFile, "utf8");
      expect(events.indexOf("import:true")).toBeLessThan(
        events.indexOf("shutdown:start"),
      );
      expect(events.indexOf("shutdown:start")).toBeLessThan(
        events.indexOf("shutdown:done"),
      );
    } finally {
      if (child && child.exitCode === null) child.kill("SIGKILL");
      await rm(outputDirectory, { recursive: true, force: true });
    }
  }, 10_000);
});
