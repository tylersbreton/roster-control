// Riot match history (app 1.17): the app's "Riot account" in Settings. The app never holds the Riot API key; it asks
// here, and this asks Riot with the key kept as the Worker secret RIOT_API_KEY.
//
//   POST /v1/riot/account    {"platform": "na1", "name": "TBiggs", "tag": "1414"}       → {puuid, gameName, tagLine}
//   POST /v1/riot/match-ids  {"platform", "puuid", "queues": [420, 440, 400, 450], "count": 50, "startTime"?: <epoch s>,
//                             "start"?: <offset, for the next page>}
//                                                                                     → {ids: {"420": [...], ...}}
//   POST /v1/riot/matches    {"platform", "ids": [up to 20 match ids], "self"?: <the asking player's PUUID>}
//                                                                                     → {matches: [...], pending: [...],
//                                                                                        retryAfter?: <seconds>}
//   POST /v1/riot/profile    {"platform", "puuid"}                                    → {ranks: [...], mastery: [...]}
//   POST /v1/riot/timeline   {"platform", "id": <match id>}                           → {timeline: {...}}
//
// Every game fetched is kept in D1 (riot_matches, trimmed by trimMatch), so a game is fetched from Riot once, however
// many players of the app were in it; so is a game's timeline (riot_timelines, trimTimeline), fetched only when someone
// opens that game. Rank and mastery are never stored here (the privacy policy says so): the app keeps its own. Riot
// IDs, PUUIDs and match ids travel in POST bodies, never in URLs, so request logs don't show who asked for what;
// nothing here stores who asked. Requests are limited per IP (hashed, as for share codes), and when Riot's own rate
// limit is reached, the games not fetched yet come back as "pending" with Riot's retry time.
//
// A player can have their Riot ID taken out (docs/privacy/): POST /v1/admin/riot/remove with the RIOT_ADMIN_TOKEN
// secret (tools/riot-remove.ps1) replaces their Riot ID and PUUID with "removed" in every stored game, and riot_removed
// does the same for games stored later. The games stay: the other nine players didn't ask. "self" lets a removed
// player's own app still find their entry: it's matched by hash and only in that reply, never stored.

import { allow, ipHash } from "./share.js";

/** Platform (the app's region setting) → the regional host for ACCOUNT-V1 and MATCH-V5. */
export const PLATFORMS = {
  na1: "americas", br1: "americas", la1: "americas", la2: "americas",
  euw1: "europe", eun1: "europe", tr1: "europe", ru: "europe", me1: "europe",
  kr: "asia", jp1: "asia",
  oc1: "sea", sg2: "sea", tw2: "sea", vn2: "sea",
};
// ACCOUNT-V1 isn't served from "sea"; any cluster answers for any account.
const accountCluster = platform => PLATFORMS[platform] === "sea" ? "asia" : PLATFORMS[platform];

/** The queues the app reads: ranked solo/duo, ranked flex, normal draft (Summoner's Rift) and ARAM, kept apart. */
export const QUEUES = [420, 440, 400, 450];
export const MAX_IDS = 20;            // match ids per /v1/riot/matches request
export const MAX_COUNT = 100;         // match ids per queue per /v1/riot/match-ids request (Riot's own maximum)
export const RIOT_LIMIT = { windowMs: 10 * 60 * 1000, max: 120 }; // requests per IP per 10 minutes
const ROWS_PER_INSERT = 5;            // 35 values a statement (7 a game), well under D1's 100 bound values

const PUUID = /^[A-Za-z0-9_-]{60,100}$/;
const TIMELINE_VERSION = 1;
const MATCH_ID = /^([A-Z0-9]{2,5})_(\d{1,20})$/;

const reply = (body, status = 200) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" },
});

class RiotError extends Error {
  constructor(status, retryAfter = null) {
    super(`Riot answered ${status}`);
    this.status = status;
    this.retryAfter = retryAfter;
  }
}

/** GET from Riot with the key. 404 → null; 429 → RiotError with Riot's Retry-After; other failures → RiotError. */
async function riot(env, host, path) {
  const response = await (env.RIOT_FETCH ?? fetch)(`https://${host}.api.riotgames.com${path}`, { headers: { "X-Riot-Token": env.RIOT_API_KEY } });
  if (response.status === 404) return null;
  if (!response.ok) throw new RiotError(response.status, response.status === 429 ? Number(response.headers.get("Retry-After") ?? "10") : null);
  return response.json();
}

/** What the app keeps of a MATCH-V5 game (~3 KB of Riot's ~80 KB). Version 1. */
export function trimMatch(match) {
  const i = match?.info;
  if (!i || !Array.isArray(i.participants) || i.participants.length === 0) return null;
  const style = (p, n) => p.perks?.styles?.[n];
  return {
    v: 1,
    id: match.metadata.matchId,
    platform: String(i.platformId ?? "").toLowerCase(),
    queue: i.queueId,
    map: i.mapId,
    mode: i.gameMode,
    version: i.gameVersion,
    patch: String(i.gameVersion ?? "").split(".").slice(0, 2).join("."),
    start: i.gameStartTimestamp ?? i.gameCreation,
    // Seconds since patch 11.20 (when gameEndTimestamp appeared); milliseconds before.
    duration: i.gameEndTimestamp ? i.gameDuration : Math.round(i.gameDuration / 1000),
    // A remake (ended early by vote): not a real result, so the app leaves it out of stats.
    remake: i.participants.some(p => p.gameEndedInEarlySurrender),
    teams: (i.teams ?? []).map(t => ({ id: t.teamId, win: !!t.win, bans: (t.bans ?? []).map(b => b.championId).filter(c => c > 0) })),
    players: i.participants.map(p => ({
      puuid: p.puuid,
      name: p.riotIdGameName ?? p.summonerName ?? "",
      tag: p.riotIdTagline ?? "",
      team: p.teamId,
      position: p.teamPosition || null,
      champion: p.championId,
      win: !!p.win,
      kills: p.kills, deaths: p.deaths, assists: p.assists,
      level: p.champLevel,
      cs: (p.totalMinionsKilled ?? 0) + (p.neutralMinionsKilled ?? 0),
      gold: p.goldEarned,
      damage: p.totalDamageDealtToChampions,
      taken: p.totalDamageTaken,
      vision: p.visionScore,
      items: [p.item0, p.item1, p.item2, p.item3, p.item4, p.item5, p.item6],
      spells: [p.summoner1Id, p.summoner2Id],
      runes: {
        primary: style(p, 0)?.style ?? 0,
        secondary: style(p, 1)?.style ?? 0,
        perks: [...(style(p, 0)?.selections ?? []), ...(style(p, 1)?.selections ?? [])].map(s => s.perk),
        shards: [p.perks?.statPerks?.offense ?? 0, p.perks?.statPerks?.flex ?? 0, p.perks?.statPerks?.defense ?? 0],
      },
    })),
  };
}

/**
 * What the app keeps of a MATCH-V5 timeline (version 1). Players are numbered 0-9 in the game's order (the same order
 * as trimMatch's players), with no PUUIDs or names; times are in seconds. Frames are a minute apart: each player's
 * [gold, CS, XP, level]. Events: item purchases, sales and undos, skill level-ups, kills, epic monsters and buildings.
 */
export function trimTimeline(raw) {
  const info = raw?.info;
  if (!info || !Array.isArray(info.frames) || info.frames.length === 0) return null;
  const who = id => (Number.isInteger(id) && id >= 1 && id <= 10 ? id - 1 : -1);
  const seconds = ms => Math.round((ms ?? 0) / 1000);
  const frames = info.frames.map(f => ({
    t: seconds(f.timestamp),
    p: Array.from({ length: 10 }, (_, i) => {
      const pf = f.participantFrames?.[String(i + 1)];
      return pf ? [pf.totalGold ?? 0, (pf.minionsKilled ?? 0) + (pf.jungleMinionsKilled ?? 0), pf.xp ?? 0, pf.level ?? 1] : [0, 0, 0, 1];
    }),
  }));
  const events = [];
  for (const f of info.frames) {
    for (const e of f.events ?? []) {
      const t = seconds(e.timestamp);
      switch (e.type) {
        case "ITEM_PURCHASED": events.push({ t, k: "buy", p: who(e.participantId), item: e.itemId }); break;
        case "ITEM_SOLD": events.push({ t, k: "sell", p: who(e.participantId), item: e.itemId }); break;
        case "ITEM_UNDO": events.push({ t, k: "undo", p: who(e.participantId), item: e.beforeId ?? 0, after: e.afterId ?? 0 }); break;
        case "SKILL_LEVEL_UP": if (e.levelUpType !== "EVOLVE") events.push({ t, k: "skill", p: who(e.participantId), slot: e.skillSlot }); break;
        case "CHAMPION_KILL": events.push({ t, k: "kill", p: who(e.killerId), victim: who(e.victimId), assists: (e.assistingParticipantIds ?? []).map(who) }); break;
        case "ELITE_MONSTER_KILL": events.push({ t, k: "monster", p: who(e.killerId), team: e.killerTeamId ?? 0, monster: e.monsterType ?? "", sub: e.monsterSubType ?? null }); break;
        case "BUILDING_KILL": events.push({ t, k: "building", team: e.teamId ?? 0, building: e.buildingType ?? "", lane: e.laneType ?? null }); break;
      }
    }
  }
  return { v: TIMELINE_VERSION, id: raw.metadata?.matchId ?? "", frames, events };
}

/** Hex SHA-256 of a PUUID: how riot_removed and a removed player's entry recognise them. */
export async function puuidHash(puuid) {
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(puuid)));
  return [...bytes].map(b => b.toString(16).padStart(2, "0")).join("");
}

/** A player taken out at their request: Riot ID and PUUID gone, the hash kept so their own app can still find them. */
export const redact = (player, hash) => ({ ...player, puuid: "", name: "", tag: "", removed: true, ph: hash });

/** Takes removed players out of games about to be stored (riot_removed is small: one read). */
async function redactRemoved(db, games) {
  const { results } = await db.prepare("SELECT puuid_hash AS h FROM riot_removed").all();
  if (results.length === 0) return;
  const removed = new Set(results.map(r => r.h));
  for (const game of games)
    game.players = await Promise.all(game.players.map(async p => {
      if (!p.puuid) return p;
      const hash = await puuidHash(p.puuid);
      return removed.has(hash) ? redact(p, hash) : p;
    }));
}

/** The asking player's own entry, if they were removed: their PUUID back in this reply only (never stored). */
async function restoreSelf(games, self) {
  if (!self || !games.some(g => g.players.some(p => p.removed))) return games;
  const hash = await puuidHash(self);
  return games.map(g => g.players.some(p => p.removed && p.ph === hash)
    ? { ...g, players: g.players.map(p => (p.removed && p.ph === hash ? { ...p, puuid: self } : p)) }
    : g);
}

async function readBody(request) {
  try {
    const text = await request.text();
    if (text.length > 8000) return null;
    const value = JSON.parse(text);
    return value && typeof value === "object" ? value : null;
  } catch {
    return null;
  }
}

/** The routes above. Returns null for any other path. */
export async function handleRiot(request, env, path, now = Date.now()) {
  const route = { "/v1/riot/account": account, "/v1/riot/match-ids": matchIds, "/v1/riot/matches": matches, "/v1/riot/profile": profile, "/v1/riot/timeline": timeline }[path];
  if (!route) return null;
  if (request.method !== "POST") return reply({ error: "Only POST is supported here." }, 405);
  if (!env.RIOT_API_KEY) return reply({ error: "Riot lookups aren't set up on this server.", code: "unavailable" }, 503);
  const body = await readBody(request);
  if (!body) return reply({ error: "Expected a JSON body." }, 400);
  const platform = typeof body.platform === "string" ? body.platform.toLowerCase() : "";
  if (!PLATFORMS[platform]) return reply({ error: "Unknown region." }, 400);
  if (!(await allow(env.DB, "riot", await ipHash(request), now, RIOT_LIMIT)))
    return reply({ error: "Too many Riot lookups from here. Try again in a few minutes.", code: "limited" }, 429);
  try {
    return await route(body, platform, env, now);
  } catch (e) {
    if (!(e instanceof RiotError)) throw e;
    if (e.status === 429) return reply({ error: "Riot is busy. Try again shortly.", code: "rate_limited", retryAfter: e.retryAfter }, 429);
    if (e.status === 401 || e.status === 403) return reply({ error: "Riot lookups aren't available right now.", code: "unavailable" }, 503);
    return reply({ error: "Riot's service isn't answering right now.", code: "riot_error" }, 502);
  }
}

async function account(body, platform, env) {
  const name = typeof body.name === "string" ? body.name.trim() : "";
  const tag = typeof body.tag === "string" ? body.tag.trim().replace(/^#/, "") : "";
  if (name.length < 1 || [...name].length > 16 || tag.length < 1 || [...tag].length > 5) return reply({ error: "Enter a Riot ID like Name#TAG." }, 400);
  const found = await riot(env, accountCluster(platform), `/riot/account/v1/accounts/by-riot-id/${encodeURIComponent(name)}/${encodeURIComponent(tag)}`);
  if (!found?.puuid) return reply({ error: "No Riot account has that Riot ID.", code: "not_found" }, 404);
  return reply({ puuid: found.puuid, gameName: found.gameName, tagLine: found.tagLine });
}

async function matchIds(body, platform, env) {
  if (typeof body.puuid !== "string" || !PUUID.test(body.puuid)) return reply({ error: "Bad player id." }, 400);
  const queues = Array.isArray(body.queues) ? [...new Set(body.queues)].filter(q => QUEUES.includes(q)) : [];
  if (queues.length === 0) return reply({ error: "No queues asked for." }, 400);
  const count = Number.isInteger(body.count) ? Math.min(Math.max(body.count, 1), MAX_COUNT) : 50;
  const since = Number.isInteger(body.startTime) && body.startTime > 0 ? `&startTime=${body.startTime}` : "";
  const start = Number.isInteger(body.start) && body.start > 0 && body.start <= 10000 ? `&start=${body.start}` : "";
  const ids = {};
  for (const queue of queues)
    ids[queue] = await riot(env, PLATFORMS[platform], `/lol/match/v5/matches/by-puuid/${body.puuid}/ids?queue=${queue}&count=${count}${since}${start}`) ?? [];
  return reply({ ids });
}

async function matches(body, platform, env, now) {
  const prefix = platform.toUpperCase();
  const ids = Array.isArray(body.ids) ? [...new Set(body.ids)] : [];
  if (ids.length === 0 || ids.length > MAX_IDS || ids.some(id => typeof id !== "string" || MATCH_ID.exec(id)?.[1] !== prefix))
    return reply({ error: `Ask for 1 to ${MAX_IDS} match ids of this region.` }, 400);
  const placeholders = ids.map((_, i) => `?${i + 1}`).join(", ");
  const { results } = await env.DB.prepare(`SELECT id, data FROM riot_matches WHERE id IN (${placeholders})`).bind(...ids).all();
  const found = new Map(results.map(r => [r.id, JSON.parse(r.data)]));
  const fresh = [], pending = [];
  let retryAfter = null;
  for (const id of ids.filter(id => !found.has(id))) {
    if (retryAfter !== null) { pending.push(id); continue; }
    try {
      const trimmed = trimMatch(await riot(env, PLATFORMS[platform], `/lol/match/v5/matches/${id}`));
      if (trimmed) { found.set(id, trimmed); fresh.push(trimmed); }
    } catch (e) {
      if (!(e instanceof RiotError) || e.status !== 429) throw e;
      retryAfter = e.retryAfter;
      pending.push(id);
    }
  }
  if (fresh.length > 0) await redactRemoved(env.DB, fresh);
  // A few statements for all of them: D1 takes at most 100 bound values per statement (7 a game), and a Worker gets
  // few D1 queries per request on the free plan.
  for (let i = 0; i < fresh.length; i += ROWS_PER_INSERT) {
    const rows = fresh.slice(i, i + ROWS_PER_INSERT);
    const values = rows.map((_, r) => `(${Array.from({ length: 7 }, (_, c) => `?${r * 7 + c + 1}`).join(", ")})`).join(", ");
    await env.DB.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES ${values} ON CONFLICT (id) DO NOTHING`)
      .bind(...rows.flatMap(m => [m.id, m.platform || platform, m.queue, m.patch, m.start ?? 0, JSON.stringify(m), now])).run();
  }
  // A game Riot doesn't have (404) is simply left out.
  const self = typeof body.self === "string" && PUUID.test(body.self) ? body.self : null;
  const games = await restoreSelf(ids.filter(id => found.has(id)).map(id => found.get(id)), self);
  return reply({ matches: games, pending, ...(retryAfter !== null ? { retryAfter } : {}) });
}

async function profile(body, platform, env) {
  if (typeof body.puuid !== "string" || !PUUID.test(body.puuid)) return reply({ error: "Bad player id." }, 400);
  const [ranks, mastery] = await Promise.all([
    riot(env, platform, `/lol/league/v4/entries/by-puuid/${body.puuid}`),
    riot(env, platform, `/lol/champion-mastery/v4/champion-masteries/by-puuid/${body.puuid}`),
  ]);
  return reply({
    ranks: (ranks ?? []).map(r => ({ queue: r.queueType, tier: r.tier, division: r.rank, lp: r.leaguePoints, wins: r.wins, losses: r.losses })),
    mastery: (mastery ?? []).map(m => ({ champion: m.championId, level: m.championLevel, points: m.championPoints, lastPlayed: m.lastPlayTime })),
  });
}

async function timeline(body, platform, env, now) {
  const id = typeof body.id === "string" ? body.id : "";
  if (MATCH_ID.exec(id)?.[1] !== platform.toUpperCase()) return reply({ error: "Ask for a match id of this region." }, 400);
  const row = await env.DB.prepare("SELECT data FROM riot_timelines WHERE id = ?1").bind(id).first();
  if (row) return reply({ timeline: JSON.parse(row.data) });
  const trimmed = trimTimeline(await riot(env, PLATFORMS[platform], `/lol/match/v5/matches/${id}/timeline`));
  if (!trimmed) return reply({ error: "Riot has no timeline for this game.", code: "not_found" }, 404);
  trimmed.id = id;
  await env.DB.prepare("INSERT INTO riot_timelines (id, data, fetched_at) VALUES (?1, ?2, ?3) ON CONFLICT (id) DO NOTHING").bind(id, JSON.stringify(trimmed), now).run();
  return reply({ timeline: trimmed });
}

/** Constant-time comparison of two secrets (through their hashes, so lengths don't leak either). */
async function sameSecret(a, b) {
  const [x, y] = await Promise.all([a, b].map(v => crypto.subtle.digest("SHA-256", new TextEncoder().encode(v))));
  const p = new Uint8Array(x), q = new Uint8Array(y);
  let diff = 0;
  for (let i = 0; i < p.length; i++) diff |= p[i] ^ q[i];
  return diff === 0;
}

const UPDATES_PER_BATCH = 50;

/**
 * POST /v1/admin/riot/remove {"platform", "name", "tag"} or {"puuid"}, with "Authorization: Bearer <RIOT_ADMIN_TOKEN>":
 * takes a player's Riot ID out of every stored game (and games stored later). Answers {games: <how many changed>}.
 */
export async function handleRiotAdmin(request, env, path, now = Date.now()) {
  if (path !== "/v1/admin/riot/remove") return null;
  if (request.method !== "POST") return reply({ error: "Only POST is supported here." }, 405);
  if (!env.RIOT_ADMIN_TOKEN) return reply({ error: "Removal isn't set up on this server.", code: "unavailable" }, 503);
  if (!(await sameSecret(request.headers.get("Authorization") ?? "", `Bearer ${env.RIOT_ADMIN_TOKEN}`)))
    return reply({ error: "Not allowed.", code: "unauthorized" }, 401);
  const body = await readBody(request);
  if (!body) return reply({ error: "Expected a JSON body." }, 400);
  let puuid = typeof body.puuid === "string" && PUUID.test(body.puuid) ? body.puuid : null;
  if (!puuid) {
    const platform = typeof body.platform === "string" ? body.platform.toLowerCase() : "";
    if (!PLATFORMS[platform]) return reply({ error: "Give a puuid, or a platform, name and tag." }, 400);
    if (!env.RIOT_API_KEY) return reply({ error: "Riot lookups aren't set up on this server.", code: "unavailable" }, 503);
    try {
      const found = await account({ name: body.name, tag: body.tag }, platform, env);
      if (found.status !== 200) return found;
      puuid = (await found.json()).puuid;
    } catch (e) {
      if (!(e instanceof RiotError)) throw e;
      return reply({ error: `Riot answered ${e.status}; try again, or give the puuid.`, code: "riot_error" }, 502);
    }
  }
  const hash = await puuidHash(puuid);
  await env.DB.prepare("INSERT INTO riot_removed (puuid_hash, removed_at) VALUES (?1, ?2) ON CONFLICT (puuid_hash) DO NOTHING").bind(hash, now).run();
  // Every stored game with them in it (a full scan: removals are rare).
  const { results } = await env.DB.prepare("SELECT id, data FROM riot_matches WHERE instr(data, ?1) > 0").bind(`"${puuid}"`).all();
  const updates = [];
  for (const row of results) {
    const game = JSON.parse(row.data);
    if (!game.players.some(p => p.puuid === puuid)) continue;
    game.players = game.players.map(p => (p.puuid === puuid ? redact(p, hash) : p));
    updates.push(env.DB.prepare("UPDATE riot_matches SET data = ?1 WHERE id = ?2").bind(JSON.stringify(game), row.id));
  }
  for (let i = 0; i < updates.length; i += UPDATES_PER_BATCH) await env.DB.batch(updates.slice(i, i + UPDATES_PER_BATCH));
  return reply({ games: updates.length });
}
