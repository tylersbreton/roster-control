// GET /api/all?range=7d   everything the dashboard shows from the server, each part ok or with its error
// GET /api/live           the last hour by minute and the last five minutes by country
// POST /api/gallery        {id, action}: what the admin decided about a reported gallery build (lib/data.mjs galleryAction)
// GET /api/data?kind=sync&q=&region=&order=&page=   the Data tab: a page of one kind's rows (lib/manage.mjs list)
// GET /api/data?kind=log   the last 100 removals
// GET /api/data?kind=rules  the cleanup rules, each with what its next run would remove
// GET /api/data?kind=alerts the last 50 alerts and whether Discord and the allowance check are set up
// POST /api/data           {kind, pick, action: "count"}: how many a removal would take;
//                          {kind, pick, action: "remove", expect}: remove them, if there are still exactly `expect`
//                          {action: "rule", rule: {id?, kind, days, hidden, enabled}}: add or change a cleanup rule
//                          {action: "deleteRule", id}
//                          {action: "testAlert"}: the Worker sends a test alert on its next run (within 10 minutes)
// GET /api/feedback        the Feedback tab: feedback sent from the app (lib/feedback.mjs list) and the saved replies
// GET /api/feedback?issue=12  one of them: what was sent, the comments, the email left with it
// POST /api/feedback       {issue, action: "reply", body, close?} / {issue, action: "close", reason} / {issue, action: "reopen"}
//                          {action: "saveReply", reply: {id?, name, text}} / {action: "deleteReply", id}
//
// Every part goes through lib/budget.mjs: answers are reused for a while, and nothing runs that would take the
// dashboard past its share of Cloudflare's free daily allowances. Each answer says when it was worked out ("at"), and
// "held" when it's an older one shown to stay within the share. "budget" says how much of the share is used.
import { usage, live, cloudflare, storage, errors, downloads, gallery, galleryAction, rangeOf } from "../../lib/data.mjs";
import { Budget, cached, forgetAnswer, meteredDb } from "../../lib/budget.mjs";
import { sameOrigin } from "../../lib/access.mjs";
import { list as listFeedback, detail as feedbackDetail, act as feedbackAct, replies as savedReplies, saveReply, deleteReply as deleteSavedReply } from "../../lib/feedback.mjs";
import { list as listData, count as countData, remove as removeData, log as removalLog, rules as cleanupRules, saveRule, deleteRule } from "../../lib/manage.mjs";

/** The alerts the Worker sent (src/alerts.js), and what it found set up on its last run. */
async function alertsOf(db) {
  const items = (await db.prepare(`SELECT at, kind, text, sent FROM alert_log ORDER BY at DESC, id DESC LIMIT 50`).all()).results ?? [];
  const row = await db.prepare(`SELECT value FROM alert_state WHERE key = 'configured'`).first();
  return { items: items.map(a => ({ ...a, sent: Number(a.sent) === 1 })), configured: row ? JSON.parse(row.value) : null };
}

const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json; charset=utf-8" } });

// One per server: the day's totals and the reused answers live as long as it does (and in D1 between them).
const budget = new Budget();

// How long each answer is reused before it's worked out again (longer while the day's share runs down).
const PARTS = {
  live: { ttl: 10_000, meters: ["ae.queries"], estimate: { "ae.queries": 1 } },
  usage: { ttl: 60_000, meters: ["ae.queries"], estimate: { "ae.queries": 5 } },
  cloudflare: { ttl: 60_000 },
  storage: { ttl: 3_600_000, meters: ["d1.rows_read"], estimate: { "d1.rows_read": 50_000 }, persist: true },
  errors: { ttl: 300_000, meters: ["d1.rows_read"], estimate: { "d1.rows_read": 5_000 } },
  downloads: { ttl: 900_000, meters: ["d1.rows_read"], estimate: { "d1.rows_read": 10_000 } },
  gallery: { ttl: 120_000, meters: ["d1.rows_read"], estimate: { "d1.rows_read": 2_000 } },
};

// What one Data tab request may read at most (a search through every stored game reads each of them once).
const DATA_READS = 200_000;

/** Runs a Data tab request on D1 counted into the budget, refused when today's share can't cover it. */
async function onData(env, now, fn) {
  budget.spend("requests", 1);
  try {
    await budget.sync(env.DB, now);
  } catch (e) {
    return json({ error: `The dashboard's daily limits couldn't be checked (${String(e?.message ?? e).slice(0, 160)})` }, 503);
  }
  if (!budget.canSpend({ "d1.rows_read": DATA_READS }, now)) return json({ error: "Held to stay within the dashboard's share of Cloudflare's free daily allowance; it frees up through the day." }, 429);
  try {
    return json(await fn(meteredDb(env.DB, budget, {})));
  } catch (e) {
    return json({ error: String(e?.message ?? e).slice(0, 300), ...(e?.n !== undefined ? { n: e.n } : {}) }, e?.status ?? 400);
  }
}

export async function onRequestGet({ request, env, params, data }) {
  const name = [params.path ?? []].flat().join("/");
  if (name === "data") {
    const q = new URL(request.url).searchParams;
    const kind = q.get("kind");
    const now = Date.now();
    return onData(env, now, db => (kind === "log" ? removalLog(db).then(items => ({ items }))
      : kind === "rules" ? cleanupRules(db, now).then(items => ({ items }))
      : kind === "alerts" ? alertsOf(db)
      : listData(db, kind, { q: q.get("q") ?? "", region: q.get("region") ?? "", order: q.get("order") ?? "recent", page: q.get("page") ?? 0 })));
  }
  if (name === "feedback") {
    const issue = new URL(request.url).searchParams.get("issue");
    return onData(env, Date.now(), async db => (issue ? feedbackDetail(env, db, Number(issue))
      : { ...(await listFeedback(env, db)), replies: await savedReplies(db) }));
  }
  if (name !== "live" && name !== "all") return new Response("Not found", { status: 404 });
  const now = Date.now();
  const range = rangeOf(new URL(request.url).searchParams.get("range"));
  budget.spend("requests", 1);
  try {
    await budget.sync(env.DB, now);
  } catch (e) {
    // Without the day's totals there's no knowing what's left: load nothing.
    const down = { ok: false, error: `The dashboard's daily limits couldn't be checked, so nothing was loaded (${String(e?.message ?? e).slice(0, 160)})` };
    return json(name === "live" ? { at: new Date(now).toISOString(), live: down }
      : { at: new Date(now).toISOString(), range, admin: data.email, usage: down, cloudflare: down, storage: down, errors: down, downloads: down, gallery: down });
  }
  const ctx = { db: env.DB, budget, now };
  const run = (part, key, fn) => cached(ctx, { key, ...PARTS[part] }, ({ db, onQuery }) => fn({ db, env: { ...env, onQuery } }));
  if (name === "live") {
    const l = await run("live", "live", ({ env }) => live(env));
    return json({ at: new Date(now).toISOString(), live: l, budget: budget.report(now) });
  }
  const [u, c, s, e, d, g] = await Promise.all([
    run("usage", `usage:${range}`, ({ env }) => usage(env, range)),
    run("cloudflare", `cloudflare:${range}`, ({ env }) => cloudflare(env, range, now)),
    run("storage", "storage", ({ db }) => storage(db, now)),
    run("errors", "errors", ({ db }) => errors(db, now)),
    run("downloads", "downloads", ({ db }) => downloads(db)),
    run("gallery", "gallery", ({ db }) => gallery(db)),
  ]);
  return json({ at: new Date(now).toISOString(), range, admin: data.email, usage: u, cloudflare: c, storage: s, errors: e, downloads: d, gallery: g, budget: budget.report(now) });
}

export async function onRequestPost({ request, env, params, data }) {
  const name = [params.path ?? []].flat().join("/");
  if (name !== "gallery" && name !== "data" && name !== "feedback") return new Response("Not found", { status: 404 });
  // Access has already let the admin in (_middleware.js); a change must also come from the dashboard's own page.
  if (!sameOrigin(request)) return json({ error: "Changes come only from the dashboard itself." }, 403);
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "Send JSON." }, 400);
  }
  if (name === "feedback") {
    const now = Date.now();
    if (body?.action === "saveReply") return onData(env, now, async db => ({ id: await saveReply(db, body.reply ?? {}, now), replies: await savedReplies(db) }));
    if (body?.action === "deleteReply") return onData(env, now, async db => { await deleteSavedReply(db, body.id); return { replies: await savedReplies(db) }; });
    return onData(env, now, db => feedbackAct(env, db, body ?? {}));
  }
  if (name === "data") {
    const now = Date.now();
    const pick = body?.pick && typeof body.pick === "object" ? body.pick : {};
    if (body?.action === "count") return onData(env, now, db => countData(db, body.kind, pick, now));
    if (body?.action === "rule") return onData(env, now, async db => ({ id: await saveRule(db, body.rule ?? {}, now) }));
    if (body?.action === "testAlert") return onData(env, now, async db => {
      await db.prepare(`INSERT INTO alert_state (key, value) VALUES ('test', ?1) ON CONFLICT (key) DO UPDATE SET value = excluded.value`).bind(JSON.stringify(now)).run();
      return { ok: true };
    });
    if (body?.action === "deleteRule") return onData(env, now, async db => { await deleteRule(db, body.id); return { ok: true }; });
    if (body?.action !== "remove") return json({ error: "Unknown action." }, 400);
    return onData(env, now, async db => {
      const done = await removeData(db, body.kind, pick, { expect: body.expect, admin: data?.email ?? "", now, canWrite: rows => budget.canSpend({ "d1.rows_written": rows }, now) });
      for (const key of ["storage", "gallery", "errors"]) forgetAnswer(key);
      return done;
    });
  }
  budget.spend("requests", 1);
  try {
    const found = await galleryAction(env.DB, body?.id, body?.action);
    // A build deleted from the reported list is a removal like the Data tab's: logged the same way.
    if (found && body?.action === "delete") await env.DB.prepare(`INSERT INTO admin_log (at, admin, kind, scope, count) VALUES (?, ?, 'gallery', 'reported', 1)`).bind(Date.now(), String(data?.email ?? "").slice(0, 200)).run();
    forgetAnswer("gallery");
    return found ? json({ ok: true }) : json({ error: "That build isn't in the gallery anymore." }, 404);
  } catch (e) {
    return json({ error: String(e?.message ?? e).slice(0, 200) }, 400);
  }
}
