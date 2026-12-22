// The Data tab: lists what the database holds, kind by kind, and removes it when the admin asks.
//
//   list(db, kind, {q, region, order, page})   a page of rows (50), newest first by default, and how many match
//   count(db, kind, pick)                      how many rows a removal would take, and how many from related tables
//   remove(db, kind, pick, {expect, admin})    removes them (only if there are still exactly `expect`), and logs it
//   log(db)                                    the last 100 removals
//
// A pick is {ids: [...]} (rows picked from the list, 100 at most), {matching: true, q, region} (everything the search
// finds), {days: n} (older than n days) or {all: true}. Removing a game takes its timeline with it, an error kind its
// days, a gallery build its reports. The players removed at their request (riot_removed) aren't here on purpose:
// removing one would put their Riot ID back into games stored later.
//
// Every value from the page is checked (kinds, orders and regions against fixed lists, ids against each kind's shape)
// or bound as a parameter, never put into SQL. The log keeps the kind, how rows were picked and how many: never the
// ids, emails or search words.

export const PAGE = 50;
export const MAX_IDS = 100;
const DAY_MS = 86_400_000;

const like = s => s.replace(/[\\%_]/g, c => `\\${c}`);
const contains = q => `%${like(q)}%`;
const startsWith = q => `${like(q)}%`;

/**
 * Each kind: its table and key, the columns the page shows, what a search looks in, the orders offered, the column
 * "older than" goes by, related rows removed with it, and how many index entries each row has (for the write estimate).
 */
export const KINDS = {
  sync: {
    label: "Synced copies", table: "sync_spaces", key: "id", idShape: /^[0-9a-f]{32}$/, indexes: 1,
    columns: "id, version, size, created_at AS createdAt, updated_at AS updatedAt, seen_at AS seenAt",
    search: q => [`id LIKE ? ESCAPE '\\'`, [startsWith(q.toLowerCase())]],
    orders: { recent: "seen_at DESC", oldest: "seen_at ASC", largest: "size DESC" }, age: "seen_at",
  },
  shares: {
    label: "Share codes", table: "shares", key: "id", idShape: /^[0-9a-f]{64}$/, indexes: 1,
    columns: "id, LENGTH(data) AS size, created_at AS createdAt, expires_at AS expiresAt",
    search: q => [`id LIKE ? ESCAPE '\\'`, [startsWith(q.toLowerCase())]],
    orders: { recent: "created_at DESC", largest: "LENGTH(data) DESC" }, age: "created_at",
  },
  feedback: {
    label: "Feedback emails", table: "feedback_contacts", key: "issue", idShape: /^[1-9]\d{0,9}$/, indexes: 0,
    columns: "issue AS id, email, created_at AS createdAt",
    search: q => [`(email LIKE ? ESCAPE '\\' OR CAST(issue AS TEXT) = ?)`, [contains(q), q.replace(/^#/, "")]],
    orders: { recent: "created_at DESC", oldest: "created_at ASC" }, age: "created_at",
  },
  appErrors: {
    label: "App error reports", table: "app_errors", key: "fingerprint", idShape: /^[0-9a-f]{20}$/, indexes: 0,
    columns: "fingerprint AS id, type, message, context, count, first_seen AS firstSeen, last_seen AS lastSeen, last_version AS lastVersion, last_platform AS lastPlatform",
    search: q => [`(type LIKE ? ESCAPE '\\' OR message LIKE ? ESCAPE '\\' OR context LIKE ? ESCAPE '\\' OR fingerprint = ?)`, [contains(q), contains(q), contains(q), q]],
    orders: { recent: "last_seen DESC", oldest: "last_seen ASC", most: "count DESC" }, age: "last_seen",
    also: [{ table: "app_error_days", key: "fingerprint", indexes: 0 }],
  },
  workerErrors: {
    label: "Worker errors", table: "worker_errors", key: "fingerprint", idShape: /^[0-9a-f]{20}$/, indexes: 0,
    columns: "fingerprint AS id, kind, message, count, first_seen AS firstSeen, last_seen AS lastSeen",
    search: q => [`(kind LIKE ? ESCAPE '\\' OR message LIKE ? ESCAPE '\\' OR fingerprint = ?)`, [contains(q), contains(q), q]],
    orders: { recent: "last_seen DESC", oldest: "last_seen ASC", most: "count DESC" }, age: "last_seen",
    also: [{ table: "worker_error_days", key: "fingerprint", indexes: 0 }],
  },
  games: {
    label: "Riot games", table: "riot_matches", key: "id", idShape: /^[A-Z0-9]{2,6}_\d{1,15}$/, indexes: 1,
    columns: "id, platform, queue, patch, started_at AS startedAt, fetched_at AS fetchedAt, LENGTH(data) + COALESCE(LENGTH(raw), 0) AS size",
    // A match id, or a player: "Name#TAG" (the trimmed game keeps each player's "name" then "tag"), or a name alone.
    search: q => {
      if (/^[A-Za-z0-9]{2,6}_\d{1,15}$/.test(q)) return ["id = ?", [q.toUpperCase()]];
      const esc = s => like(JSON.stringify(s).slice(1, -1));
      const hash = q.lastIndexOf("#");
      const pattern = hash > 0 ? `%"name":"${esc(q.slice(0, hash))}","tag":"${esc(q.slice(hash + 1))}"%` : `%"name":"${esc(q)}"%`;
      return [`data LIKE ? ESCAPE '\\'`, [pattern]];
    },
    regions: true,
    orders: { recent: "started_at DESC", oldest: "started_at ASC", largest: "LENGTH(data) + COALESCE(LENGTH(raw), 0) DESC" }, age: "started_at",
    also: [{ table: "riot_timelines", key: "id", indexes: 0 }],
  },
  gallery: {
    label: "Shared builds", table: "gallery_builds", key: "id", idShape: /^[a-z0-9]{1,16}$/, indexes: 2,
    columns: "id, champion, role, patch, name, description, nickname, copies, reports, hidden, created_at AS createdAt, updated_at AS updatedAt",
    search: q => [`(name LIKE ? ESCAPE '\\' OR champion LIKE ? ESCAPE '\\' OR nickname LIKE ? ESCAPE '\\' OR description LIKE ? ESCAPE '\\' OR id = ?)`,
      [contains(q), startsWith(q), contains(q), contains(q), q.toLowerCase()]],
    orders: { recent: "updated_at DESC", oldest: "updated_at ASC", copies: "copies DESC", reports: "reports DESC" }, age: "updated_at",
    also: [{ table: "gallery_reports", key: "build_id", indexes: 1 }],
  },
};

const REGION = /^[a-z]{2,4}\d?$/;

function kindOf(name) {
  if (!Object.hasOwn(KINDS, name)) throw new Error("Unknown kind of data.");
  return KINDS[name];
}

/** The WHERE clause (and its parameters) for a pick, or for a list's search and region. */
function where(k, pick, now) {
  const parts = [], args = [];
  if (pick.ids) {
    const ids = [...new Set([pick.ids].flat().map(String))];
    if (ids.length === 0 || ids.length > MAX_IDS) throw new Error(`Pick 1 to ${MAX_IDS} rows.`);
    if (!ids.every(id => k.idShape.test(id))) throw new Error("That isn't one of this list's rows.");
    parts.push(`${k.key} IN (${ids.map(() => "?").join(", ")})`);
    args.push(...ids.map(id => (k.key === "issue" ? Number(id) : id)));
  } else if (pick.days !== undefined) {
    const days = Number(pick.days);
    if (!Number.isInteger(days) || days < 1 || days > 3650) throw new Error("Older than 1 to 3,650 days.");
    parts.push(`${k.age} < ?`);
    args.push(now - days * DAY_MS);
  } else if (pick.matching || pick.list) {
    const q = String(pick.q ?? "").trim().slice(0, 100);
    const region = String(pick.region ?? "");
    if (q) { const [sql, a] = k.search(q); parts.push(sql); args.push(...a); }
    if (region && k.regions) {
      if (!REGION.test(region)) throw new Error("Unknown region.");
      parts.push("platform = ?");
      args.push(region);
    }
    if (pick.matching && parts.length === 0) throw new Error("Search or pick a region first (or remove all of them).");
  } else if (!pick.all) {
    throw new Error("Pick what to remove.");
  }
  return [parts.length ? `WHERE ${parts.join(" AND ")}` : "", args];
}

const rowsOf = async (db, sql, args) => (await db.prepare(sql).bind(...args).all()).results ?? [];
const firstOf = async (db, sql, args) => (await rowsOf(db, sql, args))[0] ?? null;
const num = v => Number(v ?? 0) || 0;

/** A page of one kind's rows, the number matching, and (for games) the regions to pick from. */
export async function list(db, kindName, { q = "", region = "", order = "recent", page = 0 } = {}, now = Date.now()) {
  const k = kindOf(kindName);
  const by = Object.hasOwn(k.orders, order) ? k.orders[order] : Object.values(k.orders)[0];
  const p = Math.max(0, Math.min(10_000, Math.floor(Number(page) || 0)));
  const [w, args] = where(k, { list: true, q, region }, now);
  const [items, total, regions] = await Promise.all([
    rowsOf(db, `SELECT ${k.columns} FROM ${k.table} ${w} ORDER BY ${by}, ${k.key} LIMIT ${PAGE} OFFSET ${p * PAGE}`, args),
    firstOf(db, `SELECT COUNT(*) AS n FROM ${k.table} ${w}`, args),
    k.regions ? rowsOf(db, `SELECT platform AS region, COUNT(*) AS n FROM ${k.table} GROUP BY platform ORDER BY n DESC`, []) : null,
  ]);
  return {
    kind: kindName, page: p, pageSize: PAGE, total: num(total?.n), orders: Object.keys(k.orders),
    items: items.map(r => ("hidden" in r ? { ...r, hidden: num(r.hidden) === 1 } : r)),
    ...(regions ? { regions: regions.map(r => ({ region: r.region, n: num(r.n) })) } : {}),
  };
}

/** How many rows a removal would take: n of the kind itself, related rows from the tables removed with it. */
export async function count(db, kindName, pick, now = Date.now()) {
  const k = kindOf(kindName);
  const [w, args] = where(k, pick, now);
  const n = num((await firstOf(db, `SELECT COUNT(*) AS n FROM ${k.table} ${w}`, args))?.n);
  let related = 0, writes = n * (1 + k.indexes);
  for (const a of k.also ?? []) {
    const m = n === 0 ? 0 : num((await firstOf(db, `SELECT COUNT(*) AS n FROM ${a.table} WHERE ${a.key} IN (SELECT ${k.key} FROM ${k.table} ${w})`, args))?.n);
    related += m;
    writes += m * (1 + a.indexes);
  }
  return { n, related, writes };
}

const scopeOf = pick => (pick.ids ? "picked" : pick.days !== undefined ? `older than ${Number(pick.days)} days` : pick.matching ? "matching a search" : "all");

/**
 * Removes the picked rows, if there are still exactly `expect` of them (what the admin confirmed), and logs it.
 * canWrite(rows): whether the dashboard may write that many rows today (budget.mjs); a removal past it is refused.
 */
export async function remove(db, kindName, pick, { expect, admin = "", now = Date.now(), canWrite = () => true } = {}) {
  const k = kindOf(kindName);
  const { n, related, writes } = await count(db, kindName, pick, now);
  if (n !== Number(expect)) throw Object.assign(new Error(`That now picks ${n.toLocaleString("en-US")}, not ${Number(expect).toLocaleString("en-US")}: look again before removing.`), { status: 409, n });
  if (n === 0) return { removed: 0, related: 0 };
  if (!canWrite(writes)) throw Object.assign(new Error(`Removing ${n.toLocaleString("en-US")} would write about ${writes.toLocaleString("en-US")} rows, more than the dashboard may use today. Remove fewer at a time (a longer "older than"), or wait for 00:00 UTC.`), { status: 429 });
  const [w, args] = where(k, pick, now);
  for (const a of k.also ?? []) await db.prepare(`DELETE FROM ${a.table} WHERE ${a.key} IN (SELECT ${k.key} FROM ${k.table} ${w})`).bind(...args).run();
  const gone = await db.prepare(`DELETE FROM ${k.table} ${w}`).bind(...args).run();
  const removed = num(gone?.meta?.changes ?? n);
  await db.prepare(`INSERT INTO admin_log (at, admin, kind, scope, count) VALUES (?, ?, ?, ?, ?)`).bind(now, String(admin).slice(0, 200), kindName, scopeOf(pick), removed).run();
  // The dashboard's stored counts (kept an hour, in D1 too) would show the old numbers.
  await db.prepare(`DELETE FROM admin_cache WHERE key = 'storage'`).run();
  return { removed, related };
}

/** The last 100 removals, newest first. */
export async function log(db) {
  const rows = await rowsOf(db, `SELECT at, admin, kind, scope, count FROM admin_log ORDER BY at DESC, id DESC LIMIT 100`, []);
  return rows.map(r => ({ ...r, count: num(r.count), label: KINDS[r.kind]?.label ?? r.kind }));
}
