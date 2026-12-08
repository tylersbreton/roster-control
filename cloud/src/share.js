// Share codes: a roster or backup handed between devices with a short code (the app's "Share with a code").
//
//   POST /v1/share        {"id": "<64 hex>", "data": "<base64>"}  → 201 {"expiresAt": "..."}  (409 if the id is taken)
//   POST /v1/share/claim  {"id": "<64 hex>"}                      → 200 {"data": "<base64>"}  (404 expired or used)
//
// The app makes the code, encrypts the data with a key derived from it and sends only a hash of it as the id, so this
// never sees the code or anything it could read. A share lives 30 minutes and the first claim deletes it (single use,
// atomically: two claims can't both get it). Uploads and claims are limited per IP (hashed, never stored as is), which
// with codes of about 40 bits makes guessing one hopeless.

export const SHARE_LIFETIME_MS = 30 * 60 * 1000;
export const MAX_SHARE_CHARS = 1_400_000; // base64 of ~1 MB, well within D1's 2 MB per row
export const LIMITS = {
  create: { windowMs: 60 * 60 * 1000, max: 20 },  // 20 uploads an hour per IP
  claim: { windowMs: 10 * 60 * 1000, max: 30 },   // 30 claims (right or wrong codes) per 10 minutes per IP
};

const ID = /^[0-9a-f]{64}$/;
const BASE64 = /^[A-Za-z0-9+/]+={0,2}$/;

const reply = (body, status) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" },
});

export async function ipHash(request) {
  const ip = request.headers.get("CF-Connecting-IP") ?? "unknown";
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode("roster-control-share-ip:" + ip)));
  return [...bytes.slice(0, 12)].map(b => b.toString(16).padStart(2, "0")).join("");
}

/** Counts a request against the IP's limit; false when it's over. Also drops old windows and expired shares. */
export async function allow(db, kind, ip, now, limit = LIMITS[kind]) {
  const { windowMs, max } = limit;
  const windowStart = now - (now % windowMs);
  const bucket = `${kind}:${ip}`;
  await db.prepare(`INSERT INTO share_limits (bucket, window_start, count) VALUES (?1, ?2, 1)
                    ON CONFLICT (bucket, window_start) DO UPDATE SET count = count + 1`).bind(bucket, windowStart).run();
  const row = await db.prepare(`SELECT count FROM share_limits WHERE bucket = ?1 AND window_start = ?2`).bind(bucket, windowStart).first();
  await db.prepare(`DELETE FROM share_limits WHERE window_start < ?1`).bind(now - 2 * LIMITS.create.windowMs).run();
  await db.prepare(`DELETE FROM shares WHERE expires_at <= ?1`).bind(now).run();
  return (row?.count ?? 0) <= max;
}

async function body(request) {
  const length = Number(request.headers.get("Content-Length") ?? "0");
  if (length > MAX_SHARE_CHARS + 1000) return { error: reply({ error: "Too big to share with a code. Share a file instead." }, 413) };
  try {
    const text = await request.text();
    if (text.length > MAX_SHARE_CHARS + 1000) return { error: reply({ error: "Too big to share with a code. Share a file instead." }, 413) };
    return { value: JSON.parse(text) };
  } catch {
    return { error: reply({ error: "Expected JSON." }, 400) };
  }
}

export async function create(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  const { id, data } = value ?? {};
  if (typeof id !== "string" || !ID.test(id)) return reply({ error: "Bad id." }, 400);
  if (typeof data !== "string" || data.length === 0 || !BASE64.test(data)) return reply({ error: "Bad data." }, 400);
  if (data.length > MAX_SHARE_CHARS) return reply({ error: "Too big to share with a code. Share a file instead." }, 413);
  if (!(await allow(env.DB, "create", await ipHash(request), now))) return reply({ error: "Too many shares from here. Try again in an hour." }, 429);
  const expiresAt = now + SHARE_LIFETIME_MS;
  const result = await env.DB.prepare(`INSERT INTO shares (id, data, created_at, expires_at) VALUES (?1, ?2, ?3, ?4)
                                       ON CONFLICT (id) DO NOTHING`).bind(id, data, now, expiresAt).run();
  if ((result?.meta?.changes ?? 0) === 0) return reply({ error: "That code is in use. Make another." }, 409);
  return reply({ expiresAt: new Date(expiresAt).toISOString() }, 201);
}

export async function claim(request, env, now = Date.now()) {
  const { value, error } = await body(request);
  if (error) return error;
  const { id } = value ?? {};
  if (typeof id !== "string" || !ID.test(id)) return reply({ error: "Bad id." }, 400);
  if (!(await allow(env.DB, "claim", await ipHash(request), now))) return reply({ error: "Too many tries. Wait a few minutes and try again." }, 429);
  // Deleted as it's read: a code works once.
  const row = await env.DB.prepare(`DELETE FROM shares WHERE id = ?1 AND expires_at > ?2 RETURNING data`).bind(id, now).first();
  if (!row) return reply({ error: "That code has expired or was already used." }, 404);
  return reply({ data: row.data }, 200);
}
