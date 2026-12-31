import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { DatabaseSync } from "node:sqlite";
import { parse, OpggClient } from "../collect/opgg.mjs";
import { championLookup, championRoles, toRows, toSql, newYorkDay, collect, guideName, guideCounters, missingRoles, estimatedRows, signature, TIER } from "../collect/collect.mjs";
import worker, { handle } from "../src/worker.js";
import { kindOf, toDownloadRows, downloadsSql, fetchReleases } from "../collect/downloads.mjs";
import { appStoreDays, appStoreSql } from "../collect/app-store.mjs";
import { create as createShare, claim as claimShare, SHARE_LIFETIME_MS, MAX_SHARE_CHARS, LIMITS } from "../src/share.js";
import { cleanText, cleanBuild } from "../src/gallery.js";
import { send as sendFeedback, contact as feedbackContact, status as feedbackStatus, issueFor, defuse, FEEDBACK_LIMIT, STATUS_LIMIT, STATUS_TTL_MS, REPOSITORY } from "../src/feedback.js";
import { kindOf as requestKind, clientOf, record } from "../src/usage.js";
import { report as reportError, scrub, framesOf, logWorkerError, ERROR_LIMIT } from "../src/errors.js";
import { scheduled as runAlerts, COOLDOWN_MS, DIGEST_HOUR, CLEANUP_HOUR } from "../src/alerts.js";
import { rules as cleanupRules, saveRule, runRules, NIGHTLY_WRITES } from "../src/manage.js";
import { trimMatch, trimTimeline, puuidHash, pack, unpack, RIOT_LIMIT, MAX_IDS, MATCH_VERSION } from "../src/riot.js";

// Every migration in order, as wrangler applies them.
const migrations = readdirSync(new URL("../migrations/", import.meta.url)).filter(f => f.endsWith(".sql")).sort()
  .map(f => readFileSync(new URL(`../migrations/${f}`, import.meta.url), "utf8"));
const migration = migrations.join("\n");

// Real OP.GG responses (trimmed).
const CHAMPIONS = `class LolListChampions: data
class Data: champions
class Champion: champion_id,key,name

LolListChampions(Data([Champion(1,"Annie","Annie"),Champion(62,"MonkeyKing","Wukong"),Champion(103,"Ahri","Ahri"),Champion(145,"Kaisa","Kai'Sa"),Champion(800,"Mel","Mel"),Champion(901,"Smolder","Smolder"),Champion(60001,"Jade_Annie","Annie")]))`;

const META = `class LolListLaneMetaChampions: data
class Data: positions
class Positions: top,mid,jungle,adc,support
class Top: champion,play

LolListLaneMetaChampions(Data(Positions([],[Top("Ahri",268757),Top("Annie",73077)],[Top("Wukong",90000),Top("Nobody",5)],[Top("Kai'Sa",300000)],[])))`;

const AHRI = `class LolGetChampionAnalysis: data
class Data: summary,strong_counters,weak_counters,trends
class Summary: positions
class Position: name,stats,roles,counters
class Stats: ban_rate,kda,pick_rate,play,role_rate,win_rate,tier_data
class TierData: rank,tier
class Role: stats
class Stats1: play,win
class StrongCounter: champion_id,play,win
class Trends: win
class Win: version

LolGetChampionAnalysis(Data(Summary([Position("MID",Stats(0.04,2.56,0.11,268757,0.96,0.51,TierData(1,1)),[Role(Stats1(249817,128403))],[])]),[StrongCounter(901,345,209)],[StrongCounter(1,5096,2458),StrongCounter(800,3810,1845)],Trends(Win("16.23"))))`;

test("parses OP.GG's compact class notation", () => {
  const champions = parse(CHAMPIONS);
  assert.equal(champions.data.champions.length, 7);
  assert.deepEqual({ ...champions.data.champions[3] }, { champion_id: 145, key: "Kaisa", name: "Kai'Sa" });
  assert.deepEqual(parse(`class A: x,y\n\nA("a \\"quoted\\" b",-1.5e2)`), { x: 'a "quoted" b', y: -150 });
  assert.deepEqual(parse(`class A: x\n\nA([])`), { x: [] });
  assert.throws(() => parse(`class A: x\n\nA(1`), /Expected/);
});

test("maps names to Data Dragon ids, skips special-mode copies and unknown names", () => {
  const lookup = championLookup(parse(CHAMPIONS));
  assert.equal(lookup.byName.get("Wukong"), "MonkeyKing");
  assert.equal(lookup.byName.get("Annie"), "Annie");
  assert.equal(lookup.byNumber.has(60001), false);
  const warnings = [];
  const pairs = championRoles(parse(META), lookup, w => warnings.push(w));
  assert.deepEqual(pairs.map(p => `${p.champion}/${p.position}`), ["MonkeyKing/JUNGLE", "Ahri/MIDDLE", "Annie/MIDDLE", "Kaisa/BOTTOM"]);
  assert.deepEqual(warnings, ['Unknown champion name "Nobody"']);
});

test("uses exact games and wins for the win rate and keeps every counter", () => {
  const lookup = championLookup(parse(CHAMPIONS));
  const rows = toRows({ champion: "Ahri", opggPosition: "mid", position: "MIDDLE" }, parse(AHRI), lookup);
  assert.equal(rows.stat.games, 268757);
  assert.ok(Math.abs(rows.stat.winRate - 128403 / 249817) < 1e-9);
  assert.equal(rows.stat.opTier, 1);
  assert.equal(rows.stat.patch, "16.23");
  assert.deepEqual(rows.matchups.map(m => m.opponent), ["Smolder", "Annie", "Mel"]);
  assert.equal(toRows({ champion: "Ahri", opggPosition: "mid", position: "MIDDLE" }, { data: {} }, lookup), null);
});

test("New York date rolls over at midnight Eastern, in winter and summer", () => {
  assert.equal(newYorkDay(new Date("2026-12-01T04:59:00Z")), "2026-11-30");
  assert.equal(newYorkDay(new Date("2026-12-01T05:00:00Z")), "2026-12-01");
  assert.equal(newYorkDay(new Date("2026-07-01T03:59:00Z")), "2026-06-30");
  assert.equal(newYorkDay(new Date("2026-07-01T04:00:00Z")), "2026-07-01");
});

function d1(db) {
  const stmt = (q, args = []) => ({
    // Like D1: at most 100 bound values per statement.
    bind: (...a) => { if (a.length > 100) throw new Error(`D1 takes at most 100 bound values, not ${a.length}`); return stmt(q, a); },
    all: async () => ({ results: db.prepare(q).all(...args) }),
    raw: async () => db.prepare(q).all(...args).map(r => Object.values(r)),
    first: async () => db.prepare(q).get(...args) ?? null,
    run: async () => { const r = db.prepare(q).run(...args); return { meta: { changes: Number(r.changes), last_row_id: Number(r.lastInsertRowid) } }; },
  });
  return { prepare: q => stmt(q), batch: async list => Promise.all(list.map(s => s.all())) };
}

function database() {
  const db = new DatabaseSync(":memory:");
  db.exec(migration);
  return db;
}

const lookup = championLookup(parse(CHAMPIONS));
const ahri = () => toRows({ champion: "Ahri", opggPosition: "mid", position: "MIDDLE" }, parse(AHRI), lookup);

test("a second run on the same day updates the day's rows instead of adding more", () => {
  const db = database();
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [ahri()]));
  const later = ahri();
  later.stat.games = 270000;
  later.matchups = later.matchups.slice(0, 2);
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T15:00:00Z", [later]));
  const stats = db.prepare("SELECT games, updated_at FROM champion_stats").all();
  assert.equal(stats.length, 1);
  assert.equal(stats[0].games, 270000);
  assert.equal(stats[0].updated_at, "2026-11-30T15:00:00Z");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM matchups").get().n, 2, "matchups dropped from OP.GG's list are removed");

  db.exec(toSql("2026-12-01", TIER, "2026-12-01T05:01:00Z", [ahri()]));
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM champion_stats").get().n, 2, "the next day is a new row");
});

test("SQL escapes quotes in values", () => {
  const db = database();
  const rows = ahri();
  rows.stat.champion = "Kai'Sa";
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [rows]));
  assert.equal(db.prepare("SELECT champion FROM champion_stats").get().champion, "Kai'Sa");
});

test("worker serves days and a day's data read-only", async () => {
  const db = database();
  db.exec(toSql("2026-11-29", TIER, "2026-11-29T05:01:00Z", [ahri()]));
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [ahri()]));
  const env = { DB: d1(db) };
  const get = async path => { const r = await handle(new Request("https://meta.example" + path), env); return { status: r.status, cache: r.headers.get("Cache-Control"), body: await r.json() }; };

  const days = await get("/v1/days");
  assert.equal(days.status, 200);
  assert.deepEqual(days.body.days.map(d => d.day), ["2026-11-30", "2026-11-29"]);
  assert.equal(days.body.days[0].updatedAt, "2026-11-30T05:01:00Z");

  const day = await get("/v1/day/2026-11-30?v=2026-11-30T05:01:00Z");
  assert.equal(day.status, 200);
  assert.equal(day.cache, "public, max-age=86400");
  assert.equal(day.body.patch, "16.23");
  assert.equal(day.body.source.name, "OP.GG");
  assert.equal(day.body.stats[0].champion, "Ahri");
  assert.equal(day.body.stats[0].position, "MIDDLE");
  assert.equal(day.body.matchups.length, 3);
  assert.deepEqual(day.body.matchupColumns, ["champion", "position", "opponent", "games", "wins"]);
  assert.deepEqual(day.body.matchups.find(m => m[2] === "Annie"), ["Ahri", "MIDDLE", "Annie", 5096, 2458]);

  assert.equal((await get("/v1/day/2026-01-01")).status, 404);
  assert.equal((await get("/v1/day/not-a-date")).status, 404);
  assert.equal((await get("/v1/days?tier=x;drop")).status, 400);
  const post = await handle(new Request("https://meta.example/v1/days", { method: "POST" }), env);
  assert.equal(post.status, 405);
});

test("worker answers 503 when the database fails", async () => {
  const broken = { DB: { prepare: () => { throw new Error("down"); } } };
  const r = await worker.fetch(new Request("https://meta.example/v1/days"), broken, { waitUntil() {} });
  assert.equal(r.status, 503);
});

test("patch changes are served per patch (or the newest), one row per champion, and re-runs replace them", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const get = async path => { const r = await handle(new Request("https://meta.example" + path), env); return { status: r.status, cache: r.headers.get("Cache-Control"), body: await r.json() }; };
  assert.equal((await get("/v1/patch-changes?patch=16.24")).status, 404, "not worked out yet");
  assert.equal((await get("/v1/patch-changes")).status, 404);

  // What tools/patch-changes.cs writes.
  const run = (patch, previous, version, at, champions) => db.exec([
    `DELETE FROM patch_changes WHERE patch = '${patch}';`,
    ...champions.map(c => `INSERT INTO patch_changes (patch, champion, body) VALUES ('${patch}', '${c.champion}', '${JSON.stringify(c).replaceAll("'", "''")}');`),
    `INSERT OR REPLACE INTO patch_runs (patch, previous, version, written_at, champions) VALUES ('${patch}', '${previous}', '${version}', '${at}', ${champions.length});`,
  ].join("\n"));
  const kaisa = { champion: "Kaisa", overall: "nerf", lines: [{ slot: "Q", kind: "value", label: "Total damage", before: "40/55 (+20% AP)", after: "35/50 (+15% AP)", direction: "nerf" }] };
  const leona = { champion: "Leona", overall: "nerf", lines: [{ slot: "", kind: "stat", label: "armor", from: [43], to: [38], direction: "nerf" }] };
  run("16.23", "16.22", "16.23.1", "2026-12-03T10:00:00Z", []);
  run("16.24", "16.23", "16.24.1", "2026-12-17T10:00:00Z", [leona, kaisa]);

  const changes = await get("/v1/patch-changes?patch=16.24");
  assert.equal(changes.status, 200);
  assert.equal(changes.cache, "public, max-age=900");
  assert.deepEqual({ ...changes.body, champions: changes.body.champions.map(c => c.champion) },
    { format: 1, patch: "16.24", previous: "16.23", version: "16.24.1", writtenAt: "2026-12-17T10:00:00Z", champions: ["Kaisa", "Leona"] });
  assert.deepEqual(changes.body.champions[0], kaisa, "each champion's JSON as written");
  assert.deepEqual((await get("/v1/patch-changes?patch=16.23")).body.champions, [], "a patch with no changes is still worked out");
  assert.equal((await get("/v1/patch-changes")).body.patch, "16.24", "no patch: the newest worked out");

  // A mid-patch fix (16.24.2) is worked out again and replaces the rows.
  run("16.24", "16.23", "16.24.2", "2026-12-18T10:00:00Z", [leona]);
  const again = await get("/v1/patch-changes?patch=16.24");
  assert.equal(again.body.version, "16.24.2");
  assert.deepEqual(again.body.champions.map(c => c.champion), ["Leona"]);

  assert.equal((await get("/v1/patch-changes?patch=16.24;drop")).status, 400);
  assert.equal((await get("/v1/patch-changes?patch=latest")).status, 400);
  assert.equal(requestKind("/v1/patch-changes"), "meta.patch-changes");
});

test("a patch's item, rune and spell changes are served per patch and language (English when one is missing), in parts", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const get = async path => { const r = await handle(new Request("https://meta.example" + path), env); return { status: r.status, cache: r.headers.get("Cache-Control"), text: await r.text() }; };
  assert.equal((await get("/v1/patch-items?patch=16.24")).status, 404, "not worked out yet");
  // What tools/patch-changes.cs writes: each language's document in parts.
  db.exec([
    `INSERT INTO patch_item_parts (patch, locale, part, body) VALUES ('16.24', 'default', 0, '{"format":1,"patch":"16.24",');`,
    `INSERT INTO patch_item_parts (patch, locale, part, body) VALUES ('16.24', 'default', 1, '"live":"16.23","entries":[]}');`,
    `INSERT INTO patch_item_parts (patch, locale, part, body) VALUES ('16.24', 'ko_kr', 0, '{"patch":"16.24","entries":[{"name":"자객의 발톱"}]}');`,
  ].join("\n"));
  const english = await get("/v1/patch-items?patch=16.24");
  assert.equal(english.status, 200);
  assert.equal(english.cache, "public, max-age=900");
  assert.deepEqual(JSON.parse(english.text), { format: 1, patch: "16.24", live: "16.23", entries: [] }, "the parts joined in order");
  assert.equal(JSON.parse((await get("/v1/patch-items?patch=16.24&lang=ko_kr")).text).entries[0].name, "자객의 발톱");
  assert.equal(JSON.parse((await get("/v1/patch-items?patch=16.24&lang=ja_jp")).text).live, "16.23", "English when the language isn't there");
  assert.equal((await get("/v1/patch-items?patch=16.23")).status, 404);
  assert.equal((await get("/v1/patch-items?patch=16.24&lang=xx")).status, 400);
  assert.equal((await get("/v1/patch-items?patch=latest")).status, 400);
  assert.equal(requestKind("/v1/patch-items"), "meta.patch-items");
});

test("the next-patch preview is served per language (English when one is missing), in parts, with an ETag", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const get = async (path, headers = {}) => {
    const r = await handle(new Request("https://meta.example" + path, { headers }), env);
    return { status: r.status, etag: r.headers.get("ETag"), locale: r.headers.get("X-Next-Patch-Locale"), cache: r.headers.get("Cache-Control"), text: r.status === 200 ? await r.text() : "" };
  };
  assert.equal((await get("/v1/next-patch")).status, 404, "nothing worked out yet");

  // What tools/next-patch.cs writes: each language's document in parts, then the run.
  const doc = { format: 1, patch: "17.1", live: "16.24", build: "17.1.1+x", liveBuild: "16.24.9+y", entries: [{ kind: "item", id: "3091", name: "Wit's End" }] };
  const korean = { ...doc, entries: [{ kind: "item", id: "3091", name: "마법사의 최후" }] };
  const write = (changedAt, documents) => db.exec([
    "DELETE FROM next_patch_parts;",
    ...Object.entries(documents).flatMap(([locale, d]) => {
      const text = JSON.stringify(d).replaceAll("'", "''");
      const half = Math.floor(text.length / 2);
      return [text.slice(0, half), text.slice(half)].map((part, i) => `INSERT INTO next_patch_parts (locale, part, body) VALUES ('${locale}', ${i}, '${part}');`);
    }),
    `INSERT OR REPLACE INTO next_patch_run (id, patch, live, build, live_build, written_at, changed_at, entries) VALUES (1, '17.1', '16.24', '17.1.1+x', '16.24.9+y', '${changedAt}', '${changedAt}', 1);`,
  ].join("\n"));
  write("2026-12-18T10:00:00Z", { default: doc, ko_kr: korean });

  const english = await get("/v1/next-patch");
  assert.equal(english.status, 200);
  assert.deepEqual(JSON.parse(english.text), doc, "the parts joined in order");
  assert.equal(english.locale, "default");
  assert.equal(english.cache, "public, max-age=900");
  assert.ok(english.etag?.startsWith('"17.1.1+x|'));
  assert.deepEqual(JSON.parse((await get("/v1/next-patch?lang=ko_kr")).text), korean);
  const french = await get("/v1/next-patch?lang=fr_fr");
  assert.equal(french.locale, "default", "a language not written yet: English, and the header says so");
  assert.deepEqual(JSON.parse(french.text), doc);

  // The app asks with its copy's ETag: an empty 304 until the content changes.
  assert.equal((await get("/v1/next-patch", { "If-None-Match": english.etag })).status, 304);
  write("2026-12-19T10:00:00Z", { default: doc });
  const changed = await get("/v1/next-patch", { "If-None-Match": english.etag });
  assert.equal(changed.status, 200);
  assert.notEqual(changed.etag, english.etag);

  assert.equal((await get("/v1/next-patch?lang=../x")).status, 400);
  assert.equal(requestKind("/v1/next-patch"), "meta.next-patch");
});

// The lane matchup guide (JSON): its full counter list, for the role in its summary.
const guide = (position, opponents) => JSON.stringify({
  my_champion: "Ahri", data: {
    summary: { positions: [{ name: position }] },
    counters: opponents.map(([id, play, win]) => ({ champion_id: id, champion_name: String(id), play, win })),
  },
});
const AHRI_GUIDE = guide("MID", [[1, 5096, 2458], [62, 2000, 1100], [145, 900, 470], [800, 3810, 1845], [901, 345, 209], [103, 10, 5]]);

test("guide names follow OP.GG's UPPER_SNAKE_CASE display names", () => {
  assert.deepEqual(["Dr. Mundo", "Bel'Veth", "Nunu & Willump", "Wukong", "Kai'Sa", "Renata Glasc", "Kog'Maw", "LeBlanc"].map(guideName),
    ["DR_MUNDO", "BELVETH", "NUNU_WILLUMP", "WUKONG", "KAISA", "RENATA_GLASC", "KOGMAW", "LEBLANC"]);
});

test("every opponent from the guide; its list is ignored when it answers for another role", () => {
  const pair = { champion: "Ahri", opggPosition: "mid", position: "MIDDLE" };
  const rows = toRows(pair, parse(AHRI), lookup, JSON.parse(AHRI_GUIDE));
  assert.equal(rows.allMatchups, true);
  assert.deepEqual(rows.matchups.map(m => m.opponent), ["Annie", "MonkeyKing", "Kaisa", "Mel", "Smolder", "Ahri"]);
  assert.deepEqual(rows.matchups[1], { opponent: "MonkeyKing", games: 2000, wins: 1100 });

  // Asked about Ahri top, the guide answers with her mid list: use the analysis' 3 + 3 instead.
  const top = { champion: "Ahri", opggPosition: "top", position: "TOP" };
  assert.equal(guideCounters(top, JSON.parse(AHRI_GUIDE)), null);
  const fallback = toRows(top, parse(AHRI), lookup, JSON.parse(AHRI_GUIDE));
  assert.equal(fallback.allMatchups, false);
  assert.deepEqual(fallback.matchups.map(m => m.opponent), ["Smolder", "Annie", "Mel"]);
});

test("a re-run that drops an opponent deletes only that matchup", () => {
  const db = database();
  const pair = { champion: "Ahri", opggPosition: "mid", position: "MIDDLE" };
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [toRows(pair, parse(AHRI), lookup, JSON.parse(AHRI_GUIDE))]));
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM matchups").get().n, 6);
  const fewer = toRows(pair, parse(AHRI), lookup, JSON.parse(guide("MID", [[1, 5100, 2460], [62, 2000, 1100]])));
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T15:00:00Z", [fewer]));
  assert.deepEqual(db.prepare("SELECT opponent, games FROM matchups ORDER BY opponent").all().map(r => [r.opponent, r.games]), [["Annie", 5100], ["MonkeyKing", 2000]]);
});

test("days older than the retention are removed", () => {
  const db = database();
  db.exec(toSql("2025-01-01", TIER, "2025-01-01T05:01:00Z", [ahri()]));
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [ahri()]));
  assert.deepEqual(db.prepare("SELECT DISTINCT day FROM champion_stats").all().map(r => r.day), ["2026-11-30"]);
  assert.deepEqual(db.prepare("SELECT DISTINCT day FROM matchups").all().map(r => r.day), ["2026-11-30"]);
});

test("collect runs against a fake OP.GG server", async () => {
  const replies = { lol_list_champions: CHAMPIONS, lol_list_lane_meta_champions: META, lol_get_champion_analysis: AHRI, lol_get_lane_matchup_guide: AHRI_GUIDE };
  const calls = [];
  const fetchImpl = async (_url, init) => {
    const msg = JSON.parse(init.body);
    const headers = new Headers({ "content-type": "application/json", "mcp-session-id": "s1" });
    if (msg.method !== "tools/call") return new Response(JSON.stringify({ jsonrpc: "2.0", id: msg.id, result: {} }), { headers });
    calls.push(msg.params);
    if (msg.params.arguments.champion === "KAISA") return new Response("busy", { status: 503 });
    if (msg.params.arguments.my_champion === "WUKONG")
      return new Response(JSON.stringify({ jsonrpc: "2.0", id: msg.id, error: { code: -32600, message: "Invalid position or champion specified" } }), { headers });
    const text = replies[msg.params.name];
    return new Response(JSON.stringify({ jsonrpc: "2.0", id: msg.id, result: { content: [{ type: "text", text }] } }), { headers });
  };
  const client = new OpggClient({ fetchImpl, retries: 2, retryDelayMs: 1 });
  const result = await collect({ client, day: "2026-11-30", log: () => {}, warn: () => {} });
  assert.equal(result.pairs, 4);
  assert.equal(result.results.length, 3);
  assert.equal(result.failures.length, 1);
  assert.match(result.failures[0], /^Kaisa BOTTOM/);
  const analysis = calls.find(c => c.name === "lol_get_champion_analysis" && c.arguments.champion === "AHRI");
  assert.equal(analysis.arguments.tier, "emerald_plus");
  assert.equal(analysis.arguments.position, "mid");
  assert.ok(analysis.arguments.client_app);

  const guides = calls.filter(c => c.name === "lol_get_lane_matchup_guide");
  assert.deepEqual(guides.find(c => c.arguments.position === "mid" && c.arguments.my_champion === "AHRI").arguments,
    { my_champion: "AHRI", opponent_champion: "AHRI", position: "mid", client_app: guides[0].arguments.client_app });
  assert.equal(guides.filter(c => c.arguments.my_champion === "WUKONG").length, 1, "an invalid champion isn't retried");
  const ahriMid = result.results.find(r => r.stat.champion === "Ahri");
  assert.equal(ahriMid.allMatchups, true);
  assert.equal(ahriMid.matchups.length, 6);
  const wukong = result.results.find(r => r.stat.champion === "MonkeyKing");
  assert.equal(wukong.allMatchups, false, "falls back to the analysis' 3 + 3");
});

// ── Roles OP.GG publishes no stats for (estimated from the guide's matchups) ──────────────────────

const result = (champion, position, roleRate, sig) => ({ stat: { champion, position, roleRate, patch: "16.23" }, signature: sig, matchups: [] });

test("unpublished roles are checked only for champions whose roles leave games unaccounted for", () => {
  const pairs = missingRoles([
    result("Brand", "SUPPORT", 0.58, "a"), result("Brand", "MIDDLE", 0.15, "b"),
    result("Ahri", "MIDDLE", 0.96, "c"),
    result("Nolist", "TOP", 0.5, null),
  ]);
  assert.deepEqual(pairs.map(p => `${p.champion}/${p.position}`), ["Brand/TOP", "Brand/JUNGLE", "Brand/BOTTOM"]);
  assert.deepEqual([...pairs[0].signatures], ["a", "b"]);
  assert.equal(pairs[0].patch, "16.23");
});

test("an unpublished role gets an estimated win rate from its own matchup list", () => {
  const jungle = [[64, 900, 400], [104, 700, 360], [59, 600, 290]];
  const pair = { champion: "Ahri", opggPosition: "jungle", position: "JUNGLE", signatures: new Set([signature(JSON.parse(AHRI_GUIDE).data.counters)]), patch: "16.23" };
  const guideFor = list => JSON.parse(guide("MID", list));
  const lookup2 = championLookup(parse(CHAMPIONS.replace("Champion(1,", "Champion(64,\"LeeSin\",\"Lee Sin\"),Champion(104,\"Graves\",\"Graves\"),Champion(59,\"JarvanIV\",\"Jarvan IV\"),Champion(1,")));
  const rows = estimatedRows(pair, guideFor(jungle), lookup2);
  assert.equal(rows.stat.estimated, true);
  assert.equal(rows.stat.games, 2200);
  assert.ok(Math.abs(rows.stat.winRate - 1050 / 2200) < 1e-9);
  assert.equal(rows.stat.roleRate, null);
  assert.deepEqual(rows.matchups.map(m => m.opponent), ["LeeSin", "Graves", "JarvanIV"]);

  // The guide answering with the champion's main-role list isn't a jungle list.
  assert.equal(estimatedRows(pair, JSON.parse(AHRI_GUIDE), lookup), null);
  // Too few games to estimate anything.
  assert.equal(estimatedRows(pair, guideFor([[64, 500, 250], [104, 300, 150]]), lookup2), null);
});

test("estimated roles are stored flagged and served apart from published ones", async () => {
  const db = database();
  const est = { stat: { champion: "Ahri", position: "JUNGLE", games: 2200, winRate: 0.477, pickRate: null, banRate: null, roleRate: null, kda: null, opTier: null, opRank: null, patch: "16.23", estimated: true }, matchups: [{ opponent: "Annie", games: 2200, wins: 1050 }] };
  db.exec(toSql("2026-11-30", TIER, "2026-11-30T05:01:00Z", [ahri(), est]));
  assert.deepEqual(db.prepare("SELECT position, estimated FROM champion_stats ORDER BY position").all().map(r => [r.position, r.estimated]), [["JUNGLE", 1], ["MIDDLE", 0]]);
  const r = await handle(new Request("https://meta.example/v1/day/2026-11-30"), { DB: d1(db) });
  const body = await r.json();
  assert.deepEqual(body.stats.map(s => s.position), ["MIDDLE"], "1.9.0 apps only read stats");
  assert.deepEqual(body.estimatedStats.map(s => [s.position, s.games]), [["JUNGLE", 2200]]);
  assert.equal("estimated" in body.stats[0], false);
  assert.ok(body.matchups.some(m => m[1] === "JUNGLE"));
});

test("the estimated-roles migration keeps a database created by 1.9.0", () => {
  const db = new DatabaseSync(":memory:");
  db.exec(migrations[0]);
  db.exec(`INSERT INTO champion_stats (day, tier, champion, position, games, win_rate, updated_at) VALUES ('2026-11-30', 'emerald_plus', 'Ahri', 'MIDDLE', 10, 0.5, 'x')`);
  for (const m of migrations.slice(1)) db.exec(m);
  assert.deepEqual({ ...db.prepare("SELECT champion, games, estimated FROM champion_stats").get() }, { champion: "Ahri", games: 10, estimated: 0 });
});

// ── Release downloads ─────────────────────────────────────────────────────────────────────────────

const RELEASES = [
  { tag_name: "v1.11.0", draft: false, assets: [
    { name: "RosterControl-win-Portable.zip", download_count: 3 },
    { name: "RosterControl-1.11.0-full.nupkg", download_count: 2 },
    { name: "RosterControl-1.11.0-delta.nupkg", download_count: 5 },
    { name: "RELEASES", download_count: 40 },
  ] },
  { tag_name: "v1.12.0", draft: true, assets: [{ name: "RosterControl-win-Portable.zip", download_count: 0 }] },
  { tag_name: "v1.10.0", draft: false, assets: [{ name: "RosterControl-win-Portable.zip", download_count: 1 }] },
];

test("release files are sorted into installs, full and delta updates", () => {
  assert.equal(kindOf("RosterControl-win-Portable.zip"), "install");
  assert.equal(kindOf("RosterControl-1.11.0-full.nupkg"), "update_full");
  assert.equal(kindOf("RosterControl-1.11.0-delta.nupkg"), "update_delta");
  assert.equal(kindOf("RELEASES"), "other");
  assert.equal(kindOf("RosterControl-osx-Portable.zip"), "mac_install");
  assert.equal(kindOf("RosterControl-1.17.0-osx-full.nupkg"), "mac_update_full");
  assert.equal(kindOf("RosterControl-1.18.0-osx-delta.nupkg"), "mac_update_delta");
  assert.equal(kindOf("RELEASES-osx"), "other");
  const rows = toDownloadRows(RELEASES, "2026-12-05");
  assert.equal(rows.length, 5, "drafts are skipped");
  assert.deepEqual(rows[0], { day: "2026-12-05", tag: "v1.11.0", asset: "RosterControl-win-Portable.zip", kind: "install", downloads: 3 });
});

test("a day's download snapshot is replaced by a re-run, and the worker serves totals by day and release", async () => {
  const db = database();
  db.exec(downloadsSql(toDownloadRows(RELEASES, "2026-12-05"), "2026-12-05T05:02:00Z"));
  const later = structuredClone(RELEASES);
  later[0].assets[0].download_count = 4;
  db.exec(downloadsSql(toDownloadRows(later, "2026-12-05"), "2026-12-05T08:02:00Z"));
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM release_downloads").get().n, 5, "the same day is updated, not added");
  later[2].assets[0].download_count = 2;
  db.exec(downloadsSql(toDownloadRows(later, "2026-12-06"), "2026-12-06T05:02:00Z"));
  assert.equal(downloadsSql([], "x"), "", "no releases, no SQL");

  const r = await handle(new Request("https://meta.example/v1/downloads"), { DB: d1(db) });
  assert.equal(r.status, 200);
  const body = await r.json();
  assert.deepEqual(body.days.map(d => [d.day, d.install, d.update_full, d.update_delta, d.other, d.total]),
    [["2026-12-05", 5, 2, 5, 40, 52], ["2026-12-06", 6, 2, 5, 40, 53]]);
  assert.equal(body.days[0].updatedAt, "2026-12-05T08:02:00Z");
  assert.deepEqual(body.releases.map(t => [t.tag, t.install, t.total]), [["v1.10.0", 2, 2], ["v1.11.0", 4, 51]]);
  assert.deepEqual(body.releaseDays, [
    { day: "2026-12-05", tag: "v1.10.0", install: 1, update_full: 0, update_delta: 0, crawler: 0, mac_install: 0, mac_update_full: 0, mac_update_delta: 0, mac_crawler: 0 },
    { day: "2026-12-05", tag: "v1.11.0", install: 4, update_full: 2, update_delta: 5, crawler: 40, mac_install: 0, mac_update_full: 0, mac_update_delta: 0, mac_crawler: 0 },
    { day: "2026-12-06", tag: "v1.10.0", install: 2, update_full: 0, update_delta: 0, crawler: 0, mac_install: 0, mac_update_full: 0, mac_update_delta: 0, mac_crawler: 0 },
    { day: "2026-12-06", tag: "v1.11.0", install: 4, update_full: 2, update_delta: 5, crawler: 40, mac_install: 0, mac_update_full: 0, mac_update_delta: 0, mac_crawler: 0 },
  ], "each release's files by day, with the RELEASES file's downloads as the crawler's");
  assert.deepEqual(body.appStore, { kinds: ["install", "redownload", "update"], days: [] }, "no App Store days yet");
});

test("App Store days are checked, upserted per day, and served with the downloads", async () => {
  assert.throws(() => appStoreDays({ days: [{ day: "2026-12-06'; DROP TABLE x; --", install: 1 }] }), /Not a day/);
  assert.throws(() => appStoreDays({ days: [{ day: "2026-12-06", install: 1.5 }] }), /whole number/);
  assert.throws(() => appStoreDays([]), /Expected/);
  const db = database();
  db.exec(appStoreSql(appStoreDays({ days: [{ day: "2026-12-05", install: 0 }, { day: "2026-12-06", install: 3, redownload: 1, update: 0 }] }), "2026-12-07T14:20:00Z"));
  db.exec(appStoreSql(appStoreDays({ days: [{ day: "2026-12-06", install: 4, redownload: 1, update: -1 }] }), "2026-12-08T14:20:00Z"));
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM app_store_downloads").get().n, 6, "a day fetched again is replaced, not added");
  assert.equal(appStoreSql([], "x"), "", "no days, no SQL");

  const body = await (await handle(new Request("https://meta.example/v1/downloads"), { DB: d1(db) })).json();
  assert.deepEqual(body.appStore.days, [
    { day: "2026-12-05", updatedAt: "2026-12-07T14:20:00Z", install: 0, redownload: 0, update: 0 },
    { day: "2026-12-06", updatedAt: "2026-12-08T14:20:00Z", install: 4, redownload: 1, update: -1 },
  ]);
});

test("releases are read page by page from GitHub", async () => {
  const pages = [Array.from({ length: 100 }, (_, i) => ({ tag_name: `v0.${i}`, assets: [] })), [{ tag_name: "v1.0.0", assets: [] }]];
  const urls = [];
  const fetchFn = async url => { urls.push(url); return new Response(JSON.stringify(pages[urls.length - 1])); };
  const releases = await fetchReleases("owner/repo", { token: "", fetchFn });
  assert.equal(releases.length, 101);
  assert.match(urls[1], /page=2/);
  await assert.rejects(fetchReleases("owner/repo", { fetchFn: async () => new Response("", { status: 403 }) }), /403/);
});

// ── Share codes ──────────────────────────────────────────────────────────────────────────────────

const shareId = c => c.repeat(64);
const post = (path, body, ip = "203.0.113.7") => new Request("https://worker.test" + path, {
  method: "POST", headers: { "Content-Type": "application/json", "CF-Connecting-IP": ip }, body: JSON.stringify(body),
});

test("a share is claimed once, then it's gone", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const now = Date.parse("2026-12-05T12:00:00Z");
  const made = await createShare(post("/v1/share", { id: shareId("a"), data: "c2VjcmV0" }), env, now);
  assert.equal(made.status, 201);
  assert.equal((await made.json()).expiresAt, new Date(now + SHARE_LIFETIME_MS).toISOString());
  assert.equal(made.headers.get("Cache-Control"), "no-store");

  const first = await claimShare(post("/v1/share/claim", { id: shareId("a") }), env, now + 1000);
  assert.equal(first.status, 200);
  assert.deepEqual(await first.json(), { data: "c2VjcmV0" });
  const again = await claimShare(post("/v1/share/claim", { id: shareId("a") }), env, now + 2000);
  assert.equal(again.status, 404, "single use");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM shares").get().n, 0);
});

test("a share expires after 30 minutes and is cleaned up", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const now = Date.parse("2026-12-05T12:00:00Z");
  await createShare(post("/v1/share", { id: shareId("b"), data: "eA==" }), env, now);
  const late = await claimShare(post("/v1/share/claim", { id: shareId("b") }), env, now + SHARE_LIFETIME_MS);
  assert.equal(late.status, 404);
  assert.match((await late.json()).error, /expired or was already used/);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM shares").get().n, 0, "expired rows are deleted");
});

test("shares reject bad ids, bad data, duplicates and anything too big", async () => {
  const env = { DB: d1(database()) };
  const now = Date.now();
  assert.equal((await createShare(post("/v1/share", { id: "ABC", data: "eA==" }), env, now)).status, 400);
  assert.equal((await createShare(post("/v1/share", { id: shareId("c"), data: "not base64!" }), env, now)).status, 400);
  assert.equal((await createShare(post("/v1/share", { id: shareId("c"), data: "A".repeat(MAX_SHARE_CHARS + 4) }), env, now)).status, 413);
  assert.equal((await createShare(post("/v1/share", { id: shareId("c"), data: "eA==" }), env, now)).status, 201);
  assert.equal((await createShare(post("/v1/share", { id: shareId("c"), data: "eQ==" }), env, now)).status, 409, "an id in use isn't replaced");
  assert.equal((await claimShare(post("/v1/share/claim", { id: 42 }), env, now)).status, 400);
});

test("claims and uploads are limited per IP", async () => {
  const env = { DB: d1(database()) };
  const now = Date.parse("2026-12-05T12:00:00Z");
  for (let i = 0; i < LIMITS.claim.max; i++)
    assert.equal((await claimShare(post("/v1/share/claim", { id: shareId("d") }), env, now)).status, 404);
  assert.equal((await claimShare(post("/v1/share/claim", { id: shareId("d") }), env, now)).status, 429, "guessing is cut off");
  assert.equal((await claimShare(post("/v1/share/claim", { id: shareId("d") }, "198.51.100.1"), env, now)).status, 404, "other IPs aren't");
  assert.equal((await claimShare(post("/v1/share/claim", { id: shareId("d") }), env, now + LIMITS.claim.windowMs)).status, 404, "the next window starts over");
  for (let i = 0; i < LIMITS.create.max; i++)
    assert.equal((await createShare(post("/v1/share", { id: (i + 1).toString(16).padStart(64, "0"), data: "eA==" }), env, now)).status, 201);
  assert.equal((await createShare(post("/v1/share", { id: shareId("e"), data: "eA==" }), env, now)).status, 429);
});

test("the worker routes share requests", async () => {
  const env = { DB: d1(database()) };
  const made = await worker.fetch(post("/v1/share", { id: shareId("f"), data: "eA==" }), env, { waitUntil() {} });
  assert.equal(made.status, 201);
  const got = await worker.fetch(post("/v1/share/claim", { id: shareId("f") }), env, { waitUntil() {} });
  assert.deepEqual(await got.json(), { data: "eA==" });
  const wrong = await worker.fetch(new Request("https://worker.test/v1/days", { method: "POST" }), env, { waitUntil() {} });
  assert.equal(wrong.status, 405);
});

// ── Feedback ─────────────────────────────────────────────────────────────────────────────────────

const report = (extra = {}) => ({
  kind: "bug", title: "Draft page crashes", body: "Open Draft, pick @someone… it crashes.",
  diagnostics: { "App version": "1.14.0", OS: "Windows 11", Language: "ko-KR" }, ...extra,
});

function github() {
  const calls = [];
  const fetchFn = async (url, init) => {
    calls.push({ url, init, body: JSON.parse(init.body) });
    return new Response(JSON.stringify({ number: 41 + calls.length, html_url: `https://github.com/${REPOSITORY}/issues/${41 + calls.length}` }), { status: 201 });
  };
  return { calls, fetchFn };
}

test("feedback files a GitHub issue with the report, its kind as a label and no way to ping anyone", async () => {
  const db = database();
  const env = { DB: d1(db), GITHUB_TOKEN: "ghp_test" };
  const { calls, fetchFn } = github();
  const r = await sendFeedback(post("/v1/feedback", report({ log: ["line 1", "```", "line 2"].join("\n") })), env, Date.now(), fetchFn);
  assert.equal(r.status, 201);
  const receipt = await r.json();
  assert.deepEqual({ ...receipt, token: undefined }, { issue: 42, url: `https://github.com/${REPOSITORY}/issues/42`, token: undefined });
  assert.match(receipt.token, /^[0-9a-f]{32}$/, "a token to follow the issue with");
  assert.notEqual(db.prepare("SELECT token_hash FROM feedback_follow WHERE issue = 42").get().token_hash, receipt.token, "only its hash is kept");
  const { url, init, body } = calls[0];
  assert.equal(url, `https://api.github.com/repos/${REPOSITORY}/issues`);
  assert.equal(init.headers.Authorization, "Bearer ghp_test");
  assert.equal(body.title, "Bug: Draft page crashes");
  assert.deepEqual(body.labels, ["bug", "from app"]);
  assert.match(body.body, /pick @​someone/, "mentions are defused");
  assert.match(body.body, /\| App version \| 1\.14\.0 \|/);
  assert.match(body.body, /\| Contact \| None \|/);
  assert.match(body.body, /<details><summary>Recent log<\/summary>/);
  assert.equal(body.body.split("```").length, 3, "the log can't close its own code block");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM feedback_contacts").get().n, 0);
});

test("an email stays out of the issue and only the admin key reads it", async () => {
  const db = database();
  const env = { DB: d1(db), GITHUB_TOKEN: "t", FEEDBACK_ADMIN_KEY: "s3cret" };
  const { calls, fetchFn } = github();
  await sendFeedback(post("/v1/feedback", report({ kind: "idea", email: " player@example.com " })), env, Date.now(), fetchFn);
  assert.equal(calls[0].body.title, "Idea: Draft page crashes");
  assert.deepEqual(calls[0].body.labels, ["enhancement", "from app"]);
  assert.doesNotMatch(calls[0].body.body, /example\.com/);
  assert.match(calls[0].body.body, /Email left \(kept private\)/);
  const ask = key => new Request("https://worker.test/v1/feedback/contact/42", { headers: key ? { Authorization: `Bearer ${key}` } : {} });
  assert.equal((await feedbackContact(ask(null), env, 42)).status, 401);
  assert.equal((await feedbackContact(ask("wrong"), env, 42)).status, 401);
  assert.deepEqual(await (await feedbackContact(ask("s3cret"), env, 42)).json(), { issue: 42, email: "player@example.com" });
  assert.equal((await feedbackContact(ask("s3cret"), env, 7)).status, 404);
  assert.equal((await feedbackContact(ask("s3cret"), { DB: env.DB }, 42)).status, 401, "no key configured, no access");
});

test("feedback status: only the sender's token opens it, owner comments only, fixed-in label, cached", async () => {
  const db = database();
  const env = { DB: d1(db), GITHUB_TOKEN: "ghp_test" };
  const { fetchFn: filing } = github();
  const sent = await (await sendFeedback(post("/v1/feedback", report()), env, Date.now(), filing)).json();
  const other = await (await sendFeedback(post("/v1/feedback", report(), "198.51.100.2"), env, Date.now(), filing)).json();
  let issue = { number: 42, html_url: `https://github.com/${REPOSITORY}/issues/42`, state: "open", state_reason: null, labels: [{ name: "bug" }], comments: 2 };
  const comments = [
    { id: 1, author_association: "NONE", body: "me too", created_at: "2026-12-22T10:00:00Z" },
    { id: 2, author_association: "OWNER", body: "Thanks, found it. Fixed in the next version.", created_at: "2026-12-22T11:00:00Z" },
  ];
  const asked = [];
  const gh = async url => {
    asked.push(url);
    return new Response(JSON.stringify(url.endsWith("/comments?per_page=100") ? comments : issue), { status: 200 });
  };
  const ask = (items, ip) => feedbackStatus(post("/v1/feedback/status", { items }, ip), env, now, gh);
  let now = Date.now();
  const r = await ask([{ issue: 42, token: sent.token }, { issue: 43, token: sent.token }, { issue: 99, token: sent.token }, { issue: 42, token: "x" }]);
  assert.equal(r.status, 200);
  const body = await r.json();
  assert.equal(body.items.length, 1, "another device's issue, an unknown one and a bad token are left out");
  assert.deepEqual(body.items[0], { issue: 42, url: issue.html_url, state: "open", reason: null, fixedIn: null,
    comments: [{ id: 2, body: "Thanks, found it. Fixed in the next version.", at: "2026-12-22T11:00:00Z" }] });
  assert.equal(asked.length, 2);
  assert.equal(other.issue, 43);

  // Cached for a while; then asked again and the release's label shows.
  issue = { ...issue, state: "closed", state_reason: "completed", labels: [{ name: "bug" }, { name: "fixed in 1.18.0" }] };
  await ask([{ issue: 42, token: sent.token }]);
  assert.equal(asked.length, 2, "cached");
  now += STATUS_TTL_MS + 1;
  const later = (await (await ask([{ issue: 42, token: sent.token }])).json()).items[0];
  assert.deepEqual([later.state, later.reason, later.fixedIn], ["closed", "completed", "1.18.0"]);

  // GitHub down: the last answer. Too many at once, or too often: refused.
  now += STATUS_TTL_MS + 1;
  const down = async () => new Response("nope", { status: 500 });
  assert.equal((await (await feedbackStatus(post("/v1/feedback/status", { items: [{ issue: 42, token: sent.token }] }), env, now, down)).json()).items[0].fixedIn, "1.18.0");
  assert.equal((await ask(Array.from({ length: 21 }, (_, i) => ({ issue: i + 1, token: sent.token })))).status, 400);
  for (let i = 0; i < STATUS_LIMIT.max; i++) await ask([], "203.0.113.50");
  assert.equal((await ask([], "203.0.113.50")).status, 429);
  assert.equal((await feedbackStatus(post("/v1/feedback/status", { items: [] }), { DB: env.DB }, now, gh)).status, 503);
});

test("feedback is checked, limited per IP, and says when it isn't set up", async () => {
  const env = { DB: d1(database()), GITHUB_TOKEN: "t" };
  const { calls, fetchFn } = github();
  const now = Date.parse("2026-12-06T12:00:00Z");
  for (const [bad, message] of [[{ kind: "rant" }, /bug, idea or other/], [{ title: " " }, /title/], [{ body: "" }, /Describe/],
    [{ title: "x".repeat(121) }, /under 120/], [{ email: "not an email" }, /email/]]) {
    const r = await sendFeedback(post("/v1/feedback", report(bad)), env, now, fetchFn);
    assert.equal(r.status, 400);
    assert.match((await r.json()).error, message);
  }
  assert.equal(calls.length, 0);
  for (let i = 0; i < FEEDBACK_LIMIT.max; i++) assert.equal((await sendFeedback(post("/v1/feedback", report()), env, now, fetchFn)).status, 201);
  assert.equal((await sendFeedback(post("/v1/feedback", report()), env, now, fetchFn)).status, 429);
  assert.equal((await sendFeedback(post("/v1/feedback", report()), { DB: env.DB }, now, fetchFn)).status, 503);
  const failing = async () => new Response("nope", { status: 500 });
  assert.equal((await sendFeedback(post("/v1/feedback", report(), "198.51.100.9"), env, now, failing)).status, 502);
});

test("defuse leaves ordinary text alone", () => {
  assert.equal(defuse("a@b.com and 5 @ 3"), "a@​b.com and 5 @ 3");
  assert.equal(issueFor(report(), false).labels[0], "bug");
});

// ── Riot match history ────────────────────────────────────────────────────────────────────────────

const PUUID_A = "a".repeat(78), PUUID_B = "b".repeat(78);
function riotMatch(id, { queue = 420, remake = false, legacy = false } = {}) {
  const player = (puuid, n, team, position, champion, win) => ({
    puuid, riotIdGameName: `Player${n}`, riotIdTagline: "NA1", teamId: team, teamPosition: position, championId: champion, win,
    kills: n, deaths: 2, assists: 3, champLevel: 14, totalMinionsKilled: 150, neutralMinionsKilled: 10, goldEarned: 9000,
    totalDamageDealtToChampions: 15000, totalDamageTaken: 12000, visionScore: 20, gameEndedInEarlySurrender: remake,
    item0: 3089, item1: 0, item2: 0, item3: 0, item4: 0, item5: 0, item6: 3340, summoner1Id: 4, summoner2Id: 14,
    perks: { statPerks: { offense: 5008, flex: 5008, defense: 5001 }, styles: [
      { style: 8100, selections: [{ perk: 8112, var1: 1840, var2: 0, var3: 0 }, { perk: 8139, var1: 312, var2: 0, var3: 0 }, { perk: 8138 }, { perk: 8135 }] },
      { style: 8300, selections: [{ perk: 8304, var1: 10, var2: 0, var3: 5 }, { perk: 8347 }] }] },
    challenges: { lots: "of", other: "fields", killParticipation: 0.55, laneMinionsFirst10Minutes: 61, saveAllyFromDeath: n - 1,
      completeSupportQuestInTime: n === 2 ? 1 : 0, visionScorePerMinute: 1.25, controlWardTimeCoverageInRiverOrEnemyHalf: 0.4, snowballsHit: 2 * n, poroExplosions: n,
      jungleCsBefore10Minutes: 44.0000001, buffsStolen: n - 1, scuttleCrabKills: 2, initialCrabCount: 1, epicMonsterSteals: 0, epicMonsterKillsWithin30SecondsOfSpawn: n,
      killsOnLanersEarlyJungleAsJungler: 3, dragonTakedowns: 2, riftHeraldTakedowns: 1, baronTakedowns: 0, voidMonsterKill: 3 },
    totalAllyJungleMinionsKilled: 90, totalEnemyJungleMinionsKilled: 12,
    detectorWardsPlaced: 3, totalHealsOnTeammates: 800,
    pentaKills: n === 1 ? 1 : 0, firstBloodKill: n === 1, wardsPlaced: 12, totalTimeSpentDead: 45,
  });
  return {
    metadata: { matchId: id, participants: [PUUID_A, PUUID_B] },
    info: {
      platformId: "NA1", queueId: queue, mapId: queue === 450 ? 12 : 11, gameMode: queue === 450 ? "ARAM" : "CLASSIC",
      gameVersion: "16.23.841.8428", gameStartTimestamp: 1796700000000, gameDuration: legacy ? 1500000 : 1500,
      ...(legacy ? {} : { gameEndTimestamp: 1796701500000 }),
      teams: [{ teamId: 100, win: true, bans: [{ championId: 39 }, { championId: -1 }], objectives: { dragon: { first: true, kills: 3 }, baron: { first: false, kills: 0 } } },
        { teamId: 200, win: false, bans: [] }],
      participants: [player(PUUID_A, 1, 100, "MIDDLE", 103, true), player(PUUID_B, 2, 200, "MIDDLE", 238, false)],
    },
  };
}

/** A fake Riot: records the URLs asked for; answers from <routes> (url regex → body | status number | Response). */
function fakeRiot(routes) {
  const calls = [];
  const fetchFn = async (url, init) => {
    calls.push({ url, key: init?.headers?.["X-Riot-Token"] });
    for (const [pattern, answer] of routes) {
      if (!pattern.test(url)) continue;
      const value = typeof answer === "function" ? answer(url) : answer;
      if (value instanceof Response) return value;
      if (typeof value === "number") return new Response("{}", { status: value });
      return new Response(JSON.stringify(value), { status: 200 });
    }
    return new Response("{}", { status: 404 });
  };
  return { fetchFn, calls };
}

const riotPost = async (env, path, body, ip = "203.0.113.7") => {
  const r = await handle(new Request("https://meta.example" + path, { method: "POST", body: JSON.stringify(body), headers: { "CF-Connecting-IP": ip } }), env);
  return { status: r.status, cache: r.headers.get("Cache-Control"), body: await r.json() };
};

test("a Riot match is trimmed to what the app uses, names and PUUIDs kept", () => {
  const m = trimMatch(riotMatch("NA1_100"));
  assert.equal(m.v, 6);
  assert.deepEqual([m.id, m.platform, m.queue, m.map, m.mode, m.patch, m.duration, m.remake], ["NA1_100", "na1", 420, 11, "CLASSIC", "16.23", 1500, false]);
  assert.deepEqual(m.teams, [{ id: 100, win: true, bans: [39], objectives: { dragon: { first: true, kills: 3 }, baron: { first: false, kills: 0 } } },
    { id: 200, win: false, bans: [], objectives: {} }], "no-ban turns (-1) are dropped");
  const p = m.players[0];
  assert.deepEqual([p.puuid, p.name, p.tag, p.team, p.position, p.champion, p.win, p.cs], [PUUID_A, "Player1", "NA1", 100, "MIDDLE", 103, true, 160]);
  assert.deepEqual(p.runes, { primary: 8100, secondary: 8300, perks: [8112, 8139, 8138, 8135, 8304, 8347], shards: [5008, 5008, 5001],
    vars: [[1840, 0, 0], [312, 0, 0], [0, 0, 0], [0, 0, 0], [10, 0, 5], [0, 0, 0]] }, "each rune's own numbers, 0 when Riot leaves one out");
  assert.deepEqual(p.items, [3089, 0, 0, 0, 0, 0, 3340]);
  assert.equal(p.challenges, undefined, "the rest is in raw, not here");
  assert.deepEqual([p.stats.pentaKills, p.stats.firstBlood, p.stats.wardsPlaced, p.stats.timeDead, p.stats.killParticipation, p.stats.csAt10],
    [1, true, 12, 45, 0.55, 61]);
  assert.deepEqual([p.stats.controlWardsPlaced, p.stats.healOnTeammates, p.stats.saves, p.stats.questInTime, p.stats.visionPerMinute, p.stats.controlCoverage],
    [3, 800, 0, false, 1.25, 0.4], "format 3: support and vision");
  assert.deepEqual([m.players[1].stats.saves, m.players[1].stats.questInTime], [1, true]);
  assert.deepEqual([p.stats.snowballs, p.stats.poros, m.players[1].stats.snowballs], [2, 1, 4], "format 4: ARAM's snowballs and poros");
  assert.deepEqual([p.stats.allyJungle, p.stats.enemyJungle, p.stats.jungleCsAt10, p.stats.buffsStolen, p.stats.scuttles, p.stats.firstScuttles,
    p.stats.epicSteals, p.stats.epicOnSpawn, p.stats.earlyGankKills, p.stats.dragonTakedowns, p.stats.heraldTakedowns, p.stats.baronTakedowns, p.stats.grubs],
    [90, 12, 44, 0, 2, 1, 0, 1, 3, 2, 1, 0, 3], "format 5: jungle, in whole numbers");
  assert.ok(JSON.stringify(m).length < JSON.stringify(riotMatch("NA1_100")).length);
  assert.equal(trimMatch(riotMatch("NA1_101", { remake: true })).remake, true);
  assert.equal(trimMatch(riotMatch("NA1_102", { legacy: true })).duration, 1500, "old games' durations were in milliseconds");
  assert.equal(trimMatch({ metadata: {}, info: {} }), null);
});

test("Riot routes need the key, POST, a known region and valid ids", async () => {
  const db = database();
  assert.equal((await riotPost({ DB: d1(db) }, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" })).status, 503, "no key: unavailable");
  const { fetchFn } = fakeRiot([]);
  const env = { DB: d1(db), RIOT_API_KEY: "RGAPI-test", RIOT_FETCH: fetchFn };
  assert.equal((await handle(new Request("https://meta.example/v1/riot/account"), env)).status, 405, "GET would put ids in the URL");
  assert.equal((await riotPost(env, "/v1/riot/account", { platform: "mars1", name: "A", tag: "B" })).status, 400);
  assert.equal((await riotPost(env, "/v1/riot/account", { platform: "na1", name: "", tag: "B" })).status, 400);
  assert.equal((await riotPost(env, "/v1/riot/match-ids", { platform: "na1", puuid: "short", queues: [420] })).status, 400);
  assert.equal((await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["EUW1_1"] })).status, 400, "ids of another region");
  assert.equal((await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: Array.from({ length: 21 }, (_, i) => `NA1_${i}`) })).status, 400);
  assert.equal((await riotPost(env, "/v1/riot/nope", { platform: "na1" })).status, 404);
});

test("a Riot ID is looked up on the region's cluster, with the key, and nothing is stored", async () => {
  const db = database();
  const { fetchFn, calls } = fakeRiot([[/by-riot-id\/T%20Biggs\/1414$/, { puuid: PUUID_A, gameName: "T Biggs", tagLine: "1414" }]]);
  const env = { DB: d1(db), RIOT_API_KEY: "RGAPI-test", RIOT_FETCH: fetchFn };
  const r = await riotPost(env, "/v1/riot/account", { platform: "NA1", name: " T Biggs ", tag: "#1414" });
  assert.equal(r.status, 200);
  assert.equal(r.cache, "no-store");
  assert.deepEqual(r.body, { puuid: PUUID_A, gameName: "T Biggs", tagLine: "1414" });
  assert.equal(calls[0].url, "https://americas.api.riotgames.com/riot/account/v1/accounts/by-riot-id/T%20Biggs/1414");
  assert.equal(calls[0].key, "RGAPI-test");
  assert.equal((await riotPost(env, "/v1/riot/account", { platform: "oc1", name: "Nobody", tag: "OCE" })).body.code, "not_found");
  assert.match(calls[1].url, /^https:\/\/asia\.api/, "ACCOUNT-V1 isn't on sea");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM riot_matches").get().n, 0);
});

test("match ids are listed per queue, only the app's queues, capped, from a start time", async () => {
  const { fetchFn, calls } = fakeRiot([[/queue=420/, ["NA1_3", "NA1_2"]], [/queue=450/, ["NA1_9"]]]);
  const env = { DB: d1(database()), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  const r = await riotPost(env, "/v1/riot/match-ids", { platform: "na1", puuid: PUUID_A, queues: [420, 450, 1700, 420], count: 500, startTime: 1796000000 });
  assert.deepEqual(r.body, { ids: { 420: ["NA1_3", "NA1_2"], 450: ["NA1_9"] } }, "Arena (1700) isn't asked for");
  assert.equal(calls.length, 2);
  assert.equal(calls[0].url, `https://americas.api.riotgames.com/lol/match/v5/matches/by-puuid/${PUUID_A}/ids?queue=420&count=100&startTime=1796000000`);
  await riotPost(env, "/v1/riot/match-ids", { platform: "na1", puuid: PUUID_A, queues: [420], count: 100, startTime: 1796000000, start: 200 });
  assert.equal(calls[2].url, `https://americas.api.riotgames.com/lol/match/v5/matches/by-puuid/${PUUID_A}/ids?queue=420&count=100&startTime=1796000000&start=200`, "the next page");
});

test("matches are fetched from Riot once, kept in D1, and served from there after", async () => {
  const db = database();
  const { fetchFn, calls } = fakeRiot([[/matches\/NA1_(\d+)$/, url => riotMatch(url.split("/").pop())], ]);
  const env = { DB: d1(db), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  const first = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1", "NA1_2"] });
  assert.equal(first.status, 200);
  assert.deepEqual(first.body.matches.map(m => m.id), ["NA1_1", "NA1_2"]);
  assert.deepEqual(first.body.pending, []);
  assert.equal(calls.length, 2);
  const row = db.prepare("SELECT platform, queue, patch, started_at AS startedAt FROM riot_matches WHERE id = 'NA1_1'").get();
  assert.deepEqual({ ...row }, { platform: "na1", queue: 420, patch: "16.23", startedAt: 1796700000000 });
  assert.equal(JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_1'").get().data).players[0].name, "Player1", "names are kept");

  // Riot's whole response is kept too, compressed.
  const raw = await unpack(db.prepare("SELECT raw FROM riot_matches WHERE id = 'NA1_1'").get().raw);
  assert.deepEqual(raw, riotMatch("NA1_1"));

  // A full request of games nobody fetched yet: stored in several statements (D1's 100-value limit).
  const full = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: Array.from({ length: MAX_IDS }, (_, i) => `NA1_${100 + i}`) });
  assert.equal(full.status, 200);
  assert.equal(full.body.matches.length, MAX_IDS);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM riot_matches").get().n, 2 + MAX_IDS);
  calls.length = 2;

  const again = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_2", "NA1_1", "NA1_3"] }, "198.51.100.1");
  assert.deepEqual(again.body.matches.map(m => m.id), ["NA1_2", "NA1_1", "NA1_3"], "in the order asked");
  assert.equal(calls.length, 3, "only the new game reached Riot");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM riot_matches").get().n, 3 + MAX_IDS);

  // A game stored in the old format (no raw, version 1) is fetched again, once, and replaced.
  db.prepare("UPDATE riot_matches SET raw = NULL, data = ?1 WHERE id = 'NA1_2'").run(JSON.stringify({ ...trimMatch(riotMatch("NA1_2")), v: 1 }));
  calls.length = 0;
  const upgraded = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_2"] });
  assert.equal(upgraded.body.matches[0].v, MATCH_VERSION);
  assert.equal(calls.length, 1);
  assert.ok(db.prepare("SELECT raw FROM riot_matches WHERE id = 'NA1_2'").get().raw);
  await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_2"] });
  assert.equal(calls.length, 1, "then served from D1");

  // Games kept in format 2 beside Riot's whole answer: trimmed again from it, without asking Riot, and kept upgraded.
  const v2 = id => { const m = trimMatch(riotMatch(id)); m.v = 2; for (const p of m.players) { delete p.stats.saves; delete p.stats.controlCoverage; } return JSON.stringify(m); };
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_1'").run(v2("NA1_1"));
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_3'").run(v2("NA1_3"));
  const retrimmed = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1", "NA1_2", "NA1_3"] });
  assert.deepEqual(retrimmed.body.matches.map(m => [m.id, m.v, m.players[1].stats.saves]), [["NA1_1", 6, 1], ["NA1_2", 6, 1], ["NA1_3", 6, 1]]);
  assert.equal(calls.length, 1, "no new call to Riot");
  assert.equal(JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_3'").get().data).v, 6, "kept upgraded");
  // And one kept in format 3 the same way.
  const v3 = trimMatch(riotMatch("NA1_3")); v3.v = 3; for (const p of v3.players) { delete p.stats.snowballs; delete p.stats.poros; }
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_3'").run(JSON.stringify(v3));
  const fromV3 = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_3"] });
  assert.deepEqual([fromV3.body.matches[0].v, fromV3.body.matches[0].players[1].stats.snowballs], [6, 4]);
  assert.equal(calls.length, 1, "still no new call to Riot");
  // And one kept in format 4.
  const v4 = trimMatch(riotMatch("NA1_3")); v4.v = 4; for (const p of v4.players) delete p.stats.enemyJungle;
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_3'").run(JSON.stringify(v4));
  const fromV4 = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_3"] });
  assert.deepEqual([fromV4.body.matches[0].v, fromV4.body.matches[0].players[1].stats.enemyJungle], [6, 12]);
  assert.equal(calls.length, 1, "no call to Riot for format 4 either");
  // And one kept in format 5, before the runes' own numbers.
  const v5 = trimMatch(riotMatch("NA1_3")); v5.v = 5; for (const p of v5.players) delete p.runes.vars;
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_3'").run(JSON.stringify(v5));
  const fromV5 = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_3"] });
  assert.deepEqual([fromV5.body.matches[0].v, fromV5.body.matches[0].players[0].runes.vars[0]], [6, [1840, 0, 0]]);
  assert.equal(calls.length, 1, "no call to Riot for format 5 either");
});

test("pack and unpack round-trip Riot's response", async () => {
  const value = riotMatch("NA1_5");
  const packed = await pack(value);
  assert.ok(packed.length < JSON.stringify(value).length, "smaller than the JSON");
  assert.deepEqual(await unpack(packed), value);
});

test("when Riot's rate limit is hit, the rest come back pending with Riot's retry time", async () => {
  const db = database();
  let served = 0;
  const { fetchFn, calls } = fakeRiot([[/matches\/NA1_/, url => ++served > 1 ? new Response("{}", { status: 429, headers: { "Retry-After": "7" } }) : riotMatch(url.split("/").pop())]]);
  const env = { DB: d1(db), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  const r = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1", "NA1_2", "NA1_3"] });
  assert.equal(r.status, 200);
  assert.deepEqual(r.body.matches.map(m => m.id), ["NA1_1"]);
  assert.deepEqual(r.body.pending, ["NA1_2", "NA1_3"]);
  assert.equal(r.body.retryAfter, 7);
  assert.equal(calls.length, 2, "no more calls after the 429");
  const missing = fakeRiot([]);
  const gone = await riotPost({ ...env, RIOT_FETCH: missing.fetchFn }, "/v1/riot/matches", { platform: "na1", ids: ["NA1_8"] });
  assert.deepEqual([gone.body.matches, gone.body.pending], [[], []], "a game Riot doesn't have is left out");
  const busy = fakeRiot([[/by-riot-id/, () => new Response("{}", { status: 429, headers: { "Retry-After": "3" } })]]);
  const b = await riotPost({ ...env, RIOT_FETCH: busy.fetchFn }, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" });
  assert.deepEqual([b.status, b.body.code, b.body.retryAfter], [429, "rate_limited", 3]);
  const expired = fakeRiot([[/by-riot-id/, 403]]);
  assert.equal((await riotPost({ ...env, RIOT_FETCH: expired.fetchFn }, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" })).status, 503, "a bad or expired key");
});

test("rank and mastery come from the platform host", async () => {
  const { fetchFn, calls } = fakeRiot([
    [/league\/v4\/entries\/by-puuid/, [{ queueType: "RANKED_SOLO_5x5", tier: "GOLD", rank: "II", leaguePoints: 40, wins: 20, losses: 18, puuid: PUUID_A }]],
    [/champion-masteries\/by-puuid/, [{ championId: 103, championLevel: 12, championPoints: 120000, lastPlayTime: 1796700000000, puuid: PUUID_A }]],
  ]);
  const r = await riotPost({ DB: d1(database()), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn }, "/v1/riot/profile", { platform: "euw1", puuid: PUUID_A });
  assert.deepEqual(r.body, {
    ranks: [{ queue: "RANKED_SOLO_5x5", tier: "GOLD", division: "II", lp: 40, wins: 20, losses: 18 }],
    mastery: [{ champion: 103, level: 12, points: 120000, lastPlayed: 1796700000000 }],
  });
  assert.ok(calls.every(c => c.url.startsWith("https://euw1.api.riotgames.com/")));
});

test("ranks: each player's ranked entries now, with Riot's flags; never stored; Riot's limit leaves the rest pending", async () => {
  const { fetchFn, calls } = fakeRiot([
    [new RegExp(`by-puuid/${PUUID_A}$`), [{ queueType: "RANKED_SOLO_5x5", tier: "GOLD", rank: "II", leaguePoints: 64, wins: 30, losses: 25, hotStreak: true, veteran: false, freshBlood: true, inactive: false, puuid: PUUID_A }]],
    [new RegExp(`by-puuid/${PUUID_B}$`), []],
  ]);
  const db = database();
  const env = { DB: d1(db), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  const r = await riotPost(env, "/v1/riot/ranks", { platform: "kr", puuids: [PUUID_A, PUUID_B, PUUID_A] });
  assert.equal(r.status, 200);
  assert.deepEqual(r.body, {
    players: {
      [PUUID_A]: [{ queue: "RANKED_SOLO_5x5", tier: "GOLD", division: "II", lp: 64, wins: 30, losses: 25, hotStreak: true, veteran: false, freshBlood: true, inactive: false }],
      [PUUID_B]: [],
    },
    pending: [],
  });
  assert.equal(calls.length, 2, "each player asked once");
  assert.ok(calls.every(c => c.url.startsWith("https://kr.api.riotgames.com/lol/league/v4/entries/by-puuid/")));

  const busy = new Response("{}", { status: 429, headers: { "Retry-After": "7" } });
  const limited = fakeRiot([[new RegExp(`by-puuid/${PUUID_A}$`), []], [new RegExp(`by-puuid/${PUUID_B}$`), () => busy.clone()]]);
  const some = await riotPost({ ...env, RIOT_FETCH: limited.fetchFn }, "/v1/riot/ranks", { platform: "kr", puuids: [PUUID_A, PUUID_B] });
  assert.deepEqual([some.status, some.body.pending, some.body.retryAfter, Object.keys(some.body.players)], [200, [PUUID_B], 7, [PUUID_A]]);
  const none = await riotPost({ ...env, RIOT_FETCH: limited.fetchFn }, "/v1/riot/ranks", { platform: "kr", puuids: [PUUID_B] });
  assert.deepEqual([none.status, none.body.code, none.body.retryAfter], [429, "rate_limited", 7]);

  for (const puuids of [[], Array.from({ length: 11 }, (_, i) => String(i).repeat(78)), ["removed"]])
    assert.equal((await riotPost(env, "/v1/riot/ranks", { platform: "kr", puuids })).status, 400);
});

test("Riot lookups are limited per IP", async () => {
  const { fetchFn } = fakeRiot([[/by-riot-id/, { puuid: PUUID_A, gameName: "A", tagLine: "B" }]]);
  const env = { DB: d1(database()), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  for (let i = 0; i < RIOT_LIMIT.max; i++) assert.equal((await riotPost(env, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" })).status, 200);
  const over = await riotPost(env, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" });
  assert.deepEqual([over.status, over.body.code], [429, "limited"]);
  assert.equal((await riotPost(env, "/v1/riot/account", { platform: "na1", name: "A", tag: "B" }, "192.0.2.50")).status, 200, "another IP isn't limited");
});

const adminPost = async (env, body, token = "admin-secret") => {
  const r = await handle(new Request("https://meta.example/v1/admin/riot/remove", { method: "POST", body: JSON.stringify(body), headers: { Authorization: `Bearer ${token}` } }), env);
  return { status: r.status, body: await r.json() };
};

test("removing a player takes their Riot ID out of every stored game, and games stored later, but keeps the games", async () => {
  const db = database();
  const { fetchFn } = fakeRiot([
    [/by-riot-id\/Player2\/NA1$/, { puuid: PUUID_B, gameName: "Player2", tagLine: "NA1" }],
    [/matches\/NA1_(\d+)$/, url => riotMatch(url.split("/").pop())],
  ]);
  const env = { DB: d1(db), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn, RIOT_ADMIN_TOKEN: "admin-secret" };
  await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1", "NA1_2"] });

  assert.equal((await adminPost({ DB: d1(db) }, { puuid: PUUID_B })).status, 503, "no admin token set: unavailable");
  assert.equal((await adminPost(env, { puuid: PUUID_B }, "wrong")).status, 401);
  assert.equal((await handle(new Request("https://meta.example/v1/admin/riot/remove"), env)).status, 405);
  const r = await adminPost(env, { platform: "na1", name: "Player2", tag: "NA1" });
  assert.deepEqual([r.status, r.body], [200, { games: 2 }]);

  const stored = JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_1'").get().data);
  assert.equal(stored.players.length, 2, "the game is kept");
  const removed = stored.players[1];
  assert.deepEqual([removed.puuid, removed.name, removed.tag, removed.removed, removed.champion], ["", "", "", true, 238]);
  assert.equal(removed.ph, await puuidHash(PUUID_B));
  assert.equal(stored.players[0].name, "Player1", "the other players are untouched");
  assert.ok(!db.prepare("SELECT data FROM riot_matches").all().some(row => row.data.includes(PUUID_B) || row.data.includes("Player2")));
  for (const row of db.prepare("SELECT raw FROM riot_matches").all()) {
    const text = JSON.stringify(await unpack(row.raw));
    assert.ok(!text.includes(PUUID_B) && !text.includes("Player2"), "Riot's whole response is scrubbed too");
    assert.ok(text.includes("Player1"), "and only of them");
  }

  await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_3"] });
  const later = JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_3'").get().data);
  assert.equal(later.players[1].removed, true, "a game stored after the removal is redacted too");
  assert.ok(!JSON.stringify(await unpack(db.prepare("SELECT raw FROM riot_matches WHERE id = 'NA1_3'").get().raw)).includes(PUUID_B));

  // Their own app still finds itself, in its own reply only.
  const own = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1"], self: PUUID_B });
  assert.equal(own.body.matches[0].players[1].puuid, PUUID_B);
  const other = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_1"], self: PUUID_A });
  assert.equal(other.body.matches[0].players[1].puuid, "");
  assert.ok(!JSON.stringify(db.prepare("SELECT data FROM riot_matches").all()).includes(PUUID_B), "never written back");
  assert.equal((await adminPost(env, { puuid: PUUID_B })).body.games, 0, "removing again changes nothing");

  // A game kept in an older format is trimmed again from the scrubbed whole answer: the player stays out.
  const old = JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_2'").get().data);
  db.prepare("UPDATE riot_matches SET data = ?1 WHERE id = 'NA1_2'").run(JSON.stringify({ ...old, v: 2 }));
  const again = await riotPost(env, "/v1/riot/matches", { platform: "na1", ids: ["NA1_2"], self: PUUID_B });
  assert.equal(again.body.matches[0].v, 6);
  assert.equal(again.body.matches[0].players[1].puuid, PUUID_B, "their own app still finds itself");
  const kept = JSON.parse(db.prepare("SELECT data FROM riot_matches WHERE id = 'NA1_2'").get().data);
  assert.deepEqual([kept.players[1].puuid, kept.players[1].name, kept.players[1].removed, kept.players[1].ph], ["", "", true, await puuidHash(PUUID_B)]);
});

function riotTimeline(id) {
  const frame = (minute, events = []) => ({
    timestamp: minute * 60000 + 21,
    participantFrames: { 1: { totalGold: 500 + minute * 400, currentGold: 500 + minute * 100, minionsKilled: minute * 8, jungleMinionsKilled: 0, xp: minute * 450, level: 1 + minute, position: { x: 554 + minute, y: 581 } },
      2: { totalGold: 500 + minute * 350, minionsKilled: minute * 7, jungleMinionsKilled: 1, xp: minute * 400, level: 1 + minute } },
    events,
  });
  return {
    metadata: { matchId: id, participants: [PUUID_A, PUUID_B] },
    info: { frameInterval: 60000, participants: [{ participantId: 1, puuid: PUUID_A }, { participantId: 2, puuid: PUUID_B }], frames: [
      frame(0, [{ type: "ITEM_PURCHASED", timestamp: 2000, participantId: 1, itemId: 1056 }, { type: "SKILL_LEVEL_UP", timestamp: 90000, participantId: 1, skillSlot: 1, levelUpType: "NORMAL" }]),
      frame(1, [{ type: "CHAMPION_KILL", timestamp: 100000, killerId: 1, victimId: 2, assistingParticipantIds: [], position: { x: 7000, y: 7100 }, bounty: 400, shutdownBounty: 150 },
        { type: "ITEM_UNDO", timestamp: 101000, participantId: 2, beforeId: 1055, afterId: 0 }, { type: "WARD_PLACED", timestamp: 102000, creatorId: 2, wardType: "CONTROL_WARD" },
        { type: "WARD_PLACED", timestamp: 102500, creatorId: 0, wardType: "UNDEFINED" }, { type: "WARD_KILL", timestamp: 103000, killerId: 1, wardType: "SIGHT_WARD" },
        { type: "ITEM_DESTROYED", timestamp: 104000, participantId: 2, itemId: 3865 }, { type: "ITEM_DESTROYED", timestamp: 104500, participantId: 2, itemId: 2003 },
        { type: "ELITE_MONSTER_KILL", timestamp: 110000, killerId: 1, killerTeamId: 100, monsterType: "DRAGON", monsterSubType: "FIRE_DRAGON",
          assistingParticipantIds: [2], position: { x: 9866, y: 4414 }, bounty: 0 },
        { type: "BUILDING_KILL", timestamp: 115000, teamId: 200, buildingType: "TOWER_BUILDING", laneType: "MID_LANE", killerId: 1, assistingParticipantIds: [2], bounty: 250 },
        { type: "TURRET_PLATE_DESTROYED", timestamp: 115500, killerId: 1, teamId: 200, laneType: "TOP_LANE", position: { x: 1000, y: 10000 } },
        { type: "TURRET_PLATE_DESTROYED", timestamp: 115800, killerId: 0, teamId: 100, laneType: "MID_LANE" },
        { type: "LEVEL_UP", timestamp: 116000, participantId: 1, level: 5 }, { type: "LEVEL_UP", timestamp: 117500, participantId: 1, level: 6 }]),
    ] },
  };
}

test("a timeline is trimmed to numbered players, fetched once and kept", async () => {
  const t = trimTimeline(riotTimeline("NA1_9"));
  assert.equal(t.v, 6);
  assert.deepEqual(t.frames[1].p[0], [900, 8, 450, 2, 555, 581, 0, 600]);
  assert.deepEqual(t.frames[1].p[1], [850, 8, 400, 2, 0, 0, 1, 0], "jungle camps count as CS and on their own; no position or gold on hand sent");
  assert.deepEqual(t.frames[1].p[5], [0, 0, 0, 1, 0, 0, 0, 0], "players Riot didn't send");
  assert.deepEqual(t.events.find(e => e.k === "monster"), { t: 110, k: "monster", p: 0, team: 100, monster: "DRAGON", sub: "FIRE_DRAGON", assists: [1], x: 9866, y: 4414 });
  assert.deepEqual(t.events.map(e => e.k), ["buy", "skill", "kill", "undo", "ward", "unward", "gone", "monster", "building", "plate", "plate", "level"],
    "unknown ward types, other items destroyed and levels other than 6, 11 and 16 aren't kept");
  assert.deepEqual(t.events[11], { t: 118, k: "level", p: 0, level: 6 });
  assert.deepEqual(t.events.slice(9, 11), [{ t: 116, k: "plate", p: 0, team: 200, lane: "TOP_LANE" }, { t: 116, k: "plate", p: -1, team: 100, lane: "MID_LANE" }],
    "plates: the team that lost it, and who took it (-1: minions)");
  assert.deepEqual(t.events[2], { t: 100, k: "kill", p: 0, victim: 1, assists: [], x: 7000, y: 7100, bounty: 400, shutdown: 150 }, "Riot's gold for the kill (6)");
  assert.deepEqual(t.events[8], { t: 115, k: "building", team: 200, building: "TOWER_BUILDING", lane: "MID_LANE", p: 0, assists: [1], bounty: 250 }, "who took the tower and its gold (6)");
  assert.deepEqual(t.events.slice(4, 7), [{ t: 102, k: "ward", p: 1, ward: "control" }, { t: 103, k: "unward", p: 0, ward: "sight" }, { t: 104, k: "gone", p: 1, item: 3865 }]);
  assert.ok(!JSON.stringify(t).includes(PUUID_A), "no PUUIDs");

  const db = database();
  const { fetchFn, calls } = fakeRiot([[/matches\/NA1_9\/timeline$/, riotTimeline("NA1_9")]]);
  const env = { DB: d1(db), RIOT_API_KEY: "k", RIOT_FETCH: fetchFn };
  const first = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" });
  assert.equal(first.status, 200);
  assert.equal(first.body.timeline.events.length, 12);
  assert.equal(calls[0].url, "https://americas.api.riotgames.com/lol/match/v5/matches/NA1_9/timeline");
  const again = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" }, "198.51.100.9");
  assert.deepEqual(again.body, first.body);
  assert.equal(calls.length, 1, "the second ask is answered from D1");
  assert.equal((await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "EUW1_9" })).status, 400);
  assert.equal((await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_404" })).status, 404);

  // One kept as version 1: trimmed again from the whole answer kept beside it, without asking Riot.
  const asked = calls.length;
  const v1 = { ...first.body.timeline, v: 1, events: first.body.timeline.events.filter(e => e.k !== "level") };
  await env.DB.prepare("UPDATE riot_timelines SET data = ?1 WHERE id = ?2").bind(JSON.stringify(v1), "NA1_9").run();
  const upgraded = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" });
  assert.equal(upgraded.body.timeline.v, 6);
  assert.ok(upgraded.body.timeline.events.some(e => e.k === "level"));
  assert.equal(calls.length, asked, "no new call to Riot");
  assert.equal(JSON.parse((await env.DB.prepare("SELECT data FROM riot_timelines WHERE id = ?1").bind("NA1_9").first()).data).v, 6, "kept upgraded");
  // And one kept as version 2 (no positions or wards) the same way.
  const v2 = { ...first.body.timeline, v: 2, events: first.body.timeline.events.filter(e => !["ward", "unward", "gone"].includes(e.k)) };
  await env.DB.prepare("UPDATE riot_timelines SET data = ?1 WHERE id = ?2").bind(JSON.stringify(v2), "NA1_9").run();
  const fromV2 = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" });
  assert.deepEqual(fromV2.body.timeline, first.body.timeline);
  assert.equal(calls.length, asked, "still no new call to Riot");
  // And one kept as version 4 (no plates, no gold on hand).
  const v4 = { ...first.body.timeline, v: 4, frames: first.body.timeline.frames.map(f => ({ ...f, p: f.p.map(x => x.slice(0, 7)) })),
    events: first.body.timeline.events.filter(e => e.k !== "plate") };
  await env.DB.prepare("UPDATE riot_timelines SET data = ?1 WHERE id = ?2").bind(JSON.stringify(v4), "NA1_9").run();
  const fromV4 = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" });
  assert.deepEqual(fromV4.body.timeline, first.body.timeline);
  assert.equal(calls.length, asked, "no new call to Riot for version 5 either");
  // And one kept as version 5 (no bounties, towers without who took them).
  const v5 = { ...first.body.timeline, v: 5, events: first.body.timeline.events.map(({ bounty, shutdown, ...e }) =>
    e.k === "building" ? (({ p, assists, ...b }) => b)(e) : e) };
  await env.DB.prepare("UPDATE riot_timelines SET data = ?1 WHERE id = ?2").bind(JSON.stringify(v5), "NA1_9").run();
  const fromV5 = await riotPost(env, "/v1/riot/timeline", { platform: "na1", id: "NA1_9" });
  assert.deepEqual(fromV5.body.timeline, first.body.timeline);
  assert.equal(calls.length, asked, "no new call to Riot for version 6 either");
});

// ---- Admin dashboard: request counts and errors ----

test("requests are named by what they ask for; unknown paths are 'other'", () => {
  assert.equal(requestKind("/v1/day/2026-11-30"), "meta.day");
  assert.equal(requestKind("/v1/riot/matches"), "riot.matches");
  assert.equal(requestKind("/v1/share/claim"), "share.claim");
  assert.equal(requestKind("/v1/errors"), "errors");
  assert.equal(requestKind("/v1/admin/riot/remove"), "admin");
  assert.equal(requestKind("/wp-login.php"), "other");
});

test("the app's platform and version come from its User-Agent; older apps can't be told apart", () => {
  assert.deepEqual(clientOf("RosterControl/1.17.0 (Windows; 10.0.26100)"), { platform: "windows", version: "1.17.0" });
  assert.deepEqual(clientOf("RosterControl/1.17.0 (iOS; 26.1)"), { platform: "ios", version: "1.17.0" });
  assert.deepEqual(clientOf("RosterControl/1.17.0 (Android Test Lab; 14.0)"), { platform: "android-test", version: "1.17.0" }, "Google Play's pre-launch test devices");
  // The iOS app names the device (AppHost): both count as iOS.
  assert.deepEqual(clientOf("RosterControl/1.17.0 (iPhone; 26.1)"), { platform: "ios", version: "1.17.0" });
  assert.deepEqual(clientOf("RosterControl/1.17.0 (iPad; 26.1)"), { platform: "ios", version: "1.17.0" });
  assert.deepEqual(clientOf("RosterControl/1.17.0 (Android; 15.0)"), { platform: "android", version: "1.17.0" });
  assert.deepEqual(clientOf("RosterControl/1.0"), { platform: "app", version: "1.16 or older" });
  assert.deepEqual(clientOf("Mozilla/5.0 (Windows NT 10.0)"), { platform: "browser", version: "" });
  assert.deepEqual(clientOf(null), { platform: "other", version: "" });
});

test("each request is counted with no IP or identifier, and counting never breaks a request", async () => {
  const points = [];
  const env = { DB: d1(database()), USAGE: { writeDataPoint: p => points.push(p) } };
  const request = new Request("https://meta.example/v1/days", { headers: { "User-Agent": "RosterControl/1.17.0 (Windows; 10.0)", "CF-Connecting-IP": "203.0.113.9" } });
  Object.defineProperty(request, "cf", { value: { country: "CA", region: "Quebec", city: "Montreal", latitude: "45.5" } });
  const response = await worker.fetch(request, env, { waitUntil() {} });
  assert.equal(response.status, 200);
  assert.equal(points.length, 1);
  assert.deepEqual(points[0].blobs, ["meta.days", "CA", "Quebec", "windows", "1.17.0", "200", "miss"]);
  assert.equal(points[0].doubles[0], 1);
  assert.equal(JSON.stringify(points).includes("203.0.113.9"), false, "no IP");
  assert.equal(JSON.stringify(points).includes("Montreal"), false, "no city");

  record({ USAGE: { writeDataPoint() { throw new Error("full"); } } }, request, { kind: "x", status: 200, ms: 1 });
  const plain = await worker.fetch(new Request("https://meta.example/v1/days"), { DB: env.DB }, { waitUntil() {} });
  assert.equal(plain.status, 200, "no USAGE binding: still answers");
});

test("paths, emails and Riot IDs are taken out of error reports", () => {
  assert.equal(scrub(String.raw`at Foo() in C:\Users\ana\src\RosterControl.UI\Foo.cs:line 12`), String.raw`at Foo() in …\Foo.cs:line 12`);
  assert.equal(scrub("Could not find /Users/ana/Library/Roster/data.db"), "Could not find …/data.db");
  assert.equal(scrub("mail ana.b@example.com now"), "mail <email> now");
  assert.equal(scrub("No Riot account is called Faker#KR1 on Korea"), "No Riot account is called <riot id> on Korea");
  assert.equal(scrub("Value cannot be null. (Parameter 'source')"), "Value cannot be null. (Parameter 'source')");
});

test("an error report is grouped by kind and counted by day, version and platform", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const stack = "   at RosterControl.UI.ViewModels.InsightsViewModel.Refresh() in C:\\Users\\ana\\x\\Insights.cs:line 40\n   at System.Threading.Tasks.Task.Run()";
  const send = (body, ip = "198.51.100.1", now = Date.UTC(2026, 11, 11, 12)) => reportError(new Request("https://meta.example/v1/errors", {
    method: "POST", headers: { "CF-Connecting-IP": ip }, body: typeof body === "string" ? body : JSON.stringify(body) }), env, now);
  const base = { version: "1.17.0", platform: "windows", os: "Windows 10.0.26100", type: "System.NullReferenceException", message: "Object reference not set", stack, where: "Insights" };
  assert.equal((await send(base)).status, 202);
  assert.equal((await send({ ...base, version: "1.17.1", stack: stack.replace("line 40", "line 41") })).status, 202, "same kind: lines don't matter");
  assert.equal((await send({ ...base, platform: "ios", type: "System.InvalidOperationException" })).status, 202);
  const kinds = db.prepare("SELECT type, count, last_version, frames, stack FROM app_errors ORDER BY count DESC").all();
  assert.equal(kinds.length, 2);
  assert.equal(kinds[0].count, 2);
  assert.equal(kinds[0].last_version, "1.17.1");
  assert.equal(kinds[0].frames, "at RosterControl.UI.ViewModels.InsightsViewModel.Refresh()");
  assert.equal(kinds[0].stack.includes("ana"), false, "no user folder");
  const days = db.prepare("SELECT day, version, platform, count FROM app_error_days ORDER BY version, platform").all().map(r => ({ ...r }));
  assert.deepEqual(days, [
    { day: "2026-12-11", version: "1.17.0", platform: "ios", count: 1 },
    { day: "2026-12-11", version: "1.17.0", platform: "windows", count: 1 },
    { day: "2026-12-11", version: "1.17.1", platform: "windows", count: 1 },
  ]);
  assert.equal((await send("not json")).status, 400);
  assert.equal((await send({ ...base, type: "" })).status, 400);
  for (let i = 0; i < ERROR_LIMIT.max; i++) await send(base, "198.51.100.2");
  assert.equal((await send(base, "198.51.100.2")).status, 429, "limited per IP");
  // 181 days on, a new report clears the kinds and days not seen since.
  const later = Date.UTC(2026, 11, 11, 12) + 181 * 86_400_000;
  assert.equal((await send({ ...base, type: "System.FormatException" }, "198.51.100.3", later)).status, 202);
  assert.deepEqual(db.prepare("SELECT type FROM app_errors").all().map(r => r.type), ["System.FormatException"]);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM app_error_days WHERE day < '2027'").get().n, 0);
});

test("the Worker keeps its own unexpected errors, grouped, and answers 503", async () => {
  const db = database();
  const good = d1(db);
  const waits = [];
  const env = { DB: { prepare: q => (q.includes("champion_stats") ? (() => { throw new Error("D1 down at 12:00"); })() : good.prepare(q)), batch: good.batch } };
  for (let i = 0; i < 2; i++) {
    const r = await worker.fetch(new Request("https://meta.example/v1/days"), env, { waitUntil: p => waits.push(p) });
    assert.equal(r.status, 503);
  }
  await Promise.all(waits);
  const rows = db.prepare("SELECT kind, message, count FROM worker_errors").all().map(r => ({ ...r }));
  assert.deepEqual(rows, [{ kind: "meta.days", message: "D1 down at 12:00", count: 2 }]);
  await logWorkerError({ DB: { batch() { throw new Error("no"); }, prepare: () => ({ bind: () => ({}) }) } }, "x", new Error("y"));
});


// ── Build gallery ────────────────────────────────────────────────────────────────────────────────

const galleryBuild = {
  runes: { primaryStyleId: 8100, subStyleId: 8200, primaryPerks: [8112, 8139, 8138, 8135], subPerks: [8226, 8210], shards: [5008, 5008, 5001] },
  items: { blocks: [{ name: "Starting Items", items: ["1056", "2003", "2003"] }, { name: "Core Build", items: ["6655", "3020", "4645"] }] },
  summonerSpells: ["SummonerFlash", "SummonerDot"], skillOrder: "QWEQQRQWQWRWWEEREE",
};
const KEY_A = "a".repeat(43), KEY_B = "b".repeat(43);
const galleryPublish = (extra = {}, ip) => post("/v1/gallery/publish", { key: KEY_A, champion: "Ahri", role: "Middle", patch: "16.24", name: "Electrocute burst", description: "Roam after 6.", nickname: "", build: galleryBuild, ...extra }, ip);
const gallery = async (env, query) => (await handle(new Request("https://worker.test/v1/gallery?" + query), env)).json();

test("a published build is listed, copied and counted, and only its device can change or remove it", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const made = await handle(galleryPublish(), env);
  assert.equal(made.status, 201);
  const { id } = await made.json();
  assert.match(id, /^[a-z2-7]{10}$/);
  assert.equal(db.prepare("SELECT owner FROM gallery_builds").get().owner.length, 64, "only a hash of the key is kept");
  assert.notEqual(db.prepare("SELECT owner FROM gallery_builds").get().owner, KEY_A);

  let list = await gallery(env, "champion=Ahri&role=Middle&patches=16.24,16.23");
  assert.deepEqual(list.builds.map(b => [b.id, b.name, b.copies]), [[id, "Electrocute burst", 0]]);
  assert.deepEqual(list.builds[0].build, galleryBuild);
  assert.equal("owner" in list.builds[0], false);
  assert.equal((await gallery(env, "champion=Ahri&patches=16.22")).builds.length, 0, "older patches only when asked");
  assert.equal((await gallery(env, "champion=Zed")).builds.length, 0);

  assert.deepEqual(await (await handle(post("/v1/gallery/copy", { id }), env)).json(), { copies: 1 });
  assert.deepEqual(await (await handle(post("/v1/gallery/copy", { id }), env)).json(), { copies: 1 }, "the same place counts once an hour");
  assert.deepEqual(await (await handle(post("/v1/gallery/copy", { id }, "198.51.100.2"), env)).json(), { copies: 2 });

  const change = (key, extra = {}) => handle(post("/v1/gallery/update", { id, key, champion: "Ahri", role: null, patch: "16.24", name: "Renamed", build: galleryBuild, ...extra }), env);
  assert.equal((await change(KEY_B)).status, 403, "another device's key");
  assert.equal((await change(KEY_A)).status, 200);
  list = await gallery(env, "champion=Ahri&role=Top");
  assert.deepEqual(list.builds.map(b => [b.name, b.role, b.copies]), [["Renamed", null, 2]], "any role shows under every role; copies stay");

  assert.equal((await handle(post("/v1/gallery/unpublish", { id, key: KEY_B }), env)).status, 403);
  assert.equal((await handle(post("/v1/gallery/unpublish", { id, key: KEY_A }), env)).status, 200);
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM gallery_builds").get().n, 0);
  assert.equal((await handle(post("/v1/gallery/copy", { id }, "192.0.2.9"), env)).status, 404);
});

test("the week's new builds: copied at least once, published in the last 7 days, not taken down, most copied first", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const made = [];
  for (const [i, name] of ["Old", "Uncopied", "Hidden", "Once", "Twice"].entries())
    made.push((await (await handle(galleryPublish({ name, champion: ["Ahri", "Zed", "Lux", "Jinx", "Thresh"][i] }, `192.0.2.${10 + i}`), env)).json()).id);
  const [old, , hidden, once, twice] = made;
  for (const [id, ips] of [[old, ["198.51.100.1"]], [hidden, ["198.51.100.2"]], [once, ["198.51.100.3"]], [twice, ["198.51.100.4", "198.51.100.5"]]])
    for (const ip of ips) await handle(post("/v1/gallery/copy", { id }, ip), env);
  db.prepare("UPDATE gallery_builds SET created_at = ?1 WHERE id = ?2").run(Date.now() - 8 * 86_400_000, old);
  db.prepare("UPDATE gallery_builds SET hidden = 1 WHERE id = ?1").run(hidden);
  const response = await handle(new Request("https://worker.test/v1/gallery/week"), env);
  assert.match(response.headers.get("Cache-Control"), /public, max-age=3600/, "the same for everyone, kept an hour");
  const { builds } = await response.json();
  assert.deepEqual(builds.map(b => [b.name, b.champion, b.copies]), [["Twice", "Thresh", 2], ["Once", "Jinx", 1]]);
  assert.deepEqual(builds[0].build, galleryBuild);
  assert.equal("owner" in builds[0], false);
});

test("gallery reports wait for review and nothing hides by itself", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const { id } = await (await handle(galleryPublish(), env)).json();
  assert.equal((await handle(post("/v1/gallery/report", { id, reason: "nope" }), env)).status, 400);
  for (const ip of ["192.0.2.1", "192.0.2.1", "192.0.2.2", "192.0.2.3", "192.0.2.4"])
    assert.equal((await handle(post("/v1/gallery/report", { id, reason: "text" }, ip), env)).status, 200);
  assert.deepEqual({ ...db.prepare("SELECT reports, reviewed, hidden FROM gallery_builds").get() }, { reports: 4, reviewed: 0, hidden: 0 }, "a repeat from one place counts once");
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM gallery_reports").get().n, 4);
  assert.equal((await gallery(env, "champion=Ahri")).builds.length, 1, "still listed until the admin acts");
  db.exec("UPDATE gallery_builds SET hidden = 1");
  assert.equal((await gallery(env, "champion=Ahri")).builds.length, 0, "taken down from the dashboard");
  assert.equal((await gallery(env, "ids=" + id)).builds[0].hidden, 1, "its device still sees it, marked");
  const update = post("/v1/gallery/update", { id, key: KEY_A, champion: "Ahri", role: "Middle", patch: "16.24", name: "Renamed", description: "", nickname: "", build: galleryBuild });
  assert.equal((await handle(update, env)).status, 404, "an update doesn't bring it back");
  assert.equal(db.prepare("SELECT name FROM gallery_builds").get().name, "Electrocute burst");
  assert.equal((await handle(post("/v1/gallery/unpublish", { id, key: KEY_A }), env)).status, 200, "its owner can still remove it");
});

test("the gallery checks what's published and how often", async () => {
  const db = database();
  const env = { DB: d1(db) };
  const status = async r => (await handle(r, env)).status;
  assert.equal(await status(galleryPublish({ key: "short" })), 400);
  assert.equal(await status(galleryPublish({ champion: "Ahri; DROP" })), 400);
  assert.equal(await status(galleryPublish({ role: "Mid" })), 400);
  assert.equal(await status(galleryPublish({ name: "" })), 400);
  assert.equal(await status(galleryPublish({ name: "x".repeat(41) })), 400);
  assert.equal(await status(galleryPublish({ description: "best build at www.example.com" })), 400, "no links");
  assert.equal(await status(galleryPublish({ nickname: "visit https://spam" })), 400);
  assert.equal(await status(galleryPublish({ build: { ...galleryBuild, skillOrder: "QQQZ" } })), 400);
  assert.equal(await status(galleryPublish({ build: { ...galleryBuild, items: { blocks: [{ name: "x", items: ["<script>"] }] } } })), 400);
  assert.equal(cleanText("  two\nlines\u202e here ", 40), "two lines here");
  assert.equal(typeof cleanBuild({ runes: { primaryPerks: [1, 2, 3, 4, 5] } }), "string");
  // Extra fields aren't kept.
  const { id } = await (await handle(galleryPublish({ build: { ...galleryBuild, notes: "private" } }), env)).json();
  assert.equal(JSON.parse(db.prepare("SELECT build FROM gallery_builds WHERE id = ?").get(id).build).notes, undefined);
  for (let i = 0; i < 9; i++) await handle(galleryPublish(), env);
  assert.equal(await status(galleryPublish()), 429, "10 an hour from one place");
  assert.equal(await status(galleryPublish({}, "198.51.100.77")), 201);
});

// ── Sync between devices ─────────────────────────────────────────────────────────────────────────
const SYNC_ID = "c".repeat(32), SYNC_TOKEN = "d".repeat(64), OTHER_TOKEN = "e".repeat(64);
const syncData = n => Buffer.from(`sealed copy ${n} `.repeat(8)).toString("base64");
const sync = async (env, op, body, ip) => {
  const response = await handle(post("/v1/sync/" + op, { id: SYNC_ID, token: SYNC_TOKEN, ...body }, ip), env);
  return { status: response.status, body: await response.json() };
};

test("a sync copy is replaced only over the version a device merged with, and only with its token", async () => {
  const db = database();
  const env = { DB: d1(db) };
  assert.equal((await sync(env, "get", { version: 0 })).status, 404, "nothing yet");
  assert.equal((await sync(env, "put", { version: 3, data: syncData(1) })).status, 404, "only version 0 makes one");
  assert.deepEqual(await sync(env, "put", { version: 0, data: syncData(1) }), { status: 200, body: { version: 1 } });
  const row = db.prepare("SELECT * FROM sync_spaces").get();
  assert.equal(row.token_hash.length, 64);
  assert.notEqual(row.token_hash, SYNC_TOKEN, "only a hash of the token is kept");
  assert.equal(row.size, syncData(1).length);

  assert.deepEqual(await sync(env, "put", { version: 0, data: syncData(9) }), { status: 409, body: { error: "Another device synced first.", version: 1 } }, "two first devices: the second merges");
  assert.deepEqual(await sync(env, "get", { version: 0 }), { status: 200, body: { version: 1, data: syncData(1) } });
  assert.deepEqual(await sync(env, "get", { version: 1 }), { status: 200, body: { version: 1 } }, "no data when the device has it");

  assert.deepEqual(await sync(env, "put", { version: 1, data: syncData(2) }), { status: 200, body: { version: 2 } });
  assert.equal((await sync(env, "put", { version: 1, data: syncData(3) })).status, 409, "made from an older copy");
  assert.equal((await sync(env, "get", { version: 0 })).body.data, syncData(2));

  assert.equal((await sync(env, "get", { version: 0, token: OTHER_TOKEN })).status, 401);
  assert.equal((await sync(env, "put", { version: 2, token: OTHER_TOKEN, data: syncData(4) })).status, 401);
  assert.equal((await sync(env, "delete", { token: OTHER_TOKEN })).status, 401);
  assert.equal((await sync(env, "get", { version: 0, id: "nope" })).status, 400);
  assert.equal((await sync(env, "put", { version: 2, data: "<b>" + syncData(4) })).status, 400, "only base64");
  assert.equal((await sync(env, "put", { version: 2, data: "A".repeat(1_500_004) })).status, 413);

  assert.deepEqual(await sync(env, "delete", {}), { status: 200, body: {} });
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM sync_spaces").get().n, 0);
  assert.equal((await sync(env, "get", { version: 2 })).status, 404, "the other devices learn it stopped");
  assert.equal((await handle(new Request("https://worker.test/v1/sync/get"), env)).status, 404, "POST only");
});

test("a moved sync is locked: its note stays readable, and nobody can change or delete it", async () => {
  const db = database();
  const env = { DB: d1(db) };
  await sync(env, "put", { version: 0, data: syncData(1) });
  assert.deepEqual(await sync(env, "put", { version: 1, data: syncData(2), lock: true }), { status: 200, body: { version: 2 } });
  assert.deepEqual(await sync(env, "get", { version: 0 }), { status: 200, body: { version: 2, data: syncData(2) } }, "the note is read like a copy");
  assert.deepEqual(await sync(env, "put", { version: 2, data: syncData(3) }), { status: 423, body: { error: "This sync moved.", version: 2 } });
  assert.equal((await sync(env, "delete", {})).status, 423);
  assert.equal(db.prepare("SELECT data FROM sync_spaces").get().data, syncData(2));
  await sync(env, "put", { version: 0, data: syncData(1), id: "a".repeat(32), lock: "yes" });
  assert.equal(db.prepare("SELECT locked FROM sync_spaces WHERE id = ?").get("a".repeat(32)).locked, 0, "a new space isn't locked");
});

test("sync spaces nobody synced for 180 days are deleted, and reads keep a space alive", async () => {
  const db = database();
  const env = { DB: d1(db) };
  await sync(env, "put", { version: 0, data: syncData(1) });
  const day = 24 * 60 * 60 * 1000;
  db.prepare("UPDATE sync_spaces SET seen_at = ?").run(Date.now() - 100 * day);
  await sync(env, "get", { version: 1 });
  assert.ok(db.prepare("SELECT seen_at FROM sync_spaces").get().seen_at > Date.now() - day, "a read marks it seen");
  db.prepare("UPDATE sync_spaces SET seen_at = ?").run(Date.now() - 181 * day);
  await handle(post("/v1/sync/put", { id: "f".repeat(32), token: SYNC_TOKEN, version: 0, data: syncData(2) }), env);
  assert.deepEqual(db.prepare("SELECT id FROM sync_spaces").all().map(r => r.id), ["f".repeat(32)]);
});

test("sync requests are limited per network", async () => {
  const db = database();
  const env = { DB: d1(db) };
  for (let i = 0; i < 600; i++) assert.equal((await sync(env, "delete", {})).status, 200);
  assert.equal((await sync(env, "delete", {})).status, 429);
  assert.equal((await sync(env, "put", { version: 0, data: syncData(1) })).status, 429, "writes share the limit");
  assert.equal((await sync(env, "get", { version: 0 })).status, 404, "reads have their own");
  assert.equal((await sync(env, "delete", {}, "198.51.100.8")).status, 200, "another network");
  assert.equal(requestKind("/v1/sync/put"), "sync.put");
  assert.equal(requestKind("/v1/sync/get"), "sync.get");
});

// ---- Alerts and cleanup rules (src/alerts.js, src/manage.js) ----

function alertEnv(db, extra = {}) {
  const posts = [];
  const fetcher = async (url, init) => {
    if (url.includes("graphql")) return new Response(JSON.stringify({ data: { viewer: { accounts: [{ workers: [{ sum: { requests: extra.requests ?? 1000 } }], d1: [{ sum: { rowsRead: 10, rowsWritten: extra.rowsWritten ?? 10 } }] }] } } }));
    posts.push({ url, body: JSON.parse(init.body) });
    return new Response(null, { status: 204 });
  };
  return { env: { DB: d1(db), ALERTS_DISCORD_WEBHOOK: "https://discord.example/hook", CF_ACCOUNT_ID: "a", CF_ANALYTICS_TOKEN: "t", DATABASE_ID: "d", ...extra.env }, posts, fetcher };
}
const at = (h, m = 0, day = 22) => Date.UTC(2026, 11, day, h, m);

test("alerts: hello once, new app errors right away, then at most once an hour with what waited", async () => {
  const db = database();
  const { env, posts, fetcher } = alertEnv(db);
  await runAlerts(env, at(10), { fetcher });
  assert.equal(posts.length, 1);
  assert.match(posts[0].body.content, /Alerts are on/);
  assert.deepEqual(posts[0].body.allowed_mentions, { parse: [] }, "never pings anyone");
  await runAlerts(env, at(10, 10), { fetcher });
  assert.equal(posts.length, 1, "nothing new, nothing sent; hello only once");

  const error = (fp, type, first) => db.prepare(`INSERT INTO app_errors VALUES (?, ?, 'boom', 'at X()', 'stack', 'Insights', 'Windows', ?, ?, 1, '1.18.0', 'windows')`).run(fp, type, first, first);
  error("e1", "System.NullReferenceException", at(10, 15));
  await runAlerts(env, at(10, 20), { fetcher });
  assert.equal(posts.length, 2);
  assert.match(posts[1].body.content, /New app error: \*\*System.NullReferenceException\*\*/);
  error("e2", "System.IO.IOException", at(10, 25));
  await runAlerts(env, at(10, 30), { fetcher });
  assert.equal(posts.length, 2, "within the hour: kept for later");
  await runAlerts(env, at(11, 10), { fetcher });
  assert.equal(posts.length, 2, "the hour isn't over yet");
  await runAlerts(env, at(11, 30), { fetcher });
  assert.equal(posts.length, 3);
  assert.match(posts[2].body.content, /In the last hour:\n• New app error: \*\*System.IO.IOException/);

  // 10+ reports within an hour of one kind already known.
  db.prepare(`UPDATE app_errors SET count = count + 12, last_seen = ? WHERE fingerprint = 'e1'`).run(at(11, 45));
  await runAlerts(env, at(12, 0), { fetcher });
  const before = posts.length;
  await runAlerts(env, at(12, 30), { fetcher });
  assert.equal(posts.length, before + 1);
  assert.match(posts.at(-1).body.content, /12 app error reports in the last hour/);
  assert.equal(db.prepare(`SELECT COUNT(*) AS n FROM alert_log WHERE sent = 1`).get().n, posts.length, "every alert is logged for the dashboard");
});

test("alerts: a database meter past 100% is a bad estimate, and a reading that drops back under starts over", async () => {
  const db = database();
  const usage = { rowsWritten: 204_100 };
  const { env, posts, fetcher } = alertEnv(db, usage);
  const allowances = () => posts.filter(p => /Free allowance/.test(p.body.content)).length;
  await runAlerts(env, at(10), { fetcher });
  await runAlerts(env, at(10, 30), { fetcher });
  assert.equal(allowances(), 0, "D1 refuses writes past its allowance, and this job still wrote: the number is wrong");

  usage.rowsWritten = 80_000;
  await runAlerts(env, at(11), { fetcher });
  usage.rowsWritten = 40_000;
  await runAlerts(env, at(11, 30), { fetcher });
  usage.rowsWritten = 80_000;
  await runAlerts(env, at(12), { fetcher });
  assert.equal(allowances(), 0, "over, under, over: never two in a row");
  await runAlerts(env, at(12, 30), { fetcher });
  assert.equal(allowances(), 1);

  const requests = database();
  const r = alertEnv(requests, { requests: 150_000 });
  await runAlerts(r.env, at(10), { fetcher: r.fetcher });
  await runAlerts(r.env, at(10, 30), { fetcher: r.fetcher });
  assert.ok(r.posts.some(p => /Workers requests: about 150,000/.test(p.body.content)), "requests past the limit still count: the scheduled job runs anyway");
});

test("alerts: a failing Worker, the free allowances once a day, a test from the dashboard, and no webhook", async () => {
  const db = database();
  const { env, posts, fetcher } = alertEnv(db, { rowsWritten: 80_000 });
  await runAlerts(env, at(10), { fetcher });
  assert.ok(!posts.some(p => /Free allowance/.test(p.body.content)), "one reading over the line is only noted");
  await runAlerts(env, at(10, 30), { fetcher });
  assert.ok(posts.some(p => /D1 rows written: about 80,000 of 100,000 today \(80%, Cloudflare's estimate/.test(p.body.content)), "the next check confirms it");
  const n = posts.length;
  await runAlerts(env, at(12), { fetcher });
  assert.equal(posts.filter(p => /Free allowance/.test(p.body.content)).length, 1, "once a day per allowance");

  db.prepare(`INSERT INTO worker_errors VALUES ('w1', 'riot.matches', 'D1 down', '', ?, ?, 6)`).run(at(12, 5), at(12, 5));
  await runAlerts(env, at(12, 10), { fetcher });
  assert.match(posts.at(-1).body.content, /The Worker is failing: 6 errors in the last 10 minutes.\n• riot.matches: D1 down/);

  db.prepare(`INSERT INTO alert_state (key, value) VALUES ('test', '1')`).run();
  await runAlerts(env, at(12, 20), { fetcher });
  assert.match(posts.at(-1).body.content, /Test alert from the admin dashboard/);
  const sent = posts.length;
  await runAlerts(env, at(12, 30), { fetcher });
  assert.equal(posts.length, sent, "the test goes once");
  assert.ok(n > 0);

  const quiet = database();
  const none = alertEnv(quiet, { env: { ALERTS_DISCORD_WEBHOOK: undefined, CF_ANALYTICS_TOKEN: undefined } });
  quiet.prepare(`INSERT INTO alert_state (key, value) VALUES ('test', '1')`).run();
  await runAlerts(none.env, at(10), { fetcher: none.fetcher });
  assert.equal(none.posts.length, 0, "no webhook: nothing leaves");
  assert.equal(quiet.prepare(`SELECT sent FROM alert_log`).get().sent, 0, "but it's kept for the dashboard");
  assert.deepEqual(JSON.parse(quiet.prepare(`SELECT value FROM alert_state WHERE key = 'configured'`).get().value), { discord: false, usage: false, at: at(10) });
});

test("cleanup rules: suggested ones start off, switched-on ones run nightly within the cap, the digest tells", async () => {
  const db = database();
  const day = 86_400_000;
  const now = at(CLEANUP_HOUR, 3);
  const rules = await cleanupRules(d1(db), now);
  assert.deepEqual(rules.map(r => [r.kind, r.days, r.hidden, r.enabled]), [["games", 730, false, false], ["appErrors", 90, false, false], ["workerErrors", 90, false, false], ["gallery", 90, true, false]]);
  for (let i = 0; i < 5; i++) db.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES (?, 'na1', 420, '14.1', ?, '{}', ?)`).run(`NA1_${i}`, now - (800 + i) * day, now);
  db.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES ('NA1_new', 'na1', 420, '16.24', ?, '{}', ?)`).run(now - day, now);
  const build = (id, hidden) => db.prepare(`INSERT INTO gallery_builds (id, owner, champion, patch, name, build, reports, hidden, created_at, updated_at) VALUES (?, 'o', 'Ahri', '16.1', ?, '{}', 1, ?, ?, ?)`).run(id, `Build ${id}`, hidden, now - 100 * day, now - 100 * day);
  build("kept", 0);
  build("down", 1);
  db.prepare(`INSERT INTO gallery_reports VALUES ('kept', 'spam', ?)`).run(now + day);
  assert.equal((await cleanupRules(d1(db), now))[0].total, 5, "what the next run would remove");

  const { env, posts, fetcher } = alertEnv(db);
  await runAlerts(env, now, { fetcher });
  assert.equal(db.prepare(`SELECT COUNT(*) AS n FROM riot_matches`).get().n, 6, "rules that are off don't run");

  await saveRule(d1(db), { id: 1, kind: "games", days: 730, enabled: true });
  await saveRule(d1(db), { id: 4, kind: "gallery", days: 90, hidden: true, enabled: true });
  await assert.rejects(saveRule(d1(db), { kind: "games", days: 30, hidden: true }), /Only shared builds/);
  await assert.rejects(saveRule(d1(db), { kind: "riot_removed", days: 30 }), /Unknown kind/);
  assert.equal(typeof await saveRule(d1(db), { kind: "shares", days: 1 }), "number");
  await runAlerts(env, now + 60_000, { fetcher });
  assert.equal(db.prepare(`SELECT COUNT(*) AS n FROM riot_matches`).get().n, 6, "once a night: already ran today");

  const tomorrow = now + day;
  await runAlerts(env, tomorrow, { fetcher });
  assert.deepEqual(db.prepare(`SELECT id FROM riot_matches`).all().map(r => r.id), ["NA1_new"]);
  assert.deepEqual(db.prepare(`SELECT id FROM gallery_builds`).all().map(r => r.id), ["kept"], "only the build taken down");
  assert.deepEqual(db.prepare(`SELECT admin, kind, scope, count FROM admin_log ORDER BY id`).all().map(r => ({ ...r })),
    [{ admin: "cleanup rule", kind: "games", scope: "rule: older than 730 days", count: 5 }, { admin: "cleanup rule", kind: "gallery", scope: "rule: taken down, older than 90 days", count: 1 }]);
  const r1 = (await cleanupRules(d1(db), tomorrow))[0];
  assert.equal(r1.lastRemoved, 5);

  assert.equal((await runRules(d1(db), tomorrow, 0)).every(r => r.removed === 0), true, "no writes left: nothing removed");
  for (let i = 0; i < 4; i++) db.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES (?, 'na1', 420, '14.1', ?, '{}', ?)`).run(`NA1_x${i}`, now - 900 * day, now);
  const capped = await runRules(d1(db), tomorrow, 5);
  assert.equal(capped[0].removed, 2, "the cap: 2 rows written each (the row and its index), oldest first");
  assert.ok(NIGHTLY_WRITES <= 20_000);

  await runAlerts(env, at(DIGEST_HOUR, 2, 23), { fetcher });
  const digest = posts.at(-1).body.content;
  assert.match(digest, /Build gallery: 1 new report on 1 build:\n• Build kept \(Ahri\) ×1/);
  assert.match(digest, /Cleanup rules overnight:\n• Riot games, older than 730 days: 5 removed\n• Shared builds, taken down, older than 90 days: 1 removed/);
  const count = posts.length;
  await runAlerts(env, at(DIGEST_HOUR, 7, 23), { fetcher });
  assert.equal(posts.length, count, "one digest a day");
  assert.ok(COOLDOWN_MS === 3_600_000);
});

test("the Worker runs its scheduled job", async () => {
  const db = database();
  let waited;
  await worker.scheduled({ scheduledTime: at(10) }, { DB: d1(db) }, { waitUntil: p => { waited = p; } });
  await waited;
  assert.equal(JSON.parse(db.prepare(`SELECT value FROM alert_state WHERE key = 'checked'`).get().value), at(10));
});
