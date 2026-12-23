// The build gallery: builds people chose to publish from the app, to browse by champion and role and copy.
//
//   GET  /v1/gallery?champion=Ahri&role=Middle&patches=16.24,16.23&sort=copies|new&offset=0
//        GET /v1/gallery?ids=a,b,c (your own published builds, by id)            → 200 {"builds": [...], "more": bool}
//   GET  /v1/gallery/week       the week's new builds that someone copied, most copied first (at most 200): the app
//                               picks the ones for its own rosters itself, so nothing about them is sent here → 200 {"builds"}
//   POST /v1/gallery/publish    {key, champion, role, patch, name, description, nickname, build}  → 201 {"id"}
//   POST /v1/gallery/update     {id, key, …the same}                                             → 200 {"id"}
//   POST /v1/gallery/unpublish  {id, key}                                                        → 200 {}
//   POST /v1/gallery/copy       {id}                                                             → 200 {"copies"}
//   POST /v1/gallery/report     {id, reason: "text" | "spam" | "broken" | "other"}               → 200 {}
//
// No accounts. The app makes a secret per published build and keeps it; only its hash is stored here ("owner"), so
// only that device (or its backups) can update or take the build down. Anonymous unless a nickname was typed. Copies
// are a plain count; a copy or report from the same place within the hour counts once (limits keyed by a hash of the
// IP, as share codes do, and dropped within two hours). Reports wait in the admin dashboard; nothing hides by itself.
import { allow, ipHash } from "./share.js";

export const ROLES = ["Top", "Jungle", "Middle", "Bottom", "Support"];
export const REASONS = ["text", "spam", "broken", "other"];
export const PAGE = 40;
export const LIMITS = {
  "gallery.publish": { windowMs: 60 * 60 * 1000, max: 10 },
  "gallery.update": { windowMs: 60 * 60 * 1000, max: 60 },
  "gallery.report": { windowMs: 60 * 60 * 1000, max: 20 },
  "gallery.copy": { windowMs: 60 * 60 * 1000, max: 200 },
  "gallery.once": { windowMs: 60 * 60 * 1000, max: 1 }, // one copy or report of a build per hour from one place
};
const MAX_BODY = 32_000;
const ID = /^[a-z2-7]{10}$/;
const KEY = /^[A-Za-z0-9_-]{32,128}$/;
const LINK = /(https?:\/\/|www\.|\b[a-z0-9-]+\.(com|net|org|gg|io|ly|me|tv|xyz|ru|cn)\b)/i;

const reply = (body, status = 200, maxAge = 0) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": maxAge > 0 ? `public, max-age=${maxAge}` : "no-store", "Access-Control-Allow-Origin": "*" },
});

async function sha256(text) {
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return [...bytes].map(b => b.toString(16).padStart(2, "0")).join("");
}

function newId() {
  const alphabet = "abcdefghijklmnopqrstuvwxyz234567";
  return [...crypto.getRandomValues(new Uint8Array(10))].map(b => alphabet[b % 32]).join("");
}

/** One line of text: control characters out, spaces squeezed, at most max characters; null when it has a link. */
export function cleanText(value, max) {
  if (value == null) return "";
  if (typeof value !== "string") return null;
  const text = value.replace(/[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u202a-\u202e\u2066-\u2069]/g, " ").replace(/\s+/g, " ").trim();
  if (text.length > max || LINK.test(text)) return null;
  return text;
}

const int = v => (Number.isInteger(v) && v >= 0 && v < 100_000 ? v : null);

/** The build as stored: only the fields the gallery shows, each checked, or a string saying what's wrong. */
export function cleanBuild(b) {
  if (!b || typeof b !== "object") return "Bad build.";
  const r = b.runes ?? {};
  const ints = (list, length) => (Array.isArray(list) && list.length <= length && list.every(x => int(x) !== null) ? list : null);
  const primaryPerks = ints(r.primaryPerks, 4), subPerks = ints(r.subPerks ?? [], 2), shards = ints(r.shards ?? [], 3);
  if (!primaryPerks || !subPerks || !shards) return "Bad runes.";
  const style = v => (v == null ? null : int(v));
  if ((r.primaryStyleId != null && style(r.primaryStyleId) === null) || (r.subStyleId != null && style(r.subStyleId) === null)) return "Bad runes.";
  const blocks = b.items?.blocks ?? [];
  if (!Array.isArray(blocks) || blocks.length > 8) return "Too many item blocks.";
  const items = [];
  for (const block of blocks) {
    const name = cleanText(block?.name ?? "", 40);
    if (name === null) return "An item block's name is too long or has a link.";
    const list = block?.items ?? [];
    if (!Array.isArray(list) || list.length > 16 || !list.every(i => typeof i === "string" && /^\d{1,7}$/.test(i))) return "Bad items.";
    items.push({ name, items: list });
  }
  const spells = b.summonerSpells ?? ["", ""];
  if (!Array.isArray(spells) || spells.length !== 2 || !spells.every(s => typeof s === "string" && /^(Summoner\w{1,30})?$/.test(s))) return "Bad summoner spells.";
  const skillOrder = b.skillOrder ?? "";
  if (typeof skillOrder !== "string" || !/^[QWER-]{0,18}$/.test(skillOrder)) return "Bad skill order.";
  return {
    runes: { primaryStyleId: style(r.primaryStyleId), subStyleId: style(r.subStyleId), primaryPerks, subPerks, shards },
    items: { blocks: items }, summonerSpells: spells, skillOrder,
  };
}

async function body(request) {
  try {
    const text = await request.text();
    if (text.length > MAX_BODY) return { error: reply({ error: "That build is too big to publish." }, 413) };
    const value = JSON.parse(text);
    return value && typeof value === "object" ? { value } : { error: reply({ error: "Expected JSON." }, 400) };
  } catch {
    return { error: reply({ error: "Expected JSON." }, 400) };
  }
}

/** What's published, checked: the row's fields, or {error}. */
function fields(v) {
  if (typeof v.champion !== "string" || !/^[A-Za-z0-9]{2,32}$/.test(v.champion)) return { error: "Bad champion." };
  if (v.role != null && !ROLES.includes(v.role)) return { error: "Bad role." };
  if (typeof v.patch !== "string" || !/^\d{1,2}\.\d{1,2}$/.test(v.patch)) return { error: "Bad patch." };
  const name = cleanText(v.name, 40);
  if (!name) return { error: name === "" ? "The build needs a name." : "The name is too long or has a link." };
  const description = cleanText(v.description, 200);
  if (description === null) return { error: "The description is too long or has a link." };
  const nickname = cleanText(v.nickname, 24);
  if (nickname === null) return { error: "The nickname is too long or has a link." };
  const build = cleanBuild(v.build);
  if (typeof build === "string") return { error: build };
  return { champion: v.champion, role: v.role ?? null, patch: v.patch, name, description, nickname, build: JSON.stringify(build) };
}

const PUBLIC = "id, champion, role, patch, name, description, nickname, build, copies, created_at AS createdAt, updated_at AS updatedAt";
const out = r => ({ ...r, build: JSON.parse(r.build) });

export async function list(url, env) {
  const p = url.searchParams;
  const ids = (p.get("ids") ?? "").split(",").filter(Boolean);
  if (ids.length > 0) {
    if (ids.length > 100 || !ids.every(i => ID.test(i))) return reply({ error: "Bad ids." }, 400);
    const rows = await env.DB.prepare(`SELECT ${PUBLIC}, hidden FROM gallery_builds WHERE id IN (${ids.map((_, i) => `?${i + 1}`).join(",")})`).bind(...ids).all();
    return reply({ builds: rows.results.map(out), more: false });
  }
  const where = ["hidden = 0"], args = [];
  const champion = p.get("champion");
  if (champion) {
    if (!/^[A-Za-z0-9]{2,32}$/.test(champion)) return reply({ error: "Bad champion." }, 400);
    args.push(champion); where.push(`champion = ?${args.length}`);
  }
  const role = p.get("role");
  if (role) {
    if (!ROLES.includes(role)) return reply({ error: "Bad role." }, 400);
    // A build for any role shows under every role.
    args.push(role); where.push(`(role = ?${args.length} OR role IS NULL)`);
  }
  const patches = (p.get("patches") ?? "").split(",").filter(Boolean);
  if (patches.length > 0) {
    if (patches.length > 10 || !patches.every(x => /^\d{1,2}\.\d{1,2}$/.test(x))) return reply({ error: "Bad patches." }, 400);
    where.push(`patch IN (${patches.map(x => { args.push(x); return `?${args.length}`; }).join(",")})`);
  }
  const order = p.get("sort") === "new" ? "updated_at DESC" : "copies DESC, updated_at DESC";
  const offset = Math.max(0, Math.min(10_000, Number.parseInt(p.get("offset") ?? "0", 10) || 0));
  const rows = await env.DB.prepare(`SELECT ${PUBLIC} FROM gallery_builds WHERE ${where.join(" AND ")} ORDER BY ${order} LIMIT ${PAGE + 1} OFFSET ${offset}`).bind(...args).all();
  return reply({ builds: rows.results.slice(0, PAGE).map(out), more: rows.results.length > PAGE }, 200, 60);
}

export const WEEK = { days: 7, max: 200 };

/** Builds published in the last 7 days and copied at least once, most copied first: the same answer for everyone. */
export async function week(env, now = Date.now()) {
  const rows = await env.DB.prepare(`SELECT ${PUBLIC} FROM gallery_builds WHERE hidden = 0 AND copies > 0 AND created_at >= ?1 ORDER BY copies DESC, created_at DESC LIMIT ${WEEK.max}`)
    .bind(now - WEEK.days * 86_400_000).all();
  return reply({ builds: rows.results.map(out) }, 200, 3600);
}

export async function publish(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (typeof value.key !== "string" || !KEY.test(value.key)) return reply({ error: "Bad key." }, 400);
  const f = fields(value);
  if (f.error) return reply({ error: f.error }, 400);
  if (!(await allow(env.DB, "gallery.publish", await ipHash(request), now, LIMITS["gallery.publish"]))) return reply({ error: "Too many builds published from here. Try again in an hour." }, 429);
  const id = newId();
  await env.DB.prepare(`INSERT INTO gallery_builds (id, owner, champion, role, patch, name, description, nickname, build, created_at, updated_at)
                        VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?10)`)
    .bind(id, await sha256(value.key), f.champion, f.role, f.patch, f.name, f.description, f.nickname, f.build, now).run();
  return reply({ id }, 201);
}

/** The build the request names, if its key is the owner's: {row} or {error}. */
async function owned(request, env, now, value) {
  if (typeof value.id !== "string" || !ID.test(value.id) || typeof value.key !== "string" || !KEY.test(value.key)) return { error: reply({ error: "Bad id or key." }, 400) };
  if (!(await allow(env.DB, "gallery.update", await ipHash(request), now, LIMITS["gallery.update"]))) return { error: reply({ error: "Too many changes from here. Try again in an hour." }, 429) };
  const row = await env.DB.prepare(`SELECT id, owner, hidden FROM gallery_builds WHERE id = ?1`).bind(value.id).first();
  if (!row) return { error: reply({ error: "That build isn't in the gallery anymore." }, 404) };
  if (row.owner !== (await sha256(value.key))) return { error: reply({ error: "Only the device that published this build can change it." }, 403) };
  return { row };
}

export async function update(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  const f = fields(value);
  if (f.error) return reply({ error: f.error }, 400);
  const { row, error: denied } = await owned(request, env, now, value);
  if (denied) return denied;
  // Taken down after review: an update doesn't bring it back (the app unlinks it; the owner can only take it down).
  if (row.hidden) return reply({ error: "That build isn't in the gallery anymore." }, 404);
  await env.DB.prepare(`UPDATE gallery_builds SET champion = ?2, role = ?3, patch = ?4, name = ?5, description = ?6, nickname = ?7, build = ?8, updated_at = ?9 WHERE id = ?1`)
    .bind(value.id, f.champion, f.role, f.patch, f.name, f.description, f.nickname, f.build, now).run();
  return reply({ id: value.id });
}

export async function unpublish(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  const { error: denied } = await owned(request, env, now, value);
  if (denied) return denied;
  await env.DB.prepare(`DELETE FROM gallery_reports WHERE build_id = ?1`).bind(value.id).run();
  await env.DB.prepare(`DELETE FROM gallery_builds WHERE id = ?1`).bind(value.id).run();
  return reply({});
}

/** Counts once per build per hour from one place (and within the kind's overall limit): false when it shouldn't count. */
async function once(request, env, now, kind, id) {
  const ip = await ipHash(request);
  if (!(await allow(env.DB, kind, ip, now, LIMITS[kind]))) return false;
  return allow(env.DB, "gallery.once", `${kind}:${id}:${ip}`, now, LIMITS["gallery.once"]);
}

export async function copy(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (typeof value.id !== "string" || !ID.test(value.id)) return reply({ error: "Bad id." }, 400);
  const counts = await once(request, env, now, "gallery.copy", value.id);
  const row = counts
    ? await env.DB.prepare(`UPDATE gallery_builds SET copies = copies + 1 WHERE id = ?1 RETURNING copies`).bind(value.id).first()
    : await env.DB.prepare(`SELECT copies FROM gallery_builds WHERE id = ?1`).bind(value.id).first();
  if (!row) return reply({ error: "That build isn't in the gallery anymore." }, 404);
  return reply({ copies: row.copies });
}

export async function report(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  if (typeof value.id !== "string" || !ID.test(value.id)) return reply({ error: "Bad id." }, 400);
  if (!REASONS.includes(value.reason)) return reply({ error: "Bad reason." }, 400);
  const exists = await env.DB.prepare(`SELECT id FROM gallery_builds WHERE id = ?1`).bind(value.id).first();
  if (!exists) return reply({ error: "That build isn't in the gallery anymore." }, 404);
  // Thanked either way; a repeat from the same place within the hour isn't counted again.
  if (await once(request, env, now, "gallery.report", value.id)) {
    await env.DB.prepare(`INSERT INTO gallery_reports (build_id, reason, created_at) VALUES (?1, ?2, ?3)`).bind(value.id, value.reason, now).run();
    await env.DB.prepare(`UPDATE gallery_builds SET reports = reports + 1 WHERE id = ?1`).bind(value.id).run();
  }
  return reply({});
}

/** The gallery's routes, or null for another path. */
export async function handleGallery(request, env, url) {
  if (url.pathname === "/v1/gallery" && (request.method === "GET" || request.method === "HEAD")) return list(url, env);
  if (url.pathname === "/v1/gallery/week" && (request.method === "GET" || request.method === "HEAD")) return week(env);
  if (request.method !== "POST") return null;
  switch (url.pathname) {
    case "/v1/gallery/publish": return publish(request, env);
    case "/v1/gallery/update": return update(request, env);
    case "/v1/gallery/unpublish": return unpublish(request, env);
    case "/v1/gallery/copy": return copy(request, env);
    case "/v1/gallery/report": return report(request, env);
    default: return null;
  }
}
