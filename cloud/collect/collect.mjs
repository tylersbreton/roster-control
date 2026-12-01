// Nightly OP.GG collector (run by .github/workflows/meta-stats.yml).
//
// 1. Lists every champion and every role OP.GG has ranked data for.
// 2. For each champion and role, fetches Emerald+ win rate, pick/ban rate and tier (champion analysis), and the
//    champion's win rate against every opponent OP.GG has lane data for (the lane matchup guide's full counter list;
//    the analysis only lists 3 strong and 3 weak matchups, used when the guide has no list for the role).
// 3. Writes an SQL file of upserts for the Cloudflare D1 database, keyed by the New York date: running it again the
//    same day updates that day's rows instead of adding new ones.
//
// Usage: node collect.mjs --out stats.sql [--day 2026-11-30] [--limit 5]
import { writeFileSync } from "node:fs";
import { pathToFileURL } from "node:url";
import { OpggClient } from "./opgg.mjs";

export const TIER = "emerald_plus";
/** Days kept in D1 (the app shows the last 30). */
export const RETENTION_DAYS = 400;
export const POSITIONS = { top: "TOP", jungle: "JUNGLE", mid: "MIDDLE", adc: "BOTTOM", support: "SUPPORT" };
const CONCURRENCY = 4;

const ANALYSIS_FIELDS = [
  "data.summary.positions[].name",
  "data.summary.positions[].stats.{ban_rate,kda,pick_rate,play,role_rate,win_rate}",
  "data.summary.positions[].stats.tier_data.{rank,tier}",
  "data.summary.positions[].roles[].stats.{play,win}",
  "data.summary.positions[].counters[].{champion_id,play,win}",
  "data.strong_counters[].{champion_id,play,win}",
  "data.weak_counters[].{champion_id,play,win}",
  "data.trends.win.{version}",
];

/** The calendar date in New York (the job runs at midnight Eastern). */
export function newYorkDay(date) {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "America/New_York", year: "numeric", month: "2-digit", day: "2-digit" }).format(date);
}

/** OP.GG's champion list → lookups by display name and numeric id (Data Dragon ids such as "MonkeyKing"). */
export function championLookup(list) {
  const byName = new Map(), byNumber = new Map(), nameOf = new Map();
  for (const c of list?.data?.champions ?? []) {
    if (!c.key || c.key.startsWith("Jade_") || c.champion_id >= 60000) continue; // special game mode copies
    byName.set(c.name, c.key);
    byNumber.set(c.champion_id, c.key);
    nameOf.set(c.key, c.name);
  }
  return { byName, byNumber, nameOf };
}

/**
 * The name the lane matchup guide wants: the display name in UPPER_SNAKE_CASE without apostrophes or dots
 * ("Dr. Mundo" → DR_MUNDO, "Bel'Veth" → BELVETH, "Nunu & Willump" → NUNU_WILLUMP, "Wukong" → WUKONG). The champion
 * analysis also accepts the Data Dragon id, the guide doesn't (MONKEYKING is rejected).
 */
export function guideName(displayName) {
  return displayName.toUpperCase().replace(/['.]/g, "").replace(/&/g, " ").trim().split(/\s+/).join("_");
}

/**
 * The guide's full matchup list, or null when it has none for the role. For a role OP.GG has no lane data for, the
 * guide quietly answers with the champion's main role, so the list is only used when the role is in its summary.
 */
export function guideCounters(pair, guide) {
  const data = guide?.data;
  const want = pair.opggPosition.toUpperCase();
  if (!Array.isArray(data?.counters) || data.counters.length === 0) return null;
  if (!(data.summary?.positions ?? []).some(p => p.name === want)) return null;
  return data.counters;
}

/** Lane meta (all roles) → [{ champion, opggPosition, position }], skipping names OP.GG's champion list doesn't know. */
export function championRoles(meta, lookup, warn = () => {}) {
  const pairs = [];
  for (const [opggPosition, position] of Object.entries(POSITIONS)) {
    for (const row of meta?.data?.positions?.[opggPosition] ?? []) {
      const champion = lookup.byName.get(row.champion);
      if (!champion) { warn(`Unknown champion name "${row.champion}"`); continue; }
      pairs.push({ champion, opggPosition, position });
    }
  }
  return pairs;
}

/**
 * One champion analysis (+ the guide's full matchup list when there is one) → a stats row and its matchups, or null
 * when OP.GG has no data for the role.
 */
export function toRows(pair, analysis, lookup, guide = null) {
  const data = analysis?.data ?? {};
  const want = pair.opggPosition.toUpperCase();
  const position = (data.summary?.positions ?? []).find(p => p.name === want) ?? data.summary?.positions?.[0];
  const stats = position?.stats;
  if (!stats || !(stats.play > 0)) return null;

  // Rates come rounded to 2 decimals; the per-class split has exact games and wins.
  const roles = (position.roles ?? []).map(r => r.stats).filter(s => s?.play > 0);
  const played = roles.reduce((n, s) => n + s.play, 0);
  const won = roles.reduce((n, s) => n + (s.win ?? 0), 0);
  const winRate = played > 0 ? won / played : stats.win_rate;

  const seen = new Set();
  const matchups = [];
  const full = guideCounters(pair, guide);
  let counters = full ?? [...(data.strong_counters ?? []), ...(data.weak_counters ?? [])];
  if (counters.length === 0) counters = position.counters ?? [];
  for (const c of counters) {
    const opponent = lookup.byNumber.get(c.champion_id);
    if (!opponent || seen.has(opponent) || !(c.play > 0)) continue;
    seen.add(opponent);
    matchups.push({ opponent, games: c.play, wins: c.win ?? 0 });
  }

  return {
    stat: {
      champion: pair.champion, position: pair.position, games: stats.play, winRate,
      pickRate: stats.pick_rate ?? null, banRate: stats.ban_rate ?? null, roleRate: stats.role_rate ?? null, kda: stats.kda ?? null,
      opTier: stats.tier_data?.tier ?? null, opRank: stats.tier_data?.rank ?? null,
      patch: data.trends?.win?.version ?? null,
    },
    matchups,
    allMatchups: full !== null,
  };
}

const sql = v => v === null || v === undefined || (typeof v === "number" && !Number.isFinite(v)) ? "NULL"
  : typeof v === "number" ? String(Math.round(v * 1e6) / 1e6)
  : `'${String(v).replaceAll("'", "''")}'`;

/**
 * Upserts for one day: running it again the same day updates the rows. Opponents that dropped out of a champion's list
 * are deleted; days older than RETENTION_DAYS are removed. One multi-row statement per champion and role keeps the
 * file small (D1 allows 100 KB per statement).
 */
export function toSql(day, tier, updatedAt, results) {
  const out = [];
  for (const { stat, matchups } of results) {
    const key = [day, tier, stat.champion, stat.position].map(sql).join(", ");
    out.push(
      `INSERT INTO champion_stats (day, tier, champion, position, patch, games, win_rate, pick_rate, ban_rate, role_rate, kda, op_tier, op_rank, updated_at) ` +
      `VALUES (${key}, ${[stat.patch, stat.games, stat.winRate, stat.pickRate, stat.banRate, stat.roleRate, stat.kda, stat.opTier, stat.opRank, updatedAt].map(sql).join(", ")}) ` +
      `ON CONFLICT (day, tier, champion, position) DO UPDATE SET patch = excluded.patch, games = excluded.games, win_rate = excluded.win_rate, ` +
      `pick_rate = excluded.pick_rate, ban_rate = excluded.ban_rate, role_rate = excluded.role_rate, kda = excluded.kda, ` +
      `op_tier = excluded.op_tier, op_rank = excluded.op_rank, updated_at = excluded.updated_at;`);
    const where = `day = ${sql(day)} AND tier = ${sql(tier)} AND champion = ${sql(stat.champion)} AND position = ${sql(stat.position)}`;
    out.push(matchups.length === 0
      ? `DELETE FROM matchups WHERE ${where};`
      : `DELETE FROM matchups WHERE ${where} AND opponent NOT IN (${matchups.map(m => sql(m.opponent)).join(", ")});`);
    if (matchups.length > 0)
      out.push(`INSERT INTO matchups (day, tier, champion, position, opponent, games, wins, updated_at) VALUES ` +
        matchups.map(m => `(${key}, ${[m.opponent, m.games, m.wins, updatedAt].map(sql).join(", ")})`).join(", ") +
        ` ON CONFLICT (day, tier, champion, position, opponent) DO UPDATE SET games = excluded.games, wins = excluded.wins, updated_at = excluded.updated_at;`);
  }
  const cutoff = `date(${sql(day)}, '-${RETENTION_DAYS} days')`;
  out.push(`DELETE FROM matchups WHERE day < ${cutoff};`, `DELETE FROM champion_stats WHERE day < ${cutoff};`);
  return out.join("\n") + "\n";
}

async function mapLimit(items, limit, fn) {
  const results = new Array(items.length);
  let next = 0;
  await Promise.all(Array.from({ length: Math.min(limit, items.length) }, async () => {
    while (next < items.length) { const i = next++; results[i] = await fn(items[i], i); }
  }));
  return results;
}

export async function collect({ client = new OpggClient(), day = newYorkDay(new Date()), limit = Infinity, log = console.log, warn = console.warn } = {}) {
  await client.connect();
  const lookup = championLookup(await client.call("lol_list_champions", { desired_output_fields: ["data.champions[].{champion_id,key,name}"] }));
  const meta = await client.call("lol_list_lane_meta_champions", {
    position: "all",
    desired_output_fields: Object.keys(POSITIONS).map(p => `data.positions.${p}[].{champion,play}`),
  });
  const pairs = championRoles(meta, lookup, warn).slice(0, limit);
  log(`${day}: ${lookup.byNumber.size} champions, ${pairs.length} champion roles`);

  const failures = [];
  const results = (await mapLimit(pairs, CONCURRENCY, async pair => {
    let analysis;
    try {
      analysis = await client.call("lol_get_champion_analysis", {
        champion: pair.champion.toUpperCase(), position: pair.opggPosition, game_mode: "ranked", tier: TIER, desired_output_fields: ANALYSIS_FIELDS,
      });
    } catch (e) {
      failures.push(`${pair.champion} ${pair.position}: ${e.message}`);
      return null;
    }
    // Every opponent: the guide's counter list doesn't depend on the opponent asked about, and asking about the
    // champion itself keeps the answer small (no opponent-specific builds).
    let guide = null;
    const name = guideName(lookup.nameOf.get(pair.champion) ?? pair.champion);
    try {
      guide = await client.call("lol_get_lane_matchup_guide", { my_champion: name, opponent_champion: name, position: pair.opggPosition });
    } catch (e) {
      warn(`${pair.champion} ${pair.position}: no full matchup list (${e.message})`);
    }
    return toRows(pair, analysis, lookup, guide);
  })).filter(Boolean);
  return { day, pairs: pairs.length, results, failures };
}

async function main() {
  const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]]] : a), []));
  if (!args.out) throw new Error("Usage: node collect.mjs --out stats.sql [--day YYYY-MM-DD] [--limit N]");
  if (args.day && !/^\d{4}-\d{2}-\d{2}$/.test(args.day)) throw new Error("--day must be YYYY-MM-DD");
  const { day, pairs, results, failures } = await collect({ day: args.day, limit: args.limit ? Number(args.limit) : Infinity });
  for (const f of failures.slice(0, 20)) console.log(`::warning::${f}`);
  const full = results.filter(r => r.allMatchups).length;
  const matchups = results.reduce((n, r) => n + r.matchups.length, 0);
  console.log(`Collected ${results.length} of ${pairs} champion roles (${failures.length} failed, ${pairs - results.length - failures.length} without data)`);
  console.log(`${matchups} matchups; every opponent for ${full} champion roles, OP.GG's top 3 + 3 for the other ${results.length - full}`);
  if (results.length === 0 || failures.length > pairs * 0.25) throw new Error("Too many OP.GG requests failed; nothing was written.");
  writeFileSync(args.out, toSql(day, TIER, new Date().toISOString(), results));
  console.log(`Wrote ${args.out}`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  main().catch(e => { console.error(`::error::${e.message}`); process.exit(1); });
