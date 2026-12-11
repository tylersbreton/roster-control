// Sets up Cloudflare Access in front of the admin dashboard (admin/), idempotently: run again to change the admins.
//
//   CLOUDFLARE_ACCOUNT_ID, CLOUDFLARE_ADMIN_TOKEN  (Access: Apps and Policies Edit; Access: Organizations, Identity
//                                                   Providers, and Groups Edit)
//   ADMIN_EMAILS                                   comma-separated emails allowed in (a repository secret; never logged)
//   node tools/admin-access.mjs [--github-output <file>]
//
// Makes sure the account has an Access organization (Zero Trust must have been turned on once in the dashboard) and a
// one-time PIN login (Cloudflare emails a code), then creates or updates the "Roster Control admin" application on
// roster-control-admin.pages.dev and its preview addresses, allowing only ADMIN_EMAILS. Prints the team domain and the
// application's AUD tag (not secret), which the dashboard checks every request against (admin/lib/access.mjs).

import { appendFileSync } from "node:fs";

const ACCOUNT = process.env.CLOUDFLARE_ACCOUNT_ID;
const TOKEN = process.env.CLOUDFLARE_ADMIN_TOKEN;
const EMAILS = (process.env.ADMIN_EMAILS ?? "").split(/[,\s]+/).map(e => e.trim().toLowerCase()).filter(e => /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(e));
export const APP_NAME = "Roster Control admin";
export const DOMAIN = "roster-control-admin.pages.dev";

const fail = message => { console.error(`::error::${message}`); process.exit(1); };
if (!ACCOUNT || !TOKEN) fail("Set CLOUDFLARE_ACCOUNT_ID and CLOUDFLARE_ADMIN_TOKEN (see admin/README.md).");
if (EMAILS.length === 0) fail("Set the ADMIN_EMAILS secret to the admins' emails, comma-separated (see admin/README.md).");

async function api(method, path, body) {
  const response = await fetch(`https://api.cloudflare.com/client/v4/accounts/${ACCOUNT}${path}`, {
    method, headers: { Authorization: `Bearer ${TOKEN}`, "Content-Type": "application/json" }, body: body ? JSON.stringify(body) : undefined,
  });
  const json = await response.json().catch(() => ({}));
  if (!response.ok || json.success === false) {
    const message = json.errors?.map(e => `${e.code}: ${e.message}`).join("; ") || String(response.status);
    throw new Error(`${method} ${path}: ${message}`);
  }
  return json.result;
}

let org;
try {
  org = await api("GET", "/access/organizations");
} catch (e) {
  fail(`No Access organization (${e.message}). Turn on Zero Trust once: Cloudflare dashboard → Zero Trust → pick a team name and the Free plan (see admin/README.md).`);
}
const teamDomain = org.auth_domain;
if (!teamDomain) fail("The Access organization has no team domain yet; finish Zero Trust setup in the dashboard.");

const idps = await api("GET", "/access/identity_providers");
let otp = idps.find(p => p.type === "onetimepin");
otp ??= await api("POST", "/access/identity_providers", { name: "One-time PIN", type: "onetimepin", config: {} });

const app = {
  name: APP_NAME,
  type: "self_hosted",
  domain: DOMAIN,
  self_hosted_domains: [DOMAIN, `*.${DOMAIN}`],
  session_duration: "24h",
  allowed_idps: [otp.id],
  auto_redirect_to_identity: true,
  app_launcher_visible: false,
  skip_interstitial: true,
};
const apps = await api("GET", "/access/apps");
const existing = apps.find(a => a.name === APP_NAME);
const saved = existing ? await api("PUT", `/access/apps/${existing.id}`, { ...existing, ...app }) : await api("POST", "/access/apps", app);

const policy = { name: "Admins", decision: "allow", precedence: 1, include: EMAILS.map(email => ({ email: { email } })), exclude: [], require: [] };
const policies = await api("GET", `/access/apps/${saved.id}/policies`);
const mine = policies.find(p => p.name === "Admins");
if (mine) await api("PUT", `/access/apps/${saved.id}/policies/${mine.id}`, policy);
else await api("POST", `/access/apps/${saved.id}/policies`, policy);
// Anything else on this application (added by hand) would widen who gets in: say so rather than remove it.
const others = policies.filter(p => p.name !== "Admins");
if (others.length) console.log(`::warning::The application has ${others.length} other ${others.length === 1 ? "policy" : "policies"} besides "Admins"; check them in the Zero Trust dashboard.`);

console.log(`Access: ${existing ? "updated" : "created"} "${APP_NAME}" on ${DOMAIN} (team ${teamDomain}) for ${EMAILS.length} ${EMAILS.length === 1 ? "admin" : "admins"}.`);
const out = process.argv.indexOf("--github-output");
if (out > 0) appendFileSync(process.argv[out + 1], `team_domain=${teamDomain}\naud=${saved.aud}\n`);
