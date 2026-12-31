// Riot match history (app 1.17): the app's "Riot account" in Settings. The app never holds the Riot API key; it asks
// here, and this asks Riot with the key kept as the Worker secret RIOT_API_KEY.
//
//   POST /v1/riot/account    {"platform": "na1", "name": "TBiggs", "tag": "1414"}       → {puuid, gameName, tagLine}
//   POST /v1/riot/match-ids  {"platform", "puuid", "queues": [420, 440, 400, 450], "count": 50, "startTime"?: <epoch s>,
//                             "start"?: <offset, for the next page>}
//                                                                                     → {ids: {"420": [...], ...}}
//   POST /v1/riot/matches    {"platform", "ids": [up to 10 match ids], "self"?: <the asking player's PUUID>}
//                                                                                     → {matches: [...], pending: [...],
//                                                                                        retryAfter?: <seconds>}
//   POST /v1/riot/profile    {"platform", "puuid"}                                    → {ranks: [...], mastery: [...]}
//   POST /v1/riot/ranks      {"platform", "puuids": [up to 10 PUUIDs]}                → {players: {<puuid>: [...]},
//                                                                                        pending: [...], retryAfter?}
//   POST /v1/riot/timeline   {"platform", "id": <match id>}                           → {timeline: {...}}
//
// Every game fetched is kept in D1 (riot_matches, trimmed by trimMatch), so a game is fetched from Riot once, however
// many players of the app were in it; so is a game's timeline (riot_timelines, trimTimeline), which the app asks for in
// the background for its player's games and when a game is opened. Rank and mastery are never stored here (the privacy policy says so): the app keeps its own, and other players' ranks (asked for when a game is opened in the app) aren't kept anywhere. Riot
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
export const MAX_IDS = 10;
export const MAX_RANKS = 10;          // players per /v1/riot/ranks request: one game's ten            // match ids per /v1/riot/matches request (each is parsed, trimmed and gzipped: CPU)
export const MAX_COUNT = 100;         // match ids per queue per /v1/riot/match-ids request (Riot's own maximum)
export const RIOT_LIMIT = { windowMs: 10 * 60 * 1000, max: 120 }; // requests per IP per 10 minutes
const ROWS_PER_INSERT = 5;            // 40 values a statement (8 a game), well under D1's 100 bound values
/**
 * The trimmed game's format. 2 added each player's "stats" and each team's "objectives" (older rows, kept without Riot's
 * whole answer, are fetched again); 3 added support and vision figures to "stats", 4 ARAM's snowball hits and poro
 * explosions, 5 jungle figures, 6 each rune's own numbers ("vars": what the client's post-game Runes tab shows, such as
 * Electrocute's damage or First Strike's gold, three per rune in the order of "perks") (rows in format 2 to 5 are trimmed
 * again from the whole answer kept beside them, without asking Riot).
 */
export const MATCH_VERSION = 6;

const PUUID = /^[A-Za-z0-9_-]{60,100}$/;
/**
 * The trimmed timeline's format: 2 added levels 6/11/16, 3 positions, wards and support quest upgrades, 4 jungle CS and
 * epic monsters' place and helpers, 5 gold on hand and turret plates, 6 Riot's gold for kills (bounty, shutdown),
 * objectives and towers (who took a tower and who helped). Older rows are trimmed again from the whole answer kept beside them.
 */
const TIMELINE_VERSION = 6;
/** The support quest items (World Atlas, Runic Compass, Bounty of Worlds and the finished ones): their upgrades are kept. */
const QUEST_ITEMS = new Set([3865, 3866, 3867, 3869, 3870, 3871, 3872, 3873, 3874, 3875, 3876, 3877]);
/** Riot's ward types, shortened; other types (UNDEFINED, Teemo's mushrooms…) aren't kept. */
const WARDS = { YELLOW_TRINKET: "trinket", SIGHT_WARD: "sight", CONTROL_WARD: "control", BLUE_TRINKET: "blue" };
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

/** What the app reads of a MATCH-V5 game (~6 KB of Riot's ~80 KB; the whole response is kept too, as raw). */
export function trimMatch(match) {
  const i = match?.info;
  if (!i || !Array.isArray(i.participants) || i.participants.length === 0) return null;
  const style = (p, n) => p.perks?.styles?.[n];
  const num = v => (typeof v === "number" && Number.isFinite(v) ? v : 0);
  return {
    v: MATCH_VERSION,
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
    surrender: i.participants.some(p => p.gameEndedInSurrender),
    teams: (i.teams ?? []).map(t => ({
      id: t.teamId, win: !!t.win, bans: (t.bans ?? []).map(b => b.championId).filter(c => c > 0),
      // First and count of each: baron, champion (kills), dragon, horde (void grubs), inhibitor, riftHerald, tower, atakhan.
      objectives: Object.fromEntries(Object.entries(t.objectives ?? {}).map(([k, o]) => [k, { first: !!o?.first, kills: o?.kills ?? 0 }])),
    })),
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
        // Format 6: each rune's own numbers (var1-3), in the order of perks.
        vars: [...(style(p, 0)?.selections ?? []), ...(style(p, 1)?.selections ?? [])].map(s => [num(s.var1), num(s.var2), num(s.var3)]),
        shards: [p.perks?.statPerks?.offense ?? 0, p.perks?.statPerks?.flex ?? 0, p.perks?.statPerks?.defense ?? 0],
      },
      stats: playerStats(p),
    })),
  };
}

/**
 * What the app keeps of a MATCH-V5 timeline (version 4). Players are numbered 0-9 in the game's order (the same order
 * as trimMatch's players), with no PUUIDs or names; times are in seconds. Frames are a minute apart: each player's
 * [gold, CS, XP, level] and, from version 3, their map position [x, y]. Events: item purchases, sales and undos, skill
 * level-ups, kills, epic monsters, buildings, (from version 2) reaching levels 6, 11 and 16, for the race to the
 * ultimate, and (from version 3) where each kill happened, wards placed ("ward") and destroyed ("unward"), and the
 * support quest item's upgrades ("gone": the item it upgraded from); and (from version 4) each player's jungle CS in the
 * frames (after the position: [gold, CS, XP, level, x, y, jungle CS], CS still counting both), and who helped take an
 * epic monster and where; and (from version 5) the gold each player had on hand at each frame (last in the frame:
 * [gold, CS, XP, level, x, y, jungle CS, gold on hand]) and turret plates ("plate": the team that lost it, the lane, and
 * who took it, -1 for minions).
 */
// Riot's gold for a kill, objective or tower (version 6): the bounty the killer got and, for a champion, the shutdown on
// top. Left out when 0, to keep timelines small.
function gold(bounty, shutdown) {
  const out = {};
  if (Number.isFinite(bounty) && bounty > 0) out.bounty = Math.round(bounty);
  if (Number.isFinite(shutdown) && shutdown > 0) out.shutdown = Math.round(shutdown);
  return out;
}

export function trimTimeline(raw) {
  const info = raw?.info;
  if (!info || !Array.isArray(info.frames) || info.frames.length === 0) return null;
  const who = id => (Number.isInteger(id) && id >= 1 && id <= 10 ? id - 1 : -1);
  const seconds = ms => Math.round((ms ?? 0) / 1000);
  const frames = info.frames.map(f => ({
    t: seconds(f.timestamp),
    p: Array.from({ length: 10 }, (_, i) => {
      const pf = f.participantFrames?.[String(i + 1)];
      return pf
        ? [pf.totalGold ?? 0, (pf.minionsKilled ?? 0) + (pf.jungleMinionsKilled ?? 0), pf.xp ?? 0, pf.level ?? 1, pf.position?.x ?? 0, pf.position?.y ?? 0,
           pf.jungleMinionsKilled ?? 0, pf.currentGold ?? 0]
        : [0, 0, 0, 1, 0, 0, 0, 0];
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
        case "CHAMPION_KILL": events.push({ t, k: "kill", p: who(e.killerId), victim: who(e.victimId), assists: (e.assistingParticipantIds ?? []).map(who), x: e.position?.x ?? 0, y: e.position?.y ?? 0,
          ...gold(e.bounty, e.shutdownBounty) }); break;
        case "WARD_PLACED": if (WARDS[e.wardType]) events.push({ t, k: "ward", p: who(e.creatorId), ward: WARDS[e.wardType] }); break;
        case "WARD_KILL": if (WARDS[e.wardType]) events.push({ t, k: "unward", p: who(e.killerId), ward: WARDS[e.wardType] }); break;
        case "ITEM_DESTROYED": if (QUEST_ITEMS.has(e.itemId)) events.push({ t, k: "gone", p: who(e.participantId), item: e.itemId }); break;
        case "ELITE_MONSTER_KILL": events.push({ t, k: "monster", p: who(e.killerId), team: e.killerTeamId ?? 0, monster: e.monsterType ?? "", sub: e.monsterSubType ?? null,
          assists: (e.assistingParticipantIds ?? []).map(who), x: e.position?.x ?? 0, y: e.position?.y ?? 0, ...gold(e.bounty) }); break;
        case "LEVEL_UP": if ([6, 11, 16].includes(e.level)) events.push({ t, k: "level", p: who(e.participantId), level: e.level }); break;
        case "BUILDING_KILL": events.push({ t, k: "building", team: e.teamId ?? 0, building: e.buildingType ?? "", lane: e.laneType ?? null,
          ...(who(e.killerId) >= 0 ? { p: who(e.killerId), assists: (e.assistingParticipantIds ?? []).map(who) } : {}), ...gold(e.bounty) }); break;
        case "TURRET_PLATE_DESTROYED": events.push({ t, k: "plate", p: who(e.killerId), team: e.teamId ?? 0, lane: e.laneType ?? null }); break;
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

/** Takes removed players out of games about to be stored, and out of Riot's whole response (riot_removed is small: one read). */
async function redactRemoved(db, games, raws = new Map()) {
  const { results } = await db.prepare("SELECT puuid_hash AS h FROM riot_removed").all();
  if (results.length === 0) return;
  const removed = new Set(results.map(r => r.h));
  for (const game of games) {
    const gone = [];
    game.players = await Promise.all(game.players.map(async p => {
      if (!p.puuid) return p;
      const hash = await puuidHash(p.puuid);
      if (!removed.has(hash)) return p;
      gone.push(p.puuid);
      return redact(p, hash);
    }));
    if (gone.length > 0 && raws.has(game.id)) redactRaw(raws.get(game.id), gone);
  }
}

/** The asking player's own entry, if they were removed: their PUUID back in this reply only (never stored). */
async function restoreSelf(games, self) {
  if (!self || !games.some(g => g.players.some(p => p.removed))) return games;
  const hash = await puuidHash(self);
  return games.map(g => g.players.some(p => p.removed && p.ph === hash)
    ? { ...g, players: g.players.map(p => (p.removed && p.ph === hash ? { ...p, puuid: self } : p)) }
    : g);
}

/**
 * The rest of a player's line: multikills, firsts, vision, objectives, damage kinds, and a few of Riot's "challenges"
 * (format 2); support and vision figures (format 3); ARAM's snowball (Mark) hits and poro explosions (format 4); jungle
 * figures (format 5): camps on each side, jungle CS at 10, buffs and objectives stolen, scuttles, epic monsters.
 */
function playerStats(p) {
  const c = p.challenges ?? {};
  const n = v => (typeof v === "number" && Number.isFinite(v) ? v : 0);
  const i = v => Math.round(n(v));
  return {
    doubleKills: n(p.doubleKills), tripleKills: n(p.tripleKills), quadraKills: n(p.quadraKills), pentaKills: n(p.pentaKills),
    largestMultiKill: n(p.largestMultiKill), largestKillingSpree: n(p.largestKillingSpree),
    firstBlood: !!p.firstBloodKill, firstBloodAssist: !!p.firstBloodAssist, firstTower: !!(p.firstTowerKill || p.firstTowerAssist),
    wardsPlaced: n(p.wardsPlaced), wardsKilled: n(p.wardsKilled), controlWards: n(p.visionWardsBoughtInGame),
    timeDead: n(p.totalTimeSpentDead), objectiveDamage: n(p.damageDealtToObjectives), turretDamage: n(p.damageDealtToBuildings),
    turrets: n(p.turretKills), dragons: n(p.dragonKills), barons: n(p.baronKills), stolen: n(p.objectivesStolen),
    heal: n(p.totalHeal), shield: n(p.totalDamageShieldedOnTeammates), cc: n(p.timeCCingOthers), mitigated: n(p.damageSelfMitigated),
    physical: n(p.physicalDamageDealtToChampions), magic: n(p.magicDamageDealtToChampions), trueDamage: n(p.trueDamageDealtToChampions),
    laneCs: n(p.totalMinionsKilled), jungleCs: n(p.neutralMinionsKilled), goldSpent: n(p.goldSpent), xp: n(p.champExperience),
    killParticipation: n(c.killParticipation), damageShare: n(c.teamDamagePercentage), soloKills: n(c.soloKills),
    csAt10: n(c.laneMinionsFirst10Minutes), maxCsLead: n(c.maxCsAdvantageOnLaneOpponent), laneLead: n(c.earlyLaningPhaseGoldExpAdvantage),
    skillshotsHit: n(c.skillshotsHit), skillshotsDodged: n(c.skillshotsDodged),
    // Format 3: support and vision.
    controlWardsPlaced: n(p.detectorWardsPlaced), healOnTeammates: n(p.totalHealsOnTeammates), saves: n(c.saveAllyFromDeath),
    questInTime: !!c.completeSupportQuestInTime, visionPerMinute: n(c.visionScorePerMinute),
    visionAdvantage: n(c.visionScoreAdvantageLaneOpponent), controlCoverage: n(c.controlWardTimeCoverageInRiverOrEnemyHalf),
    wardTakedowns: n(c.wardTakedowns), immobilizations: n(c.enemyChampionImmobilizations), healShield: n(c.effectiveHealAndShielding),
    // Format 4: ARAM.
    snowballs: n(c.snowballsHit), poros: n(c.poroExplosions),
    // Format 5: jungle (whole numbers: Riot gives some challenges with decimals).
    allyJungle: i(p.totalAllyJungleMinionsKilled), enemyJungle: i(p.totalEnemyJungleMinionsKilled), jungleCsAt10: i(c.jungleCsBefore10Minutes),
    buffsStolen: i(c.buffsStolen), scuttles: i(c.scuttleCrabKills), firstScuttles: i(c.initialCrabCount), epicSteals: i(c.epicMonsterSteals),
    epicOnSpawn: i(c.epicMonsterKillsWithin30SecondsOfSpawn), earlyGankKills: i(c.killsOnLanersEarlyJungleAsJungler),
    dragonTakedowns: i(c.dragonTakedowns), heraldTakedowns: i(c.riftHeraldTakedowns), baronTakedowns: i(c.baronTakedowns), grubs: i(c.voidMonsterKill),
  };
}

/** Riot's whole response, gzipped and base64-encoded, for the raw column. */
export async function pack(value) {
  const stream = new Blob([JSON.stringify(value)]).stream().pipeThrough(new CompressionStream("gzip"));
  const bytes = new Uint8Array(await new Response(stream).arrayBuffer());
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(binary);
}

export async function unpack(text) {
  const bytes = Uint8Array.from(atob(text), ch => ch.charCodeAt(0));
  const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip"));
  return JSON.parse(await new Response(stream).text());
}

/** Takes players out of Riot's whole response (a match or a timeline): PUUIDs, Riot IDs, summoner names and ids. */
export function redactRaw(raw, puuids) {
  const gone = new Set(puuids);
  if (Array.isArray(raw?.metadata?.participants)) raw.metadata.participants = raw.metadata.participants.map(p => (gone.has(p) ? "" : p));
  for (const p of raw?.info?.participants ?? []) {
    if (!gone.has(p.puuid)) continue;
    p.puuid = "";
    for (const key of ["riotIdGameName", "riotIdName", "riotIdTagline", "summonerName", "summonerId", "profileIcon", "summonerLevel"]) if (key in p) delete p[key];
    p.removed = true;
  }
  return raw;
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
  const route = { "/v1/riot/account": account, "/v1/riot/match-ids": matchIds, "/v1/riot/matches": matches, "/v1/riot/profile": profile, "/v1/riot/ranks": ranks, "/v1/riot/timeline": timeline }[path];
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
  const { results } = await env.DB.prepare(`SELECT id, data, raw FROM riot_matches WHERE id IN (${placeholders}) AND raw IS NOT NULL`).bind(...ids).all();
  const found = new Map();
  const retrimmed = [];
  for (const row of results) {
    const kept = JSON.parse(row.data);
    if (kept.v === MATCH_VERSION) { found.set(row.id, kept); continue; }
    if (kept.v < 2) continue;
    // Kept in an older format beside Riot's whole answer: trimmed again from it (no new call to Riot). Players taken out
    // at their request stay out: the whole answer was scrubbed too, and their hash is carried over.
    const again = trimMatch(await unpack(row.raw));
    if (!again) continue;
    again.id = row.id;
    again.players = again.players.map((p, i) => (kept.players[i]?.removed ? redact(p, kept.players[i].ph) : p));
    found.set(row.id, again);
    retrimmed.push(env.DB.prepare("UPDATE riot_matches SET data = ?1 WHERE id = ?2").bind(JSON.stringify(again), row.id));
  }
  if (retrimmed.length > 0) await env.DB.batch(retrimmed);
  const fresh = [], pending = [], raws = new Map();
  let retryAfter = null;
  for (const id of ids.filter(id => !found.has(id))) {
    if (retryAfter !== null) { pending.push(id); continue; }
    try {
      const raw = await riot(env, PLATFORMS[platform], `/lol/match/v5/matches/${id}`);
      const trimmed = trimMatch(raw);
      if (trimmed) { found.set(id, trimmed); fresh.push(trimmed); raws.set(trimmed.id, raw); }
    } catch (e) {
      if (!(e instanceof RiotError) || e.status !== 429) throw e;
      retryAfter = e.retryAfter;
      pending.push(id);
    }
  }
  if (fresh.length > 0) await redactRemoved(env.DB, fresh, raws);
  // A few statements for all of them: D1 takes at most 100 bound values per statement (7 a game), and a Worker gets
  // few D1 queries per request on the free plan.
  for (let i = 0; i < fresh.length; i += ROWS_PER_INSERT) {
    const rows = fresh.slice(i, i + ROWS_PER_INSERT);
    const values = rows.map((_, r) => `(${Array.from({ length: 8 }, (_, c) => `?${r * 8 + c + 1}`).join(", ")})`).join(", ");
    const packed = await Promise.all(rows.map(m => pack(raws.get(m.id))));
    // A row in the old format is replaced; one stored meanwhile by another request is left as it is.
    await env.DB.prepare(`INSERT INTO riot_matches (id, platform, queue, patch, started_at, data, raw, fetched_at) VALUES ${values}
      ON CONFLICT (id) DO UPDATE SET data = excluded.data, raw = excluded.raw, fetched_at = excluded.fetched_at WHERE riot_matches.raw IS NULL`)
      .bind(...rows.flatMap((m, r) => [m.id, m.platform || platform, m.queue, m.patch, m.start ?? 0, JSON.stringify(m), packed[r], now])).run();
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

/**
 * Each player's ranked entries now (Solo/Duo and Flex): an opened game's scoreboard and a player's quick details. Never
 * stored. Riot's rate limit reached: the players not asked yet come back as "pending" with Riot's retry time.
 */
async function ranks(body, platform, env) {
  const puuids = Array.isArray(body.puuids) ? [...new Set(body.puuids)] : [];
  if (puuids.length === 0 || puuids.length > MAX_RANKS || puuids.some(p => typeof p !== "string" || !PUUID.test(p)))
    return reply({ error: `Ask for 1 to ${MAX_RANKS} players.` }, 400);
  const answers = await Promise.allSettled(puuids.map(p => riot(env, platform, `/lol/league/v4/entries/by-puuid/${p}`)));
  const players = {}, pending = [];
  let retryAfter = null;
  answers.forEach((a, i) => {
    if (a.status === "fulfilled") { players[puuids[i]] = (a.value ?? []).map(rankEntry); return; }
    if (!(a.reason instanceof RiotError) || a.reason.status !== 429) throw a.reason;
    retryAfter = Math.max(retryAfter ?? 0, a.reason.retryAfter ?? 10);
    pending.push(puuids[i]);
  });
  // Nobody answered: as any other Riot refusal.
  if (pending.length === puuids.length) throw new RiotError(429, retryAfter);
  return reply({ players, pending, ...(retryAfter !== null ? { retryAfter } : {}) });
}

const rankEntry = r => ({
  queue: r.queueType, tier: r.tier, division: r.rank, lp: r.leaguePoints, wins: r.wins, losses: r.losses,
  hotStreak: !!r.hotStreak, veteran: !!r.veteran, freshBlood: !!r.freshBlood, inactive: !!r.inactive,
});

async function timeline(body, platform, env, now) {
  const id = typeof body.id === "string" ? body.id : "";
  if (MATCH_ID.exec(id)?.[1] !== platform.toUpperCase()) return reply({ error: "Ask for a match id of this region." }, 400);
  const row = await env.DB.prepare("SELECT data, raw FROM riot_timelines WHERE id = ?1").bind(id).first();
  if (row) {
    const kept = JSON.parse(row.data);
    if (kept.v >= TIMELINE_VERSION) return reply({ timeline: kept });
    // Kept in an older version: trimmed again from Riot's whole answer, kept beside it (no new call to Riot).
    if (row.raw) {
      const again = trimTimeline(await unpack(row.raw));
      if (again) {
        again.id = id;
        await env.DB.prepare("UPDATE riot_timelines SET data = ?1 WHERE id = ?2").bind(JSON.stringify(again), id).run();
        return reply({ timeline: again });
      }
    }
  }
  const raw = await riot(env, PLATFORMS[platform], `/lol/match/v5/matches/${id}/timeline`);
  const trimmed = trimTimeline(raw);
  if (!trimmed) return reply({ error: "Riot has no timeline for this game.", code: "not_found" }, 404);
  trimmed.id = id;
  // Its participants list has PUUIDs: removed players are taken out.
  const { results } = await env.DB.prepare("SELECT puuid_hash AS h FROM riot_removed").all();
  if (results.length > 0) {
    const removed = new Set(results.map(r => r.h));
    const puuids = [...(raw.metadata?.participants ?? []), ...(raw.info?.participants ?? []).map(p => p.puuid)].filter(Boolean);
    const gone = [];
    for (const p of new Set(puuids)) if (removed.has(await puuidHash(p))) gone.push(p);
    if (gone.length > 0) redactRaw(raw, gone);
  }
  await env.DB.prepare("INSERT INTO riot_timelines (id, data, raw, fetched_at) VALUES (?1, ?2, ?3, ?4) ON CONFLICT (id) DO UPDATE SET data = excluded.data, raw = excluded.raw, fetched_at = excluded.fetched_at")
    .bind(id, JSON.stringify(trimmed), await pack(raw), now).run();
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
  const { results } = await env.DB.prepare("SELECT id, data, raw FROM riot_matches WHERE instr(data, ?1) > 0").bind(`"${puuid}"`).all();
  const updates = [];
  for (const row of results) {
    const game = JSON.parse(row.data);
    if (!game.players.some(p => p.puuid === puuid)) continue;
    game.players = game.players.map(p => (p.puuid === puuid ? redact(p, hash) : p));
    const raw = row.raw ? await pack(redactRaw(await unpack(row.raw), [puuid])) : null;
    updates.push(env.DB.prepare("UPDATE riot_matches SET data = ?1, raw = ?2 WHERE id = ?3").bind(JSON.stringify(game), raw, row.id));
    // The game's timeline, if anyone opened it: its raw copy lists PUUIDs (the trimmed one doesn't).
    const timeline = await env.DB.prepare("SELECT raw FROM riot_timelines WHERE id = ?1").bind(row.id).first();
    if (timeline?.raw) updates.push(env.DB.prepare("UPDATE riot_timelines SET raw = ?1 WHERE id = ?2").bind(await pack(redactRaw(await unpack(timeline.raw), [puuid])), row.id));
  }
  for (let i = 0; i < updates.length; i += UPDATES_PER_BATCH) await env.DB.batch(updates.slice(i, i + UPDATES_PER_BATCH));
  return reply({ games: updates.length });
}
