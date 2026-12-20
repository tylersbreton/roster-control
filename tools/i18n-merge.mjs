// Builds src/RosterControl.UI/Strings/<code>.json from translation batches.
// A batch, tools/i18n/<code>/<anything>.json, is {"start": <index into tools/i18n/source.json>, "items": [...]}: item i
// translates source[start + i]; a string, or {"one": "…", "other": "…"} for a plural (a plain string for both is fine
// in languages without plural forms). Or {"list": "<name>", "items": [...]}: the same, against tools/i18n/lists/<name>.json (written by i18n-extract.mjs --todo):
// the cheap way to translate new texts, since the English isn't repeated. Or {"entries": {"English": "translation"}}. Existing entries in the language file are kept unless a batch replaces them.
//
//   node tools/i18n-merge.mjs [code ...]   (default: every folder under tools/i18n)
import { readFileSync, writeFileSync, readdirSync, existsSync, statSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const source = JSON.parse(readFileSync(join(root, "tools/i18n/source.json"), "utf8"));
const base = join(root, "tools/i18n");
const codes = process.argv.slice(2).length > 0 ? process.argv.slice(2)
  : readdirSync(base).filter(d => d !== "lists" && statSync(join(base, d)).isDirectory());

for (const code of codes) {
  const out = join(root, "src/RosterControl.UI/Strings", `${code}.json`);
  const merged = existsSync(out) ? JSON.parse(readFileSync(out, "utf8")) : {};
  let count = 0;
  for (const f of readdirSync(join(base, code)).filter(f => f.endsWith(".json")).sort()) {
    const batch = JSON.parse(readFileSync(join(base, code, f), "utf8"));
    // Keyed by English (texts added after source.json was frozen): {"entries": {"English": "translation"}}.
    if (batch.entries) {
      for (const [key, value] of Object.entries(batch.entries)) { merged[key] = value; count++; }
      continue;
    }
    const texts = batch.list ? JSON.parse(readFileSync(join(base, "lists", `${batch.list}.json`), "utf8")) : source;
    const start = batch.list ? 0 : batch.start;
    if (batch.list && batch.items.length !== texts.length) throw new Error(`${code}/${f}: ${batch.items.length} items for ${texts.length} texts in lists/${batch.list}.json`);
    batch.items.forEach((value, i) => {
      const entry = texts[start + i];
      if (!entry) throw new Error(`${code}/${f}: item ${i} is past the end of the source list`);
      if (value === null || value === "") return;
      merged[entry.key] = value;
      count++;
    });
  }
  const sorted = Object.fromEntries(Object.entries(merged).sort(([a], [b]) => a.localeCompare(b)));
  writeFileSync(out, JSON.stringify(sorted, null, 1) + "\n");
  console.log(`${code}: ${count} from batches, ${Object.keys(sorted).length} entries → ${out}`);
}
