// Writes the home-screen widgets' own texts (tools/widgets/strings.json) into the Android resources
// (Resources/values*/widget_strings.xml) and the iOS widget extension (<lang>.lproj/Localizable.strings).
// Run from the repository root: node tools/widgets/strings.mjs
import { readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { join } from "node:path";

const all = JSON.parse(readFileSync("tools/widgets/strings.json", "utf8"));
delete all._comment;

// The app's languages → Android resource folders (es-MX is Spanish in general; Spain gets its own).
const android = {
  "en-US": "values", "es-ES": "values-es-rES", "es-MX": "values-es", "pt-BR": "values-pt", "fr-FR": "values-fr",
  "ko-KR": "values-ko", "zh-CN": "values-zh-rCN", "zh-TW": "values-zh-rTW", "ja-JP": "values-ja",
};
// … and iOS localizations.
const ios = {
  "en-US": "en", "es-ES": "es", "es-MX": "es-419", "pt-BR": "pt-BR", "fr-FR": "fr", "ko-KR": "ko",
  "zh-CN": "zh-Hans", "zh-TW": "zh-Hant", "ja-JP": "ja",
};

const xmlEscape = (s) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/'/g, "\\'").replace(/"/g, '\\"');
const swiftEscape = (s) => s.replace(/\\/g, "\\\\").replace(/"/g, '\\"');

for (const [lang, folder] of Object.entries(android)) {
  const t = all[lang];
  const dir = join("src/RosterControl.Android/Resources", folder);
  mkdirSync(dir, { recursive: true });
  const lines = Object.entries(t).map(([k, v]) => `  <string name="widget_${k}">${xmlEscape(v)}</string>`);
  writeFileSync(join(dir, "widget_strings.xml"),
    `<?xml version="1.0" encoding="utf-8"?>\n<!-- Written by tools/widgets/strings.mjs from tools/widgets/strings.json: edit that instead -->\n<resources>\n${lines.join("\n")}\n</resources>\n`);
}

for (const [lang, folder] of Object.entries(ios)) {
  const t = all[lang];
  const dir = join("src/RosterControl.iOS.Widgets", "Widgets", `${folder}.lproj`);
  mkdirSync(dir, { recursive: true });
  const lines = Object.entries(t).map(([k, v]) => `"widget_${k}" = "${swiftEscape(v)}";`);
  writeFileSync(join(dir, "Localizable.strings"),
    `/* Written by tools/widgets/strings.mjs from tools/widgets/strings.json: edit that instead */\n${lines.join("\n")}\n`);
}
console.log("Widget strings written for", Object.keys(android).length, "languages");
