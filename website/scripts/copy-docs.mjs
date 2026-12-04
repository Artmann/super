// Copies the repository's docs into public/ before a build or dev server starts:
// docs/media for the pictures in the pages, and the Markdown itself for "View as Markdown".
// Both are generated, so git ignores them.
import { cpSync, mkdirSync, readdirSync, rmSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const website = join(dirname(fileURLToPath(import.meta.url)), "..");
const docs = join(website, "..", "docs");
const media = join(website, "public", "doc-media");
const markdown = join(website, "public", "md");

rmSync(media, { recursive: true, force: true });
cpSync(join(docs, "media"), media, { recursive: true });

rmSync(markdown, { recursive: true, force: true });
for (const folder of ["", "guides"]) {
  mkdirSync(join(markdown, folder), { recursive: true });
  for (const file of readdirSync(join(docs, folder))) {
    if (file.endsWith(".md")) {
      cpSync(join(docs, folder, file), join(markdown, folder, file));
    }
  }
}
