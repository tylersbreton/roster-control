// The Feedback tab: the issues people sent with the app's Send feedback form, answered from the dashboard.
//
// GitHub is asked with the dashboard's GITHUB_TOKEN (the same fine-grained token the Worker files the issues with:
// Issues: write on this repository only), so a reply is posted as the owner. The app shows the owner's comments, the
// issue's state and the "fixed in 1.x.y" label (added at the next release to issues closed as done) to whoever sent it
// (cloud/src/feedback.js status). The Worker keeps those answers for a few hours; anything done here forgets the
// issue's, so the sender's app sees the change at its next check.
//
// Only issues labelled "from app" are listed or changed. The email someone left (feedback_contacts) is read from D1,
// never from or into the issue. Saved replies are kept in D1 (admin_replies), so every admin and browser has them.

import { REPOSITORY } from "../../cloud/src/feedback.js";

export const LABEL = "from app";
export const MAX = { reply: 4000, name: 60, saved: 50 };
const REASONS = ["completed", "not_planned"];

const headers = token => ({
  Authorization: `Bearer ${token}`,
  Accept: "application/vnd.github+json",
  "X-GitHub-Api-Version": "2022-11-28",
  "User-Agent": "roster-control-admin",
});

function fail(message, status = 400) {
  return Object.assign(new Error(message), { status });
}

async function github(env, fetchFn, path, init = {}) {
  if (!env.GITHUB_TOKEN) throw fail("The dashboard has no GitHub token yet: add the FEEDBACK_GITHUB_TOKEN repository secret and deploy the dashboard again.", 503);
  const response = await fetchFn(`https://api.github.com/repos/${REPOSITORY}/${path}`, {
    ...init,
    headers: { ...headers(env.GITHUB_TOKEN), ...(init.body ? { "Content-Type": "application/json" } : {}) },
  });
  if (!response.ok) {
    const text = await response.text().catch(() => "");
    let message = text;
    try { message = JSON.parse(text).message ?? text; } catch { /* plain text */ }
    throw fail(`GitHub said ${response.status}${message ? `: ${String(message).slice(0, 200)}` : ""}`, response.status === 404 ? 404 : 502);
  }
  return response.status === 204 ? null : response.json();
}

const labelsOf = issue => (issue.labels ?? []).map(l => (typeof l === "string" ? l : l?.name) ?? "");
const fixedIn = labels => labels.map(n => /^fixed in (\d+\.\d+\.\d+)$/i.exec(n)).find(Boolean)?.[1] ?? null;

/** "Bug: …", "Idea: …" or "Feedback: …" (cloud/src/feedback.js issueFor) split into its kind and the title typed. */
export function kindOf(title) {
  const m = /^(Bug|Idea|Feedback): (.*)$/s.exec(String(title));
  return m ? { kind: m[1].toLowerCase() === "feedback" ? "other" : m[1].toLowerCase(), title: m[2] } : { kind: "other", title: String(title) };
}

/** An issue's body split into what the person wrote and the details the app added (diagnostics, the log). */
export function splitBody(body) {
  const text = String(body ?? "");
  const at = text.indexOf("\n\n---\n\n");
  return at < 0 ? { text: text.trim(), details: "" } : { text: text.slice(0, at).trim(), details: text.slice(at + 7).trim() };
}

function summary(issue, emails) {
  const labels = labelsOf(issue);
  const { kind, title } = kindOf(issue.title);
  return {
    issue: issue.number, url: issue.html_url, kind, title,
    state: issue.state === "closed" ? "closed" : "open",
    reason: issue.state === "closed" ? (issue.state_reason === "not_planned" ? "not_planned" : "completed") : null,
    fixedIn: fixedIn(labels), comments: issue.comments ?? 0,
    createdAt: issue.created_at, updatedAt: issue.updated_at, closedAt: issue.closed_at ?? null,
    hasEmail: emails.has(issue.number),
  };
}

async function emailsFor(db, numbers) {
  if (numbers.length === 0) return new Map();
  const rows = (await db.prepare(`SELECT issue, email FROM feedback_contacts WHERE issue IN (${numbers.map(() => "?").join(",")})`).bind(...numbers).all()).results ?? [];
  return new Map(rows.map(r => [Number(r.issue), r.email]));
}

/** The app's feedback, the 100 changed most recently: open ones first, then closed, each newest first. */
export async function list(env, db, fetchFn = fetch) {
  const issues = (await github(env, fetchFn, `issues?state=all&labels=${encodeURIComponent(LABEL)}&sort=updated&direction=desc&per_page=100`)).filter(i => !i.pull_request);
  const emails = await emailsFor(db, issues.map(i => i.number));
  const items = issues.map(i => summary(i, emails));
  items.sort((a, b) => (a.state === b.state ? 0 : a.state === "open" ? -1 : 1) || String(b.updatedAt).localeCompare(String(a.updatedAt)));
  return { items };
}

async function fromApp(env, issue, fetchFn) {
  if (!Number.isInteger(issue) || issue <= 0) throw fail("Pick an issue.");
  const found = await github(env, fetchFn, `issues/${issue}`);
  if (found.pull_request || !labelsOf(found).includes(LABEL)) throw fail("That issue wasn't sent from the app.", 404);
  return found;
}

/** One issue: what was sent, the details, every comment (the owner's marked: those are what the app shows), the email. */
export async function detail(env, db, issue, fetchFn = fetch) {
  const found = await fromApp(env, issue, fetchFn);
  const comments = found.comments > 0 ? await github(env, fetchFn, `issues/${issue}/comments?per_page=100`) : [];
  const email = (await emailsFor(db, [issue])).get(issue) ?? null;
  return {
    ...summary(found, new Map(email ? [[issue, email]] : [])),
    ...splitBody(found.body),
    email,
    thread: comments.map(c => ({ id: c.id, body: String(c.body ?? ""), at: c.created_at, by: c.user?.login ?? "", yours: c.author_association === "OWNER" })),
  };
}

/**
 * Replies, closes or reopens. {issue, action: "reply", body, close?: "completed"|"not_planned"} posts the reply (and
 * closes the issue after it, if asked); {action: "close", reason} and {action: "reopen"} change only the state.
 */
export async function act(env, db, { issue, action, body, close, reason } = {}, fetchFn = fetch) {
  if (!["reply", "close", "reopen"].includes(action)) throw fail("Unknown action.");
  const text = typeof body === "string" ? body.trim() : "";
  if (action === "reply" && text.length === 0) throw fail("Write a reply first.");
  if (text.length > MAX.reply) throw fail(`Keep a reply under ${MAX.reply} characters.`);
  const closeAs = action === "close" ? reason : action === "reply" ? close : undefined;
  if (closeAs !== undefined && closeAs !== null && !REASONS.includes(closeAs)) throw fail("Close as done or not planned.");
  await fromApp(env, issue, fetchFn);
  if (action === "reply") await github(env, fetchFn, `issues/${issue}/comments`, { method: "POST", body: JSON.stringify({ body: text }) });
  if (closeAs) await github(env, fetchFn, `issues/${issue}`, { method: "PATCH", body: JSON.stringify({ state: "closed", state_reason: closeAs }) });
  if (action === "reopen") await github(env, fetchFn, `issues/${issue}`, { method: "PATCH", body: JSON.stringify({ state: "open", state_reason: "reopened" }) });
  // The Worker's kept answer for this issue goes, so the sender's app sees the change at its next check.
  await db.prepare(`DELETE FROM feedback_status WHERE issue = ?1`).bind(issue).run();
  return detail(env, db, issue, fetchFn);
}

// ---- Saved replies ----

export async function replies(db) {
  const rows = (await db.prepare(`SELECT id, name, text, updated_at AS updatedAt FROM admin_replies ORDER BY name COLLATE NOCASE, id`).all()).results ?? [];
  return rows.map(r => ({ ...r, id: Number(r.id) }));
}

/** Adds a saved reply ({name, text}) or changes one ({id, name, text}); returns its id. */
export async function saveReply(db, { id, name, text } = {}, now = Date.now()) {
  const n = typeof name === "string" ? name.trim() : "", t = typeof text === "string" ? text.trim() : "";
  if (n.length === 0) throw fail("Give the saved reply a name.");
  if (n.length > MAX.name) throw fail(`Keep the name under ${MAX.name} characters.`);
  if (t.length === 0) throw fail("A saved reply needs some text.");
  if (t.length > MAX.reply) throw fail(`Keep a reply under ${MAX.reply} characters.`);
  if (id !== undefined && id !== null) {
    if (!Number.isInteger(id)) throw fail("Bad saved reply.");
    const r = await db.prepare(`UPDATE admin_replies SET name = ?1, text = ?2, updated_at = ?3 WHERE id = ?4`).bind(n, t, now, id).run();
    if (!r.meta?.changes) throw fail("That saved reply is gone.", 404);
    return id;
  }
  const { n: count } = await db.prepare(`SELECT COUNT(*) AS n FROM admin_replies`).first();
  if (Number(count) >= MAX.saved) throw fail(`Keep at most ${MAX.saved} saved replies.`);
  const r = await db.prepare(`INSERT INTO admin_replies (name, text, updated_at) VALUES (?1, ?2, ?3)`).bind(n, t, now).run();
  return Number(r.meta.last_row_id);
}

export async function deleteReply(db, id) {
  if (!Number.isInteger(id)) throw fail("Bad saved reply.");
  await db.prepare(`DELETE FROM admin_replies WHERE id = ?1`).bind(id).run();
}
