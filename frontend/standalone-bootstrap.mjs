import { readServerConfig, readAuthConfig } from "./server-config.mjs";

readServerConfig(process.env);
readAuthConfig(process.env);
process.env.NEXT_MANUAL_SIG_HANDLE = "true";
await import("./server.js");
