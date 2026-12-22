// The admin dashboard's data, gathered on the server (the Pages Functions in functions/api) at the time it's asked for:
//
//   usage       what the apps asked the Worker for: Analytics Engine (cloud/src/usage.js), over the chosen range
//   live        the last hour by minute and the last five minutes by country, kind, platform and version
//               (the map's pulses, filtered like the map), one query
//   cloudflare  the Worker's requests and errors and the database's size, from Cloudflare's GraphQL analytics
//   storage     what the database holds: games, timelines, share codes, sync copies (counts and size), feedback emails (counts only), stats days
//   errors      the apps' error reports and the Worker's own errors (cloud/src/errors.js)
//   downloads   recorded GitHub release and App Store downloads (the same as the Worker's /v1/downloads)
//
// Each part fails on its own (the page says which source is down) so one outage doesn't blank the dashboard.
// Nothing here can identify a person: the sources hold none of it.

import { downloads as recordedDownloads } from "../../cloud/src/worker.js";

export const DATASET = "roster_control_usage";
export const WORKER_SCRIPT = "roster-control-meta";
/** A region (state, province) shows on its own only with at least this many requests in the range; fewer join "Other". */
export const MIN_REGION_REQUESTS = 5;

export const RANGES = {
  "1h": { sql: "'1' HOUR", bucket: "'5' MINUTE", ms: 3_600_000 },
  "24h": { sql: "'24' HOUR", bucket: "'1' HOUR", ms: 86_400_000 },
  "7d": { sql: "'7' DAY", bucket: "'3' HOUR", ms: 7 * 86_400_000 },
  "30d": { sql: "'30' DAY", bucket: "'1' DAY", ms: 30 * 86_400_000 },
  "90d": { sql: "'90' DAY", bucket: "'1' DAY", ms: 90 * 86_400_000 },
};
export const rangeOf = value => (Object.hasOwn(RANGES, value) ? value : "7d");

const num = v => Number(v ?? 0) || 0;
/** Analytics Engine's "2026-12-11 10:00:00" (UTC) → ISO. */
const iso = t => (typeof t === "string" && !t.includes("T") ? t.replace(" ", "T") + "Z" : String(t));

/** Runs SQL on Analytics Engine's SQL API (each one counted with env.onQuery: see budget.mjs). */
export async function analytics(env, sql, fetcher = fetch) {
  if (!env.CF_ACCOUNT_ID || !env.CF_ANALYTICS_TOKEN) throw new Error("CF_ACCOUNT_ID and CF_ANALYTICS_TOKEN aren't set");
  env.onQuery?.();
  const response = await fetcher(`https://api.cloudflare.com/client/v4/accounts/${env.CF_ACCOUNT_ID}/analytics_engine/sql`, {
    method: "POST", headers: { Authorization: `Bearer ${env.CF_ANALYTICS_TOKEN}` }, body: sql,
  });
  const text = await response.text();
  if (!response.ok) throw new Error(`Analytics Engine ${response.status}: ${text.slice(0, 200)}`);
  return JSON.parse(text).data ?? [];
}

const since = range => `timestamp > NOW() - INTERVAL ${RANGES[range].sql}`;

/** Folds regions with fewer than MIN_REGION_REQUESTS into their country's "Other". */
export function foldRegions(rows) {
  const out = new Map();
  for (const r of rows) {
    const small = !r.region || r.n < MIN_REGION_REQUESTS;
    const key = `${r.country}\u0000${small ? "" : r.region}`;
    const row = out.get(key) ?? { country: r.country, region: small ? "" : r.region, n: 0 };
    row.n += r.n;
    out.set(key, row);
  }
  return [...out.values()].sort((a, b) => b.n - a.n);
}

/**
 * The map's rows: requests by country, region, kind, platform and version. A region whose requests in the range add up
 * to fewer than MIN_REGION_REQUESTS is "" (its country's "Other") in every row, as in foldRegions; the page folds again
 * after it filters, so a region it shows on its own always has at least that many of the requests it shows.
 */
export function placeRows(rows) {
  const totals = new Map();
  for (const r of rows) if (r.region) totals.set(`${r.country}\u0000${r.region}`, (totals.get(`${r.country}\u0000${r.region}`) ?? 0) + r.n);
  const out = new Map();
  for (const r of rows) {
    const region = r.region && totals.get(`${r.country}\u0000${r.region}`) >= MIN_REGION_REQUESTS ? r.region : "";
    const key = [r.country, region, r.kind, r.platform, r.version].join("\u0000");
    const row = out.get(key) ?? { country: r.country, region, kind: r.kind, platform: r.platform, version: r.version, n: 0 };
    row.n += r.n;
    out.set(key, row);
  }
  return [...out.values()].sort((a, b) => b.n - a.n);
}

/** Sums rows by the fields named. */
const tally = (rows, fields) => {
  const out = new Map();
  for (const r of rows) {
    const key = fields.map(f => r[f]).join("\u0000");
    const row = out.get(key) ?? { ...Object.fromEntries(fields.map(f => [f, r[f]])), n: 0 };
    row.n += r.n;
    out.set(key, row);
  }
  return [...out.values()];
};

export async function usage(env, range, fetcher = fetch) {
  const r = rangeOf(range);
  const where = `FROM ${DATASET} WHERE ${since(r)}`;
  const q = sql => analytics(env, sql + " FORMAT JSON", fetcher);
  // Countries, regions and their platforms come from one query (places), to keep within Analytics Engine's limits.
  const [series, places, clients, kinds] = await Promise.all([
    q(`SELECT toStartOfInterval(timestamp, INTERVAL ${RANGES[r].bucket}) AS t, blob1 AS kind, SUM(_sample_interval) AS n ${where} GROUP BY t, kind ORDER BY t`),
    q(`SELECT blob2 AS country, blob3 AS region, blob1 AS kind, blob4 AS platform, blob5 AS version, SUM(_sample_interval) AS n ${where} GROUP BY country, region, kind, platform, version`),
    q(`SELECT blob4 AS platform, blob5 AS version, SUM(_sample_interval) AS n ${where} GROUP BY platform, version`),
    q(`SELECT blob1 AS kind, blob6 AS status, blob7 AS cache, SUM(_sample_interval) AS n, SUM(_sample_interval * double2) AS ms ${where} GROUP BY kind, status, cache`),
  ]);
  const raw = places.map(x => ({ country: x.country, region: x.region ?? "", kind: x.kind, platform: x.platform ?? "", version: x.version ?? "", n: num(x.n) }));
  return {
    range: r,
    series: series.map(x => ({ t: iso(x.t), kind: x.kind, n: num(x.n) })),
    countries: tally(raw, ["country", "kind"]),
    regions: foldRegions(tally(raw, ["country", "region"])),
    places: placeRows(raw),
    clients: clients.map(x => ({ platform: x.platform, version: x.version, n: num(x.n) })),
    kinds: kinds.map(x => ({ kind: x.kind, status: x.status, cache: x.cache, n: num(x.n), ms: num(x.ms) })),
  };
}

/**
 * The last hour by minute, and the last five minutes by country, request kind, platform and version (the current
 * minute and the four before it). One query for both: the page asks for this every 10 seconds, and every query counts toward Analytics
 * Engine's limits.
 */
export async function live(env, fetcher = fetch, now = Date.now()) {
  const rows = await analytics(env, `SELECT toStartOfInterval(timestamp, INTERVAL '1' MINUTE) AS t, blob2 AS country, blob1 AS kind, blob4 AS platform, blob5 AS version, SUM(_sample_interval) AS n FROM ${DATASET} WHERE timestamp > NOW() - INTERVAL '1' HOUR GROUP BY t, country, kind, platform, version ORDER BY t FORMAT JSON`, fetcher);
  const minutes = new Map(), recent = [];
  const from = Math.floor(now / 60_000) * 60_000 - 4 * 60_000;
  for (const r of rows) {
    const t = iso(r.t), n = num(r.n);
    minutes.set(t, (minutes.get(t) ?? 0) + n);
    if (Date.parse(t) >= from) recent.push({ country: r.country, kind: r.kind ?? "", platform: r.platform ?? "", version: r.version ?? "", n });
  }
  return {
    minutes: [...minutes].map(([t, n]) => ({ t, n })),
    recent: tally(recent, ["country", "kind", "platform", "version"]).sort((a, b) => b.n - a.n),
  };
}

const GRAPHQL = `query Admin($account: String!, $script: String!, $since: Time!, $until: Time!, $database: String!, $sinceDate: Date!, $dayStart: Time!, $today: Date!) {
  viewer { accounts(filter: { accountTag: $account }) {
    workersToday: workersInvocationsAdaptive(limit: 1, filter: { scriptName: $script, datetime_geq: $dayStart, datetime_leq: $until }) {
      sum { requests }
    }
    d1Today: d1AnalyticsAdaptiveGroups(limit: 1, filter: { databaseId: $database, date_geq: $today }) {
      sum { rowsRead rowsWritten }
    }
    workers: workersInvocationsAdaptive(limit: 10000, filter: { scriptName: $script, datetime_geq: $since, datetime_leq: $until }) {
      sum { requests errors subrequests }
      dimensions { datetimeHour status }
    }
    d1: d1AnalyticsAdaptiveGroups(limit: 1000, filter: { databaseId: $database, date_geq: $sinceDate }) {
      sum { readQueries writeQueries rowsRead rowsWritten }
      dimensions { date }
    }
    storage: d1StorageAdaptiveGroups(limit: 1, filter: { databaseId: $database, date_geq: $sinceDate }, orderBy: [date_DESC]) {
      max { databaseSizeBytes }
      dimensions { date }
    }
  } }
}`;

/** The Worker's requests and errors by hour and status, and the database's queries and size, from Cloudflare. */
export async function cloudflare(env, range, now = Date.now(), fetcher = fetch) {
  if (!env.CF_ACCOUNT_ID || !env.CF_ANALYTICS_TOKEN) throw new Error("CF_ACCOUNT_ID and CF_ANALYTICS_TOKEN aren't set");
  // Cloudflare keeps these for about a month on the free plan.
  const span = Math.min(RANGES[rangeOf(range)].ms, 30 * 86_400_000);
  const start = new Date(now - span);
  const response = await fetcher("https://api.cloudflare.com/client/v4/graphql", {
    method: "POST",
    headers: { Authorization: `Bearer ${env.CF_ANALYTICS_TOKEN}`, "Content-Type": "application/json" },
    body: JSON.stringify({ query: GRAPHQL, variables: {
      account: env.CF_ACCOUNT_ID, script: WORKER_SCRIPT, since: start.toISOString(), until: new Date(now).toISOString(),
      database: env.DATABASE_ID ?? "", sinceDate: start.toISOString().slice(0, 10),
      dayStart: new Date(Math.floor(now / 86_400_000) * 86_400_000).toISOString(), today: new Date(now).toISOString().slice(0, 10),
    } }),
  });
  const body = await response.json().catch(() => ({}));
  if (!response.ok || body.errors?.length) throw new Error(`Cloudflare analytics: ${body.errors?.[0]?.message ?? response.status}`);
  const account = body.data?.viewer?.accounts?.[0] ?? {};
  const workers = (account.workers ?? []).map(w => ({ t: w.dimensions.datetimeHour, status: w.dimensions.status, requests: num(w.sum.requests), errors: num(w.sum.errors) }))
    .sort((a, b) => a.t.localeCompare(b.t));
  const d1 = (account.d1 ?? []).map(d => ({ day: d.dimensions.date, reads: num(d.sum.readQueries), writes: num(d.sum.writeQueries), rowsRead: num(d.sum.rowsRead), rowsWritten: num(d.sum.rowsWritten) }))
    .sort((a, b) => a.day.localeCompare(b.day));
  const size = account.storage?.[0];
  // Today so far (UTC, as Cloudflare's free daily limits count it), app and dashboard together.
  const today = {
    day: new Date(now).toISOString().slice(0, 10),
    workerRequests: num(account.workersToday?.[0]?.sum?.requests),
    d1RowsRead: num(account.d1Today?.[0]?.sum?.rowsRead),
    d1RowsWritten: num(account.d1Today?.[0]?.sum?.rowsWritten),
  };
  return { since: start.toISOString(), clamped: span < RANGES[rangeOf(range)].ms, workers, d1, today, databaseSize: size ? { bytes: num(size.max.databaseSizeBytes), asOf: size.dimensions.date } : null };
}

/**
 * What the database holds. Counts only: no rows leave it. D1 charges for every row a query scans, so each table is
 * read once (the games in one pass for their totals, queues, regions and the last 30 days' fetches).
 */
export async function storage(db, now = Date.now()) {
  const one = (sql, ...args) => db.prepare(sql).bind(...args).first();
  const all = async (sql, ...args) => (await db.prepare(sql).bind(...args).all()).results;
  const dayAgo = now - 86_400_000;
  const monthAgo = now - 30 * 86_400_000;
  const [games, timelines, removed, shares, syncs, contacts, meta, latestMeta, recorded, appStore, appErrors, workerErrors] = await Promise.all([
    all(`SELECT queue, platform, CASE WHEN fetched_at > ?2 THEN strftime('%Y-%m-%d', fetched_at / 1000, 'unixepoch') ELSE '' END AS fetchedDay,
                COUNT(*) AS n, SUM(CASE WHEN fetched_at > ?1 THEN 1 ELSE 0 END) AS day, MIN(started_at) AS oldest, MAX(started_at) AS newest
         FROM riot_matches GROUP BY queue, platform, fetchedDay`, dayAgo, monthAgo),
    one(`SELECT COUNT(*) AS n, SUM(CASE WHEN fetched_at > ?1 THEN 1 ELSE 0 END) AS day FROM riot_timelines`, dayAgo),
    one(`SELECT COUNT(*) AS n FROM riot_removed`),
    one(`SELECT COUNT(*) AS n FROM shares WHERE expires_at > ?1`, now),
    one(`SELECT COUNT(*) AS n, COALESCE(SUM(size), 0) AS bytes, SUM(CASE WHEN seen_at > ?1 THEN 1 ELSE 0 END) AS month FROM sync_spaces`, monthAgo),
    one(`SELECT COUNT(*) AS n FROM feedback_contacts`),
    one(`SELECT COUNT(DISTINCT day) AS days FROM champion_stats`),
    one(`SELECT day, MAX(updated_at) AS updatedAt FROM champion_stats WHERE day = (SELECT MAX(day) FROM champion_stats)`),
    one(`SELECT COUNT(DISTINCT day) AS days, MAX(day) AS latest FROM release_downloads`),
    one(`SELECT COUNT(DISTINCT day) AS days, MAX(day) AS latest FROM app_store_downloads`),
    one(`SELECT COUNT(*) AS kinds, COALESCE(SUM(count), 0) AS reports FROM app_errors`),
    one(`SELECT COUNT(*) AS kinds, COALESCE(SUM(count), 0) AS reports FROM worker_errors`),
  ]);
  const matchups = latestMeta?.day ? await one(`SELECT COUNT(*) AS n FROM matchups WHERE day = ?1`, latestMeta.day) : { n: 0 };
  const tally = (key, rows) => [...rows.reduce((m, r) => m.set(r[key], (m.get(r[key]) ?? 0) + num(r.n)), new Map())]
    .map(([k, n]) => ({ [key]: k, n })).sort((a, b) => b.n - a.n);
  const pick = (f, better) => games.map(f).filter(v => v !== null && v !== undefined).reduce((a, b) => (a === null || better(b, a) ? b : a), null);
  return {
    games: {
      total: games.reduce((n, r) => n + num(r.n), 0), lastDay: games.reduce((n, r) => n + num(r.day), 0),
      oldest: pick(r => r.oldest, (a, b) => a < b), newest: pick(r => r.newest, (a, b) => a > b),
      queues: tally("queue", games), regions: tally("platform", games),
      fetched: tally("fetchedDay", games.filter(r => r.fetchedDay)).map(r => ({ day: r.fetchedDay, n: r.n })).sort((a, b) => a.day.localeCompare(b.day)),
    },
    timelines: { total: num(timelines?.n), lastDay: num(timelines?.day) },
    removedPlayers: num(removed?.n),
    activeShares: num(shares?.n),
    syncSpaces: { total: num(syncs?.n), bytes: num(syncs?.bytes), lastMonth: num(syncs?.month) },
    feedbackEmails: num(contacts?.n),
    metaStats: { days: num(meta?.days), latestDay: latestMeta?.day ?? null, updatedAt: latestMeta?.updatedAt ?? null, matchupsLatestDay: num(matchups?.n) },
    releaseDownloads: { days: num(recorded?.days), latest: recorded?.latest ?? null },
    appStore: { days: num(appStore?.days), latest: appStore?.latest ?? null },
    appErrors: { kinds: num(appErrors?.kinds), reports: num(appErrors?.reports) },
    workerErrors: { kinds: num(workerErrors?.kinds), reports: num(workerErrors?.reports) },
  };
}

/** The apps' error reports and the Worker's own errors: kinds (newest first) and counts by day for 90 days. */
export async function errors(db, now = Date.now()) {
  const all = async (sql, ...args) => (await db.prepare(sql).bind(...args).all()).results;
  const from = new Date(now - 90 * 86_400_000).toISOString().slice(0, 10);
  const [appKinds, appDays, appVersions, workerKinds, workerDays] = await Promise.all([
    all(`SELECT fingerprint AS id, type, message, frames, stack, context, os, first_seen AS firstSeen, last_seen AS lastSeen, count,
                last_version AS lastVersion, last_platform AS lastPlatform FROM app_errors ORDER BY last_seen DESC LIMIT 100`),
    all(`SELECT day, platform, SUM(count) AS n FROM app_error_days WHERE day >= ?1 GROUP BY day, platform ORDER BY day`, from),
    all(`SELECT fingerprint AS id, version, platform, SUM(count) AS n FROM app_error_days WHERE day >= ?1 GROUP BY fingerprint, version, platform`, from),
    all(`SELECT fingerprint AS id, kind, message, stack, first_seen AS firstSeen, last_seen AS lastSeen, count FROM worker_errors ORDER BY last_seen DESC LIMIT 100`),
    all(`SELECT day, SUM(count) AS n FROM worker_error_days WHERE day >= ?1 GROUP BY day ORDER BY day`, from),
  ]);
  const spread = new Map();
  for (const v of appVersions) {
    const s = spread.get(v.id) ?? { versions: {}, platforms: {} };
    s.versions[v.version] = (s.versions[v.version] ?? 0) + num(v.n);
    s.platforms[v.platform] = (s.platforms[v.platform] ?? 0) + num(v.n);
    spread.set(v.id, s);
  }
  return {
    app: { kinds: appKinds.map(k => ({ ...k, ...(spread.get(k.id) ?? { versions: {}, platforms: {} }) })), days: appDays.map(d => ({ ...d, n: num(d.n) })) },
    worker: { kinds: workerKinds, days: workerDays.map(d => ({ ...d, n: num(d.n) })) },
  };
}

export const downloads = db => recordedDownloads(db);

/**
 * The build gallery's builds waiting for review (reported since the last look), and the ones taken down, with why
 * they were reported; plus totals. Only what people chose to publish: nothing here says who published or reported.
 */
export async function gallery(db) {
  const all = async (sql, ...args) => (await db.prepare(sql).bind(...args).all()).results;
  const [builds, reasons, totals] = await Promise.all([
    all(`SELECT id, champion, role, patch, name, description, nickname, copies, reports, reviewed, hidden, created_at AS createdAt, updated_at AS updatedAt
         FROM gallery_builds WHERE reports > reviewed OR hidden = 1 ORDER BY hidden, reports - reviewed DESC, updated_at DESC LIMIT 100`),
    all(`SELECT r.build_id AS id, r.reason, COUNT(*) AS n FROM gallery_reports r JOIN gallery_builds b ON b.id = r.build_id
         WHERE b.reports > b.reviewed OR b.hidden = 1 GROUP BY r.build_id, r.reason`),
    all(`SELECT COUNT(*) AS builds, COALESCE(SUM(copies), 0) AS copies, COALESCE(SUM(hidden), 0) AS hidden FROM gallery_builds`),
  ]);
  const why = new Map();
  for (const r of reasons) why.set(r.id, { ...(why.get(r.id) ?? {}), [r.reason]: num(r.n) });
  const t = totals[0] ?? {};
  return {
    builds: builds.map(b => ({ ...b, hidden: num(b.hidden) === 1, waiting: Math.max(0, num(b.reports) - num(b.reviewed)), reasons: why.get(b.id) ?? {} })),
    totals: { builds: num(t.builds), copies: num(t.copies), hidden: num(t.hidden) },
  };
}

export const GALLERY_ACTIONS = ["dismiss", "hide", "restore", "delete"];

/**
 * What the admin decided about a reported build. dismiss: looked at, stays up; hide: taken down (its owner's app
 * then offers to publish again); restore: back up; delete: gone with its reports. Each one marks the reports seen.
 * Returns whether the build was there.
 */
export async function galleryAction(db, id, action) {
  if (!/^[a-z0-9]{1,16}$/.test(String(id)) || !GALLERY_ACTIONS.includes(action)) throw new Error("Unknown build or action.");
  if (action === "delete") {
    const gone = await db.prepare(`DELETE FROM gallery_builds WHERE id = ?1`).bind(id).run();
    await db.prepare(`DELETE FROM gallery_reports WHERE build_id = ?1`).bind(id).run();
    return (gone?.meta?.changes ?? 0) > 0;
  }
  const hidden = action === "hide" ? ", hidden = 1" : action === "restore" ? ", hidden = 0" : "";
  const r = await db.prepare(`UPDATE gallery_builds SET reviewed = reports${hidden} WHERE id = ?1`).bind(id).run();
  return (r?.meta?.changes ?? 0) > 0;
}

/** Runs one part and reports its failure instead of throwing. */
export async function part(fn) {
  try {
    return { ok: true, data: await fn() };
  } catch (e) {
    return { ok: false, error: String(e?.message ?? e).slice(0, 300) };
  }
}
