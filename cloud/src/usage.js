// Request counts for the admin dashboard (admin/): what the apps ask this Worker for, counted in Cloudflare Workers
// Analytics Engine (the USAGE binding). One data point a request, holding only:
//
//   blob1 kind       what was asked: "meta.day", "riot.matches", "share.create"… (kindOf)
//   blob2 country    two-letter country code from Cloudflare (request.cf.country), "XX" when unknown
//   blob3 region     state/province name from Cloudflare (request.cf.region), "" when unknown
//   blob4 platform   the app's platform from its User-Agent: windows, ios, android, macos, linux, or android-test (Google
//                    Play's pre-launch test devices); "app" for apps before 1.17 (they don't say), "browser" or "other"
//                    for anything else
//   blob5 version    the app's version from its User-Agent ("1.17.0"), "1.16 or older", or ""
//   blob6 status     the HTTP status answered ("200", "429"…)
//   blob7 cache      "hit" when Cloudflare's edge cache answered, else "miss"
//   double1          1 (a request; Analytics Engine may sample, so sums use _sample_interval)
//   double2          milliseconds taken
//
// No IP address, no identifier, nothing from the request body: the counts can't tell one person from another.
// Analytics Engine keeps data points for three months.

const KINDS = {
  "/": "index", "/v1": "index",
  "/v1/days": "meta.days", "/v1/patch-changes": "meta.patch-changes", "/v1/next-patch": "meta.next-patch", "/v1/patch-items": "meta.patch-items", "/v1/downloads": "downloads",
  "/v1/share": "share.create", "/v1/share/claim": "share.claim",
  "/v1/gallery": "gallery.list", "/v1/gallery/week": "gallery.week", "/v1/gallery/publish": "gallery.publish", "/v1/gallery/update": "gallery.update",
  "/v1/gallery/unpublish": "gallery.unpublish", "/v1/gallery/copy": "gallery.copy", "/v1/gallery/report": "gallery.report",
  "/v1/sync/get": "sync.get", "/v1/sync/put": "sync.put", "/v1/sync/delete": "sync.delete",
  "/v1/feedback": "feedback", "/v1/feedback/status": "feedback.status", "/v1/errors": "errors",
  "/v1/riot/account": "riot.account", "/v1/riot/match-ids": "riot.match-ids", "/v1/riot/matches": "riot.matches",
  "/v1/riot/profile": "riot.profile", "/v1/riot/ranks": "riot.ranks", "/v1/riot/timeline": "riot.timeline",
};

/** What a request asked for, as a short name (unknown paths are "other", so the counts can't fill up with junk). */
export function kindOf(pathname) {
  if (KINDS[pathname]) return KINDS[pathname];
  if (/^\/v1\/day\/\d{4}-\d{2}-\d{2}$/.test(pathname)) return "meta.day";
  if (pathname.startsWith("/v1/admin/") || pathname.startsWith("/v1/feedback/contact/")) return "admin";
  return "other";
}

const PLATFORMS = { windows: "windows", ios: "ios", ipados: "ios", iphone: "ios", ipad: "ios", android: "android", "android test lab": "android-test", macos: "macos", "mac os": "macos", linux: "linux" };

/**
 * The app's platform and version from its User-Agent: "RosterControl/1.17.0 (Windows; 10.0.26100)" from 1.17 on;
 * "RosterControl/1.0" (every earlier version, on every platform) is "app" and "1.16 or older".
 */
export function clientOf(userAgent) {
  const ua = userAgent ?? "";
  const app = /^RosterControl\/(\d+\.\d+(?:\.\d+)?)(?:\s*\(([^;)]*))?/.exec(ua);
  if (app) {
    const [, version, platform] = app;
    if (version === "1.0" && platform === undefined) return { platform: "app", version: "1.16 or older" };
    return { platform: PLATFORMS[(platform ?? "").trim().toLowerCase()] ?? "app", version };
  }
  if (/Mozilla\//.test(ua)) return { platform: "browser", version: "" };
  return { platform: "other", version: "" };
}

/** Counts one request. Never throws: counting must not break the request it counts. */
export function record(env, request, { kind, status, ms, cached }) {
  try {
    if (!env?.USAGE?.writeDataPoint) return;
    const cf = request.cf ?? {};
    const { platform, version } = clientOf(request.headers.get("User-Agent"));
    env.USAGE.writeDataPoint({
      indexes: [kind],
      blobs: [kind, String(cf.country ?? "XX").slice(0, 2), String(cf.region ?? "").slice(0, 64), platform, version.slice(0, 24), String(status), cached ? "hit" : "miss"],
      doubles: [1, Math.max(0, Math.round(ms))],
    });
  } catch {
    // Counting is best effort.
  }
}
