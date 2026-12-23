// Collects every translatable text in the app: XAML c:Tr.* attributes and L.T / L.F / L.P / L.N calls in C#.
// Writes tools/i18n/strings.json: [{ "key": "...", "plural": "one form" | undefined, "files": [...] }], sorted by key.
// Translations live in src/RosterControl.UI/Strings/<code>.json, keyed by the same English text; the unit test
// (LocalizationTests) checks every language has every key with the same placeholders.
//
//   node tools/i18n-extract.mjs            write tools/i18n/strings.json and print a summary
//   node tools/i18n-extract.mjs --missing  also list each language's missing keys
//   node tools/i18n-extract.mjs --todo     also write the texts any language is missing as a numbered list,
//                                          tools/i18n/lists/<date>.json, for batches {"list": "<date>", "items": [...]}
//                                          (translations in order, without repeating the English; see i18n-merge.mjs)
import { readFileSync, writeFileSync, readdirSync, statSync, mkdirSync, existsSync } from "node:fs";
import { join, relative } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const srcDirs = ["src/RosterControl.UI", "src/RosterControl.Core", "src/RosterControl.Integrations", "src/RosterControl.Data", "src/RosterControl.Desktop", "src/RosterControl.iOS"];

function* files(dir) {
  for (const name of readdirSync(dir)) {
    if (name === "bin" || name === "obj") continue;
    const path = join(dir, name);
    if (statSync(path).isDirectory()) yield* files(path);
    else if (/\.(cs|axaml)$/.test(name)) yield path;
  }
}

const decodeXml = s => s.replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&#x([0-9a-f]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&#(\d+);/g, (_, d) => String.fromCodePoint(+d)).replace(/&amp;/g, "&");
// A C# regular string literal's value.
const decodeCs = s => s.replace(/\\(u[0-9a-fA-F]{4}|.)/g, (_, c) => c[0] === "u" ? String.fromCharCode(parseInt(c.slice(1), 16)) : ({ n: "\n", t: "\t", r: "\r", "0": "\0" })[c] ?? c);
const LIT = String.raw`"((?:[^"\\]|\\.)*)"`;

const keys = new Map();
function add(key, file, plural) {
  const entry = keys.get(key) ?? { key, files: new Set() };
  if (plural !== undefined) entry.plural = plural;
  entry.files.add(file);
  keys.set(key, entry);
}

for (const dir of srcDirs) {
  if (!existsSync(join(root, dir))) continue;
  for (const path of files(join(root, dir))) {
    const text = readFileSync(path, "utf8");
    const rel = relative(root, path).replaceAll("\\", "/");
    if (path.endsWith(".axaml")) {
      // A binding ("{Binding Label}") is translated from the view model's English text, not here.
      for (const m of text.matchAll(/c:Tr\.(?:Text|Tip|Header|Content|Placeholder|Title|Name)="([^"]*)"/g)) if (!m[1].startsWith("{")) add(decodeXml(m[1]), rel);
      // Translated StringFormats: Converter={x:Static c:Converters.TrFormat}, ConverterParameter='Open {0}'.
      for (const m of text.matchAll(/Converters\.TrFormat\},\s*ConverterParameter='([^']*)'/g)) add(decodeXml(m[1]).replace(/^\{\}/, ""), rel);
    } else {
      if (rel.endsWith("Localization/L.cs")) continue;
      // The Mac's wording for Windows texts (Services/MacText.cs): ["Windows text"] = "Mac text".
      if (rel.endsWith("Services/MacText.cs"))
        for (const m of text.matchAll(new RegExp(String.raw`\[` + LIT + String.raw`\]\s*=\s*` + LIT, "g"))) add(decodeCs(m[2]), rel);
      for (const m of text.matchAll(new RegExp(String.raw`\bL\.(?:T|F|N)\(\s*` + LIT, "g"))) add(decodeCs(m[1]), rel);
      for (const m of text.matchAll(new RegExp(String.raw`\bL\.P\(\s*` + LIT + String.raw`\s*,\s*` + LIT, "g"))) add(decodeCs(m[2]), rel, decodeCs(m[1]));
    }
  }
}

const list = [...keys.values()].sort((a, b) => a.key.localeCompare(b.key)).map(e => ({ key: e.key, ...(e.plural !== undefined ? { plural: e.plural } : {}), files: [...e.files].sort() }));
mkdirSync(join(root, "tools/i18n"), { recursive: true });
writeFileSync(join(root, "tools/i18n/strings.json"), JSON.stringify(list, null, 1) + "\n");
const words = list.reduce((n, e) => n + e.key.split(/\s+/).length + (e.plural ? e.plural.split(/\s+/).length : 0), 0);
console.log(`${list.length} texts (${list.filter(e => e.plural).length} plurals), about ${words} words → tools/i18n/strings.json`);

if (process.argv.includes("--missing") || process.argv.includes("--todo")) {
  const dir = join(root, "src/RosterControl.UI/Strings");
  const todo = new Set();
  for (const f of existsSync(dir) ? readdirSync(dir).filter(f => f.endsWith(".json")) : []) {
    const t = JSON.parse(readFileSync(join(dir, f), "utf8"));
    const missing = list.filter(e => !(e.key in t));
    if (f !== "en-US.json") missing.forEach(e => todo.add(e)); // en-US holds only a few overrides
    if (process.argv.includes("--missing")) console.log(`${f}: ${Object.keys(t).length} entries, ${missing.length} missing`);
  }
  if (process.argv.includes("--todo")) {
    if (todo.size === 0) console.log("Nothing to translate.");
    else {
      const lists = join(root, "tools/i18n/lists");
      mkdirSync(lists, { recursive: true });
      let name = new Date().toLocaleDateString("sv");
      for (let n = 2; existsSync(join(lists, `${name}.json`)); n++) name = `${new Date().toLocaleDateString("sv")}-${n}`;
      const items = list.filter(e => todo.has(e)).map(e => ({ key: e.key, ...(e.plural !== undefined ? { plural: e.plural } : {}), files: e.files }));
      writeFileSync(join(lists, `${name}.json`), JSON.stringify(items, null, 1) + "\n");
      console.log(`${items.length} texts to translate → tools/i18n/lists/${name}.json; batches: {"list": "${name}", "items": [...]}`);
    }
  }
}
