// Cloudflare Access check for the admin dashboard. Access sits in front of the site and lets only the admins' emails
// through; this checks its signed token again on every request (defense in depth: a request that somehow skips
// Access, such as a misconfigured preview address, still gets nothing). Fails closed: if Access isn't configured,
// nothing is served.
//
// Access sends a JWT in the Cf-Access-Jwt-Assertion header (and the CF_Authorization cookie), signed with the team's
// keys at https://<team>.cloudflareaccess.com/cdn-cgi/access/certs, with the application's AUD tag as its audience.

let cachedKeys = { url: "", at: 0, keys: [] };
const KEY_TTL_MS = 60 * 60 * 1000;

const b64url = s => Uint8Array.from(atob(s.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(s.length / 4) * 4, "=")), c => c.charCodeAt(0));

export function tokenOf(request) {
  const header = request.headers.get("Cf-Access-Jwt-Assertion");
  if (header) return header;
  const cookie = /(?:^|;\s*)CF_Authorization=([^;]+)/.exec(request.headers.get("Cookie") ?? "");
  return cookie ? cookie[1] : null;
}

async function keysFor(teamDomain, fetcher) {
  const url = `https://${teamDomain}/cdn-cgi/access/certs`;
  if (cachedKeys.url === url && Date.now() - cachedKeys.at < KEY_TTL_MS) return cachedKeys.keys;
  const response = await fetcher(url);
  if (!response.ok) throw new Error(`Access keys: ${response.status}`);
  const { keys } = await response.json();
  cachedKeys = { url, at: Date.now(), keys: keys ?? [] };
  return cachedKeys.keys;
}

/**
 * The signed-in admin's email when the token is valid for this application, else null.
 * teamDomain: "<team>.cloudflareaccess.com"; aud: the Access application's AUD tag.
 */
export async function verify(token, { teamDomain, aud, now = Date.now(), fetcher = fetch }) {
  if (!token || !teamDomain || !aud) return null;
  const parts = token.split(".");
  if (parts.length !== 3) return null;
  let header, payload;
  try {
    header = JSON.parse(new TextDecoder().decode(b64url(parts[0])));
    payload = JSON.parse(new TextDecoder().decode(b64url(parts[1])));
  } catch {
    return null;
  }
  if (header.alg !== "RS256") return null;
  const audiences = Array.isArray(payload.aud) ? payload.aud : [payload.aud];
  if (!audiences.includes(aud)) return null;
  if (payload.iss !== `https://${teamDomain}`) return null;
  const seconds = now / 1000;
  if (typeof payload.exp !== "number" || payload.exp < seconds - 30) return null;
  if (typeof payload.nbf === "number" && payload.nbf > seconds + 30) return null;
  const jwk = (await keysFor(teamDomain, fetcher)).find(k => k.kid === header.kid);
  if (!jwk) return null;
  const key = await crypto.subtle.importKey("jwk", jwk, { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" }, false, ["verify"]);
  const ok = await crypto.subtle.verify("RSASSA-PKCS1-v1_5", key, b64url(parts[2]), new TextEncoder().encode(`${parts[0]}.${parts[1]}`));
  return ok ? String(payload.email ?? payload.sub ?? "admin") : null;
}

export function resetKeyCache() {
  cachedKeys = { url: "", at: 0, keys: [] };
}

/** A request from the dashboard's own page (its Origin, and the browser's Sec-Fetch-Site when sent): changes need it. */
export function sameOrigin(request) {
  const origin = request.headers.get("Origin");
  const site = request.headers.get("Sec-Fetch-Site");
  return origin === new URL(request.url).origin && (site === null || site === "same-origin");
}
