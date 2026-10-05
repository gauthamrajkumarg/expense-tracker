import { spawn } from "node:child_process";
import { randomUUID } from "node:crypto";
import {
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  rename,
  rm,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { format } from "prettier";

const regenerateCommand = "npm --prefix frontend run api:generate";
const designTimeUri = "mongodb://openapi-generation.invalid:27017";
const maxDiagnosticBytes = 64 * 1024;
// OS directories and toolchain controls needed by Node, .NET, and NuGet; application settings stay private.
const toolEnvironmentNames = new Set([
  "allusersprofile",
  "appdata",
  "comspec",
  "commonprogramfiles",
  "commonprogramfiles(x86)",
  "commonprogramw6432",
  "dotnet_cli_home",
  "dotnet_cli_telemetry_optout",
  "dotnet_multilevel_lookup",
  "dotnet_nologo",
  "dotnet_roll_forward",
  "dotnet_root",
  "dotnet_skip_first_time_experience",
  "home",
  "homedrive",
  "homepath",
  "lang",
  "lc_all",
  "localappdata",
  "nuget_cert_revocation_mode",
  "nuget_http_cache_path",
  "nuget_packages",
  "os",
  "path",
  "pathext",
  "programdata",
  "programfiles",
  "programfiles(x86)",
  "programw6432",
  "public",
  "systemdrive",
  "systemroot",
  "temp",
  "tmp",
  "tmpdir",
  "usesharedcompilation",
  "userprofile",
  "windir",
  "xdg_cache_home",
  "xdg_config_home",
  "xdg_data_home",
]);

export function resolveContractPaths(scriptUrl) {
  const frontendRoot = resolve(dirname(fileURLToPath(scriptUrl)), "..");
  const repositoryRoot = resolve(frontendRoot, "..");
  return {
    repositoryRoot,
    frontendRoot,
    apiProject: join(
      repositoryRoot,
      "backend",
      "src",
      "ExpenseTracker.Api",
      "ExpenseTracker.Api.csproj",
    ),
    generatorCli: join(
      frontendRoot,
      "node_modules",
      "openapi-typescript",
      "bin",
      "cli.js",
    ),
    targetFile: join(
      frontendRoot,
      "src",
      "lib",
      "api",
      "generated",
      "schema.d.ts",
    ),
  };
}

function toolEnvironment() {
  return Object.fromEntries(
    Object.entries(process.env).filter(([name]) =>
      toolEnvironmentNames.has(name.toLowerCase()),
    ),
  );
}

function safeDiagnostic(value) {
  let message = String(value);
  const privateValues = Object.entries(process.env)
    .filter(
      ([name, entry]) =>
        !toolEnvironmentNames.has(name.toLowerCase()) &&
        entry?.length > 0 &&
        (entry.length >= 4 ||
          /secret|token|password|passphrase|credential|connection|api.?key|auth/i.test(
            name,
          )),
    )
    .map(([, entry]) => entry)
    .concat(designTimeUri)
    .sort((left, right) => right.length - left.length);
  for (const entry of privateValues) {
    message = message.replaceAll(entry, "[redacted]");
  }
  return message
    .replace(
      /\b(?:mongodb(?:\+srv)?|postgres(?:ql)?|mysql|redis|amqp|https?):\/\/[^\s"'<>]+/gi,
      "[redacted URI]",
    )
    .replace(
      /\b(password|secret|token|api[_-]?key|connection[_-]?string)\s*[:=]\s*(?:"[^"]*"|'[^']*'|[^\s,;]+)/gi,
      "$1=[redacted]",
    );
}

function stageError(stage, error) {
  return new Error(
    `${stage} failed: ${safeDiagnostic(error.message ?? error)}. Run ${regenerateCommand}.`,
  );
}

function runChild(file, args, options) {
  return new Promise((resolveChild, rejectChild) => {
    const child = spawn(file, args, {
      cwd: options.cwd,
      env: options.env,
      shell: false,
      windowsHide: true,
      stdio: ["ignore", "pipe", "pipe"],
    });
    let output = "";
    let truncated = false;
    const capture = (chunk) => {
      const remaining = maxDiagnosticBytes - Buffer.byteLength(output);
      if (remaining > 0)
        output += chunk.subarray(0, remaining).toString("utf8");
      if (chunk.length > remaining) truncated = true;
    };
    child.stdout.on("data", capture);
    child.stderr.on("data", capture);
    child.once("error", rejectChild);
    child.once("close", (code) => {
      if (code === 0) resolveChild();
      else
        rejectChild(
          new Error(
            `exit code ${code}: ${output}${truncated ? " [output truncated]" : ""}`,
          ),
        );
    });
  });
}

export async function runContractGeneration(options = {}) {
  const paths = options.paths ?? resolveContractPaths(import.meta.url);
  const execute = options.execute ?? runChild;
  const temporaryRoot = await (options.makeTemporaryDirectory ?? mkdtemp)(
    join(tmpdir(), "expense-tracker-openapi-"),
  );
  const documentDirectory = join(temporaryRoot, "openapi");
  const generatedFile = join(temporaryRoot, "schema.d.ts");
  try {
    await mkdir(documentDirectory);
    try {
      await execute(
        "dotnet",
        [
          "build",
          paths.apiProject,
          "--configuration",
          "Release",
          "--no-incremental",
          "-p:OpenApiGenerateDocumentsOnBuild=true",
          `-p:OpenApiDocumentsDirectory=${documentDirectory}`,
        ],
        {
          cwd: join(paths.repositoryRoot, "backend"),
          env: {
            ...toolEnvironment(),
            MongoDb__ConnectionString: designTimeUri,
            MongoDb__DatabaseName: "openapi-generation",
            Authentication__Issuer:
              "https://openapi-generation.invalid/realms/expense-tracker",
            Authentication__MetadataAddress:
              "https://openapi-generation.invalid/realms/expense-tracker/.well-known/openid-configuration",
            Authentication__Audience: "expense-tracker-api",
            KeycloakAdmin__BaseUrl: "https://openapi-generation.invalid",
            KeycloakAdmin__Realm: "expense-tracker",
            KeycloakAdmin__ClientId: "openapi-generation",
            KeycloakAdmin__ClientSecret: "design-time-only",
            ConnectionStrings__redis: "openapi-generation.invalid:6379",
          },
          shell: false,
        },
      );
    } catch (error) {
      throw stageError("dotnet build", error);
    }

    const documents = (await readdir(documentDirectory)).filter((name) =>
      name.endsWith(".json"),
    );
    if (documents.length !== 1 || documents[0] !== "ExpenseTracker.Api.json") {
      throw new Error(
        `Expected exactly one ExpenseTracker.Api.json OpenAPI document; found ${documents.length}. Run ${regenerateCommand}.`,
      );
    }
    let generated;
    try {
      await execute(
        process.execPath,
        [
          paths.generatorCli,
          join(documentDirectory, documents[0]),
          "--output",
          generatedFile,
        ],
        {
          cwd: paths.frontendRoot,
          env: toolEnvironment(),
          shell: false,
        },
      );
      generated = await readFile(generatedFile, "utf8");
    } catch (error) {
      throw stageError("openapi-typescript", error);
    }
    try {
      const formatted = await format(generated, {
        parser: "typescript",
        endOfLine: "lf",
      });
      return Buffer.from(`${formatted.replace(/(?:\r?\n)*$/, "")}\n`, "utf8");
    } catch (error) {
      throw stageError("generated-client formatting", error);
    }
  } finally {
    await rm(temporaryRoot, { recursive: true, force: true });
  }
}

export async function main(argv, dependencies = {}) {
  const [mode, ...extra] = argv;
  if (!["generate", "check"].includes(mode) || extra.length !== 0) {
    throw new Error(
      "Usage: node scripts/generate-api-client.mjs generate|check",
    );
  }
  const paths = dependencies.paths ?? resolveContractPaths(import.meta.url);
  const generate = dependencies.generate ?? runContractGeneration;
  const generated = await generate({ paths, execute: dependencies.execute });

  if (mode === "check") {
    let existing;
    try {
      existing = await readFile(paths.targetFile);
    } catch (error) {
      if (error.code !== "ENOENT") throw error;
      throw new Error(
        `Generated API client is missing at ${paths.targetFile}. Run ${regenerateCommand}.`,
      );
    }
    if (!existing.equals(generated)) {
      throw new Error(
        `Generated API client is stale at ${paths.targetFile}. Run ${regenerateCommand}.`,
      );
    }
    return;
  }

  await mkdir(dirname(paths.targetFile), { recursive: true });
  const sibling = `${paths.targetFile}.${randomUUID()}.tmp`;
  try {
    await writeFile(sibling, generated, { flag: "wx" });
    await rename(sibling, paths.targetFile);
  } catch (error) {
    throw stageError("atomic generated-file replacement", error);
  } finally {
    await rm(sibling, { force: true });
  }
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  main(process.argv.slice(2)).catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}
