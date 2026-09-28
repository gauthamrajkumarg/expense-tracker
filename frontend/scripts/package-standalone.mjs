import { copyFile, readFile, writeFile } from "node:fs/promises";
import { dirname, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const scriptDirectory = dirname(fileURLToPath(import.meta.url));
const frontendDirectory = resolve(scriptDirectory, "..");

export async function packageStandalone(
  standaloneDirectory = resolve(frontendDirectory, ".next", "standalone"),
) {
  const packagePath = resolve(standaloneDirectory, "package.json");
  const serverPath = resolve(standaloneDirectory, "server.js");
  const bootstrapSourcePath = resolve(
    frontendDirectory,
    "standalone-bootstrap.mjs",
  );
  const packageJson = JSON.parse(await readFile(packagePath, "utf8"));
  await readFile(serverPath);
  await copyFile(
    bootstrapSourcePath,
    resolve(standaloneDirectory, "standalone-bootstrap.mjs"),
  );
  await copyFile(
    resolve(frontendDirectory, "server-config.mjs"),
    resolve(standaloneDirectory, "server-config.mjs"),
  );
  packageJson.scripts ??= {};
  packageJson.scripts.start = "node standalone-bootstrap.mjs";
  await writeFile(packagePath, `${JSON.stringify(packageJson, null, 2)}\n`);
}

const entryPath = process.argv[1];
if (entryPath && import.meta.url === pathToFileURL(resolve(entryPath)).href) {
  await packageStandalone();
}
