// Keeps the dashboard inside a small share of Cloudflare's free daily allowances, so it can never use up what the
// app needs (on the free plan a used-up allowance makes Cloudflare refuse requests until 00:00 UTC; on a paid plan
// these caps are far below what's included, so nothing is billed either).
//
//   ae.queries      Analytics Engine SQL queries      free: 10,000 a day; nothing else reads them
//   d1.rows_read    D1 rows read (scanned)            free: 5,000,000 a day, shared with the app's Worker
//   d1.rows_written D1 rows written                   free: 100,000 a day, shared with the app's Worker
//   requests        the dashboard's API requests      free: 100,000 Workers requests a day, shared with the app
//
// Every query is counted where it happens (D1 reports rows read and written with each answer) and added to the
// day's totals in D1 (admin_usage) every couple of minutes. Answers are kept and reused for a while (longer as the
// day's share runs down); a refresh that would go over what may be used by now isn't run at all: the last answer is
// shown with its time instead. "By now": a quarter of the day's cap at once, the rest spread evenly over the day.

export const LIMITS = {
  "ae.queries": { limit: 7_000, free: 10_000, label: "Analytics Engine queries" },
  "d1.rows_read": { limit: 1_000_000, free: 5_000_000, label: "Database rows read" },
  "d1.rows_written": { limit: 10_000, free: 100_000, label: "Database rows written" },
  requests: { limit: 15_000, free: 100_000, label: "API requests" },
};

const DAY_MS = 86_400_000;
const SYNC_MS = 120_000;
export const utcDay = now => new Date(now).toISOString().slice(0, 10);

/** What may be used of a meter by this time of the (UTC) day: a quarter of the cap at once, the rest spread out. */
export const allowance = (meter, now) => Math.floor(LIMITS[meter].limit * Math.min(1, 0.25 + (now % DAY_MS) / DAY_MS));

const UPSERT = `INSERT INTO admin_usage (day, meter, used) VALUES (?1, ?2, ?3)
                ON CONFLICT (day, meter) DO UPDATE SET used = used + excluded.used`;

/** One per server (isolate): the day's totals as of the last sync, plus what's been used here since. */
export class Budget {
  constructor() { this.day = null; this.totals = {}; this.pending = {}; this.synced = 0; }

  used(meter) { return (this.totals[meter] ?? 0) + (this.pending[meter] ?? 0); }

  spend(meter, n) { if (n > 0) this.pending[meter] = (this.pending[meter] ?? 0) + n; }

  /** How much of what may be used by now has been: 0 is none, 1 is all of it. */
  pressure(meter, now) { return this.used(meter) / Math.max(1, allowance(meter, now)); }

  /** Whether spending these amounts ({meter: n}) stays within what may be used by now. */
  canSpend(cost, now) { return Object.entries(cost ?? {}).every(([m, n]) => !LIMITS[m] || this.used(m) + n <= allowance(m, now)); }

  /** How much longer than usual to keep answers: 1 while there's plenty, up to 10 as the share runs down. */
  slowdown(meters, now) {
    const p = Math.max(0, ...meters.map(m => this.pressure(m, now)));
    return p < 0.5 ? 1 : p < 0.8 ? 3 : 10;
  }

  /** Adds what was used here to the day's totals in D1 and reads them back (at most every two minutes unless forced). */
  async sync(db, now, force = false) {
    const day = utcDay(now);
    if (!force && this.day === day && now - this.synced < SYNC_MS) return;
    const flush = Object.entries(this.pending).filter(([, n]) => n > 0);
    const flushDay = this.day ?? day;
    this.pending = {};
    const statements = flush.map(([m, n]) => db.prepare(UPSERT).bind(flushDay, m, n));
    statements.push(db.prepare(`SELECT meter, used FROM admin_usage WHERE day = ?1`).bind(day));
    let results;
    try {
      results = await db.batch(statements);
    } catch (e) {
      for (const [m, n] of flush) this.spend(m, n);
      throw e;
    }
    this.day = day;
    this.totals = Object.fromEntries((results.at(-1).results ?? []).map(r => [r.meter, Number(r.used) || 0]));
    this.synced = now;
    for (const r of results) {
      this.spend("d1.rows_read", r.meta?.rows_read ?? 0);
      this.spend("d1.rows_written", r.meta?.rows_written ?? 0);
    }
  }

  report(now) {
    return {
      day: utcDay(now),
      resets: new Date(Math.floor(now / DAY_MS) * DAY_MS + DAY_MS).toISOString(),
      pace: this.slowdown(["ae.queries", "requests"], now),
      meters: Object.fromEntries(Object.entries(LIMITS).map(([m, l]) => [m, { label: l.label, used: this.used(m), limit: l.limit, allowedNow: allowance(m, now), free: l.free }])),
    };
  }
}

/**
 * D1 that counts what each query reads and writes, into the budget and into tally (this answer's own cost).
 * first() runs all(), since only all() and run() report rows read.
 */
export function meteredDb(db, budget, tally) {
  const count = meta => {
    for (const [meter, n] of [["d1.rows_read", meta?.rows_read ?? 0], ["d1.rows_written", meta?.rows_written ?? 0]]) {
      budget.spend(meter, n);
      if (n) tally[meter] = (tally[meter] ?? 0) + n;
    }
  };
  const wrap = stmt => ({
    bind: (...args) => wrap(stmt.bind(...args)),
    all: async () => { const r = await stmt.all(); count(r.meta); return r; },
    first: async column => {
      const r = await stmt.all();
      count(r.meta);
      const row = r.results?.[0] ?? null;
      return column ? row?.[column] ?? null : row;
    },
    run: async () => { const r = await stmt.run(); count(r.meta); return r; },
  });
  return { prepare: sql => wrap(db.prepare(sql)) };
}

const memo = new Map();
export const forgetAnswers = () => memo.clear();
/** Drops one reused answer, after a change it would no longer show. */
export const forgetAnswer = key => memo.delete(key);

/**
 * An answer from fn, reused for ttl ms (longer while the day's share runs down: Budget.slowdown). meters: what fn
 * uses; estimate: its cost before it's been measured. persist: kept in D1 too (for answers that are costly to work
 * out). fn gets { db, onQuery } to count with. Returns a part ({ok, data, at} or {ok: false, error}), with held: true
 * when the last answer is shown because a new one would go over what may be used by now.
 */
export async function cached({ db, budget, now }, { key, ttl, meters = [], estimate = {}, persist = false }, fn) {
  let hit = memo.get(key);
  if (!hit && persist) {
    const row = await meteredDb(db, budget, {}).prepare(`SELECT at, body, cost FROM admin_cache WHERE key = ?1`).bind(key).first();
    if (row) memo.set(key, (hit = { at: row.at, data: JSON.parse(row.body), cost: JSON.parse(row.cost) }));
  }
  const iso = t => new Date(t).toISOString();
  if (hit && now - hit.at < ttl * budget.slowdown(meters, now)) return { ok: true, data: hit.data, at: iso(hit.at) };
  if (!budget.canSpend(hit?.cost ?? estimate, now)) {
    const why = "Held to stay within the dashboard's share of Cloudflare's free daily allowance";
    return hit ? { ok: true, data: hit.data, at: iso(hit.at), held: why } : { ok: false, held: why, error: `${why}; it frees up through the day (the day starts at 00:00 UTC).` };
  }
  const tally = {};
  const onQuery = () => { budget.spend("ae.queries", 1); tally["ae.queries"] = (tally["ae.queries"] ?? 0) + 1; };
  let data;
  try {
    data = await fn({ db: meteredDb(db, budget, tally), onQuery });
  } catch (e) {
    return { ok: false, error: String(e?.message ?? e).slice(0, 300) };
  }
  memo.set(key, { at: now, data, cost: tally });
  if (persist) {
    await meteredDb(db, budget, {}).prepare(`INSERT INTO admin_cache (key, at, body, cost) VALUES (?1, ?2, ?3, ?4)
      ON CONFLICT (key) DO UPDATE SET at = excluded.at, body = excluded.body, cost = excluded.cost`)
      .bind(key, now, JSON.stringify(data), JSON.stringify(tally)).run().catch(() => {});
  }
  return { ok: true, data, at: iso(now) };
}
