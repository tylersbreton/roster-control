// Shows the email someone left with their feedback (kept private, never in the public issue).
// Usage: FEEDBACK_ADMIN_KEY=... node tools/feedback-contact.mjs <issue number>
// The key is the FEEDBACK_ADMIN_KEY repository secret (see cloud/README.md → Feedback).
const issue = Number(process.argv[2]);
const key = process.env.FEEDBACK_ADMIN_KEY;
const base = process.env.ROSTERCONTROL_META_URL ?? "https://roster-control-meta.tyler-breton.workers.dev";
if (!Number.isInteger(issue) || issue <= 0 || !key) {
  console.error("Usage: FEEDBACK_ADMIN_KEY=... node tools/feedback-contact.mjs <issue number>");
  process.exitCode = 1;
} else {
  const response = await fetch(`${base.replace(/\/$/, "")}/v1/feedback/contact/${issue}`, { headers: { Authorization: `Bearer ${key}` } });
  const body = await response.json().catch(() => ({}));
  if (response.ok) console.log(`Issue #${body.issue}: ${body.email}`);
  else {
    console.error(body.error ?? `Failed (${response.status})`);
    process.exitCode = 1;
  }
}
