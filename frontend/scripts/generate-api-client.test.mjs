import {
  mkdtemp,
  mkdir,
  readFile,
  readdir,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { afterEach, describe, expect, it } from "vitest";

import {
  main,
  resolveContractPaths,
  runContractGeneration,
} from "./generate-api-client.mjs";

const scratch = [];
const designTimeUri = "mongodb://openapi-generation.invalid:27017";

async function fixture() {
  const root = await mkdtemp(join(tmpdir(), "api-contract-test-"));
  scratch.push(root);
  const targetFile = join(
    root,
    "frontend",
    "src",
    "lib",
    "api",
    "generated",
    "schema.d.ts",
  );
  await mkdir(dirname(targetFile), { recursive: true });
  return {
    root,
    paths: {
      repositoryRoot: root,
      frontendRoot: join(root, "frontend"),
      apiProject: join(
        root,
        "backend",
        "src",
        "ExpenseTracker.Api",
        "ExpenseTracker.Api.csproj",
      ),
      generatorCli: join(
        root,
        "frontend",
        "node_modules",
        "openapi-typescript",
        "bin",
        "cli.js",
      ),
      targetFile,
    },
  };
}

function fakeCommands({
  schemaNames = ["ExpenseTracker.Api.json"],
  generated = "export type paths = {};",
  failAt,
} = {}) {
  const calls = [];
  const execute = async (file, args, options) => {
    calls.push({ file, args, options });
    if (file === "dotnet") {
      if (failAt === "build") throw new Error(`build failed ${designTimeUri}`);
      const outputArg = args.find((arg) =>
        arg.startsWith("-p:OpenApiDocumentsDirectory="),
      );
      const outputDirectory = outputArg.slice(
        "-p:OpenApiDocumentsDirectory=".length,
      );
      await mkdir(outputDirectory, { recursive: true });
      for (const name of schemaNames) {
        await writeFile(join(outputDirectory, name), '{"openapi":"3.1.0"}');
      }
      return;
    }
    if (failAt === "typescript")
      throw new Error(`generator failed ${designTimeUri}`);
    await writeFile(args[args.indexOf("--output") + 1], generated);
  };
  return { calls, execute };
}

afterEach(async () => {
  await Promise.all(
    scratch.splice(0).map((path) => rm(path, { recursive: true, force: true })),
  );
});

describe("API contract generation", () => {
  it("pins generated declarations to LF in Git checkouts", async () => {
    const repositoryRoot = resolve(
      dirname(fileURLToPath(import.meta.url)),
      "../..",
    );
    const attributes = await readFile(
      join(repositoryRoot, ".gitattributes"),
      "utf8",
    ).catch((error) => {
      if (error.code === "ENOENT") return "";
      throw error;
    });
    expect(attributes).toMatch(
      /^frontend\/src\/lib\/api\/generated\/schema\.d\.ts text eol=lf$/m,
    );
  });

  it("resolves the same paths from repository root and frontend callers", () => {
    const originalCwd = process.cwd();
    const scriptUrl = pathToFileURL(
      join(originalCwd, "scripts", "generate-api-client.mjs"),
    ).href;
    try {
      process.chdir(resolve(originalCwd, ".."));
      const fromRoot = resolveContractPaths(scriptUrl);
      process.chdir(fromRoot.frontendRoot);
      expect(resolveContractPaths(scriptUrl)).toEqual(fromRoot);
      expect(fromRoot.apiProject).toBe(
        join(
          fromRoot.repositoryRoot,
          "backend",
          "src",
          "ExpenseTracker.Api",
          "ExpenseTracker.Api.csproj",
        ),
      );
      expect(fromRoot.targetFile).toBe(
        join(
          fromRoot.frontendRoot,
          "src",
          "lib",
          "api",
          "generated",
          "schema.d.ts",
        ),
      );
    } finally {
      process.chdir(originalCwd);
    }
  });

  it("builds the API with exact opt-in arguments and child-only design-time settings", async () => {
    const { root, paths } = await fixture();
    const { calls, execute } = fakeCommands();
    const prior = process.env.MongoDb__ConnectionString;
    const result = await runContractGeneration({ paths, execute });
    expect(result.toString()).toBe("export type paths = {};\n");
    expect(calls).toHaveLength(2);
    expect(calls[0].file).toBe("dotnet");
    expect(calls[0].args.slice(0, 4)).toEqual([
      "build",
      paths.apiProject,
      "--configuration",
      "Release",
    ]);
    expect(calls[0].args).toContain("--no-incremental");
    expect(calls[0].args).toContain("-p:OpenApiGenerateDocumentsOnBuild=true");
    expect(calls[0].args).toEqual(
      expect.arrayContaining([
        expect.stringMatching(/^-p:OpenApiDocumentsDirectory=/),
      ]),
    );
    expect(calls[0].options.cwd).toBe(join(root, "backend"));
    expect(calls[0].options.shell).toBe(false);
    expect(calls[0].options.env.MongoDb__ConnectionString).toBe(designTimeUri);
    expect(calls[0].options.env.MongoDb__DatabaseName).toBe(
      "openapi-generation",
    );
    expect(calls[0].options.env.Authentication__Issuer).toBe(
      "https://openapi-generation.invalid/realms/expense-tracker",
    );
    expect(calls[0].options.env.KeycloakAdmin__BaseUrl).toBe(
      "https://openapi-generation.invalid",
    );
    expect(calls[0].options.env.KeycloakAdmin__Realm).toBe("expense-tracker");
    expect(calls[0].options.env.KeycloakAdmin__ClientId).toBe(
      "openapi-generation",
    );
    expect(calls[0].options.env.KeycloakAdmin__ClientSecret).toBe(
      "design-time-only",
    );
    expect(calls[0].options.env.ConnectionStrings__redis).toBe(
      "openapi-generation.invalid:6379",
    );
    expect(calls[0].options.env.Authentication__MetadataAddress).toBe(
      "https://openapi-generation.invalid/realms/expense-tracker/.well-known/openid-configuration",
    );
    expect(calls[0].options.env.Authentication__Audience).toBe(
      "expense-tracker-api",
    );
    expect(process.env.MongoDb__ConnectionString).toBe(prior);
    expect(calls[1].file).toBe(process.execPath);
    expect(calls[1].args[0]).toBe(paths.generatorCli);
    expect(calls[1].args[1]).toMatch(/ExpenseTracker\.Api\.json$/);
    expect(calls[1].options.shell).toBe(false);
    expect(await readdir(root)).toEqual(["frontend"]);
  });

  it("does not pass a caller's MongoDB settings to the TypeScript generator", async () => {
    const { paths } = await fixture();
    const { calls, execute } = fakeCommands();
    const prior = process.env.MongoDb__ConnectionString;
    process.env.MongoDb__ConnectionString = "mongodb://private.example/secret";
    try {
      await runContractGeneration({ paths, execute });
      expect(calls[0].options.env.MongoDb__ConnectionString).toBe(
        designTimeUri,
      );
      expect(calls[1].options.env).not.toHaveProperty(
        "MongoDb__ConnectionString",
      );
    } finally {
      if (prior === undefined) delete process.env.MongoDb__ConnectionString;
      else process.env.MongoDb__ConnectionString = prior;
    }
  });

  it("keeps private caller configuration out of both children and failure diagnostics", async () => {
    const { paths } = await fixture();
    const privateToken = "sensitive-token-123456789";
    const privateOrigin = "https://internal.example/private-api";
    const shortSecret = "z9q";
    const priorToken = process.env.ExpenseTracker__ClientSecret;
    const priorOrigin = process.env.API_BASE_URL;
    const priorShortSecret = process.env.SHORT_TOKEN;
    const priorHomeDrive = process.env.HOMEDRIVE;
    const priorHomePath = process.env.HOMEPATH;
    const priorProgramData = process.env.ProgramData;
    const priorAllUsersProfile = process.env.ALLUSERSPROFILE;
    const priorProgramFilesX86 = process.env["ProgramFiles(x86)"];
    process.env.ExpenseTracker__ClientSecret = privateToken;
    process.env.API_BASE_URL = privateOrigin;
    process.env.SHORT_TOKEN = shortSecret;
    process.env.HOMEDRIVE = "C:";
    process.env.HOMEPATH = "\\Users\\test-user";
    process.env.ProgramData = "C:\\ProgramData";
    process.env.ALLUSERSPROFILE = "C:\\ProgramData";
    process.env["ProgramFiles(x86)"] = "C:\\Program Files (x86)";
    try {
      const { calls, execute } = fakeCommands();
      await runContractGeneration({ paths, execute });
      for (const call of calls) {
        expect(call.options.env).not.toHaveProperty(
          "ExpenseTracker__ClientSecret",
        );
        expect(call.options.env).not.toHaveProperty("API_BASE_URL");
        expect(call.options.env).not.toHaveProperty("SHORT_TOKEN");
        expect(call.options.env.PATH).toBe(process.env.PATH);
        expect(call.options.env.HOMEDRIVE).toBe("C:");
        expect(call.options.env.HOMEPATH).toBe("\\Users\\test-user");
        expect(
          Object.entries(call.options.env).find(
            ([name]) => name.toLowerCase() === "programdata",
          )?.[1],
        ).toBe("C:\\ProgramData");
        expect(
          Object.entries(call.options.env).find(
            ([name]) => name.toLowerCase() === "allusersprofile",
          )?.[1],
        ).toBe("C:\\ProgramData");
        expect(
          Object.entries(call.options.env).find(
            ([name]) => name.toLowerCase() === "programfiles(x86)",
          )?.[1],
        ).toBe("C:\\Program Files (x86)");
      }
      const failure = await main(["generate"], {
        paths,
        execute: async () => {
          throw new Error(
            `build failed: ${privateToken} ${privateOrigin} ${shortSecret} ${designTimeUri}`,
          );
        },
      }).catch((error) => error);
      expect(failure.message).toContain("dotnet build failed");
      expect(failure.message).not.toContain(privateToken);
      expect(failure.message).not.toContain(privateOrigin);
      expect(failure.message).not.toContain(shortSecret);
      expect(failure.message).not.toContain(designTimeUri);
    } finally {
      if (priorToken === undefined)
        delete process.env.ExpenseTracker__ClientSecret;
      else process.env.ExpenseTracker__ClientSecret = priorToken;
      if (priorOrigin === undefined) delete process.env.API_BASE_URL;
      else process.env.API_BASE_URL = priorOrigin;
      if (priorShortSecret === undefined) delete process.env.SHORT_TOKEN;
      else process.env.SHORT_TOKEN = priorShortSecret;
      if (priorHomeDrive === undefined) delete process.env.HOMEDRIVE;
      else process.env.HOMEDRIVE = priorHomeDrive;
      if (priorHomePath === undefined) delete process.env.HOMEPATH;
      else process.env.HOMEPATH = priorHomePath;
      if (priorProgramData === undefined) delete process.env.ProgramData;
      else process.env.ProgramData = priorProgramData;
      if (priorAllUsersProfile === undefined)
        delete process.env.ALLUSERSPROFILE;
      else process.env.ALLUSERSPROFILE = priorAllUsersProfile;
      if (priorProgramFilesX86 === undefined)
        delete process.env["ProgramFiles(x86)"];
      else process.env["ProgramFiles(x86)"] = priorProgramFilesX86;
    }
  });

  it("rejects absent or ambiguous OpenAPI documents and removes scratch output", async () => {
    for (const names of [[], ["ExpenseTracker.Api.json", "Extra.json"]]) {
      const { root, paths } = await fixture();
      const { execute } = fakeCommands({ schemaNames: names });
      await expect(runContractGeneration({ paths, execute })).rejects.toThrow(
        /exactly one.*ExpenseTracker\.Api\.json/i,
      );
      expect(await readdir(root)).toEqual(["frontend"]);
    }
  });

  it("preserves a target and removes scratch output after backend or generator failure", async () => {
    for (const failAt of ["build", "typescript"]) {
      const { root, paths } = await fixture();
      await writeFile(paths.targetFile, "previous\n");
      const { execute } = fakeCommands({ failAt });
      await expect(main(["generate"], { paths, execute })).rejects.toThrow(
        /npm --prefix frontend run api:generate/,
      );
      expect(await readFile(paths.targetFile, "utf8")).toBe("previous\n");
      expect(await readdir(root)).toEqual(["frontend"]);
      expect(await readdir(dirname(paths.targetFile))).toEqual(["schema.d.ts"]);
    }
  });

  it("removes the actual temporary directory after success and both child failure stages", async () => {
    for (const failAt of [undefined, "build", "typescript"]) {
      const { root, paths } = await fixture();
      const { execute } = fakeCommands({ failAt });
      let temporaryRoot;
      const makeTemporaryDirectory = async () => {
        temporaryRoot = await mkdtemp(join(root, "scratch-"));
        return temporaryRoot;
      };
      await runContractGeneration({
        paths,
        execute,
        makeTemporaryDirectory,
      }).catch((error) => {
        if (!failAt) throw error;
      });
      expect(temporaryRoot).toBeTruthy();
      await expect(stat(temporaryRoot)).rejects.toMatchObject({
        code: "ENOENT",
      });
    }
  });

  it("redacts design-time URI from failed stage diagnostics", async () => {
    const { paths } = await fixture();
    const { execute } = fakeCommands({ failAt: "build" });
    const failure = await main(["generate"], { paths, execute }).catch(
      (error) => error,
    );
    expect(failure.message).toContain("dotnet build");
    expect(failure.message).toContain("npm --prefix frontend run api:generate");
    expect(failure.message).not.toContain(designTimeUri);
  });

  it("atomically replaces the target after complete generation and stabilizes final LF", async () => {
    const { paths } = await fixture();
    await writeFile(paths.targetFile, "previous\n");
    const { execute } = fakeCommands({
      generated: "export type paths = {};\n\n",
    });
    await main(["generate"], { paths, execute });
    const first = await readFile(paths.targetFile);
    expect(first.toString()).toBe("export type paths = {};\n");
    await main(["generate"], { paths, execute });
    expect(await readFile(paths.targetFile)).toEqual(first);
    expect(await readdir(dirname(paths.targetFile))).toEqual(["schema.d.ts"]);
  });

  it("formats generated declarations deterministically before comparison or promotion", async () => {
    const { paths } = await fixture();
    const { execute } = fakeCommands({
      generated: "export interface paths{status:string}\n\n",
    });
    await main(["generate"], { paths, execute });
    expect(await readFile(paths.targetFile, "utf8")).toBe(
      "export interface paths {\n  status: string;\n}\n",
    );
    await expect(main(["check"], { paths, execute })).resolves.toBeUndefined();
  });

  it("identifies a formatting failure without replacing an existing target", async () => {
    const { paths } = await fixture();
    await writeFile(paths.targetFile, "previous\n");
    const { execute } = fakeCommands({ generated: "export interface {" });
    await expect(main(["generate"], { paths, execute })).rejects.toThrow(
      /^generated-client formatting failed:/,
    );
    expect(await readFile(paths.targetFile, "utf8")).toBe("previous\n");
  });

  it("checks identical bytes and rejects missing or stale targets without mutation", async () => {
    const { paths } = await fixture();
    const { execute } = fakeCommands();
    await expect(main(["check"], { paths, execute })).rejects.toThrow(
      /missing.*npm --prefix frontend run api:generate/i,
    );
    await writeFile(paths.targetFile, "stale\n");
    await expect(main(["check"], { paths, execute })).rejects.toThrow(
      /stale.*npm --prefix frontend run api:generate/i,
    );
    expect(await readFile(paths.targetFile, "utf8")).toBe("stale\n");
    await writeFile(paths.targetFile, "export type paths = {};\n");
    await expect(main(["check"], { paths, execute })).resolves.toBeUndefined();
    expect(await readdir(dirname(paths.targetFile))).toEqual(["schema.d.ts"]);
  });

  it("rejects an unknown mode with usage text", async () => {
    const { paths } = await fixture();
    await expect(main(["oops"], { paths })).rejects.toThrow(
      /Usage:.*generate\|check/i,
    );
  });
});
