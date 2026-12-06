// Feedback from the app: each report becomes an issue on the project's GitHub repository, which the owner then decides
// to work on (or closes). Nobody needs a GitHub account; the Worker files the issue with its own token (the GITHUB_TOKEN
// secret: a fine-grained token with Issues: write on this repository only).
//
//   POST /v1/feedback  {"kind": "bug"|"idea"|"other", "title", "body", "email"?, "diagnostics": {...}, "log"?}
//                      → 201 {"issue": 123, "url": "https://github.com/…/issues/123"}
//   GET  /v1/feedback/contact/123  (Authorization: Bearer <FEEDBACK_ADMIN_KEY>) → {"issue": 123, "email": "…"}
//
// An email, if given, is never put in the public issue: it's kept in D1 (feedback_contacts) for the owner. Reports are
// limited per IP (hashed), like share codes, and @mentions are defused so a report can't ping other GitHub users.

import { allow } from "./share.js";

export const REPOSITORY = "tylersbreton/roster-control";
export const FEEDBACK_LIMIT = { windowMs: 60 * 60 * 1000, max: 5 }; // 5 reports an hour per IP
export const MAX = { title: 120, body: 8000, email: 200, log: 20000, diagnostic: 200 };
const KINDS = { bug: { label: "bug", prefix: "Bug" }, idea: { label: "enhancement", prefix: "Idea" }, other: { label: "feedback", prefix: "Feedback" } };
const EMAIL = /^[^\s@<>()",;]+@[^\s@<>()",;]+\.[^\s@<>()",;]{2,}$/;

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
    headers: {
      Authorization: `Bearer ${env.GITHUB_TOKEN}`,
      Accept: "application/vnd.github+json",
      "X-GitHub-Api-Version": "2022-11-28",
      "User-Agent": "roster-control-feedback",
      "Content-Type": "application/json",
    },
    body: JSON.stringify(issueFor(report, email.length > 0)),
  });
  if (!response.ok) {
    console.error("GitHub issue failed", response.status, await response.text());
    return reply({ error: "Couldn't file the feedback right now. Try again later." }, 502);
  }
  const issue = await response.json();
  if (email.length > 0)
    await env.DB.prepare(`INSERT OR REPLACE INTO feedback_contacts (issue, email, created_at) VALUES (?1, ?2, ?3)`).bind(issue.number, email, now).run();
  return reply({ issue: issue.number, url: issue.html_url }, 201);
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
