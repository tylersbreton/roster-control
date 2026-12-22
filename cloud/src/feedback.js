// Feedback from the app: each report becomes an issue on the project's GitHub repository, which the owner then decides
// to work on (or closes). Nobody needs a GitHub account; the Worker files the issue with its own token (the GITHUB_TOKEN
// secret: a fine-grained token with Issues: write on this repository only).
//
//   POST /v1/feedback  {"kind": "bug"|"idea"|"other", "title", "body", "email"?, "diagnostics": {...}, "log"?}
//                      → 201 {"issue": 123, "url": "https://github.com/…/issues/123", "token": "<32 hex>"}
//   POST /v1/feedback/status  {"items": [{"issue": 123, "token": "…"}, …]} (at most 20)
//                      → {"items": [{"issue", "url", "state": "open"|"closed", "reason": "completed"|"not_planned"|null,
//                                    "fixedIn": "1.18.0"|null, "comments": [{"id", "body", "at"}]}]}
//   GET  /v1/feedback/contact/123  (Authorization: Bearer <FEEDBACK_ADMIN_KEY>) → {"issue": 123, "email": "…"}
//
// An email, if given, is never put in the public issue: it's kept in D1 (feedback_contacts) for the owner. Reports are
// limited per IP (hashed), like share codes, and @mentions are defused so a report can't ping other GitHub users.
//
// Following: the token returned with a report lets the device that sent it (and only it: the Worker keeps a hash) ask
// for the issue's state, the "fixed in 1.x.y" label the release workflow adds, and the developer's own comments (other
// people's comments aren't passed on). Answers are cached per issue for STATUS_TTL_MS, so GitHub is asked rarely.

import { allow } from "./share.js";

export const REPOSITORY = "tylersbreton/roster-control";
export const FEEDBACK_LIMIT = { windowMs: 60 * 60 * 1000, max: 5 }; // 5 reports an hour per IP
export const STATUS_LIMIT = { windowMs: 60 * 60 * 1000, max: 12 }; // status checks an hour per IP
export const STATUS_TTL_MS = 3 * 60 * 60 * 1000;
export const STATUS_MAX_ITEMS = 20;
export const MAX = { title: 120, body: 8000, email: 200, log: 20000, diagnostic: 200 };
const KINDS = { bug: { label: "bug", prefix: "Bug" }, idea: { label: "enhancement", prefix: "Idea" }, other: { label: "feedback", prefix: "Feedback" } };
const EMAIL = /^[^\s@<>()",;]+@[^\s@<>()",;]+\.[^\s@<>()",;]{2,}$/;

const GITHUB_HEADERS = token => ({
  Authorization: `Bearer ${token}`,
  Accept: "application/vnd.github+json",
  "X-GitHub-Api-Version": "2022-11-28",
  "User-Agent": "roster-control-feedback",
});

const hex = bytes => [...bytes].map(b => b.toString(16).padStart(2, "0")).join("");
const tokenHash = async token => hex(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode("roster-control-feedback-follow:" + token))));

const reply = (body, status) => new Response(JSON.stringify(body), {
  status,
  headers: { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store", "Access-Control-Allow-Origin": "*" },
});

/** Text from a report, made safe for an issue: no @mentions (a zero-width space after @), no closing the log's fence. */
export const defuse = text => String(text).replace(/@(?=[A-Za-z0-9-])/g, "@​").replace(/```/g, "ʼʼʼ");

async function ipHash(request) {
  const ip = request.headers.get("CF-Connecting-IP") ?? "unknown";
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode("roster-control-feedback-ip:" + ip)));
  return [...bytes.slice(0, 12)].map(b => b.toString(16).padStart(2, "0")).join("");
}

/** The issue's title and body for a report. */
export function issueFor(report, hasEmail) {
  const kind = KINDS[report.kind];
  const lines = [defuse(report.body.trim()), "", "---", "", "| | |", "|---|---|"];
  for (const [key, value] of Object.entries(report.diagnostics ?? {}))
    if (typeof value === "string" && value.length > 0)
      lines.push(`| ${defuse(key).slice(0, 40).replace(/\|/g, "/")} | ${defuse(value).slice(0, MAX.diagnostic).replace(/\|/g, "/")} |`);
  lines.push(`| Contact | ${hasEmail ? "Email left (kept private): `node tools/feedback-contact.mjs <this issue's number>`" : "None"} |`);
  if (report.log) lines.push("", "<details><summary>Recent log</summary>", "", "```", defuse(report.log), "```", "", "</details>");
  lines.push("", "_Sent from Roster Control's feedback form._");
  return { title: `${kind.prefix}: ${defuse(report.title.trim())}`, body: lines.join("\n"), labels: [kind.label, "from app"] };
}

export function validate(report) {
  if (!report || typeof report !== "object") return "Expected JSON.";
  if (!(report.kind in KINDS)) return "Choose bug, idea or other.";
  if (typeof report.title !== "string" || report.title.trim().length === 0) return "Add a title.";
  if (report.title.length > MAX.title) return `Keep the title under ${MAX.title} characters.`;
  if (typeof report.body !== "string" || report.body.trim().length === 0) return "Describe it in a few words.";
  if (report.body.length > MAX.body) return `Keep the description under ${MAX.body} characters.`;
  if (report.email != null && report.email !== "" && (typeof report.email !== "string" || report.email.length > MAX.email || !EMAIL.test(report.email.trim())))
    return "That email address doesn't look right.";
  if (report.log != null && (typeof report.log !== "string" || report.log.length > MAX.log)) return "The log is too long.";
  if (report.diagnostics != null && (typeof report.diagnostics !== "object" || Array.isArray(report.diagnostics))) return "Bad diagnostics.";
  return null;
}

export async function send(request, env, now = Date.now(), fetchFn = fetch) {
  if (!env.GITHUB_TOKEN) return reply({ error: "Feedback isn't set up on the server yet. Try again later." }, 503);
  let report;
  try {
    const text = await request.text();
    if (text.length > MAX.body + MAX.log + 4000) return reply({ error: "That's too long." }, 413);
    report = JSON.parse(text);
  } catch {
    return reply({ error: "Expected JSON." }, 400);
  }
  const problem = validate(report);
  if (problem) return reply({ error: problem }, 400);
  const limited = !(await allow(env.DB, "feedback", await ipHash(request), now, FEEDBACK_LIMIT));
  if (limited) return reply({ error: "That's a lot of feedback at once. Try again in an hour." }, 429);

  const email = typeof report.email === "string" ? report.email.trim() : "";
  const response = await fetchFn(`https://api.github.com/repos/${REPOSITORY}/issues`, {
    method: "POST",
    headers: { ...GITHUB_HEADERS(env.GITHUB_TOKEN), "Content-Type": "application/json" },
    body: JSON.stringify(issueFor(report, email.length > 0)),
  });
  if (!response.ok) {
    console.error("GitHub issue failed", response.status, await response.text());
    return reply({ error: "Couldn't file the feedback right now. Try again later." }, 502);
  }
  const issue = await response.json();
  if (email.length > 0)
    await env.DB.prepare(`INSERT OR REPLACE INTO feedback_contacts (issue, email, created_at) VALUES (?1, ?2, ?3)`).bind(issue.number, email, now).run();
  // The device keeps the token to follow the issue; only its hash is stored.
  const token = hex(crypto.getRandomValues(new Uint8Array(16)));
  await env.DB.prepare(`INSERT OR REPLACE INTO feedback_follow (issue, token_hash, created_at) VALUES (?1, ?2, ?3)`).bind(issue.number, await tokenHash(token), now).run();
  return reply({ issue: issue.number, url: issue.html_url, token }, 201);
}

/** What the app shows for an issue: its state, the release that fixed it, and the developer's comments. */
export function statusOf(issue, comments) {
  const fixed = (issue.labels ?? []).map(l => (typeof l === "string" ? l : l?.name) ?? "").map(n => /^fixed in (\d+\.\d+\.\d+)$/i.exec(n)).find(m => m);
  return {
    issue: issue.number,
    url: issue.html_url,
    state: issue.state === "closed" ? "closed" : "open",
    reason: issue.state === "closed" ? (issue.state_reason === "not_planned" ? "not_planned" : "completed") : null,
    fixedIn: fixed ? fixed[1] : null,
    comments: comments
      .filter(c => c.author_association === "OWNER")
      .map(c => ({ id: c.id, body: String(c.body ?? "").slice(0, 2000), at: c.created_at })),
  };
}

async function fetchStatus(env, number, fetchFn) {
  const base = `https://api.github.com/repos/${REPOSITORY}/issues/${number}`;
  const response = await fetchFn(base, { headers: GITHUB_HEADERS(env.GITHUB_TOKEN) });
  if (!response.ok) throw new Error(`GitHub ${response.status} for issue ${number}`);
  const issue = await response.json();
  let comments = [];
  if (issue.comments > 0) {
    const c = await fetchFn(`${base}/comments?per_page=100`, { headers: GITHUB_HEADERS(env.GITHUB_TOKEN) });
    if (!c.ok) throw new Error(`GitHub ${c.status} for issue ${number}'s comments`);
    comments = await c.json();
  }
  return statusOf(issue, comments);
}

/** The app asks about the feedback it sent (at most once a day per device). Unknown issues or wrong tokens are left out. */
export async function status(request, env, now = Date.now(), fetchFn = fetch) {
  if (!env.GITHUB_TOKEN) return reply({ error: "Feedback isn't set up on the server yet. Try again later." }, 503);
  let asked;
  try {
    const text = await request.text();
    if (text.length > 4000) return reply({ error: "That's too long." }, 413);
    asked = JSON.parse(text)?.items;
  } catch {
    return reply({ error: "Expected JSON." }, 400);
  }
  if (!Array.isArray(asked) || asked.length > STATUS_MAX_ITEMS) return reply({ error: `Ask about 1 to ${STATUS_MAX_ITEMS} issues.` }, 400);
  if (!(await allow(env.DB, "feedback-status", await ipHash(request), now, STATUS_LIMIT))) return reply({ error: "Too many checks. Try again later." }, 429);

  const items = [];
  for (const { issue, token } of asked) {
    if (!Number.isInteger(issue) || issue <= 0 || typeof token !== "string" || !/^[0-9a-f]{32}$/.test(token)) continue;
    const follow = await env.DB.prepare(`SELECT token_hash FROM feedback_follow WHERE issue = ?1`).bind(issue).first();
    if (!follow || follow.token_hash !== (await tokenHash(token))) continue;
    const cached = await env.DB.prepare(`SELECT json, fetched_at FROM feedback_status WHERE issue = ?1`).bind(issue).first();
    if (cached && now - cached.fetched_at < STATUS_TTL_MS) {
      items.push(JSON.parse(cached.json));
      continue;
    }
    try {
      const fresh = await fetchStatus(env, issue, fetchFn);
      await env.DB.prepare(`INSERT OR REPLACE INTO feedback_status (issue, json, fetched_at) VALUES (?1, ?2, ?3)`).bind(issue, JSON.stringify(fresh), now).run();
      items.push(fresh);
    } catch (e) {
      console.error("Feedback status failed", issue, e);
      if (cached) items.push(JSON.parse(cached.json)); // GitHub unreachable: the last answer
    }
  }
  return reply({ items }, 200);
}

/** The owner looks up the email left with an issue (tools/feedback-contact.mjs). */
export async function contact(request, env, issue) {
  const key = env.FEEDBACK_ADMIN_KEY;
  const given = (request.headers.get("Authorization") ?? "").replace(/^Bearer\s+/i, "");
  if (!key || given.length === 0 || !(await sameSecret(given, key))) return reply({ error: "Not allowed." }, 401);
  const row = await env.DB.prepare(`SELECT email FROM feedback_contacts WHERE issue = ?1`).bind(issue).first();
  return row ? reply({ issue, email: row.email }, 200) : reply({ error: "No email was left with that issue." }, 404);
}

/** Compares two secrets without leaking where they differ (hashing first evens out the lengths). */
async function sameSecret(a, b) {
  const hash = async s => new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)));
  const [x, y] = await Promise.all([hash(a), hash(b)]);
  let diff = 0;
  for (let i = 0; i < x.length; i++) diff |= x[i] ^ y[i];
  return diff === 0;
}
