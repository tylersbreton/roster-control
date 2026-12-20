// Writes the website (docs/) in every language from the English pages.
//
// The English pages (docs/index.html, docs/randomizer/index.html, docs/privacy/index.html, docs/terms/index.html) are the source: edit those, then run this. Each
// language gets a copy in its folder (docs/ko/, docs/ko/randomizer/…) with every text translated from
// tools/site/<code>.json, Data Dragon's champion names in that language, hreflang links, a language switcher and the
// sitemap. It stops if a text has no translation, so a change to an English page can't go out half translated.
//
//   node tools/site-i18n.mjs            write every language (and refresh the English pages' switcher and links)
//   node tools/site-i18n.mjs --extract  write tools/site/source.json: the texts to translate, in page order
//   node tools/site-i18n.mjs --missing  list the texts each language is missing, without writing anything
//   node tools/site-i18n.mjs --check    fail if a page in docs/ isn't what this would write (a test runs this)
//
// What counts as a text: every run of text between tags (so "<strong>Your groups.</strong> Roll only…" is two), the
// <title>, the alt/title/aria-label/placeholder attributes, the description and social meta tags, the name,
// description and text fields of the JSON-LD, and the I18N object in each page's script.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const SITE = "https://tylersbreton.github.io/roster-control/";
const PAGES = ["index.html", "randomizer/index.html", "privacy/index.html", "terms/index.html"];

// Mirrors AppLanguages.cs (WebsitePath). hreflang uses ISO 639-1 plus a region where two copies share a language.
export const LANGUAGES = [
  { code: "en", dir: "", hreflang: "en", name: "English", locale: "en_US" },
  { code: "es-ES", dir: "es-es", hreflang: "es-ES", name: "Español (España)", locale: "es_ES" },
  { code: "es-MX", dir: "es", hreflang: "es", name: "Español (Latinoamérica)", locale: "es_MX" },
  { code: "pt-BR", dir: "pt-br", hreflang: "pt-BR", name: "Português (Brasil)", locale: "pt_BR" },
  { code: "fr-FR", dir: "fr", hreflang: "fr", name: "Français", locale: "fr_FR" },
  { code: "de-DE", dir: "de", hreflang: "de", name: "Deutsch", locale: "de_DE" },
  { code: "it-IT", dir: "it", hreflang: "it", name: "Italiano", locale: "it_IT" },
  { code: "pl-PL", dir: "pl", hreflang: "pl", name: "Polski", locale: "pl_PL" },
  { code: "cs-CZ", dir: "cs", hreflang: "cs", name: "Čeština", locale: "cs_CZ" },
  { code: "hu-HU", dir: "hu", hreflang: "hu", name: "Magyar", locale: "hu_HU" },
  { code: "ro-RO", dir: "ro", hreflang: "ro", name: "Română", locale: "ro_RO" },
  { code: "el-GR", dir: "el", hreflang: "el", name: "Ελληνικά", locale: "el_GR" },
  { code: "ru-RU", dir: "ru", hreflang: "ru", name: "Русский", locale: "ru_RU" },
  { code: "tr-TR", dir: "tr", hreflang: "tr", name: "Türkçe", locale: "tr_TR" },
  { code: "ko-KR", dir: "ko", hreflang: "ko", name: "한국어", locale: "ko_KR" },
  { code: "zh-CN", dir: "zh-cn", hreflang: "zh-CN", name: "简体中文", locale: "zh_CN" },
  { code: "zh-TW", dir: "zh-tw", hreflang: "zh-TW", name: "繁體中文", locale: "zh_TW" },
  { code: "ja-JP", dir: "ja", hreflang: "ja", name: "日本語", locale: "ja_JP" },
  { code: "vi-VN", dir: "vi", hreflang: "vi", name: "Tiếng Việt", locale: "vi_VN" },
];
const htmlLang = l => (l.code === "en" ? "en" : l.code);

// Texts that are the same in every language.
const SAME = new Set(["Roster Control", "GitHub", "Ctrl", "R", "8", "Meraki Analytics", "Windows 10, Windows 11", "Windows 10, Windows 11, iOS 15, iPadOS 15", "League of Legends Champion Randomizer"]);
const TRANSLATED_ATTRIBUTES = ["alt", "title", "aria-label", "placeholder"];
const TRANSLATED_META = /^(description|og:title|og:description|og:image:alt|twitter:title|twitter:description)$/;
const JSON_LD_FIELDS = new Set(["name", "description", "text", "operatingSystem"]);

const norm = text => text.replace(/\s+/g, " ").trim();
const needsTranslation = text => /\p{L}/u.test(text) && !SAME.has(text);
const pagePath = (language, page) => (language.dir ? `${language.dir}/` : "") + page;
const pageUrl = (language, page) => SITE + pagePath(language, page).replace(/index\.html$/, "");

/** Calls visit(text) for every translatable text in a page and puts back what it returns. */
function mapTexts(html, visit, { i18n, locale } = {}) {
  const token = /<!--langs-->[\s\S]*?<!--\/langs-->|<!--[\s\S]*?-->|<script\b[^>]*>[\s\S]*?<\/script>|<style\b[^>]*>[\s\S]*?<\/style>|<[^>]+>|[^<]+/g;
  return html.replace(token, t => {
    if (t.startsWith("<!--") || t.startsWith("<style")) return t;
    if (t.startsWith("<script")) {
      if (/type="application\/ld\+json"/.test(t)) {
        const [, open, body, close] = t.match(/^(<script[^>]*>)([\s\S]*?)(<\/script>)$/);
        const data = JSON.parse(body);
        const walk = node => {
          if (Array.isArray(node)) return node.map(walk);
          if (node && typeof node === "object")
            return Object.fromEntries(Object.entries(node).map(([k, v]) =>
              [k, typeof v === "string" && JSON_LD_FIELDS.has(k) && needsTranslation(v) ? visit(v) : walk(v)]));
          return node;
        };
        return open + "\n" + JSON.stringify(walk(data), null, 2) + "\n" + close;
      }
      let script = t;
      if (i18n) script = script.replace(/const I18N = (\{[\s\S]*?\}); \/\/ end I18N/, (_, json) =>
        `const I18N = ${JSON.stringify(i18n(JSON.parse(json)), null, 2).replace(/\n/g, "\n  ")}; // end I18N`);
      if (locale) script = script.replace(/const LOCALE = "[a-z]{2}_[A-Z]{2}";/, `const LOCALE = "${locale}";`);
      return script;
    }
    if (t.startsWith("<")) {
      const isMeta = /^<meta\b/.test(t) && TRANSLATED_META.test((t.match(/\b(?:name|property)="([^"]+)"/) || [])[1] || "");
      return t.replace(/\s([a-z-]+)="([^"]*)"/g, (whole, name, value) =>
        (TRANSLATED_ATTRIBUTES.includes(name) || (isMeta && name === "content")) && needsTranslation(norm(value))
          ? ` ${name}="${visit(norm(value))}"` : whole);
    }
    const text = norm(t);
    if (!needsTranslation(text)) return t;
    const [, lead, , trail] = t.match(/^(\s*)([\s\S]*?)(\s*)$/);
    return lead + visit(text) + trail;
  });
}

const i18nObjects = html => {
  const m = html.match(/const I18N = (\{[\s\S]*?\}); \/\/ end I18N/);
  return m ? JSON.parse(m[1]) : null;
};

/** Every leaf of the English I18N object, filled from the translation (missing leaves are reported). */
function translateTree(english, translated, path, missing) {
  if (typeof english === "string") {
    if (typeof translated === "string" && translated.length > 0) return translated;
    missing.push(`I18N ${path}`);
    return english;
  }
  return Object.fromEntries(Object.entries(english).map(([k, v]) => [k, translateTree(v, translated?.[k], `${path}.${k}`, missing)]));
}

/** The language switcher and the hreflang links, between the <!--langs--> and <!--hreflang--> markers. */
function navigation(html, language, page, label) {
  const depth = "../".repeat(pagePath(language, page).split("/").length - 1);
  const links = LANGUAGES.map(l => {
    const href = depth + pagePath(l, page).replace(/index\.html$/, "") || "./";
    const current = l === language ? ' aria-current="true"' : "";
    return `<li><a href="${href}" hreflang="${l.hreflang}" lang="${htmlLang(l)}"${current}>${l.name}</a></li>`;
  }).join("");
  const globe = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="10"/><path d="M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20"/><path d="M2 12h20"/></svg>';
  const switcher = `<!--langs--><details class="langs"><summary aria-label="${label}">${globe}<span>${language.name}</span></summary><ul>${links}</ul></details><!--/langs-->`;
  const alternates = LANGUAGES.map(l => `<link rel="alternate" hreflang="${l.hreflang}" href="${pageUrl(l, page)}">`)
    .concat(`<link rel="alternate" hreflang="x-default" href="${pageUrl(LANGUAGES[0], page)}">`).join("\n");
  const replace = (text, marker, value) => {
    const re = new RegExp(`<!--${marker}-->[\\s\\S]*?<!--/${marker}-->`);
    if (!re.test(text)) throw new Error(`${page}: no <!--${marker}--> … <!--/${marker}--> marker`);
    return text.replace(re, value);
  };
  html = replace(html, "langs", switcher);
  return replace(html, "hreflang", `<!--hreflang-->\n${alternates}\n<!--/hreflang-->`);
}

/** A translated page: texts, language, canonical address and the relative links that move one folder down. */
function translatePage(english, language, page, table, missing) {
  let html = mapTexts(english, text => {
    const value = table.segments?.[text];
    if (typeof value === "string" && value.length > 0) return value;
    missing.push(text);
    return text;
  }, { i18n: tree => translateTree(tree, table.i18n?.[page], page, missing), locale: language.locale });
  html = html.replace('<html lang="en">', `<html lang="${htmlLang(language)}">`);
  const own = pageUrl(language, page), english_ = pageUrl(LANGUAGES[0], page);
  html = html.replace(`<link rel="canonical" href="${english_}">`, `<link rel="canonical" href="${own}">`)
    .replace(`<meta property="og:url" content="${english_}">`, `<meta property="og:url" content="${own}">`);
  const up = "../".repeat(language.dir.split("/").length);
  // The App Store badge and the iPhone and iPad screenshots come in each language (tools/SiteAppStoreImages.cs).
  html = html.replaceAll("images/app-store/badge-en.svg", `images/app-store/badge-${language.code}.svg`)
    .replaceAll("images/app-store/en/", `images/app-store/${language.code}/`);
  // Other images and the randomizer's role list stay in the English folders.
  html = html.replace(/(src|href)="((?:\.\.\/)*)images\//g, (_, attr, dots) => `${attr}="${up}${dots}images/`)
    .replace('fetch("roles.json")', `fetch("${up}../randomizer/roles.json")`); // only the randomizer page loads it
  return navigation(html, language, page, table.languageLabel || "Language");
}

function sitemap() {
  const urls = PAGES.flatMap(page => LANGUAGES.map(language => [
    "  <url>",
    `    <loc>${pageUrl(language, page)}</loc>`,
    ...LANGUAGES.map(l => `    <xhtml:link rel="alternate" hreflang="${l.hreflang}" href="${pageUrl(l, page)}"/>`),
    `    <xhtml:link rel="alternate" hreflang="x-default" href="${pageUrl(LANGUAGES[0], page)}"/>`,
    "  </url>",
  ].join("\n")));
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n${urls.join("\n")}\n</urlset>\n`;
}

// Line endings are compared and written as LF (git may check files out with CRLF on Windows).
const read = file => readFileSync(join(root, file), "utf8").replace(/\r\n/g, "\n");
const stale = [];
const write = (file, text) => {
  const path = join(root, file);
  if (mode === "--check") { if (!existsSync(path) || read(file) !== text) stale.push(file); return; }
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(path, text);
};
const sources = Object.fromEntries(PAGES.map(page => [page, read(`docs/${page}`)]));
const mode = process.argv[2];

if (mode === "--extract") {
  const segments = [];
  for (const page of PAGES) mapTexts(sources[page], text => { if (!segments.includes(text)) segments.push(text); return text; });
  const i18n = Object.fromEntries(PAGES.map(page => [page, i18nObjects(sources[page])]).filter(([, v]) => v));
  write("tools/site/source.json", JSON.stringify({ segments, i18n }, null, 1) + "\n");
  console.log(`${segments.length} texts → tools/site/source.json`);
} else {
  let failed = false;
  for (const language of LANGUAGES.slice(1)) {
    const file = `tools/site/${language.code}.json`;
    const table = existsSync(join(root, file)) ? JSON.parse(read(file)) : {};
    const missing = [];
    const pages = PAGES.map(page => [page, translatePage(sources[page], language, page, table, missing)]);
    if (missing.length) {
      failed = true;
      console.error(`${language.code}: ${missing.length} texts have no translation in ${file}:\n  ${[...new Set(missing)].slice(0, 40).join("\n  ")}`);
      continue;
    }
    if (mode !== "--missing") for (const [page, html] of pages) write(`docs/${pagePath(language, page)}`, html);
    console.log(`${language.code}: ${PAGES.length} pages → docs/${language.dir}/`);
  }
  if (mode !== "--missing") {
    for (const page of PAGES) write(`docs/${page}`, navigation(sources[page], LANGUAGES[0], page, "Language"));
    write("docs/sitemap.xml", sitemap());
  }
  if (stale.length) {
    console.error(`Out of date (run node tools/site-i18n.mjs): ${stale.join(", ")}`);
    failed = true;
  }
  if (failed) process.exit(1);
}
