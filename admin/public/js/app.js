// The admin dashboard. Server data from /api/all (every 2 minutes) and /api/live (every 30 seconds); GitHub's public
// API straight from the browser (every 10 minutes). Every value shown is also in a table (each card's Table button).

import { h, fmt, timeChart, columns, bars, sparkline, table } from "./charts.js";
import { drawMap, countryName } from "./map.js";
import { computeDownloads } from "./downloads-model.js";

const REPO = "tylersbreton/roster-control";
const DEMO = new URLSearchParams(location.search).has("demo");
const demo = DEMO ? await import("./demo.js") : null;

const GROUPS = [
  { key: "meta", label: "Meta stats", color: "--s1", test: k => k.startsWith("meta.") },
  { key: "riot", label: "Riot lookups", color: "--s2", test: k => k.startsWith("riot.") },
  { key: "share", label: "Share codes", color: "--s3", test: k => k.startsWith("share.") },
  { key: "reports", label: "Feedback and error reports", color: "--s4", test: k => k === "feedback" || k === "errors" },
  { key: "other", label: "Other", color: "--s5", test: () => true },
];
const groupOf = kind => GROUPS.find(g => g.test(kind));
const KIND_LABELS = {
  "meta.days": "Meta stats: days available", "meta.day": "Meta stats: a day's numbers", downloads: "Downloads chart data",
  "share.create": "Share code made", "share.claim": "Share code opened", feedback: "Feedback sent", errors: "Error report sent",
  "riot.account": "Riot ID looked up", "riot.match-ids": "Riot: list of games", "riot.matches": "Riot: games", "riot.profile": "Riot: rank and mastery",
  "riot.timeline": "Riot: game timeline", index: "API index", admin: "Admin tools", preflight: "Browser preflight", other: "Unknown address",
};
const PLATFORM_LABELS = { windows: "Windows", ios: "iPhone and iPad", android: "Android", macos: "Mac", linux: "Linux", app: "App (1.16 or older)", browser: "Web browser", other: "Other" };
const QUEUES = { 420: "Ranked solo/duo", 440: "Ranked flex", 400: "Normal draft", 430: "Normal blind", 450: "ARAM", 490: "Quickplay", 1700: "Arena" };
const RANGE_LABEL = { "1h": "the last hour", "24h": "the last 24 hours", "7d": "the last 7 days", "30d": "the last 30 days", "90d": "the last 90 days" };

const state = {
  range: localStorage.getItem("admin.range") ?? "7d",
  auto: localStorage.getItem("admin.auto") !== "0",
  all: null, live: null, github: null,
  mapGroup: "all", country: null, tables: new Set(), expandedError: null,
};

// ---- Theme ----
const savedTheme = localStorage.getItem("admin.theme");
if (savedTheme) document.documentElement.dataset.theme = savedTheme;
else if (matchMedia("(prefers-color-scheme: light)").matches) document.documentElement.dataset.theme = "light";
document.getElementById("theme").addEventListener("click", () => {
  const next = document.documentElement.dataset.theme === "light" ? "dark" : "light";
  document.documentElement.dataset.theme = next;
  localStorage.setItem("admin.theme", next);
  render();
});

// ---- Loading ----
async function getJson(url) {
  const r = await fetch(url, { cache: "no-store", credentials: "same-origin" });
  if (!r.ok) throw new Error(`${url.split("?")[0]}: ${r.status}`);
  return r.json();
}

async function loadAll() {
  setLoading(true);
  try {
    state.all = DEMO ? demo.all(state.range) : await getJson(`/api/all?range=${state.range}`);
  } catch (e) {
    state.allError = String(e.message ?? e);
  } finally {
    setLoading(false);
  }
  render();
}

async function loadLive() {
  try {
    state.live = DEMO ? demo.live() : await getJson("/api/live");
  } catch {
    state.live = null;
  }
  renderLive();
}

async function loadGithub() {
  const api = path => fetch(`https://api.github.com/repos/${REPO}/${path}`, { headers: { Accept: "application/vnd.github+json" }, cache: "no-store" })
    .then(r => (r.ok ? r.json() : Promise.reject(new Error(`GitHub ${r.status}`))));
  if (DEMO) {
    state.github = demo.github();
  } else {
    const [releases, runs, issues] = await Promise.allSettled([api("releases?per_page=100"), api("actions/runs?per_page=60"), api("issues?state=open&labels=from%20app&per_page=50")]);
    state.github = {
      at: new Date().toISOString(),
      releases: releases.status === "fulfilled" ? releases.value : null,
      runs: runs.status === "fulfilled" ? runs.value.workflow_runs ?? [] : null,
      issues: issues.status === "fulfilled" ? issues.value.filter(i => !i.pull_request) : null,
      error: [releases, runs, issues].find(p => p.status === "rejected")?.reason?.message ?? null,
    };
  }
  render();
}

function setLoading(on) {
  document.querySelectorAll(".card").forEach(c => c.classList.toggle("loading", on));
  if (on) setStatus("loading", "Refreshing…");
}

function setStatus(kind, text) {
  const s = document.getElementById("status");
  s.dataset.state = kind;
  s.querySelector("span").textContent = text;
}

// ---- Helpers ----
const card = id => document.getElementById(id);
const body = id => card(id).querySelector(".body");
const partOf = name => state.all?.[name] ?? { ok: false, error: state.allError ?? "Not loaded yet" };
const sum = (list, f = x => x.n) => list.reduce((n, x) => n + f(x), 0);

/** Fills a card: the chart, or its table when the card's Table button is on; or the part's error. */
function fill(id, part, chart, tableOf) {
  const el = body(id);
  el.replaceChildren();
  if (part && !part.ok) {
    el.append(h("div", { class: "error" }, `Couldn't load: ${part.error}`));
    return;
  }
  if (state.tables.has(id) && tableOf) el.append(tableOf());
  else chart(el);
}

document.querySelectorAll("[data-table]").forEach(b => b.addEventListener("click", () => {
  const id = b.dataset.table;
  state.tables.has(id) ? state.tables.delete(id) : state.tables.add(id);
  b.textContent = state.tables.has(id) ? "Chart" : "Table";
  render();
}));

function timeline(series, keyOf, groups) {
  const times = [...new Set(series.map(s => s.t))].sort();
  const index = new Map(times.map((t, i) => [t, i]));
  const out = groups.map(g => ({ ...g, values: times.map(() => 0) }));
  for (const s of series) {
    const g = out.find(o => o.key === keyOf(s));
    if (g) g.values[index.get(s.t)] += s.n;
  }
  return { x: times.map(t => new Date(t)), series: out };
}

const xFormatFor = range => (range === "1h" || range === "24h" ? fmt.time : range === "7d" ? fmt.dayTime : fmt.day);

// ---- Sections ----
function renderTiles() {
  const el = body("tiles");
  const u = partOf("usage"), s = partOf("storage"), e = partOf("errors"), d = partOf("downloads");
  const tiles = [];
  const tile = (label, value, detail, spark) => h("div", { class: "tile" }, h("span", { class: "label" }, label), h("span", { class: "value" }, value), h("span", { class: "detail" }, detail), spark ?? null);
  if (u.ok) {
    const total = sum(u.data.series);
    const { series } = timeline(u.data.series, () => "all", [{ key: "all" }]);
    const countries = new Set(u.data.countries.filter(c => c.n > 0 && c.country !== "XX").map(c => c.country)).size;
    const riot = sum(u.data.series.filter(x => x.kind.startsWith("riot.")));
    const shares = sum(u.data.kinds.filter(k => k.kind === "share.create" && k.status.startsWith("2")));
    tiles.push(tile("Requests", fmt.compact(total), RANGE_LABEL[u.data.range], sparkline(series[0].values)));
    tiles.push(tile("Countries", fmt.int(countries), RANGE_LABEL[u.data.range]));
    tiles.push(tile("Riot lookups", fmt.compact(riot), "games, timelines, ranks, Riot IDs"));
    tiles.push(tile("Share codes made", fmt.int(shares), RANGE_LABEL[u.data.range]));
  } else tiles.push(tile("Requests", "–", `Couldn't load: ${u.error}`));
  const win = windowsModel();
  if (win) {
    const last = win.series.at(-1);
    tiles.push(tile("Windows installs", fmt.int(last?.installs ?? 0), `all time · ${fmt.int(last?.copies ?? 0)} copies updating`, sparkline(win.series.map(x => x.installs))));
  }
  if (d.ok) {
    const days = d.data.appStore?.days ?? [];
    tiles.push(tile("App Store first downloads", fmt.int(sum(days, x => x.install)), days.length ? `as of ${fmt.day(days.at(-1).day)} · ${fmt.int(sum(days, x => x.redownload))} redownloads` : "nothing recorded yet",
      sparkline(days.slice(-30).map(x => x.install), { colorVar: "--s2" })));
  }
  if (s.ok) tiles.push(tile("Games stored", fmt.compact(s.data.games.total), `${fmt.int(s.data.games.lastDay)} fetched in 24 hours · ${fmt.compact(s.data.timelines.total)} timelines`));
  if (e.ok) {
    const recent = sum(e.data.app.days.filter(x => x.day >= new Date(Date.now() - 7 * 86_400_000).toISOString().slice(0, 10)));
    tiles.push(tile("App error reports", fmt.int(recent), `last 7 days · ${fmt.int(e.data.app.kinds.length)} kinds in all`));
  }
  el.replaceChildren(...tiles);
}

function renderMap() {
  const u = partOf("usage");
  const select = document.getElementById("map-kind");
  if (!select.options.length) {
    select.append(h("option", { value: "all" }, "All requests"), ...GROUPS.map(g => h("option", { value: g.key }, g.label)));
    select.addEventListener("change", () => { state.mapGroup = select.value; renderMap(); });
  }
  select.value = state.mapGroup;
  if (!u.ok) return fill("map", u);
  const rows = u.data.countries.filter(c => state.mapGroup === "all" || groupOf(c.kind).key === state.mapGroup);
  const counts = new Map();
  for (const r of rows) counts.set(r.country, (counts.get(r.country) ?? 0) + r.n);
  const recent = new Map((state.live?.live?.ok ? state.live.live.data.recent : []).map(r => [r.country, r.n]));
  const ranked = [...counts].map(([country, n]) => ({ country, n })).sort((a, b) => b.n - a.n);
  const total = sum(ranked);
  document.getElementById("map-sub").textContent = `${fmt.int(total)} requests from ${ranked.filter(r => r.country !== "XX").length} countries in ${RANGE_LABEL[u.data.range]}. Click a country for its states or provinces.`;
  const places = () => {
    const c = state.country;
    const regions = c ? u.data.regions.filter(r => r.country === c) : [];
    return h("div", { class: "places" },
      h("h4", {}, c ? `${countryName(c)}: states and provinces` : "Top countries"),
      c
        ? [table([{ label: "Region", value: r => r.region || "Other (fewer than 5 requests each, or unknown)" }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], regions),
           h("button", { class: "btn", style: "margin-top:8px", onclick: () => { state.country = null; renderMap(); } }, "All countries")]
        : table([{ label: "Country", value: r => countryName(r.country) }, { label: "Requests", num: true, value: r => fmt.int(r.n) }, { label: "Share", num: true, value: r => fmt.pct(r.n / total, 1) }],
          ranked, { onRow: r => { state.country = r.country; renderMap(); } }));
  };
  fill("map", u, el => {
    const wrap = h("div", { class: "map-wrap" }, h("div", { class: "map" }), places());
    el.append(wrap);
    drawMap(wrap.firstChild, { counts, recent, selected: state.country, onSelect: c => { state.country = c; renderMap(); } });
  }, () => table([{ label: "Country", value: r => countryName(r.country) }, { label: "Code", value: r => r.country }, { label: "Requests", num: true, value: r => fmt.int(r.n) },
    { label: "Last 5 min", num: true, value: r => fmt.int(recent.get(r.country) ?? 0) }], ranked));
}

function renderRequests() {
  const u = partOf("usage");
  if (!u.ok) return fill("requests", u);
  const { x, series } = timeline(u.data.series, s => groupOf(s.kind).key, GROUPS.map(g => ({ key: g.key, label: g.label, color: g.color })));
  const shown = series.filter(s => s.values.some(v => v > 0));
  fill("requests", u, el => timeChart(el, { x, series: shown.length ? shown : series.slice(0, 1), xFormat: xFormatFor(u.data.range) }),
    () => table([{ label: "Time", value: r => xFormatFor(u.data.range)(r.t) }, ...series.map(s => ({ label: s.label, num: true, value: r => fmt.int(s.values[r.i]) }))],
      x.map((t, i) => ({ t, i })).reverse()));
}

function renderLive() {
  const l = state.live?.live;
  if (!l?.ok) {
    fill("lasthour", l ?? { ok: false, error: "Not loaded yet" });
  } else {
    // Every minute of the hour, empty ones too.
    const end = Math.floor(Date.now() / 60_000) * 60_000;
    const byMinute = new Map(l.data.minutes.map(m => [Math.floor(new Date(m.t).getTime() / 60_000) * 60_000, m.n]));
    const minutes = Array.from({ length: 60 }, (_, i) => end - (59 - i) * 60_000);
    const values = minutes.map(t => byMinute.get(t) ?? 0);
    fill("lasthour", l, el => {
      columns(el, { x: minutes.map(t => new Date(t)), series: [{ label: "Requests", color: "--s1", values }], height: 180, xFormat: fmt.time });
      el.append(h("div", { class: "sub" }, `${fmt.int(sum(values, v => v))} in the last hour · ${fmt.int(sum(l.data.recent))} in the last 5 minutes from ${l.data.recent.length} ${l.data.recent.length === 1 ? "country" : "countries"}`));
    }, () => table([{ label: "Minute", value: r => fmt.time(r.t) }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], minutes.map((t, i) => ({ t, n: values[i] })).reverse()));
  }
  if (state.all) renderMap();
  updateStatus();
}

function renderActions() {
  const u = partOf("usage");
  if (!u.ok) return fill("actions", u);
  const byKind = new Map();
  for (const k of u.data.kinds) {
    const row = byKind.get(k.kind) ?? { kind: k.kind, n: 0, failed: 0, cached: 0, ms: 0 };
    row.n += k.n;
    row.ms += k.ms;
    if (!/^[23]/.test(k.status)) row.failed += k.n;
    if (k.cache === "hit") row.cached += k.n;
    byKind.set(k.kind, row);
  }
  const rows = [...byKind.values()].sort((a, b) => b.n - a.n);
  fill("actions", u, el => bars(el, rows.map(r => ({
    label: KIND_LABELS[r.kind] ?? r.kind, value: r.n, color: groupOf(r.kind).color,
    detail: `${fmt.pct(r.failed / r.n, 1)} failed · ${fmt.pct(r.cached / r.n)} from cache · ${fmt.ms(r.ms / r.n)} average`,
  })), { limit: 14 }), () => table([
    { label: "Kind", value: r => KIND_LABELS[r.kind] ?? r.kind }, { label: "Requests", num: true, value: r => fmt.int(r.n) },
    { label: "Failed", num: true, value: r => fmt.pct(r.failed / r.n, 1) }, { label: "Cache", num: true, value: r => fmt.pct(r.cached / r.n) },
    { label: "Average", num: true, value: r => fmt.ms(r.ms / r.n) }], rows));
}

function renderClients() {
  const u = partOf("usage");
  if (!u.ok) { fill("platforms", u); fill("versions", u); return; }
  const apps = u.data.clients;
  const total = sum(apps);
  const by = key => [...apps.reduce((m, c) => m.set(key(c), (m.get(key(c)) ?? 0) + c.n), new Map())].map(([k, n]) => ({ k, n })).sort((a, b) => b.n - a.n);
  const platforms = by(c => c.platform);
  const versions = by(c => c.version || "(not an app)").filter(v => v.k !== "(not an app)");
  fill("platforms", u, el => bars(el, platforms.map(p => ({ label: PLATFORM_LABELS[p.k] ?? p.k, value: p.n, detail: fmt.pct(p.n / total, 1) }))),
    () => table([{ label: "Platform", value: r => PLATFORM_LABELS[r.k] ?? r.k }, { label: "Requests", num: true, value: r => fmt.int(r.n) }, { label: "Share", num: true, value: r => fmt.pct(r.n / total, 1) }], platforms));
  fill("versions", u, el => {
    bars(el, versions.map(v => ({ label: v.k, value: v.n, detail: fmt.pct(v.n / total, 1) })));
    el.append(h("div", { class: "sub" }, "Apps before 1.17 all say 1.0, on every platform."));
  }, () => table([{ label: "Version", value: r => r.k }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], versions));
}

function windowsModel() {
  const d = partOf("downloads");
  if (!d.ok && !state.github?.releases) return null;
  const github = state.github?.releases ?? null;
  return computeDownloads(d.ok ? d.data.releaseDays ?? [] : [], github, new Date());
}

function renderWindows() {
  const model = windowsModel();
  const asof = document.getElementById("windows-asof");
  asof.textContent = state.github?.releases ? "live" : "recorded";
  asof.className = state.github?.releases ? "asof live" : "asof";
  if (!model) return fill("windows", partOf("downloads"));
  const x = model.series.map(s => new Date(s.day + "T12:00:00Z"));
  fill("windows", { ok: true }, el => {
    timeChart(el, { x, stacked: false, total: false, series: [
      { label: "New installs (zip downloads)", color: "--s1", values: model.series.map(s => s.installs) },
      { label: "Installed copies updating", color: "--s2", values: model.series.map(s => s.copies) },
    ] });
    el.append(table([{ label: "Release", value: r => r.tag }, { label: "Installs", num: true, value: r => fmt.int(r.installs) }, { label: "Copies updating", num: true, value: r => fmt.int(r.copies) }], model.releases.slice(0, 8)));
    el.append(h("div", { class: "sub" }, "A crawler's and the release job's own downloads are taken off; the owner's own downloads are still in. Each day is that night's snapshot; today is live from GitHub."));
  }, () => table([{ label: "Day", value: r => r.day }, { label: "New installs", num: true, value: r => fmt.int(r.installs) }, { label: "Copies updating", num: true, value: r => fmt.int(r.copies) }], [...model.series].reverse()));
}

function renderAppStore() {
  const d = partOf("downloads");
  const asof = document.getElementById("appstore-asof");
  if (!d.ok) { asof.textContent = ""; return fill("appstore", d); }
  const days = d.data.appStore?.days ?? [];
  asof.textContent = days.length ? `as of ${fmt.day(days.at(-1).day)}` : "nothing recorded";
  const recent = days.slice(-60);
  fill("appstore", d, el => {
    columns(el, { x: recent.map(r => r.day), xFormat: fmt.day, series: [
      { label: "First downloads", color: "--s1", values: recent.map(r => r.install) },
      { label: "Redownloads", color: "--s2", values: recent.map(r => r.redownload) },
      { label: "Updates", color: "--s3", values: recent.map(r => r.update) },
    ] });
    el.append(h("div", { class: "sub" }, `All time: ${fmt.int(sum(days, r => r.install))} first downloads, ${fmt.int(sum(days, r => r.redownload))} redownloads, ${fmt.int(sum(days, r => r.update))} updates. TestFlight isn't included.`));
  }, () => table([{ label: "Day", value: r => r.day }, { label: "First", num: true, value: r => fmt.int(r.install) }, { label: "Redownloads", num: true, value: r => fmt.int(r.redownload) }, { label: "Updates", num: true, value: r => fmt.int(r.update) }], [...days].reverse()));
}

function renderStored() {
  const s = partOf("storage"), c = partOf("cloudflare");
  if (!s.ok) return fill("stored", s);
  const d = s.data;
  const t = (label, value, detail) => h("div", { class: "tile" }, h("span", { class: "label" }, label), h("span", { class: "value" }, value), h("span", { class: "detail" }, detail ?? ""));
  const size = c.ok ? c.data.databaseSize : null;
  const rows = [
    ["Games", d.games.total, `${fmt.int(d.games.lastDay)} new in 24 hours`],
    ["Timelines", d.timelines.total, `${fmt.int(d.timelines.lastDay)} new in 24 hours`],
    ["Players removed at their request", d.removedPlayers, "Riot IDs taken out of stored games"],
    ["Share codes waiting", d.activeShares, "encrypted, 30 minutes each"],
    ["Feedback emails", d.feedbackEmails, "left with feedback (private)"],
    ["Meta stats days", d.metaStats.days, d.metaStats.latestDay ? `newest ${fmt.day(d.metaStats.latestDay)} · ${fmt.int(d.metaStats.matchupsLatestDay)} matchups` : ""],
    ["Download snapshots", d.releaseDownloads.days, d.releaseDownloads.latest ? `newest ${fmt.day(d.releaseDownloads.latest)}` : ""],
    ["App Store days", d.appStore.days, d.appStore.latest ? `newest ${fmt.day(d.appStore.latest)}` : ""],
    ["Error kinds kept", d.appErrors.kinds + d.workerErrors.kinds, `${fmt.int(d.appErrors.reports)} app reports, ${fmt.int(d.workerErrors.reports)} Worker errors`],
  ];
  fill("stored", s, el => {
    el.append(h("div", { class: "minitiles" },
      size ? t("Database size", fmt.bytes(size.bytes), `as of ${fmt.day(size.asOf)} (Cloudflare)`) : null,
      rows.map(([label, n, detail]) => t(label, fmt.compact(n), detail))));
    const queueHost = h("div", { style: "margin-top:14px" }, h("div", { class: "sub" }, "Stored games by queue"), h("div"));
    const fetchedHost = h("div", { style: "margin-top:14px" }, h("div", { class: "sub" }, "Games fetched a day (last 30 days)"), h("div"));
    el.append(queueHost, fetchedHost);
    bars(queueHost.lastChild, d.games.queues.map(q => ({ label: QUEUES[q.queue] ?? `Queue ${q.queue}`, value: q.n })), { colorVar: "--s2" });
    columns(fetchedHost.lastChild, { x: d.games.fetched.map(f => f.day), xFormat: fmt.day, height: 150, series: [{ label: "Games fetched", color: "--s2", values: d.games.fetched.map(f => f.n) }] });
  }, () => table([{ label: "What", value: r => r[0] }, { label: "Count", num: true, value: r => fmt.int(r[1]) }, { label: "", value: r => r[2] }],
    [...rows, ...d.games.queues.map(q => [`Games: ${QUEUES[q.queue] ?? q.queue}`, q.n, ""]), ...d.games.regions.map(r => [`Games: region ${r.platform}`, r.n, ""])]));
}

function renderCloudflare() {
  const c = partOf("cloudflare");
  const asof = document.getElementById("cloudflare-asof");
  asof.textContent = c.ok && c.data.clamped ? "last 30 days at most" : "";
  if (!c.ok) return fill("cloudflare", c);
  const hours = [...new Set(c.data.workers.map(w => w.t))].sort();
  const ok = hours.map(t => sum(c.data.workers.filter(w => w.t === t && w.status === "success"), w => w.requests));
  const bad = hours.map(t => sum(c.data.workers.filter(w => w.t === t && w.status !== "success"), w => w.requests));
  fill("cloudflare", c, el => {
    timeChart(el, { x: hours.map(t => new Date(t)), height: 170, xFormat: fmt.dayTime, series: [{ label: "Answered", color: "--s1", values: ok }, { label: "Failed (threw, over limits)", color: "--s2", values: bad }] });
    const host = h("div", { style: "margin-top:12px" }, h("div", { class: "sub" }, "Database queries a day"), h("div"));
    el.append(host);
    columns(host.lastChild, { x: c.data.d1.map(d => d.day), xFormat: fmt.day, height: 140, series: [{ label: "Reads", color: "--s1", values: c.data.d1.map(d => d.reads) }, { label: "Writes", color: "--s2", values: c.data.d1.map(d => d.writes) }] });
  }, () => table([{ label: "Hour", value: r => fmt.dayTime(r.t) }, { label: "Answered", num: true, value: r => fmt.int(r.ok) }, { label: "Failed", num: true, value: r => fmt.int(r.bad) }],
    hours.map((t, i) => ({ t, ok: ok[i], bad: bad[i] })).reverse()));
}

function renderAppErrors() {
  const e = partOf("errors");
  if (!e.ok) return fill("apperrors", e);
  const { kinds, days } = e.data.app;
  const dayList = [...new Set(days.map(d => d.day))].sort();
  const platforms = [...new Set(days.map(d => d.platform))];
  const colors = ["--s1", "--s2", "--s3", "--s4", "--s5"];
  const list = () => kinds.length === 0 ? h("div", { class: "empty" }, "No error reports yet.") : h("div", { class: "scroll" }, h("table", { class: "data" },
    h("thead", {}, h("tr", {}, h("th", {}, "Error"), h("th", { class: "num" }, "Reports"), h("th", {}, "Versions and platforms"), h("th", { class: "num" }, "Last seen"))),
    h("tbody", {}, kinds.flatMap(k => {
      const open = state.expandedError === k.id;
      const row = h("tr", { class: `clickable${open ? " selected" : ""}`, onclick: () => { state.expandedError = open ? null : k.id; renderAppErrors(); } },
        h("td", {}, h("div", { class: "mono" }, k.type.split(".").pop()), h("div", { class: "sub" }, k.message || "(no message)")),
        h("td", { class: "num" }, fmt.int(k.count)),
        h("td", {}, Object.entries(k.versions).map(([v, n]) => h("span", { class: "pill" }, `${v} ×${n}`)), Object.entries(k.platforms).map(([p, n]) => h("span", { class: "pill" }, `${PLATFORM_LABELS[p] ?? p} ×${n}`))),
        h("td", { class: "num" }, fmt.ago(k.lastSeen)));
      return open ? [row, h("tr", {}, h("td", { colspan: 4 },
        h("div", { class: "sub" }, `${k.type} · first seen ${fmt.dayTime(k.firstSeen)} · ${k.os}${k.context ? ` · in ${k.context}` : ""}`),
        h("pre", { class: "stack mono" }, k.stack || k.frames)))] : [row];
    }))));
  fill("apperrors", e, el => {
    columns(el, { x: dayList, xFormat: fmt.day, height: 150, series: platforms.map((p, i) => ({ label: PLATFORM_LABELS[p] ?? p, color: colors[i % colors.length], values: dayList.map(d => sum(days.filter(x => x.day === d && x.platform === p))) })) });
    el.append(list());
  }, list);
}

function renderWorkerErrors() {
  const e = partOf("errors");
  if (!e.ok) return fill("workererrors", e);
  const { kinds } = e.data.worker;
  fill("workererrors", e, el => el.append(kinds.length === 0 ? h("div", { class: "empty" }, "No Worker errors kept.") :
    table([{ label: "Request", value: k => KIND_LABELS[k.kind] ?? k.kind }, { label: "Error", value: k => k.message }, { label: "Count", num: true, value: k => fmt.int(k.count) }, { label: "Last", num: true, value: k => fmt.ago(k.lastSeen) }], kinds)));
}

function renderRuns() {
  const el = body("runs");
  const g = state.github;
  if (!g) return el.replaceChildren(h("div", { class: "empty" }, "Loading…"));
  if (!g.runs) return el.replaceChildren(h("div", { class: "error" }, `Couldn't load: ${g.error}`));
  const latest = new Map();
  for (const r of g.runs) if (!latest.has(r.name)) latest.set(r.name, r);
  const badge = r => {
    const c = r.status !== "completed" ? ["warning", r.status.replace("_", " ")] : r.conclusion === "success" ? ["good", "passed"] : r.conclusion === "skipped" ? ["", "skipped"] : ["critical", r.conclusion ?? "failed"];
    return h("span", { class: `badge ${c[0]}` }, c[1]);
  };
  const failures = g.runs.filter(r => r.conclusion === "failure").slice(0, 6);
  el.replaceChildren(
    table([{ label: "Workflow", value: r => r.name }, { label: "Result", value: badge }, { label: "When", num: true, value: r => fmt.ago(r.run_started_at ?? r.created_at) }], [...latest.values()],
      { onRow: r => open(r.html_url, "_blank", "noopener") }),
    h("div", { class: "sub", style: "margin-top:10px" }, failures.length ? "Recent failures" : "No failures in the recent runs."),
    failures.length ? table([{ label: "Workflow", value: r => r.name }, { label: "Branch", value: r => r.head_branch }, { label: "When", num: true, value: r => fmt.ago(r.created_at) }], failures, { onRow: r => open(r.html_url, "_blank", "noopener") }) : null);
}

function renderBugs() {
  const el = body("bugs");
  const g = state.github;
  if (!g) return el.replaceChildren(h("div", { class: "empty" }, "Loading…"));
  if (!g.issues) return el.replaceChildren(h("div", { class: "error" }, `Couldn't load: ${g.error}`));
  const kind = i => (i.labels.some(l => l.name === "bug") ? "Bug" : i.labels.some(l => l.name === "enhancement") ? "Idea" : "Feedback");
  const bugs = g.issues.filter(i => kind(i) === "Bug").length;
  el.replaceChildren(
    h("div", { class: "sub" }, `${bugs} open ${bugs === 1 ? "bug" : "bugs"} · ${g.issues.length - bugs} ideas and other feedback`),
    g.issues.length === 0 ? h("div", { class: "empty" }, "Nothing open.") :
      table([{ label: "#", num: true, value: i => String(i.number) }, { label: "Kind", value: kind }, { label: "Title", value: i => i.title.replace(/^(Bug|Idea|Feedback): /, "") }, { label: "Opened", num: true, value: i => fmt.ago(i.created_at) }],
        g.issues, { onRow: i => open(i.html_url, "_blank", "noopener") }));
}

function renderHealth() {
  const el = body("health");
  const s = partOf("storage"), g = state.github, l = state.live?.live;
  const today = new Intl.DateTimeFormat("en-CA", { timeZone: "America/New_York" }).format(new Date());
  const daysOld = day => (day ? Math.round((Date.parse(today) - Date.parse(day)) / 86_400_000) : Infinity);
  const checks = [];
  const add = (what, level, text) => checks.push(h("li", {}, h("span", { class: "what" }, what), h("span", { class: `badge ${level}` }, text)));
  if (l?.ok) {
    const hour = sum(l.data.minutes);
    add("Apps reaching the Worker", hour > 0 ? "good" : "warning", hour > 0 ? `${fmt.int(hour)} requests in the last hour` : "no requests in the last hour");
  } else add("Apps reaching the Worker", "serious", "request counts unavailable");
  for (const [name, p] of [["Usage counts", partOf("usage")], ["Cloudflare analytics", partOf("cloudflare")], ["Database", s]])
    if (!p.ok) add(name, "critical", p.error);
  if (s.ok) {
    const meta = daysOld(s.data.metaStats.latestDay);
    add("Meta stats", meta <= 1 ? "good" : meta <= 2 ? "warning" : "critical", s.data.metaStats.latestDay ? `newest day ${fmt.day(s.data.metaStats.latestDay)}` : "none");
    const rec = daysOld(s.data.releaseDownloads.latest);
    add("Download snapshots", rec <= 1 ? "good" : "warning", s.data.releaseDownloads.latest ? `newest ${fmt.day(s.data.releaseDownloads.latest)}` : "none");
    const apple = daysOld(s.data.appStore.latest);
    add("App Store numbers", apple <= 2 ? "good" : apple <= 4 ? "warning" : "serious", s.data.appStore.latest ? `newest ${fmt.day(s.data.appStore.latest)} (Apple is a day behind)` : "none");
  }
  if (g?.runs) {
    for (const name of ["Meta stats", "App Store downloads", "CI"]) {
      const r = g.runs.find(x => x.name === name);
      if (r) add(`${name} workflow`, r.conclusion === "success" ? "good" : r.status !== "completed" ? "warning" : "critical", `${r.status !== "completed" ? r.status.replace("_", " ") : r.conclusion} · ${fmt.ago(r.created_at)}`);
    }
  } else if (g) add("GitHub", "serious", g.error ?? "unavailable");
  el.replaceChildren(h("ul", { class: "checks" }, checks));
}

function updateStatus() {
  if (!state.all) return;
  const failed = ["usage", "cloudflare", "storage", "errors", "downloads"].filter(p => !partOf(p).ok);
  const at = state.live?.at ?? state.all.at;
  if (state.allError && !state.all.at) setStatus("down", `Couldn't load: ${state.allError}`);
  else if (failed.length) setStatus("partial", `Live · ${failed.length} ${failed.length === 1 ? "source" : "sources"} down (${failed.join(", ")}) · ${fmt.time(at)}`);
  else setStatus("live", `Live · updated ${fmt.time(at)}`);
}

function render() {
  document.querySelectorAll("#ranges button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.range === state.range)));
  document.getElementById("who").textContent = state.all?.admin ? `Signed in as ${state.all.admin}` : "";
  if (DEMO) document.getElementById("demo").replaceChildren(h("div", { class: "demo-banner" }, "Demo data: made-up numbers to preview the layout (remove ?demo from the address for the real ones)."));
  for (const f of [renderTiles, renderRequests, renderActions, renderClients, renderWindows, renderAppStore, renderStored, renderCloudflare, renderAppErrors, renderWorkerErrors, renderRuns, renderBugs, renderHealth]) {
    try { f(); } catch (e) { console.error(f.name, e); }
  }
  renderLive();
}

// ---- Controls and timers ----
document.querySelectorAll("#ranges button").forEach(b => b.addEventListener("click", () => {
  state.range = b.dataset.range;
  localStorage.setItem("admin.range", state.range);
  loadAll();
}));
const auto = document.getElementById("auto");
auto.checked = state.auto;
auto.addEventListener("change", () => { state.auto = auto.checked; localStorage.setItem("admin.auto", state.auto ? "1" : "0"); });
document.getElementById("refresh").addEventListener("click", () => { loadAll(); loadLive(); loadGithub(); });
const every = (ms, fn) => setInterval(() => { if (state.auto && document.visibilityState === "visible") fn(); }, ms);
every(120_000, loadAll);
every(30_000, loadLive);
every(600_000, loadGithub);
document.addEventListener("visibilitychange", () => { if (document.visibilityState === "visible" && state.auto) { loadLive(); } });
let resizeTimer;
addEventListener("resize", () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(render, 150); });
setInterval(updateStatus, 15_000);

render();
await Promise.all([loadAll(), loadLive(), loadGithub()]);
