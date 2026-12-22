// Sync between a person's devices: one encrypted copy of their data per "space", replaced whole.
//
//   POST /v1/sync/get     {id, token, version}        → 200 {"version", "data"} ({"version"} alone when it's still `version`), 404 none
//   POST /v1/sync/put     {id, token, version, data, lock?}  → 200 {"version"}; 409 {"version"} when the copy isn't `version` anymore
//   POST /v1/sync/delete  {id, token}                 → 200 {} (every device stops syncing)
//
// `lock: true` makes that put the space's last: a device removed another one, moved the rest to a new space, and left a
// note here that only they can use. Later puts and deletes get 423, so the removed device can't undo the move.
//
// The devices share a secret that never comes here: the id and the token are hashes of it, and the data is encrypted
// with keys made from it on the device (src/RosterControl.Core/Sync/SyncSpace.cs), so this server can't read what it
// keeps. Only the token's hash is stored. No account, nothing about the devices. A space nobody has synced for 180
// days is deleted. Requests are limited per network (a hash of the IP, as share codes do).
import { allow, ipHash } from "./share.js";

export const MAX_DATA = 1_500_000;
export const STALE_MS = 180 * 24 * 60 * 60 * 1000;
export const LIMITS = {
  "sync.get": { windowMs: 60 * 60 * 1000, max: 600 },
  "sync.put": { windowMs: 60 * 60 * 1000, max: 600 },
};
const ID = /^[0-9a-f]{32}$/;
const TOKEN = /^[0-9a-f]{64}$/;
const DATA = /^[A-Za-z0-9+/]+={0,2}$/;
const DAY = 24 * 60 * 60 * 1000;

const reply = (body, status = 200) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" },
});

async function sha256(text) {
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return [...bytes].map(b => b.toString(16).padStart(2, "0")).join("");
}

/** Constant-time comparison of two hex strings of the same length. */
function same(a, b) {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

async function body(request) {
  const length = Number(request.headers.get("Content-Length") ?? 0);
  if (length > MAX_DATA + 4096) return { error: reply({ error: "There's too much to sync." }, 413) };
  try {
    const value = await request.json();
    if (!value || typeof value !== "object") return { error: reply({ error: "Bad request." }, 400) };
    if (typeof value.id !== "string" || !ID.test(value.id) || typeof value.token !== "string" || !TOKEN.test(value.token))
      return { error: reply({ error: "Bad id or token." }, 400) };
    return { value };
  } catch {
    return { error: reply({ error: "Bad request." }, 400) };
  }
}

/** The space, if the token is its token: {row} or {error}; {row: null} when there's no such space. */
async function space(env, value) {
  const row = await env.DB.prepare(`SELECT id, token_hash, version, data, seen_at, locked FROM sync_spaces WHERE id = ?1`).bind(value.id).first();
  if (!row) return { row: null };
  if (!same(row.token_hash, await sha256(value.token))) return { error: reply({ error: "This device can't open that sync." }, 401) };
  return { row };
}

export async function get(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (!(await allow(env.DB, "sync.get", await ipHash(request), now, LIMITS["sync.get"]))) return reply({ error: "Too many syncs from here. Try again later." }, 429);
  const { row, error: denied } = await space(env, value);
  if (denied) return denied;
  if (!row) return reply({ error: "There's no synced copy." }, 404);
  // Remember it's in use (at most once a day, to keep writes down), so it isn't deleted as stale.
  if (now - row.seen_at > DAY) await env.DB.prepare(`UPDATE sync_spaces SET seen_at = ?2 WHERE id = ?1`).bind(value.id, now).run();
  return Number(value.version) === row.version ? reply({ version: row.version }) : reply({ version: row.version, data: row.data });
}

export async function put(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (typeof value.data !== "string" || value.data.length < 64 || !DATA.test(value.data)) return reply({ error: "Bad data." }, 400);
  if (value.data.length > MAX_DATA) return reply({ error: "There's too much to sync." }, 413);
  const expected = Number(value.version);
  if (!Number.isInteger(expected) || expected < 0) return reply({ error: "Bad version." }, 400);
  if (!(await allow(env.DB, "sync.put", await ipHash(request), now, LIMITS["sync.put"]))) return reply({ error: "Too many syncs from here. Try again later." }, 429);
  const { row, error: denied } = await space(env, value);
  if (denied) return denied;
  if (!row) {
    if (expected !== 0) return reply({ error: "There's no synced copy.", version: 0 }, 404);
    await env.DB.prepare(`DELETE FROM sync_spaces WHERE seen_at < ?1`).bind(now - STALE_MS).run();
    const made = await env.DB.prepare(`INSERT INTO sync_spaces (id, token_hash, version, data, size, created_at, updated_at, seen_at)
      VALUES (?1, ?2, 1, ?3, ?4, ?5, ?5, ?5) ON CONFLICT (id) DO NOTHING`).bind(value.id, await sha256(value.token), value.data, value.data.length, now).run();
    if (!made.meta?.changes) return reply({ error: "Another device synced first.", version: 1 }, 409);
    return reply({ version: 1 });
  }
  if (row.locked) return reply({ error: "This sync moved.", version: row.version }, 423);
  // Only over the copy the device merged with: otherwise it would drop another device's changes.
  const updated = await env.DB.prepare(`UPDATE sync_spaces SET version = version + 1, data = ?3, size = ?4, updated_at = ?5, seen_at = ?5, locked = ?6
    WHERE id = ?1 AND version = ?2 AND locked = 0`).bind(value.id, expected, value.data, value.data.length, now, value.lock === true ? 1 : 0).run();
  if (!updated.meta?.changes) return reply({ error: "Another device synced first.", version: row.version }, 409);
  return reply({ version: expected + 1 });
}

export async function remove(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (!(await allow(env.DB, "sync.put", await ipHash(request), now, LIMITS["sync.put"]))) return reply({ error: "Too many syncs from here. Try again later." }, 429);
  const { row, error: denied } = await space(env, value);
  if (denied) return denied;
  if (row?.locked) return reply({ error: "This sync moved." }, 423);
  if (row) await env.DB.prepare(`DELETE FROM sync_spaces WHERE id = ?1`).bind(value.id).run();
  return reply({});
}

/** Routes /v1/sync/*; null for anything else. */
export async function handleSync(request, env, url) {
  if (request.method !== "POST") return null;
  switch (url.pathname) {
    case "/v1/sync/get": return get(request, env);
    case "/v1/sync/put": return put(request, env);
    case "/v1/sync/delete": return remove(request, env);
    default: return null;
  }
}
