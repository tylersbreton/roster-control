// Records how often each file of the app's GitHub releases has been downloaded, once a day (the nightly workflow, after
// the stats). GitHub keeps only each file's all-time total, so a daily snapshot is what gives a history.
//
// Usage: node collect/downloads.mjs --out downloads.sql [--day 2026-12-05] [--repo owner/name]
//   GITHUB_TOKEN (optional) raises GitHub's rate limit; the releases are public.

import { writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";
import { newYorkDay } from "./collect.mjs";

export const REPO = "tylersbreton/roster-control";

/** What a release file is for: a new install, an update (full or delta package), or something else (RELEASES, setup).
 *  The Mac's files (Velopack channel osx: RosterControl-osx-Portable.zip, -osx-full.nupkg…) get their own kinds. */
export function kindOf(asset) {
  const mac = /(^|-)osx(-|$)/i.test(asset) ? "mac_" : "";
  if (/portable\.zip$/i.test(asset)) return mac + "install";
  if (/-full\.nupkg$/i.test(asset)) return mac + "update_full";
  if (/-delta\.nupkg$/i.test(asset)) return mac + "update_delta";
  return "other";
}

/** One row per release file: its all-time download count as of <day>. Drafts are skipped. */
export function toDownloadRows(releases, day) {
  return releases.filter(r => !r.draft).flatMap(r => (r.assets ?? []).map(a => ({
    day, tag: r.tag_name, asset: a.name, kind: kindOf(a.name), downloads: a.download_count ?? 0,
  })));
}

const sql = v => typeof v === "number" ? String(Math.trunc(v)) : `'${String(v).replaceAll("'", "''")}'`;

/** Upserts: running again the same day replaces that day's counts. */
export function downloadsSql(rows, updatedAt) {
  if (rows.length === 0) return "";
  return `INSERT INTO release_downloads (day, tag, asset, kind, downloads, updated_at) VALUES ` +
    rows.map(r => `(${[r.day, r.tag, r.asset, r.kind, r.downloads, updatedAt].map(sql).join(", ")})`).join(", ") +
    ` ON CONFLICT (day, tag, asset) DO UPDATE SET kind = excluded.kind, downloads = excluded.downloads, updated_at = excluded.updated_at;\n`;
}

/** Every release of <repo> (all pages). */
export async function fetchReleases(repo = REPO, { token = process.env.GITHUB_TOKEN, fetchFn = fetch } = {}) {
  const all = [];
  for (let page = 1; page < 50; page++) {
    const response = await fetchFn(`https://api.github.com/repos/${repo}/releases?per_page=100&page=${page}`, {
      headers: { Accept: "application/vnd.github+json", "User-Agent": "roster-control-meta", ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    });
    if (!response.ok) throw new Error(`GitHub answered ${response.status} for the releases of ${repo}.`);
    const batch = await response.json();
    all.push(...batch);
    if (batch.length < 100) break;
  }
  return all;
}

async function main() {
  const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]]] : a), []));
  if (!args.out) throw new Error("Usage: node collect/downloads.mjs --out downloads.sql [--day YYYY-MM-DD] [--repo owner/name]");
  const rows = toDownloadRows(await fetchReleases(args.repo ?? REPO), args.day ?? newYorkDay(new Date()));
  writeFileSync(args.out, downloadsSql(rows, new Date().toISOString()));
  const total = rows.reduce((n, r) => n + r.downloads, 0);
  console.log(`${rows.length} release files, ${total} downloads in all, written to ${args.out}.`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  main().catch(e => { console.error(e.message); process.exit(1); });
