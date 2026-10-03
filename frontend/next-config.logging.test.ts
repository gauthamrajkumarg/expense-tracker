// @vitest-environment node
import { createRequire } from "node:module";
import { describe, expect, it, vi } from "vitest";
import { PHASE_PRODUCTION_BUILD } from "next/constants";
import type { NextConfig } from "next";
import createNextConfig from "./next.config";

const { logRequests } = createRequire(import.meta.url)(
  "next/dist/server/dev/log-requests.js",
) as {
  logRequests(
    request: { url: string; method: string },
    response: { statusCode: number },
    config: NextConfig["logging"],
    start: bigint,
    end: bigint,
  ): void;
};
describe("framework callback log privacy", () => {
  it.each([
    "/auth/callback?code=synthetic-private-code&state=synthetic-private-state",
    "/auth/callback?error=synthetic-private-error&error_description=synthetic-private-description&state=synthetic-private-state",
  ])(
    "suppresses sensitive query values through the installed Next development logger",
    (url) => {
      const captured: string[] = [];
      const stdout = vi
        .spyOn(process.stdout, "write")
        .mockImplementation((chunk) => {
          captured.push(String(chunk));
          return true;
        });
      try {
        // Positive control proves the real framework logger sees this URL.
        logRequests(
          { url, method: "GET" },
          { statusCode: 400 },
          undefined,
          BigInt(1),
          BigInt(2),
        );
        expect(captured.join("")).toContain("synthetic-private-");
        captured.length = 0;
        logRequests(
          { url, method: "GET" },
          { statusCode: 400 },
          createNextConfig(PHASE_PRODUCTION_BUILD).logging,
          BigInt(1),
          BigInt(2),
        );
        expect(captured.join("")).not.toContain("synthetic-private-");
        expect(captured.join("")).toBe("");
      } finally {
        stdout.mockRestore();
      }
    },
  );
});
