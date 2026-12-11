// Errors, for the admin dashboard (admin/).
//
//   POST /v1/errors   an app's error report, sent only when its user agrees (the app asks each time, or "Always send"):
//                     {"version": "1.17.0", "platform": "windows", "os": "Windows 10.0.26100", "type": "System.Exception",
//                      "message": "...", "stack": "...", "where": "Insights"}  → 202
//
// Reports are grouped by kind (a fingerprint of the exception type and its first frames) and counted per day, version
// and platform; the newest one's stack is kept. Days go after 180 days, and a kind not reported for 180 days goes too.
// File paths are cut back to the file name and email addresses and Riot IDs are taken out (the app does the same before
// sending; this is a second pass). Nothing identifies who sent a report:
// no IP address (the per-IP limit uses a hash that's deleted within hours, as for share codes), no account, no ID.
//
// The Worker's own unexpected errors (a request that threw) are kept the same way in worker_errors.

import { allow, ipHash } from "./share.js";

export const ERROR_LIMIT = { windowMs: 60 * 60 * 1000, max: 20 }; // 20 reports an hour per IP
export const KEEP_DAYS = 180;
const MAX = { version: 24, platform: 16, os: 80, type: 160, message: 600, stack: 6000, where: 60 };

const reply = (body, status) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" },
});

/** Takes out what could point at a person: folders (user names live in them), email addresses, Riot IDs. */
export function scrub(text) {
  return String(text ?? "")
    // Windows and Unix paths: keep only the file name ("C:\Users\ana\x\Foo.cs" → "…\Foo.cs").
    .replace(/[A-Za-z]:\\(?:[^\\\s:"'<>|]+\\)+/g, "…\\")
    .replace(/(?:\/(?:Users|home|var|private|data|mnt|Volumes|tmp|opt)\/)(?:[^/\s:"'<>]+\/)+/g, "…/")
    .replace(/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, "<email>")
    .replace(/[^\s#"'(){}[\],;:]{3,16}#[A-Za-z0-9]{3,5}\b/g, "<riot id>");
}

/** The frames that say where an error came from: "at Namespace.Type.Method(args)" without files, lines or offsets. */
export function framesOf(stack) {
  const frames = String(stack ?? "").split(/\r?\n/).map(l => l.trim()).filter(l => l.startsWith("at "))
    .map(l => l.replace(/ in .*$/, "").replace(/\s*\+\s*0x[0-9a-f]+$/i, "").replace(/`\d+/g, ""));
  const own = frames.filter(f => f.includes("RosterControl"));
  return (own.length > 0 ? own : frames).slice(0, 6);
}

async function sha(text) {
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return [...bytes.slice(0, 10)].map(b => b.toString(16).padStart(2, "0")).join("");
}

export const fingerprint = (type, frames) => sha(`${type}\n${frames.join("\n")}`);

const clip = (value, max) => (typeof value === "string" ? value : "").slice(0, max);
const day = now => new Date(now).toISOString().slice(0, 10);

export async function report(request, env, now = Date.now()) {
  let body;
  try {
    const text = await request.text();
    if (text.length > 20_000) return reply({ error: "Too big." }, 413);
    body = JSON.parse(text);
  } catch {
    return reply({ error: "Expected JSON." }, 400);
  }
  const type = clip(body?.type, MAX.type).replace(/[^\w.`+<>,[\]-]/g, "");
  if (!type) return reply({ error: "Missing type." }, 400);
  if (!(await allow(env.DB, "errors", await ipHash(request), now, ERROR_LIMIT))) return reply({ error: "Too many reports from here." }, 429);
  const message = scrub(clip(body.message, MAX.message));
  const stack = scrub(clip(body.stack, MAX.stack));
  const version = clip(body.version, MAX.version).replace(/[^\w.+-]/g, "") || "unknown";
  const platform = clip(body.platform, MAX.platform).toLowerCase().replace(/[^a-z]/g, "") || "unknown";
  const os = scrub(clip(body.os, MAX.os));
  const where = clip(body.where, MAX.where).replace(/[^\w .-]/g, "");
  const frames = framesOf(stack);
  const id = await fingerprint(type, frames);
  await env.DB.batch([
    env.DB.prepare(`INSERT INTO app_errors (fingerprint, type, message, frames, stack, context, os, first_seen, last_seen, count, last_version, last_platform)
                    VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?8, 1, ?9, ?10)
                    ON CONFLICT (fingerprint) DO UPDATE SET message = excluded.message, stack = excluded.stack, context = excluded.context,
                      os = excluded.os, last_seen = excluded.last_seen, count = count + 1, last_version = excluded.last_version,
                      last_platform = excluded.last_platform`)
      .bind(id, type, message, frames.join("\n"), stack, where, os, now, version, platform),
    env.DB.prepare(`INSERT INTO app_error_days (day, fingerprint, version, platform, count) VALUES (?1, ?2, ?3, ?4, 1)
                    ON CONFLICT (day, fingerprint, version, platform) DO UPDATE SET count = count + 1`).bind(day(now), id, version, platform),
    env.DB.prepare(`DELETE FROM app_error_days WHERE day < ?1`).bind(day(now - KEEP_DAYS * 86_400_000)),
    // An error not reported for 180 days goes, example and all (the privacy policy says so).
    env.DB.prepare(`DELETE FROM app_errors WHERE last_seen < ?1`).bind(now - KEEP_DAYS * 86_400_000),
  ]);
  return reply({ ok: true }, 202);
}

/** Keeps one of the Worker's own unexpected errors (what was asked, the message and stack). Never throws. */
export async function logWorkerError(env, kind, error, now = Date.now()) {
  try {
    const message = scrub(String(error?.message ?? error)).slice(0, MAX.message);
    const stack = scrub(String(error?.stack ?? "")).slice(0, MAX.stack);
    const id = await sha(`${kind}\n${error?.name ?? "Error"}\n${message.replace(/\d+/g, "#")}`);
    await env.DB.batch([
      env.DB.prepare(`INSERT INTO worker_errors (fingerprint, kind, message, stack, first_seen, last_seen, count) VALUES (?1, ?2, ?3, ?4, ?5, ?5, 1)
                      ON CONFLICT (fingerprint) DO UPDATE SET message = excluded.message, stack = excluded.stack, last_seen = excluded.last_seen, count = count + 1`)
        .bind(id, kind, message, stack, now),
      env.DB.prepare(`INSERT INTO worker_error_days (day, fingerprint, count) VALUES (?1, ?2, 1)
                      ON CONFLICT (day, fingerprint) DO UPDATE SET count = count + 1`).bind(day(now), id),
      env.DB.prepare(`DELETE FROM worker_error_days WHERE day < ?1`).bind(day(now - KEEP_DAYS * 86_400_000)),
      env.DB.prepare(`DELETE FROM worker_errors WHERE last_seen < ?1`).bind(now - KEEP_DAYS * 86_400_000),
    ]);
  } catch {
    // The database may be what failed.
  }
}
