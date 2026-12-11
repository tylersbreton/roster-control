// Every request (pages, scripts, data) needs a valid Cloudflare Access sign-in: see lib/access.mjs. Also sets strict
// security headers. For local development only, ADMIN_DEV=1 (in .dev.vars, never in production) lets localhost in.
import { tokenOf, verify } from "../lib/access.mjs";

const SECURITY = {
  "Content-Security-Policy": "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self' https://api.github.com; frame-ancestors 'none'; base-uri 'none'; form-action 'none'",
  "X-Content-Type-Options": "nosniff",
  "Referrer-Policy": "no-referrer",
  "X-Frame-Options": "DENY",
  "Permissions-Policy": "geolocation=(), camera=(), microphone=()",
};

export async function onRequest(context) {
  const { request, env } = context;
  const local = env.ADMIN_DEV === "1" && ["localhost", "127.0.0.1"].includes(new URL(request.url).hostname);
  let email = local ? "local developer" : null;
  if (!local) {
    try {
      email = await verify(tokenOf(request), { teamDomain: env.ACCESS_TEAM_DOMAIN, aud: env.ACCESS_AUD });
    } catch {
      email = null;
    }
  }
  if (!email) {
    return new Response(env.ACCESS_AUD ? "Sign in through Cloudflare Access to see this page." : "Cloudflare Access isn't set up for this site yet.",
      { status: 403, headers: { "Content-Type": "text/plain; charset=utf-8", "Cache-Control": "no-store", ...SECURITY } });
  }
  context.data.email = email;
  const response = await context.next();
  const headers = new Headers(response.headers);
  for (const [k, v] of Object.entries(SECURITY)) headers.set(k, v);
  headers.set("Cache-Control", "no-store");
  return new Response(response.body, { status: response.status, statusText: response.statusText, headers });
}
