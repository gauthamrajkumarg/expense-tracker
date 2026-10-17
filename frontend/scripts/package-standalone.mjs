import { copyFile, cp, readFile, stat, writeFile } from "node:fs/promises";
import { dirname, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const scriptDirectory = dirname(fileURLToPath(import.meta.url));
const frontendDirectory = resolve(scriptDirectory, "..");

export async function packageStandalone(
  standaloneDirectory = resolve(frontendDirectory, ".next", "standalone"),
  assetDirectory = frontendDirectory,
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
  // Next's standalone output excludes browser assets by default. Include them
  // so the documented start command serves the same product as the image.
  for (const relative of [".next/static", "public"]) {
    const source = resolve(assetDirectory, relative);
    const exists = await stat(source).catch((error) => {
      if (error.code !== "ENOENT") throw error;
      return null;
    });
    if (exists)
      await cp(source, resolve(standaloneDirectory, relative), {
        recursive: true,
      });
  }
  packageJson.scripts ??= {};
  packageJson.scripts.start = "node standalone-bootstrap.mjs";
  await writeFile(packagePath, `${JSON.stringify(packageJson, null, 2)}\n`);
}

const entryPath = process.argv[1];
if (entryPath && import.meta.url === pathToFileURL(resolve(entryPath)).href) {
  await packageStandalone();
}
