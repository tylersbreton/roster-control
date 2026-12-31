// Public API in front of the D1 database. The app calls this; it needs no key or password. The stats are read-only here
// (the nightly GitHub Action writes them with its own Cloudflare API token); the only writes are share codes (share.js), the build gallery (gallery.js) and sync copies (sync.js).
//
//   GET /v1/days?tier=emerald_plus         the days available, newest first, with when each was last updated
//   GET /v1/day/2026-11-30?tier=emerald_plus  every champion's stats, and its record against every opponent, that day
//                                            (matchups are rows of matchupColumns, ~13,000 a day, to keep it small)
//   GET /v1/downloads                      the app's GitHub release downloads, one snapshot a day: all-time totals by
//                                            kind (install, update_full, update_delta, mac_* for the Mac, other) and the newest per release;
//                                            appStore: the iOS app's App Store units per day (install, redownload, update)
//   GET /v1/patch-changes?patch=16.24      the champions whose numbers changed that patch (or the newest worked out),
//                                            from the game files (tools/patch-changes.cs, the patch-changes workflow)
//   GET /v1/patch-items?patch=16.24&lang=ko_kr  that patch's item, rune and summoner spell changes, in the next-patch
//                                            format (tools/patch-changes.cs); English when the language isn't there
//   GET /v1/next-patch?lang=ko_kr          the test server (PBE) against live: champions, items, runes and summoner
//                                            spells (tools/next-patch.cs, the next-patch workflow); ETag + 304
//   POST /v1/share, POST /v1/share/claim   share codes: encrypted rosters and backups for 30 minutes, single use
//   POST /v1/sync/{get|put|delete}          sync between devices: one encrypted copy per space (sync.js)
//   POST /v1/feedback                      the app's feedback form: files a GitHub issue (feedback.js)
//   POST /v1/feedback/status               the state of feedback this device sent, and the developer's replies
//   POST /v1/riot/...                      a player's own Riot match history, rank and mastery (riot.js)
//   POST /v1/errors                        an app's error report, sent when its user agrees (errors.js)
//
// Every request is counted for the admin dashboard (usage.js: what was asked, country and region, app platform and
// version, status; no IP or identifier), and the Worker's own unexpected errors are kept (errors.js).
//
// Responses are cached at Cloudflare's edge so repeated requests don't reach the database.

import { create as createShare, claim as claimShare } from "./share.js";
import { handleGallery } from "./gallery.js";
import { handleSync } from "./sync.js";
import { send as sendFeedback, contact as feedbackContact, status as feedbackStatus } from "./feedback.js";
import { handleRiot, handleRiotAdmin } from "./riot.js";
import { report as reportError, logWorkerError } from "./errors.js";
import { scheduled } from "./alerts.js";
import { kindOf, record } from "./usage.js";

const SOURCE = { name: "OP.GG", url: "https://op.gg/lol/champions" };
const DEFAULT_TIER = "emerald_plus";
const MAX_DAYS = 60;
export const MATCHUP_COLUMNS = ["champion", "position", "opponent", "games", "wins"];

const json = (body, status = 200, maxAge = 0) => new Response(JSON.stringify(body), {
  status,
  headers: {
    "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": maxAge > 0 ? `public, max-age=${maxAge}` : "no-store",
    "Access-Control-Allow-Origin": "*",
  },
});

export async function days(db, tier) {
  const { results } = await db.prepare(
    `SELECT day, MAX(updated_at) AS updatedAt, MAX(patch) AS patch, COUNT(*) AS rows
     FROM champion_stats WHERE tier = ?1 GROUP BY day ORDER BY day DESC LIMIT ?2`).bind(tier, MAX_DAYS).all();
  return { tier, source: SOURCE, days: results };
}

/** A patch's champion changes ({ format, patch, previous, version, writtenAt, champions }); null when not worked out. */
export async function patchChanges(db, patch) {
  const run = patch
    ? await db.prepare(`SELECT patch, previous, version, written_at AS writtenAt FROM patch_runs WHERE patch = ?1`).bind(patch).first()
    : await db.prepare(`SELECT patch, previous, version, written_at AS writtenAt FROM patch_runs ORDER BY written_at DESC LIMIT 1`).first();
  if (!run) return null;
  const { results } = await db.prepare(`SELECT body FROM patch_changes WHERE patch = ?1 ORDER BY champion`).bind(run.patch).all();
  return { format: 1, ...run, champions: results.map(r => JSON.parse(r.body)) };
}

/** A patch's item, rune and summoner spell changes in `locale` (else English): the stored document, or null. */
export async function patchItems(db, patch, locale) {
  const parts = async l => (await db.prepare(`SELECT body FROM patch_item_parts WHERE patch = ?1 AND locale = ?2 ORDER BY part`).bind(patch, l).all()).results;
  let rows = await parts(locale);
  if (rows.length === 0 && locale !== "default") rows = await parts("default");
  return rows.length === 0 ? null : rows.map(r => r.body).join("");
}

/** Community Dragon's language folders the next-patch preview is written in (the app's languages). */
export const NEXT_PATCH_LOCALES = new Set([
  "default", "es_es", "es_mx", "pt_br", "fr_fr", "de_de", "it_it", "pl_pl", "cs_cz", "hu_hu", "ro_ro", "el_gr", "ru_ru", "tr_tr",
  "ko_kr", "zh_cn", "zh_tw", "ja_jp", "vi_vn",
]);

/** The preview in `locale` (English when that language isn't written yet), or null when there's none. */
export async function nextPatch(db, locale) {
  const run = await db.prepare(`SELECT patch, build, live_build AS liveBuild, changed_at AS changedAt FROM next_patch_run WHERE id = 1`).first();
  if (!run) return null;
  const parts = async l => (await db.prepare(`SELECT body FROM next_patch_parts WHERE locale = ?1 ORDER BY part`).bind(l).all()).results;
  let served = locale;
  let rows = await parts(locale);
  if (rows.length === 0 && locale !== "default") {
    served = "default";
    rows = await parts("default");
  }
  if (rows.length === 0) return null;
  return { run, served, body: rows.map(r => r.body).join("") };
}

export async function day(db, tier, date) {
  const [stats, matchupRows] = await Promise.all([
    db.prepare(`SELECT champion, position, patch, games, win_rate AS winRate, pick_rate AS pickRate, ban_rate AS banRate,
                       role_rate AS roleRate, kda, op_tier AS opTier, op_rank AS opRank, estimated, updated_at AS updatedAt
                FROM champion_stats WHERE day = ?1 AND tier = ?2 ORDER BY champion, position`).bind(date, tier).all(),
    // Rows as arrays (no per-row objects): cheaper to build and to send.
    db.prepare(`SELECT ${MATCHUP_COLUMNS.join(", ")} FROM matchups WHERE day = ?1 AND tier = ?2 ORDER BY champion, position, opponent`)
      .bind(date, tier).raw(),
  ]);
  if (stats.results.length === 0) return null;
  const updatedAt = stats.results.reduce((max, r) => (r.updatedAt > max ? r.updatedAt : max), "");
  const patch = stats.results.find(r => r.patch)?.patch ?? null;
  const row = ({ updatedAt: _, patch: __, estimated: ___, ...r }) => r;
  return {
    day: date, tier, patch, updatedAt, source: SOURCE,
    stats: stats.results.filter(r => !r.estimated).map(row),
    // Roles OP.GG publishes no stats for, estimated from their matchups (separate, so older apps ignore them).
    estimatedStats: stats.results.filter(r => r.estimated).map(row),
    matchupColumns: MATCHUP_COLUMNS,
    matchups: matchupRows,
  };
}

const KINDS = ["install", "update_full", "update_delta", "mac_install", "mac_update_full", "mac_update_delta", "other"];

export async function downloads(db) {
  const [byDay, newest, perRelease] = await Promise.all([
    db.prepare(`SELECT day, kind, SUM(downloads) AS downloads, MAX(updated_at) AS updatedAt
                FROM release_downloads GROUP BY day, kind ORDER BY day`).all(),
    db.prepare(`SELECT tag, kind, SUM(downloads) AS downloads FROM release_downloads
                WHERE day = (SELECT MAX(day) FROM release_downloads) GROUP BY tag, kind ORDER BY tag, kind`).all(),
    // Each release's files by day, so tools/downloads.mjs can back out automated downloads per release. "crawler" is the
    // RELEASES file: the app never reads it (Velopack reads releases.win.json), so its downloads are something fetching
    // every file of the release, and that many come off each of the release's other files.
    db.prepare(`SELECT day, tag,
                  SUM(CASE WHEN kind = 'install' THEN downloads ELSE 0 END) AS install,
                  SUM(CASE WHEN kind = 'update_full' THEN downloads ELSE 0 END) AS update_full,
                  SUM(CASE WHEN kind = 'update_delta' THEN downloads ELSE 0 END) AS update_delta,
                  SUM(CASE WHEN asset = 'RELEASES' THEN downloads ELSE 0 END) AS crawler,
                  SUM(CASE WHEN kind = 'mac_install' THEN downloads ELSE 0 END) AS mac_install,
                  SUM(CASE WHEN kind = 'mac_update_full' THEN downloads ELSE 0 END) AS mac_update_full,
                  SUM(CASE WHEN kind = 'mac_update_delta' THEN downloads ELSE 0 END) AS mac_update_delta,
                  SUM(CASE WHEN asset = 'RELEASES-osx' THEN downloads ELSE 0 END) AS mac_crawler
                FROM release_downloads GROUP BY day, tag ORDER BY day, tag`).all(),
  ]);
  const days = new Map();
  for (const r of byDay.results) {
    const d = days.get(r.day) ?? { day: r.day, updatedAt: "", total: 0, ...Object.fromEntries(KINDS.map(k => [k, 0])) };
    d[r.kind] = r.downloads;
    d.total += r.downloads;
    if (r.updatedAt > d.updatedAt) d.updatedAt = r.updatedAt;
    days.set(r.day, d);
  }
  const releases = new Map();
  for (const r of newest.results) {
    const t = releases.get(r.tag) ?? { tag: r.tag, total: 0, ...Object.fromEntries(KINDS.map(k => [k, 0])) };
    t[r.kind] = r.downloads;
    t.total += r.downloads;
    releases.set(r.tag, t);
  }
  return { kinds: KINDS, days: [...days.values()], releases: [...releases.values()], releaseDays: perRelease.results, appStore: await appStoreDownloads(db) };
}

const APP_STORE_KINDS = ["install", "redownload", "update"];

// The iOS app's App Store units, each day's own count (not a running total), from Apple's daily sales report.
async function appStoreDownloads(db) {
  const rows = await db.prepare(`SELECT day, kind, units, updated_at AS updatedAt FROM app_store_downloads ORDER BY day`).all();
  const days = new Map();
  for (const r of rows.results) {
    const d = days.get(r.day) ?? { day: r.day, updatedAt: "", ...Object.fromEntries(APP_STORE_KINDS.map(k => [k, 0])) };
    if (APP_STORE_KINDS.includes(r.kind)) d[r.kind] = r.units;
    if (r.updatedAt > d.updatedAt) d.updatedAt = r.updatedAt;
    days.set(r.day, d);
  }
  return { kinds: APP_STORE_KINDS, days: [...days.values()] };
}

export async function handle(request, env) {
  if (request.method === "OPTIONS") return new Response(null, { status: 204, headers: { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "GET, POST", "Access-Control-Allow-Headers": "Content-Type" } });
  const url = new URL(request.url);
  if (url.pathname.startsWith("/v1/riot/")) return await handleRiot(request, env, url.pathname) ?? json({ error: "Not found." }, 404);
  if (url.pathname.startsWith("/v1/admin/riot/")) return await handleRiotAdmin(request, env, url.pathname) ?? json({ error: "Not found." }, 404);
  if (url.pathname.startsWith("/v1/sync/")) return await handleSync(request, env, url) ?? json({ error: "Not found." }, 404);
  if (url.pathname.startsWith("/v1/gallery")) return await handleGallery(request, env, url) ?? json({ error: "Not found." }, 404);
  if (request.method === "POST" && url.pathname === "/v1/share") return createShare(request, env);
  if (request.method === "POST" && url.pathname === "/v1/share/claim") return claimShare(request, env);
  if (request.method === "POST" && url.pathname === "/v1/feedback") return sendFeedback(request, env);
  if (request.method === "POST" && url.pathname === "/v1/feedback/status") return feedbackStatus(request, env);
  if (request.method === "POST" && url.pathname === "/v1/errors") return reportError(request, env);
  const contact = /^\/v1\/feedback\/contact\/(\d{1,9})$/.exec(url.pathname);
  if (request.method === "GET" && contact) return feedbackContact(request, env, Number(contact[1]));
  if (request.method !== "GET" && request.method !== "HEAD") return json({ error: "Only GET is supported here." }, 405);
  const tier = url.searchParams.get("tier") ?? DEFAULT_TIER;
  if (!/^[a-z_]{1,24}$/.test(tier)) return json({ error: "Unknown tier." }, 400);

  if (url.pathname === "/" || url.pathname === "/v1") return json({ name: "Roster Control meta stats", source: SOURCE, endpoints: ["/v1/days", "/v1/day/{YYYY-MM-DD}", "/v1/patch-changes?patch={16.24}", "/v1/patch-items?patch={16.24}&lang={default|ko_kr|…}", "/v1/next-patch?lang={default|ko_kr|…}", "/v1/downloads", "POST /v1/share", "POST /v1/share/claim", "GET /v1/gallery", "GET /v1/gallery/week", "POST /v1/gallery/{publish|update|unpublish|copy|report}", "POST /v1/sync/{get|put|delete}", "POST /v1/feedback", "POST /v1/feedback/status", "POST /v1/errors", "POST /v1/riot/account", "POST /v1/riot/match-ids", "POST /v1/riot/matches", "POST /v1/riot/profile", "POST /v1/riot/ranks", "POST /v1/riot/timeline"] }, 200, 3600);
  if (url.pathname === "/v1/downloads") return json(await downloads(env.DB), 200, 300);
  if (url.pathname === "/v1/days") return json(await days(env.DB, tier), 200, 300);
  if (url.pathname === "/v1/patch-changes") {
    const patch = url.searchParams.get("patch");
    if (patch !== null && !/^\d{1,3}\.\d{1,3}$/.test(patch)) return json({ error: "A patch looks like 16.24." }, 400);
    const body = await patchChanges(env.DB, patch);
    // Worked out every few hours at most: a short cache, so a new patch (or a re-run after a fix) shows up soon.
    return body ? json(body, 200, 900) : json({ error: "That patch isn't worked out yet." }, 404, 300);
  }
  if (url.pathname === "/v1/patch-items") {
    const patch = url.searchParams.get("patch") ?? "";
    const lang = url.searchParams.get("lang") ?? "default";
    if (!/^\d{1,3}\.\d{1,3}$/.test(patch)) return json({ error: "A patch looks like 16.24." }, 400);
    if (!NEXT_PATCH_LOCALES.has(lang)) return json({ error: "Unknown language." }, 400);
    const body = await patchItems(env.DB, patch, lang);
    if (!body) return json({ error: "That patch isn't worked out yet." }, 404, 300);
    return new Response(request.method === "HEAD" ? null : body, { status: 200, headers: {
      "Content-Type": "application/json; charset=utf-8", "Cache-Control": "public, max-age=900", "Access-Control-Allow-Origin": "*" } });
  }
  if (url.pathname === "/v1/next-patch") {
    const lang = url.searchParams.get("lang") ?? "default";
    if (!NEXT_PATCH_LOCALES.has(lang)) return json({ error: "Unknown language." }, 400);
    const preview = await nextPatch(env.DB, lang);
    if (!preview) return json({ error: "There's no next patch to preview right now." }, 404, 300);
    // The builds and when the content last changed say whether the app's copy is current: it asks with If-None-Match
    // every few hours and gets an empty 304 until a new test build is worked out.
    const etag = `"${[preview.run.build, preview.run.liveBuild, preview.run.changedAt, preview.served].join("|").replace(/[^\x21\x23-\x7e]/g, "")}"`;
    const headers = {
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": "public, max-age=900",
      "ETag": etag,
      "X-Next-Patch-Locale": preview.served,
      "Access-Control-Allow-Origin": "*",
      "Access-Control-Expose-Headers": "ETag, X-Next-Patch-Locale",
    };
    if (request.headers.get("If-None-Match") === etag) return new Response(null, { status: 304, headers });
    return new Response(request.method === "HEAD" ? null : preview.body, { status: 200, headers });
  }
  const m = /^\/v1\/day\/(\d{4}-\d{2}-\d{2})$/.exec(url.pathname);
  if (m) {
    const body = await day(env.DB, tier, m[1]);
    // The app adds ?v=<updatedAt> to day requests, so a re-run the same day is a new address and caching long is safe.
    return body ? json(body, 200, url.searchParams.has("v") ? 86400 : 300) : json({ error: "No data for that day." }, 404, 300);
  }
  return json({ error: "Not found." }, 404, 3600);
}

export default {
  async fetch(request, env, ctx) {
    const started = Date.now();
    const kind = request.method === "OPTIONS" ? "preflight" : kindOf(new URL(request.url).pathname);
    const done = (response, cached = false) => {
      record(env, request, { kind, status: response.status, ms: Date.now() - started, cached });
      return response;
    };
    const cache = typeof caches !== "undefined" && request.method === "GET" ? caches.default : null;
    const hit = cache ? await cache.match(request) : null;
    if (hit) return done(hit, true);
    let response;
    try {
      response = await handle(request, env);
    } catch (e) {
      console.error(e);
      ctx.waitUntil(logWorkerError(env, kind, e));
      return done(json({ error: "The service isn't available right now.", code: "server_error" }, 503));
    }
    if (cache && response.ok && response.headers.get("Cache-Control")?.startsWith("public")) ctx.waitUntil(cache.put(request, response.clone()));
    return done(response);
  },

  /** Every 10 minutes (wrangler.toml): alerts to the admin and, once a night, the cleanup rules (src/alerts.js). */
  async scheduled(controller, env, ctx) {
    ctx.waitUntil(scheduled(env, controller.scheduledTime, { onError: (name, e) => { console.error(name, e); return logWorkerError(env, `scheduled.${name}`, e); } }));
  },
};
