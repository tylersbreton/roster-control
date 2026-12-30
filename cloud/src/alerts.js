// Alerts to the admin, and the nightly cleanup rules: the Worker's scheduled job, every 10 minutes (wrangler.toml).
//
// Right away (then at most once an hour per kind; what happens in that hour comes with the next one as a summary):
//   errors.app     a kind of app error not seen before, or 10+ app error reports within an hour
//   errors.worker  5+ of the Worker's own errors within 10 minutes
//   test           asked for from the dashboard (its Send a test alert button)
//   allowance      75% of one of Cloudflare's free daily allowances used (Workers requests, D1 rows read or
//                  written; the whole account, app and dashboard) at two checks in a row, at most once a day per
//                  allowance; a database meter past 100% is ignored as a bad estimate (see allowance below)
// Each morning (DIGEST_HOUR UTC): the build gallery's reports since the last digest, and what the cleanup rules removed.
// Nightly (CLEANUP_HOUR UTC): the cleanup rules the admin switched on (src/manage.js runRules).
//
// Alerts go to a Discord channel through a webhook (the ALERTS_DISCORD_WEBHOOK secret); without it they're only kept
// in alert_log, which the dashboard shows. Nothing in them points at a person: error kinds and counts (messages are
// scrubbed when reported: src/errors.js), allowance numbers, and the names of reported builds (public in the gallery).

import { runRules } from "./manage.js";

export const DIGEST_HOUR = 14;    // 06:00 Pacific, 09:00 Eastern
export const CLEANUP_HOUR = 9;    // 01:00 Pacific, the quietest hours
export const COOLDOWN_MS = 60 * 60 * 1000;
export const APP_SPIKE = 10;      // app error reports within an hour
export const WORKER_SPIKE = 5;    // Worker errors within one run (10 minutes)
export const ALLOWANCE_SHARE = 0.75;
export const FREE = { requests: 100_000, rowsRead: 5_000_000, rowsWritten: 100_000 };
const FREE_LABEL = { requests: "Workers requests", rowsRead: "D1 rows read", rowsWritten: "D1 rows written" };
const DASHBOARD = "https://roster-control-admin.pages.dev";
const HOUR = 60 * 60 * 1000;

const num = v => Number(v ?? 0) || 0;
const fmt = n => num(n).toLocaleString("en-US");
const short = (s, n) => (String(s ?? "").length > n ? `${String(s).slice(0, n - 1)}…` : String(s ?? ""));

async function loadState(db) {
  const rows = (await db.prepare(`SELECT key, value FROM alert_state`).all()).results ?? [];
  return Object.fromEntries(rows.map(r => [r.key, JSON.parse(r.value)]));
}
const saveState = (db, key, value) => db.prepare(`INSERT INTO alert_state (key, value) VALUES (?1, ?2) ON CONFLICT (key) DO UPDATE SET value = excluded.value`).bind(key, JSON.stringify(value)).run();

/** Posts to the admin's Discord channel (no mentions), and keeps it in alert_log either way. Returns whether Discord took it. */
export async function send(env, kind, text, now, fetcher = fetch) {
  let sent = false;
  if (env.ALERTS_DISCORD_WEBHOOK) {
    try {
      const r = await fetcher(env.ALERTS_DISCORD_WEBHOOK, {
        method: "POST", headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ username: "Roster Control", content: short(text, 1900), allowed_mentions: { parse: [] } }),
      });
      sent = r.ok;
    } catch { /* kept in the log as not sent */ }
  }
  await env.DB.prepare(`INSERT INTO alert_log (at, kind, text, sent) VALUES (?, ?, ?, ?)`).bind(now, kind, text, sent ? 1 : 0).run();
  await env.DB.prepare(`DELETE FROM alert_log WHERE at < ?`).bind(now - 90 * 24 * HOUR).run();
  return sent;
}

/**
 * Sends an alert of this kind now, or, within an hour of the last one, keeps it for then. With no new alert, what was
 * kept goes out once the hour has passed.
 */
async function alert(env, state, kind, text, now, fetcher) {
  const last = state[`sent.${kind}`] ?? 0;
  const waiting = state[`waiting.${kind}`] ?? [];
  if (text && now - last < COOLDOWN_MS) {
    await saveState(env.DB, `waiting.${kind}`, [...waiting, text].slice(-20));
    return;
  }
  if (!text && (waiting.length === 0 || now - last < COOLDOWN_MS)) return;
  const parts = text ? [text] : [];
  if (waiting.length) parts.push(`${text ? "Also in the last hour" : "In the last hour"}:\n${waiting.map(w => `• ${w.split("\n")[0]}`).join("\n")}`);
  await send(env, kind, parts.join("\n\n"), now, fetcher);
  await saveState(env.DB, `sent.${kind}`, now);
  await saveState(env.DB, `waiting.${kind}`, []);
}

/** New app error kinds since the last run, and the reports added within the last hour (from the totals a few runs back). */
async function appErrors(env, state, now) {
  const since = state["checked"] ?? now;
  const fresh = (await env.DB.prepare(`SELECT type, message, context, last_version AS version, last_platform AS platform, count FROM app_errors WHERE first_seen > ?1 ORDER BY first_seen`).bind(since).all()).results ?? [];
  const total = num((await env.DB.prepare(`SELECT COALESCE(SUM(count), 0) AS n FROM app_errors`).first())?.n);
  const history = [...(state["app.totals"] ?? []).filter(([at]) => now - at <= HOUR + 5 * 60_000), [now, total]];
  await saveState(env.DB, "app.totals", history);
  const lines = fresh.map(e => `New app error: **${short(e.type, 80)}** — ${short(e.message, 140)} (${e.context || "?"} · ${e.platform} ${e.version}${num(e.count) > 1 ? ` · ${fmt(e.count)} reports` : ""})`);
  const added = total - history[0][1];
  if (history.length > 1 && added >= APP_SPIKE) lines.push(`${fmt(added)} app error reports in the last hour.`);
  return lines.length ? `${lines.join("\n")}\n${DASHBOARD}` : null;
}

/** The Worker's own errors added since the last run. */
async function workerErrors(env, state, now) {
  const total = num((await env.DB.prepare(`SELECT COALESCE(SUM(count), 0) AS n FROM worker_errors`).first())?.n);
  const before = state["worker.total"];
  await saveState(env.DB, "worker.total", total);
  if (before === undefined || total - before < WORKER_SPIKE) return null;
  const kinds = (await env.DB.prepare(`SELECT kind, message, count FROM worker_errors WHERE last_seen > ?1 ORDER BY last_seen DESC LIMIT 3`).bind(state["checked"] ?? now).all()).results ?? [];
  return `The Worker is failing: ${fmt(total - before)} errors in the last 10 minutes.${kinds.map(k => `\n• ${k.kind}: ${short(k.message, 140)}`).join("")}\n${DASHBOARD}`;
}

const USAGE_QUERY = `query Today($account: String!, $database: String!, $dayStart: Time!, $until: Time!, $today: Date!) {
  viewer { accounts(filter: { accountTag: $account }) {
    workers: workersInvocationsAdaptive(limit: 1, filter: { datetime_geq: $dayStart, datetime_leq: $until }) { sum { requests } }
    d1: d1AnalyticsAdaptiveGroups(limit: 1, filter: { databaseId: $database, date_geq: $today }) { sum { rowsRead rowsWritten } }
  } }
}`;

/** Today's use of the free allowances (UTC day), from Cloudflare's analytics; null when the Worker can't read them. */
export async function usageToday(env, now, fetcher = fetch) {
  if (!env.CF_ACCOUNT_ID || !env.CF_ANALYTICS_TOKEN || !env.DATABASE_ID) return null;
  const dayStart = new Date(Math.floor(now / (24 * HOUR)) * 24 * HOUR);
  const r = await fetcher("https://api.cloudflare.com/client/v4/graphql", {
    method: "POST", headers: { Authorization: `Bearer ${env.CF_ANALYTICS_TOKEN}`, "Content-Type": "application/json" },
    body: JSON.stringify({ query: USAGE_QUERY, variables: { account: env.CF_ACCOUNT_ID, database: env.DATABASE_ID, dayStart: dayStart.toISOString(), until: new Date(now).toISOString(), today: dayStart.toISOString().slice(0, 10) } }),
  });
  const body = await r.json().catch(() => ({}));
  if (!r.ok || body.errors?.length) throw new Error(`Cloudflare analytics: ${body.errors?.[0]?.message ?? r.status}`);
  const a = body.data?.viewer?.accounts?.[0] ?? {};
  return { requests: num(a.workers?.[0]?.sum?.requests), rowsRead: num(a.d1?.[0]?.sum?.rowsRead), rowsWritten: num(a.d1?.[0]?.sum?.rowsWritten) };
}

/**
 * Cloudflare's numbers are estimates from sampled analytics, and one big burst (the nightly upload's 1,200 queries) can
 * come out several times too high. So an allowance is only reported when two checks in a row (30 minutes apart) are
 * over the line, and a database meter past 100% is ignored: D1 refuses reads and writes past its allowance, and this
 * job has just read the database and is about to write to it.
 */
const PAST_LIMIT_IMPOSSIBLE = new Set(["rowsRead", "rowsWritten"]);

async function allowance(env, state, now, fetcher) {
  const used = await usageToday(env, now, fetcher);
  if (!used) return null;
  const day = new Date(now).toISOString().slice(0, 10);
  const lines = [];
  for (const [meter, limit] of Object.entries(FREE)) {
    const over = used[meter] >= limit * ALLOWANCE_SHARE;
    const impossible = PAST_LIMIT_IMPOSSIBLE.has(meter) && used[meter] > limit;
    if (impossible) console.log(`allowance: ignored ${meter} = ${used[meter]} (past the limit while the database still works)`);
    const seen = `allowance.seen.${meter}`;
    if (!over || impossible) {
      if (state[seen]) await saveState(env.DB, seen, null);
      continue;
    }
    if (state[`allowance.${meter}`] === day) continue;
    // The first reading over the line is only noted; the next check confirms it.
    if (state[seen] !== day) { await saveState(env.DB, seen, day); continue; }
    await saveState(env.DB, `allowance.${meter}`, day);
    lines.push(`${FREE_LABEL[meter]}: about ${fmt(used[meter])} of ${fmt(limit)} today (${Math.round((used[meter] / limit) * 100)}%, Cloudflare's estimate, over the line at two checks in a row). At 100% Cloudflare refuses requests until 00:00 UTC, the app's included.`);
  }
  return lines.length ? `Free allowance running low.\n${lines.join("\n")}\n${DASHBOARD}` : null;
}

/** The morning digest: gallery reports since the last one, and what the cleanup rules removed overnight. */
async function digest(env, state, now) {
  const since = state["digest.at"] ?? now - 24 * HOUR;
  const reports = (await env.DB.prepare(`SELECT b.name, b.champion, b.hidden, COUNT(*) AS n FROM gallery_reports r JOIN gallery_builds b ON b.id = r.build_id
    WHERE r.created_at > ?1 GROUP BY r.build_id ORDER BY n DESC LIMIT 10`).bind(since).all()).results ?? [];
  const cleanup = state["cleanup.last"];
  await saveState(env.DB, "digest.at", now);
  const parts = [];
  if (reports.length) {
    const total = reports.reduce((n, r) => n + num(r.n), 0);
    parts.push(`Build gallery: ${fmt(total)} new ${total === 1 ? "report" : "reports"} on ${reports.length} ${reports.length === 1 ? "build" : "builds"}:\n${reports.map(r => `• ${short(r.name, 60)} (${r.champion}) ×${num(r.n)}${num(r.hidden) ? ", taken down" : ""}`).join("\n")}`);
  }
  if (cleanup && cleanup.at > since && cleanup.results.length) {
    parts.push(`Cleanup rules overnight:\n${cleanup.results.map(c => `• ${c.label}, ${c.rule}: ${c.error ? `failed (${short(c.error, 120)})` : `${fmt(c.removed)} removed`}`).join("\n")}`);
  }
  return parts.length ? `Good morning. Since yesterday's digest:\n\n${parts.join("\n\n")}\n${DASHBOARD}` : null;
}

/** One run of the scheduled job. Each part fails on its own, and a failure is kept as a Worker error. */
export async function scheduled(env, now = Date.now(), { fetcher = fetch, onError = () => {} } = {}) {
  const state = await loadState(env.DB);
  const hour = new Date(now).getUTCHours(), minute = new Date(now).getUTCMinutes();
  const step = async (name, fn) => { try { await fn(); } catch (e) { onError(name, e); } };

  if (env.ALERTS_DISCORD_WEBHOOK && !state["hello"]) {
    await step("hello", async () => {
      if (await send(env, "hello", `Alerts are on. You'll hear here about new app errors, a failing Worker and the free allowances running low, and get a digest each morning (${DIGEST_HOUR}:00 UTC).\n${DASHBOARD}`, now, fetcher)) await saveState(env.DB, "hello", now);
    });
  }
  // "Send a test alert" on the dashboard leaves a request here (the webhook is the Worker's secret, not the dashboard's).
  if (state["test"]) {
    await step("test", async () => {
      await saveState(env.DB, "test", null);
      await send(env, "test", `Test alert from the admin dashboard. Alerts reach this channel.\n${DASHBOARD}`, now, fetcher);
    });
  }
  await step("errors.app", async () => alert(env, state, "errors.app", await appErrors(env, state, now), now, fetcher));
  await step("errors.worker", async () => alert(env, state, "errors.worker", await workerErrors(env, state, now), now, fetcher));
  if (minute < 10 || (minute >= 30 && minute < 40)) await step("allowance", async () => alert(env, state, "allowance", await allowance(env, state, now, fetcher), now, fetcher));
  if (hour === CLEANUP_HOUR && minute < 10 && state["cleanup.day"] !== new Date(now).toISOString().slice(0, 10)) {
    await step("cleanup", async () => {
      await saveState(env.DB, "cleanup.day", new Date(now).toISOString().slice(0, 10));
      const results = await runRules(env.DB, now);
      await saveState(env.DB, "cleanup.last", { at: now, results: results.filter(r => r.removed || r.error) });
    });
  }
  if (hour === DIGEST_HOUR && minute < 10 && state["digest.day"] !== new Date(now).toISOString().slice(0, 10)) {
    await step("digest", async () => {
      await saveState(env.DB, "digest.day", new Date(now).toISOString().slice(0, 10));
      const text = await digest(env, state, now);
      if (text) await send(env, "digest", text, now, fetcher);
    });
  }
  await saveState(env.DB, "checked", now);
  await saveState(env.DB, "configured", { discord: !!env.ALERTS_DISCORD_WEBHOOK, usage: !!(env.CF_ACCOUNT_ID && env.CF_ANALYTICS_TOKEN && env.DATABASE_ID), at: now });
}
