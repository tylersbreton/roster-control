// Riot match history (app 1.17): the app's "Riot account" in Settings. The app never holds the Riot API key; it asks
// here, and this asks Riot with the key kept as the Worker secret RIOT_API_KEY.
//
//   POST /v1/riot/account    {"platform": "na1", "name": "TBiggs", "tag": "1414"}       → {puuid, gameName, tagLine}
//   POST /v1/riot/match-ids  {"platform", "puuid", "queues": [420, 440, 400, 450], "count": 50, "startTime"?: <epoch s>,
//                             "start"?: <offset, for the next page>}
//                                                                                     → {ids: {"420": [...], ...}}
//   POST /v1/riot/matches    {"platform", "ids": [up to 20 match ids]}                → {matches: [...], pending: [...],
//                                                                                        retryAfter?: <seconds>}
//   POST /v1/riot/profile    {"platform", "puuid"}                                    → {ranks: [...], mastery: [...]}
//
// Every game fetched is kept in D1 (riot_matches, trimmed by trimMatch), so a game is fetched from Riot once, however
// many players of the app were in it. Riot IDs, PUUIDs and match ids travel in POST bodies, never in URLs, so request
// logs don't show who asked for what; nothing here stores who asked. Requests are limited per IP (hashed, as for
// share codes), and when Riot's own rate limit is reached, the games not fetched yet come back as "pending" with
// Riot's retry time.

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
  const route = { "/v1/riot/account": account, "/v1/riot/match-ids": matchIds, "/v1/riot/matches": matches, "/v1/riot/profile": profile }[path];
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
  // A few statements for all of them: D1 takes at most 100 bound values per statement (7 a game), and a Worker gets
  // few D1 queries per request on the free plan.
  for (let i = 0; i < fresh.length; i += ROWS_PER_INSERT) {
    const rows = fresh.slice(i, i + ROWS_PER_INSERT);
    const values = rows.map((_, r) => `(${Array.from({ length: 7 }, (_, c) => `?${r * 7 + c + 1}`).join(", ")})`).join(", ");
    await env.DB.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, fetched_at) VALUES ${values} ON CONFLICT (id) DO NOTHING`)
      .bind(...rows.flatMap(m => [m.id, m.platform || platform, m.queue, m.patch, m.start ?? 0, JSON.stringify(m), now])).run();
  }
  // A game Riot doesn't have (404) is simply left out.
  return reply({ matches: ids.filter(id => found.has(id)).map(id => found.get(id)), pending, ...(retryAfter !== null ? { retryAfter } : {}) });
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
