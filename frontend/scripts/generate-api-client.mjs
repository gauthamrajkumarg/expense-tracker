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

const regenerateCommand = "npm --prefix frontend run api:generate";
const designTimeUri = "mongodb://openapi-generation.invalid:27017";
const maxDiagnosticBytes = 64 * 1024;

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

function safeDiagnostic(value) {
  return String(value).replaceAll(designTimeUri, "[redacted design-time URI]");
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
  const temporaryRoot = await mkdtemp(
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
          cwd: paths.repositoryRoot,
          env: {
            ...process.env,
            MongoDb__ConnectionString: designTimeUri,
            MongoDb__DatabaseName: "openapi-generation",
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
          env: Object.fromEntries(
            Object.entries(process.env).filter(
              ([name]) => !name.toLowerCase().startsWith("mongodb__"),
            ),
          ),
          shell: false,
        },
      );
      const generated = await readFile(generatedFile, "utf8");
      return Buffer.from(`${generated.replace(/(?:\r?\n)*$/, "")}\n`, "utf8");
    } catch (error) {
      throw stageError("openapi-typescript", error);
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
    console.error(safeDiagnostic(error.message));
    process.exitCode = 1;
  });
}
