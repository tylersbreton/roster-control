// GET /api/all?range=7d   everything the dashboard shows from the server, each part ok or with its error
// GET /api/live           the last hour by minute and the last five minutes by country
// POST /api/gallery        {id, action}: what the admin decided about a reported gallery build (lib/data.mjs galleryAction)
//
// Every part goes through lib/budget.mjs: answers are reused for a while, and nothing runs that would take the
// dashboard past its share of Cloudflare's free daily allowances. Each answer says when it was worked out ("at"), and
// "held" when it's an older one shown to stay within the share. "budget" says how much of the share is used.
import { usage, live, cloudflare, storage, errors, downloads, gallery, galleryAction, rangeOf } from "../../lib/data.mjs";
import { Budget, cached, forgetAnswer } from "../../lib/budget.mjs";
import { sameOrigin } from "../../lib/access.mjs";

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

export async function onRequestGet({ request, env, params, data }) {
  const name = [params.path ?? []].flat().join("/");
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

export async function onRequestPost({ request, env, params }) {
  const name = [params.path ?? []].flat().join("/");
  if (name !== "gallery") return new Response("Not found", { status: 404 });
  // Access has already let the admin in (_middleware.js); a change must also come from the dashboard's own page.
  if (!sameOrigin(request)) return json({ error: "Changes come only from the dashboard itself." }, 403);
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "Send JSON." }, 400);
  }
  budget.spend("requests", 1);
  try {
    const found = await galleryAction(env.DB, body?.id, body?.action);
    forgetAnswer("gallery");
    return found ? json({ ok: true }) : json({ error: "That build isn't in the gallery anymore." }, 404);
  } catch (e) {
    return json({ error: String(e?.message ?? e).slice(0, 200) }, 400);
  }
}
