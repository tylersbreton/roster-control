// Made-up data in the shape of /api/all, /api/live and GitHub's API, for previewing the layout (?demo). The page says
// so in a banner whenever it's on. The same numbers every time, except that they creep up as the minutes pass (and the
// live part is random), so the page's refreshes have something to show.

let seed = 7;
const rand = () => ((seed = (seed * 16807) % 2147483647) - 1) / 2147483646;
const pick = (list, weights) => { let r = rand() * weights.reduce((a, b) => a + b, 0); for (let i = 0; i < list.length; i++) if ((r -= weights[i]) <= 0) return list[i]; return list.at(-1); };

const COUNTRIES = [["US", 40], ["CA", 9], ["BR", 7], ["DE", 6], ["GB", 6], ["FR", 5], ["KR", 5], ["MX", 4], ["ES", 4], ["PL", 3], ["JP", 3], ["AU", 3], ["PH", 2], ["VN", 2], ["TR", 2], ["SE", 1], ["NL", 1], ["AR", 1], ["CL", 1], ["TW", 1]];
const REGIONS = { US: ["California", "Texas", "New York", "Florida", "Illinois", "Washington", "Ohio"], CA: ["Ontario", "Quebec", "British Columbia", "Alberta"], BR: ["São Paulo", "Rio de Janeiro", "Minas Gerais"], DE: ["Bavaria", "Berlin", "Hesse"] };
const KINDS = [["meta.day", 30], ["meta.days", 22], ["riot.profile", 14], ["riot.match-ids", 12], ["riot.matches", 10], ["riot.timeline", 8], ["riot.account", 2], ["share.create", 2], ["share.claim", 2], ["downloads", 3], ["feedback", 0.5], ["errors", 0.6], ["other", 1.5], ["preflight", 0.5]];
// Platform and version shares (the made-up apps), nudged per country below.
const CLIENTS = [["windows", "1.17.0", 46], ["windows", "1.16.1", 10], ["ios", "1.17.0", 20], ["ios", "1.16.0", 5], ["android", "1.17.0", 7], ["app", "1.16 or older", 8], ["android-test", "1.17.0", 2], ["browser", "", 4]];
const RANGE = { "1h": [12, 300_000], "24h": [24, 3_600_000], "7d": [56, 3 * 3_600_000], "30d": [30, 86_400_000], "90d": [90, 86_400_000] };

export function all(range) {
  seed = 7;
  const [points, step] = RANGE[range] ?? RANGE["7d"];
  const now = Math.floor(Date.now() / step) * step;
  const series = [];
  const scale = step / 3_600_000;
  for (let i = 0; i < points; i++) {
    const t = new Date(now - (points - 1 - i) * step).toISOString();
    const hour = new Date(t).getUTCHours();
    const daily = 0.55 + 0.45 * Math.sin(((hour - 6) / 24) * 2 * Math.PI);
    const growth = 0.7 + (0.6 * i) / points;
    // The newest bucket is still filling up.
    const filled = i === points - 1 ? 0.15 + 0.85 * ((Date.now() % step) / step) : 1;
    for (const [kind, w] of KINDS) series.push({ t, kind, n: Math.round(w * 4 * scale * (step >= 86_400_000 ? 1 : daily) * growth * filled * (0.8 + 0.4 * rand())) });
  }
  const total = series.reduce((n, s) => n + s.n, 0);
  // The map's rows (country × region × kind × platform × version), and the totals the Worker side adds up from them.
  const places = [];
  const weight = COUNTRIES.reduce((n, c) => n + c[1], 0);
  for (const [country, w] of COUNTRIES) {
    const list = REGIONS[country] ?? [];
    const shares = [];
    let left = 1;
    list.forEach((region, i) => { const s = left * (i === list.length - 1 ? 0.7 : 0.38); left -= s; shares.push([region, s]); });
    shares.push(["", left]);
    const tilt = CLIENTS.map(([platform, , cw]) => cw * (platform === "ios" && ["US", "KR", "JP"].includes(country) ? 1.8 : platform === "android" && ["BR", "MX", "PH", "VN"].includes(country) ? 3 : 0.6 + 0.8 * rand()));
    const tiltSum = tilt.reduce((a, b) => a + b, 0);
    for (const [kind, kw] of KINDS) {
      const n = (total * (w / weight) * kw) / 116 * (0.7 + 0.6 * rand());
      for (const [region, rs] of shares) CLIENTS.forEach(([platform, version], i) => {
        const v = Math.round(n * rs * (tilt[i] / tiltSum));
        if (v > 0) places.push({ country, region, kind, platform, version, n: v });
      });
    }
  }
  const add = (rows, keyOf, make) => { const m = new Map(); for (const r of rows) { const k = keyOf(r); const o = m.get(k) ?? make(r); o.n += r.n; m.set(k, o); } return [...m.values()]; };
  const countries = add(places, r => r.country + "|" + r.kind, r => ({ country: r.country, kind: r.kind, n: 0 }));
  const regionTotals = add(places, r => r.country + "|" + r.region, r => ({ country: r.country, region: r.region, n: 0 }));
  const regions = add(regionTotals.map(r => (r.n < 5 ? { ...r, region: "" } : r)), r => r.country + "|" + r.region, r => ({ country: r.country, region: r.region, n: 0 }));
  const clients = [["windows", "1.17.0", 0.48], ["windows", "1.16 or older", 0.1], ["ios", "1.17.0", 0.22], ["ios", "1.16.0", 0.05], ["app", "1.16 or older", 0.08], ["browser", "", 0.05], ["other", "", 0.02]]
    .map(([platform, version, w]) => ({ platform, version: version === "1.16 or older" && platform === "windows" ? "1.16.1" : version, n: Math.round(total * w) }));
  const kinds = KINDS.flatMap(([kind, w]) => {
    const n = Math.round((total * w) / 116);
    const failed = kind === "other" ? Math.round(n * 0.9) : kind.startsWith("riot.") ? Math.round(n * 0.02) : Math.round(n * 0.003);
    const hit = kind.startsWith("meta.") ? Math.round((n - failed) * 0.7) : 0;
    const ms = kind.startsWith("riot.") ? 420 : kind.startsWith("meta.") ? 60 : 35;
    return [
      { kind, status: "200", cache: "miss", n: n - failed - hit, ms: (n - failed - hit) * ms },
      { kind, status: "200", cache: "hit", n: hit, ms: hit * 4 },
      { kind, status: kind === "other" ? "404" : "429", cache: "miss", n: failed, ms: failed * 20 },
    ].filter(k => k.n > 0);
  });
  const days = n => Array.from({ length: n }, (_, i) => new Date(Date.now() - (n - 1 - i) * 86_400_000).toISOString().slice(0, 10));
  const releaseDays = [];
  const tags = ["v1.14.0", "v1.15.0", "v1.16.0", "v1.17.0"];
  days(40).forEach((day, d) => tags.forEach((tag, k) => {
    const age = d - k * 9;
    if (age < 0) return;
    const crawler = 3;
    const row = { day, tag, install: crawler + Math.round(age * (3 + k)), update_full: crawler + 1 + Math.round(age * 0.6), update_delta: crawler + Math.round(age * (5 + k)), crawler };
    // The Mac from 1.17.0 on: a full package only (no older Mac release to make a delta from).
    if (tag === "v1.17.0") Object.assign(row, { mac_install: crawler + Math.round(age * 1.5), mac_update_full: crawler + Math.round(age * 0.4), mac_update_delta: 0, mac_crawler: crawler });
    releaseDays.push(row);
  }));
  const appStore = days(26).map((day, i) => ({ day, install: Math.round(4 + i * 0.6 + rand() * 5), redownload: Math.round(rand() * 3), update: i > 12 ? Math.round(10 + rand() * 8) : 0 }));
  const hours = Array.from({ length: Math.min(points * scale, 24 * 30) }, (_, i) => new Date(Math.floor(Date.now() / 3_600_000) * 3_600_000 - (Math.min(points * scale, 720) - 1 - i) * 3_600_000).toISOString());
  const errorKinds = [
    { id: "a1", type: "System.NullReferenceException", message: "Object reference not set to an instance of an object.", frames: "at RosterControl.UI.ViewModels.InsightsViewModel.RefreshJungle()",
      stack: "System.NullReferenceException: Object reference not set to an instance of an object.\n   at RosterControl.UI.ViewModels.InsightsViewModel.RefreshJungle() in …\\InsightsViewModel.Jungle.cs:line 52\n   at RosterControl.UI.ViewModels.InsightsViewModel.RefreshEarly()",
      context: "Insights", os: "Windows 10.0.26100", firstSeen: Date.now() - 5 * 86_400_000, lastSeen: Date.now() - 3_600_000, count: 14, lastVersion: "1.17.0", lastPlatform: "windows",
      versions: { "1.17.0": 14 }, platforms: { windows: 11, ios: 3 } },
    { id: "b2", type: "System.IO.IOException", message: "The process cannot access the file because it is being used by another process.", frames: "at RosterControl.Infrastructure.BackupService.WriteAsync()",
      stack: "System.IO.IOException: The process cannot access the file …\\roster-2026-12-10.json because it is being used by another process.\n   at RosterControl.Infrastructure.BackupService.WriteAsync()",
      context: "Settings", os: "Windows 10.0.22631", firstSeen: Date.now() - 12 * 86_400_000, lastSeen: Date.now() - 2 * 86_400_000, count: 4, lastVersion: "1.17.0", lastPlatform: "windows",
      versions: { "1.17.0": 4 }, platforms: { windows: 4 } },
  ];
  return {
    at: new Date().toISOString(), range, admin: "demo@example.com",
    usage: { ok: true, data: { range, series, countries, regions, places, clients, kinds } },
    cloudflare: { ok: true, data: {
      since: hours[0], clamped: range === "90d",
      workers: hours.flatMap((t, i) => [{ t, status: "success", requests: Math.round(40 + 30 * Math.sin(i / 4) + rand() * 20), errors: 0 }, ...(i % 37 === 5 ? [{ t, status: "scriptThrewException", requests: 2, errors: 2 }] : [])]),
      d1: days(Math.min(30, points)).map(day => ({ day, reads: Math.round(900 + rand() * 500), writes: Math.round(120 + rand() * 90), rowsRead: 0, rowsWritten: 0 })),
      databaseSize: { bytes: 187_400_000, asOf: days(1)[0] },
      today: { day: days(1)[0], workerRequests: 18_240, d1RowsRead: 1_320_000, d1RowsWritten: 15_400 },
    } },
    storage: { ok: true, data: {
      games: { total: 48_213 + (Math.floor(Date.now() / 60_000) % 1000) * 7, lastDay: 1_204, oldest: null, newest: null,
        queues: [{ queue: 420, n: 25_102 }, { queue: 450, n: 9_830 }, { queue: 440, n: 6_204 }, { queue: 400, n: 5_877 }, { queue: 490, n: 1_200 }],
        regions: [{ platform: "na1", n: 30_100 }, { platform: "euw1", n: 9_900 }, { platform: "br1", n: 5_100 }, { platform: "kr", n: 3_113 }],
        fetched: days(30).map((day, i) => ({ day, n: Math.round(700 + i * 18 + rand() * 300) })) },
      timelines: { total: 21_870, lastDay: 640 }, removedPlayers: 2, activeShares: 3, syncSpaces: { total: 48, bytes: 3_900_000, lastMonth: 41 }, feedbackEmails: 11,
      metaStats: { days: 60, latestDay: days(1)[0], updatedAt: new Date().toISOString(), matchupsLatestDay: 13_208 },
      releaseDownloads: { days: 40, latest: days(1)[0] }, appStore: { days: 26, latest: days(2)[0] },
      appErrors: { kinds: 2, reports: 18 }, workerErrors: { kinds: 1, reports: 3 },
    } },
    errors: { ok: true, data: {
      app: { kinds: errorKinds, days: days(14).flatMap((day, i) => [{ day, platform: "windows", n: i % 3 === 0 ? 2 : 1 }, ...(i % 4 === 1 ? [{ day, platform: "ios", n: 1 }] : [])]) },
      worker: { kinds: [{ id: "w1", kind: "riot.matches", message: "D1_ERROR: too many SQL variables", stack: "", firstSeen: Date.now() - 9 * 86_400_000, lastSeen: Date.now() - 6 * 86_400_000, count: 3 }], days: [] },
    } },
    downloads: { ok: true, data: { releaseDays, appStore: { kinds: ["install", "redownload", "update"], days: appStore } } },
    gallery: { ok: true, data: { builds: galleryBuilds.filter(b => b.hidden || b.reports > b.reviewed).map(b => ({ ...b, waiting: Math.max(0, b.reports - b.reviewed) })),
      totals: { builds: 212 + galleryBuilds.length, copies: 4_830, hidden: galleryBuilds.filter(b => b.hidden).length } } },
    budget: budget(),
  };
}

// Reported builds the demo's Keep / Take down / Put back / Delete buttons change.
const galleryBuilds = [
  { id: "k7d2mq4x9a", champion: "Ahri", role: "Middle", patch: "16.24", name: "Free elo build", description: "Best build, visit my site for more", nickname: "", copies: 2, reports: 3, reviewed: 0, hidden: false, updatedAt: Date.now() - 3 * 3_600_000, reasons: { spam: 2, text: 1 } },
  { id: "p3w8zt5b2c", champion: "Zed", role: null, patch: "16.23", name: "Tank Zed", description: "", nickname: "jokes", copies: 14, reports: 1, reviewed: 0, hidden: false, updatedAt: Date.now() - 26 * 3_600_000, reasons: { broken: 1 } },
  { id: "m2q7rv6d3e", champion: "Lux", role: "Support", patch: "16.24", name: "Rude name", description: "", nickname: "", copies: 0, reports: 4, reviewed: 4, hidden: true, updatedAt: Date.now() - 50 * 3_600_000, reasons: { text: 4 } },
];

export function galleryAction(id, action) {
  const i = galleryBuilds.findIndex(b => b.id === id);
  if (i < 0) return;
  const b = galleryBuilds[i];
  if (action === "delete") galleryBuilds.splice(i, 1);
  else Object.assign(b, { reviewed: b.reports, hidden: action === "hide" ? true : action === "restore" ? false : b.hidden });
}

function budget() {
  const reset = new Date(Math.floor(Date.now() / 86_400_000) * 86_400_000 + 86_400_000).toISOString();
  const m = (label, used, limit, free) => ({ label, used, limit, free, allowedNow: limit });
  return { day: reset.slice(0, 10), resets: reset, pace: 1, meters: {
    "ae.queries": m("Analytics Engine queries", 1_240, 7_000, 10_000), "d1.rows_read": m("Database rows read", 212_000, 1_000_000, 5_000_000),
    "d1.rows_written": m("Database rows written", 610, 10_000, 100_000), requests: m("API requests", 2_380, 15_000, 100_000) } };
}

export function live() {
  const end = Math.floor(Date.now() / 60_000) * 60_000;
  return {
    at: new Date().toISOString(),
    live: { ok: true, data: {
      minutes: Array.from({ length: 60 }, (_, i) => ({ t: new Date(end - (59 - i) * 60_000).toISOString(), n: Math.round(3 + 4 * Math.abs(Math.sin(i / 7)) + Math.random() * 5) })),
      recent: [["US", 21, "windows"], ["US", 9, "ios"], ["BR", 6, "android"], ["DE", 4, "windows"], ["KR", 3, "ios"], ["CA", 2, "windows"], ["GB", 3, "app"], ["JP", 2, "ios"], ["AU", 1, "windows"], ["MX", 2, "android"], ["PL", 1, "windows"]]
        .filter(([, n]) => Math.random() < 0.4 + n / 25)
        .map(([country, n, platform]) => ({ country, kind: Math.random() < 0.6 ? "meta.day" : "riot.matches", platform, version: platform === "app" ? "1.16 or older" : "1.17.0", n: Math.max(1, Math.round(n * (0.6 + Math.random() * 0.8))) })),
    } },
  };
}

export function github() {
  const ago = h => new Date(Date.now() - h * 3_600_000).toISOString();
  const run = (name, conclusion, h, branch = "main") => ({ name, status: "completed", conclusion, run_started_at: ago(h), created_at: ago(h), head_branch: branch, html_url: "https://github.com/" });
  return {
    at: new Date().toISOString(), error: null,
    releases: ["v1.17.0", "v1.16.0", "v1.15.0", "v1.14.0"].map((tag, k) => ({ tag_name: tag, draft: false, assets: [
      { name: "RosterControl-win-Portable.zip", download_count: 3 + (4 - k) * 60 }, { name: `RosterControl-${tag.slice(1)}-full.nupkg`, download_count: 4 + (4 - k) * 20 },
      { name: `RosterControl-${tag.slice(1)}-delta.nupkg`, download_count: 3 + (4 - k) * 140 }, { name: "RELEASES", download_count: 3 },
      ...(k === 0 ? [{ name: "RosterControl-osx-Portable.zip", download_count: 3 + 70 }, { name: `RosterControl-${tag.slice(1)}-osx-full.nupkg`, download_count: 3 + 18 }, { name: "RELEASES-osx", download_count: 3 }] : [])] })),
    runs: [run("Meta stats", "success", 9), run("App Store downloads", "success", 4), run("CI", "success", 2, "admin-dashboard"), run("CI", "failure", 30, "riot-match-history"), run("Release", "success", 200)],
    issues: [
      { number: 41, title: "Bug: Insights crashes after filtering by jungle", labels: [{ name: "bug" }, { name: "from app" }], created_at: ago(20), html_url: "https://github.com/" },
      { number: 39, title: "Idea: show vision score per minute", labels: [{ name: "enhancement" }, { name: "from app" }], created_at: ago(70), html_url: "https://github.com/" },
    ],
  };
}
