// GET /api/all?range=7d   everything the dashboard shows from the server, each part ok or with its error
// GET /api/live           the last hour by minute and the last five minutes by country
import { usage, live, cloudflare, storage, errors, downloads, part, rangeOf } from "../../lib/data.mjs";

const json = body => new Response(JSON.stringify(body), { headers: { "Content-Type": "application/json; charset=utf-8" } });

export async function onRequestGet({ request, env, params, data }) {
  const name = [params.path ?? []].flat().join("/");
  const range = rangeOf(new URL(request.url).searchParams.get("range"));
  if (name === "live") return json({ at: new Date().toISOString(), live: await part(() => live(env)) });
  if (name !== "all") return new Response("Not found", { status: 404 });
  const [u, c, s, e, d] = await Promise.all([
    part(() => usage(env, range)),
    part(() => cloudflare(env, range)),
    part(() => storage(env.DB)),
    part(() => errors(env.DB)),
    part(() => downloads(env.DB)),
  ]);
  return json({ at: new Date().toISOString(), range, admin: data.email, usage: u, cloudflare: c, storage: s, errors: e, downloads: d });
}
