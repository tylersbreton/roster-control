import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { DatabaseSync } from "node:sqlite";
import { verify, tokenOf, resetKeyCache, sameOrigin } from "../lib/access.mjs";
import { foldRegions, placeRows, usage, live, storage, errors, gallery, galleryAction, cloudflare, part, rangeOf, MIN_REGION_REQUESTS } from "../lib/data.mjs";
import { onRequest as middleware } from "../functions/_middleware.js";
import { Budget, LIMITS, allowance, cached, meteredDb, forgetAnswers } from "../lib/budget.mjs";

const migrations = readdirSync(new URL("../../cloud/migrations/", import.meta.url)).filter(f => f.endsWith(".sql")).sort()
  .map(f => readFileSync(new URL(`../../cloud/migrations/${f}`, import.meta.url), "utf8")).join("\n");

function d1(db) {
  const stmt = (q, args = []) => ({
    bind: (...a) => stmt(q, a),
    all: async () => ({ results: db.prepare(q).all(...args) }),
    first: async () => db.prepare(q).get(...args) ?? null,
    run: async () => ({ meta: { changes: Number(db.prepare(q).run(...args).changes) } }),
  });
  return { prepare: q => stmt(q), batch: async list => Promise.all(list.map(s => s.all())) };
}

// ---- Access ----

const TEAM = "rc-admins.cloudflareaccess.com";
const AUD = "aud-tag-123";
const b64url = bytes => Buffer.from(bytes).toString("base64url");

async function keyPair() {
  const pair = await crypto.subtle.generateKey({ name: "RSASSA-PKCS1-v1_5", modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: "SHA-256" }, true, ["sign", "verify"]);
  const jwk = { ...(await crypto.subtle.exportKey("jwk", pair.publicKey)), kid: "k1", alg: "RS256" };
  const sign = async (payload, header = { alg: "RS256", kid: "k1" }) => {
    const head = b64url(JSON.stringify(header)), body = b64url(JSON.stringify(payload));
    const sig = await crypto.subtle.sign("RSASSA-PKCS1-v1_5", pair.privateKey, new TextEncoder().encode(`${head}.${body}`));
    return `${head}.${body}.${b64url(new Uint8Array(sig))}`;
  };
  const fetcher = async url => {
    assert.equal(url, `https://${TEAM}/cdn-cgi/access/certs`);
    return new Response(JSON.stringify({ keys: [jwk] }));
  };
  return { sign, fetcher };
}

test("only a token Access signed for this application, unexpired, lets an admin in", async () => {
  resetKeyCache();
  const { sign, fetcher } = await keyPair();
  const now = Date.UTC(2026, 11, 11, 12);
  const good = { aud: [AUD], iss: `https://${TEAM}`, email: "admin@example.com", exp: now / 1000 + 600, nbf: now / 1000 - 10 };
  const check = (token, opts = {}) => verify(token, { teamDomain: TEAM, aud: AUD, now, fetcher, ...opts });
  assert.equal(await check(await sign(good)), "admin@example.com");
  assert.equal(await check(await sign({ ...good, aud: ["another-app"] })), null, "another application's token");
  assert.equal(await check(await sign({ ...good, iss: "https://evil.cloudflareaccess.com" })), null, "another team");
  assert.equal(await check(await sign({ ...good, exp: now / 1000 - 3600 })), null, "expired");
  assert.equal(await check(await sign(good, { alg: "none", kid: "k1" })), null, "unsigned");
  assert.equal(await check(await sign(good, { alg: "RS256", kid: "k2" })), null, "unknown key");
  const token = await sign(good);
  assert.equal(await check(token.slice(0, -4) + "AAAA"), null, "tampered signature");
  assert.equal(await check(token, { aud: "" }), null, "not configured: closed");
  assert.equal(await check(null), null);
});

test("the token comes from Access's header or its cookie", () => {
  assert.equal(tokenOf(new Request("https://a.example", { headers: { "Cf-Access-Jwt-Assertion": "h.e.y" } })), "h.e.y");
  assert.equal(tokenOf(new Request("https://a.example", { headers: { Cookie: "x=1; CF_Authorization=c.o.k; y=2" } })), "c.o.k");
  assert.equal(tokenOf(new Request("https://a.example")), null);
});

test("the middleware refuses everything without Access, and adds strict headers when it lets someone in", async () => {
  resetKeyCache();
  const refused = await middleware({ request: new Request("https://roster-control-admin.pages.dev/"), env: {}, data: {}, next: () => assert.fail("must not serve") });
  assert.equal(refused.status, 403);
  assert.match(await refused.text(), /isn't set up/);
  const outsider = await middleware({ request: new Request("https://roster-control-admin.pages.dev/api/all"), env: { ACCESS_TEAM_DOMAIN: TEAM, ACCESS_AUD: AUD }, data: {}, next: () => assert.fail("must not serve") });
  assert.equal(outsider.status, 403);
  const notLocal = await middleware({ request: new Request("https://roster-control-admin.pages.dev/"), env: { ADMIN_DEV: "1" }, data: {}, next: () => assert.fail("dev pass is localhost only") });
  assert.equal(notLocal.status, 403);
  const data = {};
  const local = await middleware({ request: new Request("http://localhost:8788/"), env: { ADMIN_DEV: "1" }, data, next: async () => new Response("ok") });
  assert.equal(local.status, 200);
  assert.equal(data.email, "local developer");
  assert.match(local.headers.get("Content-Security-Policy"), /frame-ancestors 'none'/);
  assert.equal(local.headers.get("Cache-Control"), "no-store");
});

// ---- Usage ----

test("small regions fold into their country's 'Other', so a region can't point at one person", () => {
  const rows = foldRegions([
    { country: "US", region: "California", n: 40 }, { country: "US", region: "Vermont", n: MIN_REGION_REQUESTS - 1 },
    { country: "US", region: "Wyoming", n: 2 }, { country: "US", region: "", n: 3 }, { country: "CA", region: "Yukon", n: 1 },
  ]);
  assert.deepEqual(rows, [
    { country: "US", region: "California", n: 40 },
    { country: "US", region: "", n: MIN_REGION_REQUESTS - 1 + 2 + 3 },
    { country: "CA", region: "", n: 1 },
  ]);
});

test("the map's rows keep platform and version, and a region under the minimum is its country's 'Other' in all of them", () => {
  const row = (region, platform, n, kind = "meta.day") => ({ country: "US", region, kind, platform, version: "1.17.0", n });
  const rows = placeRows([
    row("Texas", "windows", 3), row("Texas", "ios", 2, "riot.matches"), // 5 in all: on its own
    row("Vermont", "windows", MIN_REGION_REQUESTS - 2), row("Wyoming", "windows", 1), row("", "windows", 1),
  ]);
  assert.deepEqual(rows, [
    { country: "US", region: "", kind: "meta.day", platform: "windows", version: "1.17.0", n: MIN_REGION_REQUESTS - 2 + 1 + 1 },
    { country: "US", region: "Texas", kind: "meta.day", platform: "windows", version: "1.17.0", n: 3 },
    { country: "US", region: "Texas", kind: "riot.matches", platform: "ios", version: "1.17.0", n: 2 },
  ]);
});

test("usage asks Analytics Engine for the range and turns its rows into numbers", async () => {
  const sqls = [];
  const fetcher = async (url, init) => {
    assert.match(url, /accounts\/acc\/analytics_engine\/sql$/);
    assert.equal(init.headers.Authorization, "Bearer tok");
    sqls.push(init.body);
    const sql = init.body;
    const data = sql.includes("AS t,") ? [{ t: "2026-12-11 10:00:00", kind: "meta.day", n: "12" }]
      : sql.includes("blob3") ? [{ country: "CA", region: "Quebec", kind: "meta.day", platform: "windows", version: "1.17.0", n: "9" },
        { country: "CA", region: "Yukon", kind: "meta.day", platform: "ios", version: "1.17.0", n: "1" }]
      : sql.includes("blob4") ? [{ platform: "windows", version: "1.17.0", n: 30 }]
      : sql.includes("blob6") ? [{ kind: "meta.day", status: "200", cache: "hit", n: "5", ms: "20" }]
      : [];
    return new Response(JSON.stringify({ data }));
  };
  const u = await usage({ CF_ACCOUNT_ID: "acc", CF_ANALYTICS_TOKEN: "tok" }, "30d", fetcher);
  assert.equal(sqls.length, 4, "countries, regions and their platforms come from one query");
  assert.ok(sqls.every(s => s.includes("FROM roster_control_usage WHERE timestamp > NOW() - INTERVAL '30' DAY") && s.endsWith("FORMAT JSON")));
  assert.ok(sqls[0].includes("INTERVAL '1' DAY"), "daily buckets for 30 days");
  assert.deepEqual(u.series, [{ t: "2026-12-11T10:00:00Z", kind: "meta.day", n: 12 }]);
  assert.deepEqual(u.countries, [{ country: "CA", kind: "meta.day", n: 10 }]);
  assert.deepEqual(u.regions, [{ country: "CA", region: "Quebec", n: 9 }, { country: "CA", region: "", n: 1 }]);
  assert.deepEqual(u.places, [
    { country: "CA", region: "Quebec", kind: "meta.day", platform: "windows", version: "1.17.0", n: 9 },
    { country: "CA", region: "", kind: "meta.day", platform: "ios", version: "1.17.0", n: 1 },
  ]);
  assert.deepEqual(u.kinds, [{ kind: "meta.day", status: "200", cache: "hit", n: 5, ms: 20 }]);
  assert.equal(rangeOf("drop table"), "7d", "only known ranges reach the SQL");

  // One query for the live part: minutes from all countries, and only the last five minutes count toward the pulses
  // (by country, kind, platform and version, for the map's filters and pulse colors).
  const liveSqls = [];
  const l = await live({ CF_ACCOUNT_ID: "acc", CF_ANALYTICS_TOKEN: "tok" }, async (_, init) => {
    liveSqls.push(init.body);
    return new Response(JSON.stringify({ data: [
      { t: "2026-12-11 10:01:00", country: "US", kind: "meta.day", platform: "windows", version: "1.17.0", n: "3" }, { t: "2026-12-11 10:01:00", country: "CA", kind: "meta.day", platform: "ios", version: "1.17.0", n: "1" },
      { t: "2026-12-11 10:40:00", country: "US", kind: "meta.day", platform: "app", version: "1.16 or older", n: "2" }, { t: "2026-12-11 10:44:00", country: "DE", kind: "riot.matches", platform: "windows", version: "1.17.0", n: "4" },
      { t: "2026-12-11 10:44:00", country: "DE", kind: "riot.matches", platform: "windows", version: "1.17.0", n: "1" },
    ] }));
  }, Date.parse("2026-12-11T10:44:30Z"));
  assert.equal(liveSqls.length, 1);
  assert.deepEqual(l, {
    minutes: [{ t: "2026-12-11T10:01:00Z", n: 4 }, { t: "2026-12-11T10:40:00Z", n: 2 }, { t: "2026-12-11T10:44:00Z", n: 5 }],
    recent: [{ country: "DE", kind: "riot.matches", platform: "windows", version: "1.17.0", n: 5 }, { country: "US", kind: "meta.day", platform: "app", version: "1.16 or older", n: 2 }],
  });
});

test("a source that fails is reported, not thrown", async () => {
  const failed = await part(() => usage({}, "7d"));
  assert.equal(failed.ok, false);
  assert.match(failed.error, /CF_ANALYTICS_TOKEN/);
  const down = await part(() => usage({ CF_ACCOUNT_ID: "a", CF_ANALYTICS_TOKEN: "t" }, "7d", async () => new Response("nope", { status: 500 })));
  assert.match(down.error, /Analytics Engine 500/);
  const cf = await part(() => cloudflare({ CF_ACCOUNT_ID: "a", CF_ANALYTICS_TOKEN: "t" }, "7d", Date.now(), async () => new Response(JSON.stringify({ errors: [{ message: "not authorized" }] }))));
  assert.match(cf.error, /not authorized/);
});

test("Cloudflare's analytics are read by hour and day, capped at 30 days", async () => {
  let sent;
  const fetcher = async (_, init) => {
    sent = JSON.parse(init.body);
    return new Response(JSON.stringify({ data: { viewer: { accounts: [{
      workers: [{ sum: { requests: 10, errors: 0 }, dimensions: { datetimeHour: "2026-12-11T10:00:00Z", status: "success" } }],
      d1: [{ sum: { readQueries: 100, writeQueries: 5, rowsRead: 1000, rowsWritten: 5 }, dimensions: { date: "2026-12-11" } }],
      storage: [{ max: { databaseSizeBytes: 2048 }, dimensions: { date: "2026-12-11" } }],
    }] } } }));
  };
  const now = Date.UTC(2026, 11, 11, 12);
  const c = await cloudflare({ CF_ACCOUNT_ID: "a", CF_ANALYTICS_TOKEN: "t", DATABASE_ID: "db1" }, "90d", now, fetcher);
  assert.equal(sent.variables.script, "roster-control-meta");
  assert.equal(sent.variables.database, "db1");
  assert.equal(sent.variables.since, new Date(now - 30 * 86_400_000).toISOString());
  assert.equal(c.clamped, true);
  assert.deepEqual(c.databaseSize, { bytes: 2048, asOf: "2026-12-11" });
  assert.deepEqual(c.workers, [{ t: "2026-12-11T10:00:00Z", status: "success", requests: 10, errors: 0 }]);
});

// ---- Database ----

test("storage counts what the database holds, and nothing else leaves it", async () => {
  const db = new DatabaseSync(":memory:");
  db.exec(migrations);
  const now = Date.UTC(2026, 11, 11, 12);
  const game = (id, queue, fetched) => db.prepare("INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES (?, 'na1', ?, '16.23', ?, '{}', ?)").run(id, queue, fetched - 3_600_000, fetched);
  game("NA1_1", 420, now - 3_600_000);
  game("NA1_2", 420, now - 3 * 86_400_000);
  game("NA1_3", 450, now - 3_600_000);
  db.prepare("INSERT INTO riot_timelines (id, data, fetched_at) VALUES ('NA1_1', '{}', ?)").run(now);
  db.prepare("INSERT INTO shares (id, data, created_at, expires_at) VALUES ('a', 'x', ?, ?), ('b', 'x', ?, ?)").run(now, now + 60_000, now - 3_600_000, now - 1);
  db.prepare("INSERT INTO feedback_contacts (issue, email, created_at) VALUES (1, 'someone@example.com', ?)").run(now);
  const space = (id, seen) => db.prepare("INSERT INTO sync_spaces (id, token_hash, version, data, size, created_at, updated_at, seen_at) VALUES (?, 'h', 1, 'x', 150, ?, ?, ?)").run(id, seen, seen, seen);
  space("a", now - 3_600_000);
  space("b", now - 60 * 86_400_000);
  const s = await storage(d1(db), now);
  assert.equal(s.games.total, 3);
  assert.equal(s.games.lastDay, 2);
  assert.deepEqual(s.games.queues.map(q => ({ ...q })), [{ queue: 420, n: 2 }, { queue: 450, n: 1 }]);
  assert.equal(s.timelines.total, 1);
  assert.equal(s.activeShares, 1, "expired shares don't count");
  assert.deepEqual({ ...s.syncSpaces }, { total: 2, bytes: 300, lastMonth: 1 });
  assert.equal(s.feedbackEmails, 1);
  assert.equal(JSON.stringify(s).includes("someone@example.com"), false, "counts, never the emails");
  assert.deepEqual(s.games.fetched, [{ day: "2026-12-08", n: 1 }, { day: "2026-12-11", n: 2 }], "the last 30 days' fetches, from the same pass");
  assert.deepEqual(s.games.regions, [{ platform: "na1", n: 3 }]);
});

test("errors come grouped with their versions and platforms", async () => {
  const db = new DatabaseSync(":memory:");
  db.exec(migrations);
  const now = Date.UTC(2026, 11, 11, 12);
  db.prepare(`INSERT INTO app_errors VALUES ('f1', 'System.Exception', 'boom', 'at X()', 'stack', 'Insights', 'Windows', ?, ?, 3, '1.17.0', 'windows')`).run(now - 86_400_000, now);
  db.prepare(`INSERT INTO app_error_days VALUES ('2026-12-10', 'f1', '1.17.0', 'windows', 2), ('2026-12-11', 'f1', '1.17.0', 'ios', 1)`).run();
  db.prepare(`INSERT INTO worker_errors VALUES ('w1', 'riot.matches', 'D1 down', '', ?, ?, 2)`).run(now, now);
  const e = await errors(d1(db), now);
  assert.equal(e.app.kinds.length, 1);
  assert.deepEqual(e.app.kinds[0].versions, { "1.17.0": 3 });
  assert.deepEqual(e.app.kinds[0].platforms, { windows: 2, ios: 1 });
  assert.equal(e.app.days.length, 2);
  assert.equal(e.worker.kinds[0].message, "D1 down");
});

// ---- Staying within Cloudflare's free daily allowances ----

test("reported gallery builds wait for review; keep, take down, put back and delete change them", async () => {
  const db = new DatabaseSync(":memory:");
  db.exec(migrations);
  const add = (id, reports, reviewed = 0, hidden = 0) => db.prepare(`INSERT INTO gallery_builds (id, owner, champion, role, patch, name, description, nickname, build, copies, reports, reviewed, hidden, created_at, updated_at)
    VALUES (?, 'hash', 'Ahri', 'Middle', '16.24', ?, '', '', '{}', 5, ?, ?, ?, 1, 1)`).run(id, `Build ${id}`, reports, reviewed, hidden);
  add("aaaaaaaaaa", 2);
  add("bbbbbbbbbb", 1, 1);
  add("cccccccccc", 0);
  for (const [id, reason] of [["aaaaaaaaaa", "spam"], ["aaaaaaaaaa", "spam"], ["bbbbbbbbbb", "text"]]) db.prepare(`INSERT INTO gallery_reports VALUES (?, ?, 1)`).run(id, reason);
  const g = await gallery(d1(db));
  assert.deepEqual(g.builds.map(b => [b.id, b.waiting, b.reasons]), [["aaaaaaaaaa", 2, { spam: 2 }]], "seen reports and unreported builds aren't listed");
  assert.deepEqual(g.totals, { builds: 3, copies: 15, hidden: 0 });
  assert.equal("owner" in g.builds[0], false, "nothing about who published it");

  assert.equal(await galleryAction(d1(db), "aaaaaaaaaa", "hide"), true);
  let b = (await gallery(d1(db))).builds;
  assert.deepEqual(b.map(x => [x.id, x.hidden, x.waiting]), [["aaaaaaaaaa", true, 0]], "taken down stays listed, reports seen");
  await galleryAction(d1(db), "aaaaaaaaaa", "restore");
  assert.deepEqual((await gallery(d1(db))).builds, [], "back up and seen: off the list");
  db.prepare(`UPDATE gallery_builds SET reports = reports + 1 WHERE id = 'bbbbbbbbbb'`).run();
  assert.equal((await gallery(d1(db))).builds[0].id, "bbbbbbbbbb", "a new report brings it back");
  await galleryAction(d1(db), "bbbbbbbbbb", "dismiss");
  assert.deepEqual((await gallery(d1(db))).builds, []);
  assert.equal(await galleryAction(d1(db), "bbbbbbbbbb", "delete"), true);
  assert.equal(db.prepare(`SELECT COUNT(*) AS n FROM gallery_reports WHERE build_id = 'bbbbbbbbbb'`).get().n, 0, "its reports go with it");
  assert.equal(await galleryAction(d1(db), "bbbbbbbbbb", "dismiss"), false, "gone");
  await assert.rejects(galleryAction(d1(db), "x' OR 1=1 --", "delete"));
  await assert.rejects(galleryAction(d1(db), "cccccccccc", "drop"));
});

test("changes come only from the dashboard's own page", () => {
  const req = headers => new Request("https://admin.example.com/api/gallery", { method: "POST", headers });
  assert.equal(sameOrigin(req({ Origin: "https://admin.example.com", "Sec-Fetch-Site": "same-origin" })), true);
  assert.equal(sameOrigin(req({ Origin: "https://admin.example.com" })), true);
  assert.equal(sameOrigin(req({ Origin: "https://evil.example.com" })), false);
  assert.equal(sameOrigin(req({ Origin: "https://admin.example.com", "Sec-Fetch-Site": "cross-site" })), false);
  assert.equal(sameOrigin(req({})), false, "no Origin, no change");
});

test("the caps are a small share of the free allowances, paced through the UTC day", () => {
  for (const [meter, { limit, free }] of Object.entries(LIMITS)) assert.ok(limit <= free * 0.7, `${meter} stays well under the free allowance`);
  const midnight = Date.UTC(2026, 11, 11);
  assert.equal(allowance("ae.queries", midnight), LIMITS["ae.queries"].limit / 4, "a quarter at once");
  assert.equal(allowance("ae.queries", midnight + 12 * 3_600_000), LIMITS["ae.queries"].limit * 0.75);
  assert.equal(allowance("ae.queries", midnight + 23 * 3_600_000), LIMITS["ae.queries"].limit, "never more than the cap");
});

test("what's used is added up across servers in D1, and starts again each UTC day", async () => {
  const db = new DatabaseSync(":memory:");
  db.exec(migrations);
  const now = Date.UTC(2026, 11, 11, 12);
  const a = new Budget(), b = new Budget();
  await a.sync(d1(db), now);
  a.spend("ae.queries", 30);
  a.spend("requests", 2);
  await a.sync(d1(db), now + 1000);
  assert.equal(a.used("ae.queries"), 0 + 0 + 30 - 0, "not synced again before two minutes");
  await a.sync(d1(db), now + 1000, true);
  b.spend("ae.queries", 5);
  await b.sync(d1(db), now + 2000);
  assert.equal(b.used("ae.queries"), 35, "the other server's queries count too");
  assert.equal(b.used("requests"), 2);
  await b.sync(d1(db), now + 13 * 3_600_000);
  assert.equal(b.used("ae.queries"), 0, "a new UTC day");
  assert.deepEqual(db.prepare("SELECT day, meter, used FROM admin_usage ORDER BY day, meter").all().map(r => ({ ...r })),
    [{ day: "2026-12-11", meter: "ae.queries", used: 35 }, { day: "2026-12-11", meter: "requests", used: 2 }]);
});

test("D1's own count of rows read and written is what's charged to the budget", async () => {
  const fake = { prepare: () => ({ bind() { return this; }, all: async () => ({ results: [{ n: 1 }], meta: { rows_read: 1200, rows_written: 0 } }), run: async () => ({ meta: { rows_read: 1, rows_written: 3 } }) }) };
  const budget = new Budget(), tally = {};
  const db = meteredDb(fake, budget, tally);
  assert.equal(await db.prepare("SELECT COUNT(*) AS n FROM x").bind().first("n"), 1);
  await db.prepare("INSERT …").run();
  assert.equal(budget.used("d1.rows_read"), 1201);
  assert.equal(budget.used("d1.rows_written"), 3);
  assert.deepEqual(tally, { "d1.rows_read": 1201, "d1.rows_written": 3 });
});

test("answers are reused, and nothing runs that would go over what may be used by now", async () => {
  forgetAnswers();
  const db = new DatabaseSync(":memory:");
  db.exec(migrations);
  const now = Date.UTC(2026, 11, 11, 0, 30);
  const budget = new Budget();
  let runs = 0;
  const fn = async ({ onQuery }) => { runs++; onQuery(); onQuery(); return { n: runs }; };
  const opts = { key: "t", ttl: 10_000, meters: ["ae.queries"], estimate: { "ae.queries": 2 } };
  const first = await cached({ db: d1(db), budget, now }, opts, fn);
  assert.deepEqual([first.ok, first.data, runs, budget.used("ae.queries")], [true, { n: 1 }, 1, 2]);
  const again = await cached({ db: d1(db), budget, now: now + 5_000 }, opts, fn);
  assert.deepEqual([again.data, runs], [{ n: 1 }, 1], "reused within its time");
  // Nearly all of what may be used by now is gone: answers are kept ten times longer, and then the next refresh is held,
  // with the last answer and its time.
  const later = now + 200_000;
  budget.spend("ae.queries", allowance("ae.queries", later) - budget.used("ae.queries") - 1);
  assert.equal((await cached({ db: d1(db), budget, now: now + 60_000 }, opts, fn)).held, undefined, "still within its (longer) time");
  const held = await cached({ db: d1(db), budget, now: later }, opts, fn);
  assert.equal(runs, 1, "not run");
  assert.deepEqual([held.ok, held.data, held.at], [true, { n: 1 }, new Date(now).toISOString()]);
  assert.match(held.held, /free daily allowance/);
  const none = await cached({ db: d1(db), budget, now }, { ...opts, key: "other" }, fn);
  assert.deepEqual([none.ok, runs], [false, 1], "no answer yet and no room: an error, not a query");
  // Answers that are costly to work out are kept in D1 for the next server.
  forgetAnswers();
  await cached({ db: d1(db), budget: new Budget(), now }, { key: "kept", ttl: 60_000, persist: true }, async () => ({ n: 7 }));
  forgetAnswers();
  const kept = await cached({ db: d1(db), budget: new Budget(), now: now + 1_000 }, { key: "kept", ttl: 60_000, persist: true }, async () => assert.fail("worked out again"));
  assert.deepEqual(kept.data, { n: 7 });
});
