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

// ---- The Data tab (made-up rows, kept in memory: removing works until the page reloads) ----
const hex = n => Array.from({ length: n }, () => "0123456789abcdef"[Math.floor(rand() * 16)]).join("");
let rows = null;
const removals = [];
function dataRows() {
  if (rows) return rows;
  seed = 11;
  const now = Date.now(), day = 86_400_000;
  const champions = ["Ahri", "Jinx", "Lee Sin", "Thresh", "Garen", "Lux", "Yasuo", "Ezreal", "Leona", "Darius"];
  const regions = ["na1", "na1", "na1", "euw1", "euw1", "kr", "br1", "eun1"];
  rows = {
    sync: Array.from({ length: 63 }, () => { const seen = now - Math.floor(rand() * 200) * day - Math.floor(rand() * day); return { id: hex(32), version: 1 + Math.floor(rand() * 400), size: 4_000 + Math.floor(rand() * 180_000), createdAt: seen - Math.floor(rand() * 60) * day, updatedAt: seen - Math.floor(rand() * 3) * day, seenAt: seen }; }),
    shares: Array.from({ length: 3 }, (_, i) => ({ id: hex(64), size: 2_000 + Math.floor(rand() * 40_000), createdAt: now - (i * 7 + 2) * 60_000, expiresAt: now + (28 - i * 7) * 60_000 })),
    feedback: Array.from({ length: 9 }, (_, i) => ({ id: 120 - i * 7, email: `${["sam", "alex", "jo", "kim", "riley", "max", "lee", "pat", "dana"][i]}@example.com`, createdAt: now - i * 9 * day })),
    appErrors: Array.from({ length: 14 }, (_, i) => ({ id: hex(20), type: ["System.NullReferenceException", "System.Net.Http.HttpRequestException", "System.IO.IOException", "System.InvalidOperationException"][i % 4], message: ["Object reference not set to an instance of an object.", "The SSL connection could not be established.", "The process cannot access the file because it is being used by another process.", "Sequence contains no elements"][i % 4], context: ["Roster", "Match history", "Builds", "Settings", "Meta"][i % 5], count: 1 + Math.floor(rand() * 60), firstSeen: now - (40 + i * 3) * day, lastSeen: now - i * 2 * day, lastVersion: "1.17.0", lastPlatform: ["windows", "ios", "android", "mac"][i % 4] })),
    workerErrors: Array.from({ length: 4 }, (_, i) => ({ id: hex(20), kind: ["riot.matches", "meta.day", "share.create", "riot.timeline"][i], message: ["Riot answered 503", "D1_ERROR: database is locked", "Too many subrequests", "timeout"][i], count: 1 + Math.floor(rand() * 9), firstSeen: now - (20 + i) * day, lastSeen: now - i * 4 * day })),
    games: Array.from({ length: 240 }, (_, i) => { const started = now - Math.floor(rand() * 400) * day; return { id: `${["NA1", "EUW1", "KR"][i % 3]}_${5_600_000_000 + Math.floor(rand() * 99_999_999)}`, platform: regions[Math.floor(rand() * regions.length)], queue: [420, 420, 440, 450, 400][i % 5], patch: `16.${String(24 - Math.floor((now - started) / (14 * day)) % 24).padStart(2, "0")}`, startedAt: started, fetchedAt: started + Math.floor(rand() * 30) * day, size: 6_000 + Math.floor(rand() * 90_000), player: ["TBiggs#1414", "Faker#KR1", "Doublelift#NA1"][i % 3] }; }),
    gallery: Array.from({ length: 22 }, (_, i) => ({ id: hex(10), champion: champions[i % champions.length], role: ["Middle", "Bottom", "Jungle", "Support", "Top", null][i % 6], patch: "16.24", name: ["Burst mid", "Crit ADC", "Early ganks", "Engage support", "Split push", "Poke"][i % 6], description: "", nickname: i % 3 ? "" : "Demo", copies: Math.floor(rand() * 300), reports: i % 7 === 0 ? 2 : 0, hidden: i === 7, createdAt: now - (i + 3) * day, updatedAt: now - i * day })),
  };
  return rows;
}
const DEMO_ORDERS = { recent: (a, b) => (b.seenAt ?? b.lastSeen ?? b.startedAt ?? b.updatedAt ?? b.createdAt) - (a.seenAt ?? a.lastSeen ?? a.startedAt ?? a.updatedAt ?? a.createdAt) };
function demoPick(kind, pick) {
  const all = dataRows()[kind];
  const age = r => r.seenAt ?? r.lastSeen ?? r.startedAt ?? r.updatedAt ?? r.createdAt;
  if (pick.ids) return all.filter(r => pick.ids.map(String).includes(String(r.id)));
  if (pick.days !== undefined) return all.filter(r => age(r) < Date.now() - pick.days * 86_400_000);
  if (pick.matching || pick.list) {
    const q = String(pick.q ?? "").trim().toLowerCase();
    return all.filter(r => (!q || JSON.stringify(r).toLowerCase().includes(q)) && (!pick.region || r.platform === pick.region));
  }
  return pick.all ? all : [];
}
export function dataList(kind, { q = "", region = "", order = "recent", page = 0 }) {
  const found = demoPick(kind, { list: true, q, region });
  const sorted = [...found].sort(DEMO_ORDERS.recent);
  if (order === "oldest") sorted.reverse();
  if (order === "largest") sorted.sort((a, b) => b.size - a.size);
  if (order === "most") sorted.sort((a, b) => b.count - a.count);
  if (order === "copies") sorted.sort((a, b) => b.copies - a.copies);
  if (order === "reports") sorted.sort((a, b) => b.reports - a.reports);
  const p = Number(page) || 0;
  const regions = kind === "games" ? [...dataRows().games.reduce((m, g) => m.set(g.platform, (m.get(g.platform) ?? 0) + 1), new Map())].map(([r, n]) => ({ region: r, n })).sort((a, b) => b.n - a.n) : undefined;
  return { kind, page: p, pageSize: 50, total: found.length, items: sorted.slice(p * 50, p * 50 + 50), ...(regions ? { regions } : {}) };
}
let demoRules = null;
const RULE_LABELS = { sync: "Synced copies", shares: "Share codes", feedback: "Feedback emails", appErrors: "App error reports", workerErrors: "Worker errors", games: "Riot games", gallery: "Shared builds" };
export function dataRules() {
  demoRules ??= [["games", 730, false], ["appErrors", 90, false], ["workerErrors", 90, false], ["gallery", 90, true]]
    .map(([kind, days, hidden], i) => ({ id: i + 1, kind, days, hidden, enabled: i === 1, lastRun: i === 1 ? Date.now() - 9 * 3_600_000 : null, lastRemoved: i === 1 ? 3 : null, lastError: null }));
  return demoRules.map(r => {
    const total = demoPick(r.kind, { days: r.days }).filter(x => !r.hidden || x.hidden).length;
    return { ...r, label: RULE_LABELS[r.kind], total, next: Math.min(total, 10_000) };
  });
}
export const dataAlerts = () => ({
  configured: { discord: true, usage: true, at: Date.now() - 4 * 60_000 },
  items: [
    { at: Date.now() - 2 * 3_600_000, kind: "errors.app", sent: true, text: "New app error: **System.IO.IOException** — The process cannot access the file because it is being used by another process. (Builds · windows 1.18.0)" },
    { at: Date.now() - 20 * 3_600_000, kind: "digest", sent: true, text: "Good morning. Since yesterday's digest:\n\nBuild gallery: 3 new reports on 2 builds:\n• Burst mid (Ahri) ×2\n• Poke (Lux) ×1" },
    { at: Date.now() - 2 * 86_400_000, kind: "hello", sent: true, text: "Alerts are on. You'll hear here about new app errors, a failing Worker and the free allowances running low, and get a digest each morning (14:00 UTC)." },
  ],
});
export function dataPost({ action, kind, pick, expect, rule, id }) {
  if (action === "rule") {
    dataRules();
    if (rule.id) Object.assign(demoRules.find(r => r.id === rule.id), rule);
    else demoRules.push({ ...rule, hidden: !!rule.hidden, id: Math.max(0, ...demoRules.map(r => r.id)) + 1, lastRun: null, lastRemoved: null, lastError: null });
    return { id: rule.id ?? demoRules.at(-1).id };
  }
  if (action === "deleteRule") { demoRules = demoRules.filter(r => r.id !== id); return { ok: true }; }
  if (action === "testAlert") return { ok: true };
  const picked = demoPick(kind, pick);
  const related = kind === "games" ? Math.round(picked.length * 0.4) : kind === "appErrors" || kind === "workerErrors" ? picked.length * 6 : kind === "gallery" ? sum(picked.map(b => b.reports)) : 0;
  if (action === "count") return { n: picked.length, related, writes: picked.length * 2 };
  if (picked.length !== expect) throw new Error(`That now picks ${picked.length}, not ${expect}: look again before removing.`);
  const gone = new Set(picked);
  rows[kind] = rows[kind].filter(r => !gone.has(r));
  removals.unshift({ at: Date.now(), admin: "you@example.com", kind, label: { sync: "Synced copies", shares: "Share codes", feedback: "Feedback emails", appErrors: "App error reports", workerErrors: "Worker errors", games: "Riot games", gallery: "Shared builds" }[kind], scope: pick.ids ? "picked" : pick.days !== undefined ? `older than ${pick.days} days` : pick.matching ? "matching a search" : "all", count: picked.length });
  return { removed: picked.length, related };
}
const sum = list => list.reduce((a, b) => a + b, 0);
export const dataLog = () => removals.length ? removals : [{ at: Date.now() - 3 * 86_400_000, admin: "you@example.com", kind: "games", label: "Riot games", scope: "older than 365 days", count: 1_204 }];

// ---- The Feedback tab ----
const day = 86_400_000;
const iso = ago => new Date(Date.now() - ago).toISOString();
const demoIssues = [
  { issue: 214, kind: "bug", title: "Tier list image cuts off the last row", state: "open", reason: null, fixedIn: null, createdAt: iso(2 * 3_600_000), closedAt: null, email: "player@example.com",
    text: "When I share a tier list with more than 6 rows, the image stops after the sixth one. Happens on iPhone and on Windows.",
    details: "| | |\n|---|---|\n| Version | 1.18.0 |\n| Platform | iOS 26.2 |\n| Language | en-US |\n| Contact | Email left (kept private) |", thread: [] },
  { issue: 211, kind: "idea", title: "Show the patch next to each gallery build", state: "open", reason: null, fixedIn: null, createdAt: iso(1.5 * day), closedAt: null, email: null,
    text: "It would help to see which patch a build was made on before copying it.",
    details: "| | |\n|---|---|\n| Version | 1.18.0 |\n| Platform | Windows 11 |", thread: [{ id: 9001, body: "Good idea, thanks! It's on the list.", at: iso(1.2 * day), by: "tylersbreton", yours: true }] },
  { issue: 205, kind: "bug", title: "Sync stops after restoring a backup", state: "closed", reason: "completed", fixedIn: "1.18.0", createdAt: iso(6 * day), closedAt: iso(3 * day), email: null,
    text: "After I restored an older backup, sync said it couldn't read the copy.", details: "| | |\n|---|---|\n| Version | 1.17.0 |\n| Platform | Android 16 |",
    thread: [{ id: 8990, body: "Found it: fixed in the next version. Thanks for the report!", at: iso(3 * day), by: "tylersbreton", yours: true }] },
  { issue: 198, kind: "other", title: "Can you add Arena?", state: "closed", reason: "not_planned", fixedIn: null, createdAt: iso(12 * day), closedAt: iso(10 * day), email: null,
    text: "Arena mode support please", details: "", thread: [{ id: 8950, body: "+1 from me", at: iso(11 * day), by: "someone-else", yours: false }] },
];
let demoReplies = [{ id: 1, name: "Thanks, fixed next version", text: "Thanks for the report! It's fixed in the next version.", updatedAt: Date.now() - 5 * day },
  { id: 2, name: "On the list", text: "Good idea, thanks! It's on the list.", updatedAt: Date.now() - 9 * day }];
const asSummary = i => ({ issue: i.issue, url: `https://github.com/tylersbreton/roster-control/issues/${i.issue}`, kind: i.kind, title: i.title, state: i.state, reason: i.reason, fixedIn: i.fixedIn,
  comments: i.thread.length, createdAt: i.createdAt, updatedAt: i.thread.at(-1)?.at ?? i.createdAt, closedAt: i.closedAt, hasEmail: !!i.email });
export const feedbackList = () => ({ items: demoIssues.map(asSummary), replies: demoReplies });
export function feedbackIssue(number) {
  const i = demoIssues.find(x => x.issue === number);
  if (!i) throw new Error("That issue wasn't sent from the app.");
  return { ...asSummary(i), text: i.text, details: i.details, email: i.email, thread: i.thread };
}
export function feedbackPost({ issue, action, body, close, reason, reply, id }) {
  if (action === "saveReply") {
    if (!reply?.name?.trim()) throw new Error("Give the saved reply a name.");
    demoReplies = [...demoReplies, { id: Math.max(0, ...demoReplies.map(r => r.id)) + 1, name: reply.name.trim(), text: reply.text.trim(), updatedAt: Date.now() }].sort((a, b) => a.name.localeCompare(b.name));
    return { id: demoReplies.at(-1).id, replies: demoReplies };
  }
  if (action === "deleteReply") { demoReplies = demoReplies.filter(r => r.id !== id); return { replies: demoReplies }; }
  const i = demoIssues.find(x => x.issue === issue);
  if (action === "reply") i.thread.push({ id: Date.now(), body: body.trim(), at: new Date().toISOString(), by: "you", yours: true });
  const closeAs = action === "close" ? reason : action === "reply" ? close : null;
  if (closeAs) Object.assign(i, { state: "closed", reason: closeAs, closedAt: new Date().toISOString() });
  if (action === "reopen") Object.assign(i, { state: "open", reason: null, closedAt: null, fixedIn: null });
  return feedbackIssue(issue);
}
