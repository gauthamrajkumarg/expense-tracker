import type { NextConfig } from "next";
import {
  PHASE_DEVELOPMENT_SERVER,
  PHASE_PRODUCTION_SERVER,
} from "next/constants";
import { readServerConfig, readAuthConfig } from "./server-config.mjs";

export default function createNextConfig(phase: string): NextConfig {
  if (phase === PHASE_DEVELOPMENT_SERVER || phase === PHASE_PRODUCTION_SERVER) {
    readServerConfig(process.env);
    readAuthConfig(process.env);
  }
  return {
    output: "standalone",
    experimental: { agentUpgrade: "security" },
    // Next's default development access logger prints callback code/state and
    // provider-controlled errors verbatim. Disable this unredacted URL channel.
    logging: { incomingRequests: false },
  };
}
