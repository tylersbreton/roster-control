// Writes the iOS app's daily App Store units to D1. The numbers come from tools/AppStoreSales.cs, which runs on the Mac
// (the only place with the App Store Connect key) and writes a JSON file; the morning workflow
// (.github/workflows/app-store-downloads.yml) carries it here.
//
// Usage: node collect/app-store.mjs --in app-store-downloads.json --out app-store.sql
//   The JSON: { "days": [ { "day": "2026-12-06", "install": 3, "redownload": 0, "update": 1 }, ... ] }

import { readFileSync, writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";

export const APP_STORE_KINDS = ["install", "redownload", "update"];

/** The days from the Mac's JSON, checked: a real date and whole numbers for every kind (refunds can make one negative). */
export function appStoreDays(json) {
  const days = json?.days;
  if (!Array.isArray(days)) throw new Error("Expected { days: [...] }.");
  return days.map(d => {
    if (typeof d?.day !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(d.day) || Number.isNaN(Date.parse(d.day))) throw new Error(`Not a day: ${JSON.stringify(d?.day)}`);
    const row = { day: d.day };
    for (const kind of APP_STORE_KINDS) {
      const n = d[kind] ?? 0;
      if (!Number.isInteger(n) || Math.abs(n) > 1e9) throw new Error(`${d.day} ${kind} isn't a whole number: ${JSON.stringify(n)}`);
      row[kind] = n;
    }
    return row;
  });
}

/** Upserts one row per day and kind: Apple's report for a day can be fetched again and replaces what was there. */
export function appStoreSql(days, updatedAt) {
  if (days.length === 0) return "";
  const q = s => `'${String(s).replaceAll("'", "''")}'`;
  return `INSERT INTO app_store_downloads (day, kind, units, updated_at) VALUES ` +
    days.flatMap(d => APP_STORE_KINDS.map(k => `(${q(d.day)}, ${q(k)}, ${Math.trunc(d[k])}, ${q(updatedAt)})`)).join(", ") +
    ` ON CONFLICT (day, kind) DO UPDATE SET units = excluded.units, updated_at = excluded.updated_at;\n`;
}

function main() {
  const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]]] : a), []));
  if (!args.in || !args.out) throw new Error("Usage: node collect/app-store.mjs --in app-store-downloads.json --out app-store.sql");
  const days = appStoreDays(JSON.parse(readFileSync(args.in, "utf8")));
  writeFileSync(args.out, appStoreSql(days, new Date().toISOString()));
  console.log(`${days.length} App Store day${days.length === 1 ? "" : "s"} written to ${args.out}.`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  try { main(); } catch (e) { console.error(e.message); process.exit(1); }
