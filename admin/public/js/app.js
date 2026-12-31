// The admin dashboard. Server data from /api/all (every minute) and /api/live (every 10 seconds); GitHub's public API
// straight from the browser (every 5 minutes). Every value shown is also in a table (each card's Table button).
//
// The page keeps itself current: charts move from the numbers they showed to the new ones, headline numbers count to
// theirs (with the change beside them), the map's countries fade to their new color and its pulses come and go. It
// also notices a new version of the dashboard (reloads when the tab is in the background, or offers a button) and an
// ended Access session (offers to sign in again), so it never needs a manual reload.

import { h, fmt, timeChart, columns, bars, sparkline, table, countUp, legend } from "./charts.js";
import { drawMap, countryName } from "./map.js";
import { computeDownloads } from "./downloads-model.js";
import { dataTab } from "./data.js";
import { feedbackTab } from "./feedback.js";

const REPO = "tylersbreton/roster-control";
const DEMO = new URLSearchParams(location.search).has("demo");
const demo = DEMO ? await import("./demo.js") : null;

const GROUPS = [
  { key: "meta", label: "Meta stats", color: "--s1", test: k => k.startsWith("meta.") },
  { key: "riot", label: "Riot lookups", color: "--s2", test: k => k.startsWith("riot.") },
  { key: "share", label: "Share codes, sync and build gallery", color: "--s3", test: k => k.startsWith("share.") || k.startsWith("gallery.") || k.startsWith("sync.") },
  { key: "reports", label: "Feedback and error reports", color: "--s4", test: k => k === "feedback" || k === "feedback.status" || k === "errors" },
  { key: "other", label: "Other", color: "--s5", test: () => true },
];
const groupOf = kind => GROUPS.find(g => g.test(kind));
const KIND_LABELS = {
  "meta.days": "Meta stats: days available", "meta.day": "Meta stats: a day's numbers", "meta.patch-changes": "Patch changes: champions changed in a patch", "meta.next-patch": "Next patch: the test server against live", downloads: "Downloads chart data",
  "share.create": "Share code made", "share.claim": "Share code opened",
  "sync.get": "Sync: checked for changes", "sync.put": "Sync: changes sent", "sync.delete": "Sync: stopped everywhere",
  "gallery.list": "Build gallery: browsed", "gallery.week": "Build gallery: this week's picks", "gallery.publish": "Build gallery: published", "gallery.update": "Build gallery: updated",
  "gallery.unpublish": "Build gallery: taken down by its owner", "gallery.copy": "Build gallery: copied", "gallery.report": "Build gallery: reported", feedback: "Feedback sent", "feedback.status": "Feedback: status checked", errors: "Error report sent",
  "riot.account": "Riot ID looked up", "riot.match-ids": "Riot: list of games", "riot.matches": "Riot: games", "riot.profile": "Riot: rank and mastery", "riot.ranks": "Riot: players' ranks",
  "riot.timeline": "Riot: game timeline", index: "API index", admin: "Admin tools", preflight: "Browser preflight", other: "Unknown address",
};
const PLATFORM_LABELS = { windows: "Windows", ios: "iPhone and iPad", android: "Android", "android-test": "Android (Google test devices)", androidtestlab: "Android (Google test devices)", macos: "Mac", linux: "Linux", app: "App (1.16 or older)", browser: "Web browser", other: "Other" };
const QUEUES = { 420: "Ranked solo/duo", 440: "Ranked flex", 400: "Normal draft", 430: "Normal blind", 450: "ARAM", 490: "Quickplay", 1700: "Arena" };
const EVERY = { live: 10_000, all: 60_000, github: 300_000, version: 300_000 };
// Nobody has touched the page for half an hour (left open on another screen): refresh less often, to go easy on
// Analytics Engine's query allowance. Any movement or key brings it straight back.
const IDLE = { after: 30 * 60_000, live: 60_000, all: 300_000 };
let lastActive = Date.now();
const idle = () => Date.now() - lastActive > IDLE.after;
// The server says to slow down (1 = normal, up to 10) as the dashboard's daily share of Cloudflare's free allowances
// runs down (lib/budget.mjs); it holds back anything over the share either way.
const pace = () => state.budget?.pace ?? 1;
const RANGE_LABEL = { "1h": "the last hour", "24h": "the last 24 hours", "7d": "the last 7 days", "30d": "the last 30 days", "90d": "the last 90 days" };

function viewOfHash() {
  return location.hash === "#data" ? "data" : location.hash === "#feedback" ? "feedback" : "dashboard";
}

const state = {
  range: localStorage.getItem("admin.range") ?? "7d",
  auto: localStorage.getItem("admin.auto") !== "0",
  downloadsMode: localStorage.getItem("admin.downloadsMode") === "total" ? "total" : "daily",
  all: null, live: null, github: null,
  view: viewOfHash(),
  mapGroup: "all", mapPlatform: "all", mapVersion: "all", country: null, usState: null, tables: new Set(), expandedError: null,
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
// Access answers a fetch with a redirect to its sign-in page once the session has ended; the middleware with 403.
const signedOutResponse = r => r.type === "opaqueredirect" || r.status === 401 || r.status === 403;

async function getJson(url) {
  const r = await fetch(url, { cache: "no-store", credentials: "same-origin", redirect: "manual" });
  if (signedOutResponse(r)) { signedOut(); throw new Error("signed out"); }
  if (!r.ok) throw new Error(`${url.split("?")[0]}: ${r.status}`);
  return r.json();
}

/** POSTs JSON from the dashboard's own page; an error answer throws with its message (and n, when it has one). */
async function postJson(url, body) {
  const r = await fetch(url, { method: "POST", credentials: "same-origin", redirect: "manual", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  if (signedOutResponse(r)) { signedOut(); throw new Error("signed out"); }
  const answer = await r.json().catch(() => ({}));
  if (!r.ok) throw Object.assign(new Error(answer.error ?? `${r.status}`), { n: answer.n });
  return answer;
}

/** One load at a time per kind: a slow answer isn't overtaken by the next timer. */
const busy = new Set();
const single = (name, fn) => async () => {
  if (busy.has(name)) return;
  busy.add(name);
  try { await fn(); } finally { busy.delete(name); }
};

const loadAll = single("all", async () => {
  setLoading(true);
  try {
    state.all = DEMO ? demo.all(state.range) : await getJson(`/api/all?range=${state.range}`);
    state.allError = null;
    if (state.all.budget) state.budget = state.all.budget;
  } catch (e) {
    state.allError = String(e.message ?? e);
  } finally {
    setLoading(false);
  }
  state.allAt = Date.now();
  render();
  blip();
});

const loadLive = single("live", async () => {
  try {
    state.live = DEMO ? demo.live() : await getJson("/api/live");
    if (state.live.budget) state.budget = state.live.budget;
  } catch {
    state.live = null;
  }
  renderLive();
  blip();
  restartCountdown();
});

const loadGithub = single("github", async () => {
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
});

// A new version of the dashboard: reload straight away if nobody's looking, else offer it and reload when the tab
// goes to the background. The deploy writes the commit into version.txt (one small file, so checking costs little).
let deployed = null, updateReady = false;
const checkVersion = single("version", async () => {
  if (DEMO || state.signedOut) return;
  try {
    const r = await fetch("/version.txt", { cache: "no-store", credentials: "same-origin", redirect: "manual" });
    if (signedOutResponse(r)) return signedOut();
    if (!r.ok) return;
    const tag = (await r.text()).trim();
    if (deployed && tag && tag !== deployed) newVersion();
    deployed ??= tag;
  } catch {
    // Offline for a moment: try again next time.
  }
});

function newVersion() {
  if (updateReady) return;
  updateReady = true;
  if (document.visibilityState === "hidden") return location.reload();
  offer("A new version of the dashboard is ready · Reload");
}

function signedOut() {
  if (state.signedOut) return;
  state.signedOut = true;
  setStatus("down", "Signed out: the Access session ended");
  offer("Sign in again");
}

function offer(text) {
  const b = document.getElementById("reload");
  b.textContent = text;
  b.hidden = false;
}
document.getElementById("reload").addEventListener("click", () => location.reload());

function setLoading(on) {
  document.querySelectorAll(".card").forEach(c => c.classList.toggle("loading", on));
  if (on) setStatus("loading", "Refreshing…");
}

function setStatus(kind, text) {
  const s = document.getElementById("status");
  s.dataset.state = kind;
  s.querySelector(".text").textContent = text;
}

/** The status dot flashes when new numbers arrive. */
function blip() {
  const dot = document.querySelector("#status i");
  dot.classList.remove("blip");
  void dot.getBoundingClientRect();
  dot.classList.add("blip");
}

/** The ring around the status dot fills up until the next live refresh. */
function restartCountdown() {
  const ring = document.querySelector("#status .progress");
  ring.style.animation = "none";
  void ring.getBoundingClientRect();
  ring.style.animation = "";
  ring.style.animationDuration = `${(idle() ? IDLE.live : EVERY.live) * pace()}ms`;
  document.getElementById("status").classList.toggle("paused", !state.auto);
}

// ---- Helpers ----
const card = id => document.getElementById(id);
const body = id => card(id).querySelector(".body");
const partOf = name => state.all?.[name] ?? { ok: false, error: state.allError ?? "Not loaded yet" };
const sum = (list, f = x => x.n) => list.reduce((n, x) => n + f(x), 0);

/** Runs fn (which redraws el) and puts el's scrolled tables back where they were. */
function keepScroll(el, fn) {
  const tops = [...el.querySelectorAll(".scroll")].map(s => s.scrollTop);
  fn();
  el.querySelectorAll(".scroll").forEach((s, i) => { if (tops[i]) s.scrollTop = tops[i]; });
}

/** Fills a card: the chart, or its table when the card's Table button is on; or the part's error. */
function fill(id, part, chart, tableOf) {
  const el = body(id);
  keepScroll(el, () => {
    el.replaceChildren();
    if (part && !part.ok) {
      el.append(h("div", { class: "error" }, `Couldn't load: ${part.error}`));
      return;
    }
    if (state.tables.has(id) && tableOf) el.append(tableOf());
    else chart(el);
    if (part?.held) el.append(heldNote(part));
  });
}

/** Under a card whose numbers are an older answer, kept to stay within the day's share of the free allowances. */
const heldNote = part => h("div", { class: "held" }, `As of ${fmt.time(part.at)}: held to stay within the dashboard's share of Cloudflare's free daily allowance.`);

document.querySelectorAll("#downloads-mode button").forEach(b => b.addEventListener("click", () => {
  state.downloadsMode = b.dataset.mode;
  localStorage.setItem("admin.downloadsMode", state.downloadsMode);
  renderDesktop();
}));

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

/**
 * A headline number that counts to its new value, with the change since the last refresh beside it for a few seconds.
 * key: what makes it the same number (the range, for numbers over the chosen range).
 */
function tile({ label, value, format = fmt.int, detail = "", spark, key = "" }) {
  const v = h("span", { class: "value" });
  const node = h("div", { class: "tile" }, h("span", { class: "label" }, label), v, h("span", { class: "detail" }, detail), spark ?? null);
  if (typeof value !== "number") { v.textContent = value; return node; }
  const change = countUp(v, `tile:${label}:${key}`, value, format);
  // Not while the page is still loading: a number filled in from a second source isn't a change.
  if (change && state.ready) {
    node.classList.add("bumped");
    node.append(h("span", { class: `delta ${change > 0 ? "up" : "down"}`, title: "Since the last refresh" }, `${change > 0 ? "+" : "−"}${format(Math.abs(change))}`));
  }
  return node;
}

// ---- Sections ----
function renderTiles() {
  const el = body("tiles");
  const u = partOf("usage"), s = partOf("storage"), e = partOf("errors"), d = partOf("downloads");
  const tiles = [];
  const range = u.ok ? u.data.range : state.range;
  if (u.ok) {
    const total = sum(u.data.series);
    const { series } = timeline(u.data.series, () => "all", [{ key: "all" }]);
    const countries = new Set(u.data.countries.filter(c => c.n > 0 && c.country !== "XX").map(c => c.country)).size;
    const riot = sum(u.data.series.filter(x => x.kind.startsWith("riot.")));
    const shares = sum(u.data.kinds.filter(k => k.kind === "share.create" && k.status.startsWith("2")));
    tiles.push(tile({ label: "Requests", value: total, format: fmt.compact, detail: RANGE_LABEL[range], key: range, spark: sparkline(series[0].values, { key: `spark:requests:${range}`, live: true }) }));
    tiles.push(tile({ label: "Countries", value: countries, detail: RANGE_LABEL[range], key: range }));
    tiles.push(tile({ label: "Riot lookups", value: riot, format: fmt.compact, detail: "games, timelines, ranks, Riot IDs", key: range }));
    tiles.push(tile({ label: "Share codes made", value: shares, detail: RANGE_LABEL[range], key: range }));
  } else tiles.push(tile({ label: "Requests", value: "–", detail: `Couldn't load: ${u.error}` }));
  const desktop = desktopModel();
  if (desktop) {
    const last = desktop.days.at(-1);
    tiles.push(tile({ label: "Windows installs", value: last?.win.installs ?? 0, detail: `all time · ${fmt.int(last?.win.copies ?? 0)} copies updating`, spark: sparkline(desktop.days.map(x => x.win.installs), { key: "spark:windows" }) }));
    tiles.push(tile({ label: "Mac installs", value: last?.mac.installs ?? 0, detail: desktop.mac.series.length ? `all time · ${fmt.int(last?.mac.copies ?? 0)} copies updating` : "no Mac release yet",
      spark: sparkline(desktop.days.map(x => x.mac.installs), { colorVar: "--s3", key: "spark:mac" }) }));
  }
  if (d.ok) {
    const days = d.data.appStore?.days ?? [];
    tiles.push(tile({ label: "App Store first downloads", value: sum(days, x => x.install), detail: days.length ? `as of ${fmt.day(days.at(-1).day)} · ${fmt.int(sum(days, x => x.redownload))} redownloads` : "nothing recorded yet",
      spark: sparkline(days.slice(-30).map(x => x.install), { colorVar: "--s2", key: "spark:appstore" }) }));
  }
  if (s.ok) tiles.push(tile({ label: "Games stored", value: s.data.games.total, format: fmt.compact, detail: `${fmt.int(s.data.games.lastDay)} fetched in 24 hours · ${fmt.compact(s.data.timelines.total)} timelines` }));
  if (e.ok) {
    const recent = sum(e.data.app.days.filter(x => x.day >= new Date(Date.now() - 7 * 86_400_000).toISOString().slice(0, 10)));
    tiles.push(tile({ label: "App error reports", value: recent, detail: `last 7 days · ${fmt.int(e.data.app.kinds.length)} kinds in all` }));
  }
  el.replaceChildren(...tiles);
}

// The map's platforms: what the apps say in their User-Agent (from 1.17), in fixed colors. Apps before 1.17 don't say.
// Six series colors at most: web browsers join everything else that isn't the app, in gray.
const PLATFORM_GROUPS = [
  { key: "windows", label: "Windows", color: "--s1" },
  { key: "ios", label: "iPhone and iPad", color: "--s2" },
  { key: "android", label: "Android", color: "--s3" },
  { key: "macos", label: "Mac", color: "--s4" },
  { key: "app", label: "Older app (1.16 and earlier)", color: "--s5" },
  { key: "android-test", label: "Google test devices (Android)", color: "--s6" },
  { key: "other", label: "Web browser or other", color: "--ink-3" },
];
const platformOf = p => PLATFORM_GROUPS.find(g => g.key === p) ?? PLATFORM_GROUPS.at(-1);
/** "1.17.0" before "1.16.1" before "1.16 or older"; "" (no app) last. */
const versionOrder = (a, b) => (!a - !b) || (/older/.test(a) - /older/.test(b)) || b.localeCompare(a, "en", { numeric: true });

/** The map's rows for the request type, platform and version picked. */
const mapMatch = r => (state.mapGroup === "all" || groupOf(r.kind ?? "other").key === state.mapGroup)
  && (state.mapPlatform === "all" || platformOf(r.platform).key === state.mapPlatform)
  && (state.mapVersion === "all" || r.version === state.mapVersion);

/** place → {n, by: Map(platform group → n)} from rows, keyed by keyOf(row). */
function tallyPlaces(rows, keyOf) {
  const out = new Map();
  for (const r of rows) {
    const k = keyOf(r);
    const t = out.get(k) ?? { n: 0, by: new Map() };
    const g = platformOf(r.platform).key;
    t.n += r.n;
    t.by.set(g, (t.by.get(g) ?? 0) + r.n);
    out.set(k, t);
  }
  return out;
}
const mergeInto = (a, b) => { a.n += b.n; for (const [k, v] of b.by) a.by.set(k, (a.by.get(k) ?? 0) + v); return a; };

/** A country's regions after filtering: those under the minimum join "Other" again, so a shown region has 5 or more. */
function regionsOf(country) {
  const u = partOf("usage");
  const byRegion = tallyPlaces(u.data.places.filter(r => r.country === country && mapMatch(r)), r => r.region);
  const other = { n: 0, by: new Map() };
  const rows = [];
  for (const [region, t] of byRegion) {
    if (region && t.n >= MIN_REGION) rows.push({ region, ...t });
    else mergeInto(other, t);
  }
  rows.sort((a, b) => b.n - a.n);
  if (other.n) rows.push({ region: "", ...other });
  return rows;
}
const MIN_REGION = 5;

/** The platforms of a place as shares: tooltip rows, and a thin split bar for the tables. */
const platformRows = t => PLATFORM_GROUPS.filter(g => t?.by.get(g.key)).map(g => ({ color: `var(${g.color})`, value: fmt.pct(t.by.get(g.key) / t.n, 0), label: g.label }));
const splitBar = t => {
  const parts = PLATFORM_GROUPS.filter(g => t.by.get(g.key));
  const title = parts.map(g => `${g.label} ${fmt.pct(t.by.get(g.key) / t.n, 0)}`).join(" · ");
  return h("div", { class: "split", title, "aria-label": title }, parts.map(g => h("span", { style: `flex:${t.by.get(g.key)};background:var(${g.color})` })));
};
const splitText = t => PLATFORM_GROUPS.filter(g => t.by.get(g.key)).map(g => `${g.label} ${fmt.pct(t.by.get(g.key) / t.n, 0)}`).join(", ");

function mapSelect(id, onChange) {
  const select = document.getElementById(id);
  if (!select.dataset.ready) { select.dataset.ready = "1"; select.addEventListener("change", () => onChange(select.value)); }
  return select;
}
const setOptions = (select, options, value) => {
  const sig = JSON.stringify(options);
  if (select.dataset.sig !== sig) { select.dataset.sig = sig; select.replaceChildren(...options.map(([v, label]) => h("option", { value: v }, label))); }
  select.value = value;
};

function renderMap() {
  const u = partOf("usage");
  setOptions(mapSelect("map-kind", v => { state.mapGroup = v; renderMap(); }), [["all", "All requests"], ...GROUPS.map(g => [g.key, g.label])], state.mapGroup);
  if (!u.ok) { state.mapCounts = null; return fill("map", u); }
  // Versions seen in the range for the platform picked (and the one picked, so it doesn't vanish when there's none).
  const places = u.data.places ?? [];
  const versions = [...new Set(places.filter(r => r.version && (state.mapPlatform === "all" || platformOf(r.platform).key === state.mapPlatform)).map(r => r.version))].sort(versionOrder);
  if (state.mapVersion !== "all" && !versions.includes(state.mapVersion)) versions.unshift(state.mapVersion);
  setOptions(mapSelect("map-platform", v => { state.mapPlatform = v; state.mapVersion = "all"; renderMap(); }), [["all", "All platforms"], ...PLATFORM_GROUPS.map(g => [g.key, g.label])], state.mapPlatform);
  setOptions(mapSelect("map-version", v => { state.mapVersion = v; renderMap(); }), [["all", "All versions"], ...versions.map(v => [v, v])], state.mapVersion);

  const byCountry = tallyPlaces(places.filter(mapMatch), r => r.country);
  state.mapCounts = new Map([...byCountry].map(([c, t]) => [c, t.n]));
  state.mapPlatforms = byCountry;
  const recent = recentByCountry();
  const ranked = [...byCountry].map(([country, t]) => ({ country, ...t })).sort((a, b) => b.n - a.n);
  const total = sum(ranked);
  const picked = [state.mapPlatform !== "all" ? platformOf(state.mapPlatform).label : "", state.mapVersion !== "all" ? state.mapVersion : ""].filter(Boolean).join(" ");
  const from = picked ? ` (${picked})` : "";
  const usRegions = state.country === "US" ? regionsOf("US") : [];
  document.getElementById("map-sub").textContent = state.country === "US"
    ? `${fmt.int(sum(usRegions))} requests${from} from the United States, ${usRegions.filter(r => r.region).length} states on their own, in ${RANGE_LABEL[u.data.range]}. States with fewer than 5 are in Other.`
    : `${fmt.int(total)} requests${from} from ${ranked.filter(r => r.country !== "XX").length} countries in ${RANGE_LABEL[u.data.range]}. Click a country for its states or provinces; the United States opens a map of its states.`;
  const platformCol = { label: "Platforms", value: r => splitBar(r) };
  const side = () => {
    const c = state.country;
    const regions = c ? (c === "US" ? usRegions : regionsOf(c)) : [];
    const pick = c === "US" ? { onRow: r => { if (r.region) { state.usState = r.region === state.usState ? null : r.region; renderMap(); } }, selected: r => r.region && r.region === state.usState } : {};
    const shown = new Set([...(c ? regions : ranked)].flatMap(r => [...r.by.keys()]));
    return h("div", { class: "places" },
      h("h4", {}, c ? `${countryName(c)}: ${c === "US" ? "states" : "states and provinces"}` : "Top countries"),
      legend(PLATFORM_GROUPS.filter(g => shown.has(g.key)).map(g => ({ label: g.label, color: g.color }))),
      c
        ? [table([{ label: c === "US" ? "State" : "Region", value: r => r.region || "Other (fewer than 5 requests each, or unknown)" }, platformCol, { label: "Requests", num: true, value: r => fmt.int(r.n) }], regions, pick),
           h("button", { class: "btn", style: "margin-top:8px", onclick: () => toWorld() }, c === "US" ? "Back to the world map" : "All countries")]
        : table([{ label: "Country", value: r => countryName(r.country) }, platformCol, { label: "Requests", num: true, value: r => fmt.int(r.n) }, { label: "Share", num: true, value: r => fmt.pct(r.n / total, 1) }],
          ranked, { onRow: r => { state.country = r.country; state.usState = null; renderMap(); } }),
      shown.has("app") ? h("p", { class: "note" }, "Apps before 1.17 don't say which platform they're on: they're Older app.") : null,
      shown.has("android-test") ? h("p", { class: "note" }, "Google test devices: Google Play's pre-launch report trying each Android test build, not people.") : null);
  };
  if (!state.tables.has("map")) {
    // The map stays on the page between refreshes and updates in place (see drawMap).
    const el = body("map");
    mapView ??= { map: h("div", { class: "map" }), places: h("div"), back: h("button", { class: "btn map-back", onclick: () => toWorld() }, "← World") };
    mapView.wrap ??= h("div", { class: "map-wrap" }, h("div", { class: "map-side" }, mapView.back, mapView.map), mapView.places);
    mapView.back.hidden = state.country !== "US";
    if (el.firstChild !== mapView.wrap || el.childNodes.length !== 1) el.replaceChildren(mapView.wrap);
    keepScroll(mapView.places, () => mapView.places.replaceChildren(side(), u.held ? heldNote(u) : ""));
    return drawLiveMap();
  }
  fill("map", u, null, () => state.country
    ? table([{ label: "Region", value: r => r.region || "Other" }, { label: "Platforms", value: r => splitText(r) }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], regionsOf(state.country))
    : table([{ label: "Country", value: r => countryName(r.country) }, { label: "Code", value: r => r.country }, { label: "Platforms", value: r => splitText(r) },
      { label: "Requests", num: true, value: r => fmt.int(r.n) }, { label: "Last 5 min", num: true, value: r => fmt.int(recent.get(r.country)?.n ?? 0) }], ranked));
}

let mapView = null;
const toWorld = () => { state.country = null; state.usState = null; renderMap(); };
/** The last five minutes by country, for the filters picked: country → {n, by: Map(platform → n)}. */
const recentByCountry = () => tallyPlaces((state.live?.live?.ok ? state.live.live.data.recent : []).filter(mapMatch), r => r.country);

/** The map with the latest five minutes' pulses (every live refresh); in table mode, the table again. */
function drawLiveMap() {
  if (!state.mapCounts) return;
  if (state.tables.has("map")) return renderMap();
  const tipRows = t => (t ? platformRows(t) : []);
  if (state.country === "US") {
    // The states (no pulses: the live numbers have no regions).
    const regions = regionsOf("US").filter(r => r.region);
    const byState = new Map(regions.map(r => [r.region, r]));
    return drawMap(mapView.map, { shape: "us", counts: new Map(regions.map(r => [r.region, r.n])), recent: new Map(), selected: state.usState,
      nameOf: name => name, zeroNote: "fewer than 5 requests (in Other), or none", details: name => tipRows(byState.get(name)),
      onSelect: name => { state.usState = name; renderMap(); } });
  }
  const recent = recentByCountry();
  // Each pulse in the color of the platform with the most requests there in the last five minutes.
  const top = t => [...t.by].sort((a, b) => b[1] - a[1])[0]?.[0];
  drawMap(mapView.map, { counts: state.mapCounts, recent: new Map([...recent].map(([c, t]) => [c, t.n])), selected: state.country,
    details: c => tipRows(state.mapPlatforms.get(c)), pulseColor: c => { const t = recent.get(c); return t ? `var(${platformOf(top(t)).color})` : null; },
    pulseNote: "colored by the platform with the most",
    onSelect: c => { state.country = c; state.usState = null; renderMap(); } });
}

function renderRequests() {
  const u = partOf("usage");
  if (!u.ok) return fill("requests", u);
  const { x, series } = timeline(u.data.series, s => groupOf(s.kind).key, GROUPS.map(g => ({ key: g.key, label: g.label, color: g.color })));
  const shown = series.filter(s => s.values.some(v => v > 0));
  fill("requests", u, el => timeChart(el, { x, series: shown.length ? shown : series.slice(0, 1), xFormat: xFormatFor(u.data.range), key: `requests:${u.data.range}`, live: true }),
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
      columns(el, { x: minutes.map(t => new Date(t)), series: [{ label: "Requests", color: "--s1", values }], height: 180, xFormat: fmt.time, key: "lasthour", live: true });
      const hour = h("b"), five = h("b"), countries = new Set(l.data.recent.map(r => r.country)).size;
      el.append(h("div", { class: "sub" }, hour, " in the last hour · ", five, ` in the last 5 minutes from ${countries} ${countries === 1 ? "country" : "countries"}`));
      countUp(hour, "lasthour:hour", sum(values, v => v));
      countUp(five, "lasthour:five", sum(l.data.recent));
    }, () => table([{ label: "Minute", value: r => fmt.time(r.t) }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], minutes.map((t, i) => ({ t, n: values[i] })).reverse()));
  }
  drawLiveMap();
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
  })), { limit: 14, key: `actions:${u.data.range}` }), () => table([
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
  fill("platforms", u, el => bars(el, platforms.map(p => ({ label: PLATFORM_LABELS[p.k] ?? p.k, value: p.n, detail: fmt.pct(p.n / total, 1) })), { key: `platforms:${u.data.range}` }),
    () => table([{ label: "Platform", value: r => PLATFORM_LABELS[r.k] ?? r.k }, { label: "Requests", num: true, value: r => fmt.int(r.n) }, { label: "Share", num: true, value: r => fmt.pct(r.n / total, 1) }], platforms));
  fill("versions", u, el => {
    bars(el, versions.map(v => ({ label: v.k, value: v.n, detail: fmt.pct(v.n / total, 1) })), { key: `versions:${u.data.range}` });
    el.append(h("div", { class: "sub" }, "Apps before 1.17 all say 1.0, on every platform."));
  }, () => table([{ label: "Version", value: r => r.k }, { label: "Requests", num: true, value: r => fmt.int(r.n) }], versions));
}

/**
 * Windows and the Mac side by side: each platform's model, and one row per day for both. The totals are all-time, so a
 * day one platform has no snapshot for keeps its last total (zero before its first release); its daily numbers are
 * zero that day (they land on the next snapshot), and unknown (null) on the first recorded day.
 */
function desktopModel() {
  const d = partOf("downloads");
  if (!d.ok && !state.github?.releases) return null;
  const github = state.github?.releases ?? null, recorded = d.ok ? d.data.releaseDays ?? [] : [], now = new Date();
  const win = computeDownloads(recorded, github, now, "win"), mac = computeDownloads(recorded, github, now, "mac");
  const zero = { installs: 0, copies: 0 };
  const at = (series, day) => {
    const s = series.findLast(s => s.day <= day) ?? zero;
    const first = series[0]?.day === day && s.newInstalls === null;
    return { ...s, newInstalls: s.day === day ? s.newInstalls : first ? null : 0, newCopies: s.day === day ? s.newCopies : first ? null : 0 };
  };
  const days = [...new Set([...win.series, ...mac.series].map(s => s.day))].sort().map(day => ({ day, win: at(win.series, day), mac: at(mac.series, day) }));
  // One row per release: Mac files from 1.17.0 on, so older releases have no Mac numbers.
  const byTag = new Map();
  for (const [key, model] of [["win", win], ["mac", mac]])
    for (const r of model.releases) byTag.set(r.tag, { tag: r.tag, ...byTag.get(r.tag), [key]: r });
  const releases = [...byTag.values()].sort((a, b) => b.tag.localeCompare(a.tag, "en", { numeric: true }));
  return { win, mac, days, releases };
}

function renderDesktop() {
  const model = desktopModel();
  const asof = document.getElementById("windows-asof");
  asof.textContent = state.github?.releases ? "live" : "recorded";
  asof.className = state.github?.releases ? "asof live" : "asof";
  if (!model) return fill("windows", partOf("downloads"));
  const daily = state.downloadsMode === "daily";
  document.querySelectorAll("#downloads-mode button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.mode === state.downloadsMode)));
  document.getElementById("windows-sub").textContent = daily
    ? "GitHub release downloads a day, with automated ones backed out"
    : "GitHub release downloads with automated ones backed out (running total)";
  // Daily: the first recorded day has nothing before it, so the chart starts the day after.
  const days = daily ? model.days.filter(s => s.win.newInstalls !== null || s.mac.newInstalls !== null) : model.days;
  const x = days.map(s => new Date(s.day + "T12:00:00Z"));
  const installs = daily ? "newInstalls" : "installs", copies = daily ? "newCopies" : "copies";
  const v = (s, key, part) => s[key][part] ?? 0;
  const n = (r, key, part) => (r[key] ? fmt.int(r[key][part]) : "–");
  fill("windows", { ok: true }, el => {
    if (days.length === 0) el.append(h("div", { class: "empty" }, "Daily numbers start the day after the first recorded night."));
    else timeChart(el, { x, stacked: false, total: false, key: `windows:${state.downloadsMode}`, series: [
      { label: "Windows: new installs (zip downloads)", color: "--s1", values: days.map(s => v(s, "win", installs)) },
      { label: "Windows: installed copies updating", color: "--s2", values: days.map(s => v(s, "win", copies)) },
      { label: "Mac: new installs (zip downloads)", color: "--s3", values: days.map(s => v(s, "mac", installs)) },
      { label: "Mac: installed copies updating", color: "--s4", values: days.map(s => v(s, "mac", copies)) },
    ] });
    el.append(table([{ label: "Release", value: r => r.tag },
      { label: "Windows installs", num: true, value: r => n(r, "win", "installs") }, { label: "Windows updating", num: true, value: r => n(r, "win", "copies") },
      { label: "Mac installs", num: true, value: r => n(r, "mac", "installs") }, { label: "Mac updating", num: true, value: r => n(r, "mac", "copies") }], model.releases.slice(0, 8)));
    el.append(h("div", { class: "sub" }, daily
      ? "A crawler's and the release job's own downloads are taken off; the owner's own downloads are still in. Each day is what changed since the night before (today: live from GitHub); updating copies count once even when they pass several releases. A night with no snapshot adds to the next day. Mac files start with 1.17.0."
      : "A crawler's and the release job's own downloads are taken off; the owner's own downloads are still in. Each day is that night's snapshot; today is live from GitHub. Mac files start with 1.17.0."));
  }, () => table([{ label: "Day", value: r => r.day },
    { label: daily ? "Windows new installs" : "Windows installs", num: true, value: r => fmt.int(v(r, "win", installs)) }, { label: "Windows updating", num: true, value: r => fmt.int(v(r, "win", copies)) },
    { label: daily ? "Mac new installs" : "Mac installs", num: true, value: r => fmt.int(v(r, "mac", installs)) }, { label: "Mac updating", num: true, value: r => fmt.int(v(r, "mac", copies)) }], [...days].reverse()));
}

function renderAppStore() {
  const d = partOf("downloads");
  const asof = document.getElementById("appstore-asof");
  if (!d.ok) { asof.textContent = ""; return fill("appstore", d); }
  const days = d.data.appStore?.days ?? [];
  asof.textContent = days.length ? `as of ${fmt.day(days.at(-1).day)}` : "nothing recorded";
  const recent = days.slice(-60);
  fill("appstore", d, el => {
    columns(el, { x: recent.map(r => r.day), xFormat: fmt.day, key: "appstore", series: [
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
  const size = c.ok ? c.data.databaseSize : null;
  const rows = [
    ["Games", d.games.total, `${fmt.int(d.games.lastDay)} new in 24 hours`],
    ["Timelines", d.timelines.total, `${fmt.int(d.timelines.lastDay)} new in 24 hours`],
    ["Players removed at their request", d.removedPlayers, "Riot IDs taken out of stored games"],
    ["Share codes waiting", d.activeShares, "encrypted, 30 minutes each"],
    ["Synced copies", d.syncSpaces?.total ?? 0, d.syncSpaces ? `${fmt.int(d.syncSpaces.lastMonth)} synced in 30 days · ${(d.syncSpaces.bytes / 1_048_576).toFixed(1)} MB, encrypted` : ""],
    ["Feedback emails", d.feedbackEmails, "left with feedback (private)"],
    ["Meta stats days", d.metaStats.days, d.metaStats.latestDay ? `newest ${fmt.day(d.metaStats.latestDay)} · ${fmt.int(d.metaStats.matchupsLatestDay)} matchups` : ""],
    ["Download snapshots", d.releaseDownloads.days, d.releaseDownloads.latest ? `newest ${fmt.day(d.releaseDownloads.latest)}` : ""],
    ["App Store days", d.appStore.days, d.appStore.latest ? `newest ${fmt.day(d.appStore.latest)}` : ""],
    ["Error kinds kept", d.appErrors.kinds + d.workerErrors.kinds, `${fmt.int(d.appErrors.reports)} app reports, ${fmt.int(d.workerErrors.reports)} Worker errors`],
  ];
  fill("stored", s, el => {
    el.append(h("div", { class: "minitiles" },
      size ? tile({ label: "Database size", value: size.bytes, format: fmt.bytes, detail: `as of ${fmt.day(size.asOf)} (Cloudflare)` }) : null,
      rows.map(([label, n, detail]) => tile({ label, value: n, format: fmt.compact, detail }))));
    const queueHost = h("div", { style: "margin-top:14px" }, h("div", { class: "sub" }, "Stored games by queue"), h("div"));
    const fetchedHost = h("div", { style: "margin-top:14px" }, h("div", { class: "sub" }, "Games fetched a day (last 30 days)"), h("div"));
    el.append(queueHost, fetchedHost);
    bars(queueHost.lastChild, d.games.queues.map(q => ({ label: QUEUES[q.queue] ?? `Queue ${q.queue}`, value: q.n })), { colorVar: "--s2", key: "queues" });
    columns(fetchedHost.lastChild, { x: d.games.fetched.map(f => f.day), xFormat: fmt.day, height: 150, key: "fetched", series: [{ label: "Games fetched", color: "--s2", values: d.games.fetched.map(f => f.n) }] });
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
    timeChart(el, { x: hours.map(t => new Date(t)), height: 170, xFormat: fmt.dayTime, key: `cloudflare:${state.range}`, live: true, series: [{ label: "Answered", color: "--s1", values: ok }, { label: "Failed (threw, over limits)", color: "--s2", values: bad }] });
    const host = h("div", { style: "margin-top:12px" }, h("div", { class: "sub" }, "Database queries a day"), h("div"));
    el.append(host);
    columns(host.lastChild, { x: c.data.d1.map(d => d.day), xFormat: fmt.day, height: 140, key: "d1", series: [{ label: "Reads", color: "--s1", values: c.data.d1.map(d => d.reads) }, { label: "Writes", color: "--s2", values: c.data.d1.map(d => d.writes) }] });
  }, () => table([{ label: "Hour", value: r => fmt.dayTime(r.t) }, { label: "Answered", num: true, value: r => fmt.int(r.ok) }, { label: "Failed", num: true, value: r => fmt.int(r.bad) }],
    hours.map((t, i) => ({ t, ok: ok[i], bad: bad[i] })).reverse()));
}

const REASON_LABELS = { text: "Name, description or nickname", spam: "Spam", broken: "Doesn't work", other: "Something else" };

/** Sends what the admin decided about a reported build, then loads the list again. */
async function galleryDecide(id, action) {
  state.galleryBusy = id;
  renderGallery();
  try {
    if (DEMO) demo.galleryAction(id, action);
    else {
      const r = await fetch("/api/gallery", { method: "POST", credentials: "same-origin", redirect: "manual", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ id, action }) });
      if (signedOutResponse(r)) { signedOut(); return; }
      if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error ?? `${r.status}`);
    }
    state.galleryError = null;
  } catch (e) {
    state.galleryError = `Couldn't change it: ${e.message ?? e}`;
  } finally {
    state.galleryBusy = null;
  }
  await loadAll();
}

function renderGallery() {
  const g = partOf("gallery");
  if (!g.ok) return fill("gallery", g);
  const { builds, totals } = g.data;
  const waiting = builds.filter(b => !b.hidden && b.waiting > 0).length;
  const button = (b, action, label, cls = "") => h("button", { class: `btn ${cls}`, disabled: state.galleryBusy === b.id ? "" : null,
    onclick: () => (action !== "delete" || confirm(`Delete "${b.name}" from the gallery for good?`)) && galleryDecide(b.id, action) }, label);
  fill("gallery", g, el => {
    el.append(h("div", { class: "sub" }, `${fmt.int(totals.builds)} published · ${fmt.int(totals.copies)} copies made · ${fmt.int(totals.hidden)} taken down · ${waiting} waiting for review`));
    if (state.galleryError) el.append(h("div", { class: "error" }, state.galleryError));
    if (builds.length === 0) return el.append(h("div", { class: "empty" }, "Nothing reported."));
    el.append(h("div", { class: "scroll" }, h("table", { class: "data" },
      h("thead", {}, h("tr", {}, h("th", {}, "Build"), h("th", {}, "What it says"), h("th", {}, "Reported for"), h("th", { class: "num" }, "Copies"), h("th", {}, ""))),
      h("tbody", {}, builds.map(b => h("tr", {},
        h("td", {}, h("div", {}, b.name), h("div", { class: "sub" }, `${b.champion}${b.role ? ` · ${b.role}` : ""} · patch ${b.patch} · ${fmt.ago(new Date(b.updatedAt).toISOString())}`),
          b.hidden ? h("span", { class: "badge critical" }, "taken down") : h("span", { class: "badge warning" }, `${b.waiting} new ${b.waiting === 1 ? "report" : "reports"}`)),
        h("td", {}, h("div", {}, b.description || "(no description)"), h("div", { class: "sub" }, b.nickname ? `by ${b.nickname}` : "anonymous")),
        h("td", {}, Object.entries(b.reasons).map(([r, n]) => h("span", { class: "pill" }, `${REASON_LABELS[r] ?? r} ×${n}`))),
        h("td", { class: "num" }, fmt.int(b.copies)),
        h("td", { class: "actions" }, b.hidden ? button(b, "restore", "Put back") : [button(b, "dismiss", "Keep"), button(b, "hide", "Take down")], button(b, "delete", "Delete", "danger"))))))));
  });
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
    columns(el, { x: dayList, xFormat: fmt.day, height: 150, key: "apperrors", series: platforms.map((p, i) => ({ label: PLATFORM_LABELS[p] ?? p, color: colors[i % colors.length], values: dayList.map(d => sum(days.filter(x => x.day === d && x.platform === p))) })) });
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
  el.replaceChildren(h("ul", { class: "checks" }, checks), allowances());
}

/**
 * Cloudflare's free daily allowances (reset at 00:00 UTC): the whole account's use today (app and dashboard), and the
 * dashboard's own capped share of each.
 */
function allowances() {
  const level = share => (share < 0.5 ? "good" : share < 0.8 ? "warning" : "serious");
  const meter = (what, used, of, detail) => h("li", {},
    h("span", { class: "what" }, what),
    h("span", {}, h("span", { class: `badge ${level(used / of)}` }, `${fmt.compact(used)} of ${fmt.compact(of)}`), h("span", { class: "sub" }, detail ?? ""),
      h("span", { class: "meter" }, h("span", { style: `width:${Math.min(100, (used / of) * 100).toFixed(1)}%` }))));
  const c = partOf("cloudflare"), b = state.budget;
  const rows = [];
  if (c.ok && c.data.today) {
    const t = c.data.today;
    rows.push(meter("Worker requests", t.workerRequests, 100_000, "the app's Worker, today"));
    rows.push(meter("Database rows read", t.d1RowsRead, 5_000_000, "app and dashboard, today"));
    rows.push(meter("Database rows written", t.d1RowsWritten, 100_000, "app and dashboard, today"));
  }
  if (b) for (const m of Object.values(b.meters)) rows.push(meter(`Dashboard: ${m.label}`, m.used, m.limit, `capped at ${fmt.pct(m.limit / m.free)} of the free ${fmt.compact(m.free)}`));
  if (!rows.length) return "";
  return h("div", { class: "allowances" },
    h("div", { class: "sub" }, `Cloudflare's free daily allowances${b ? ` (UTC day; resets ${fmt.time(b.resets)})` : ""}. The free plan never bills: a used-up allowance stops the app until the reset, so the dashboard keeps to a small share and holds back anything over it. The account's numbers are Cloudflare's estimates from sampled analytics and can read high for a while after the nightly upload.`),
    h("ul", { class: "checks" }, rows));
}

function updateStatus() {
  if (!state.all || state.signedOut) return;
  const failed = ["usage", "cloudflare", "storage", "errors", "downloads"].filter(p => !partOf(p).ok);
  const at = [state.live?.at, state.all.at].filter(Boolean).sort().at(-1);
  const mode = !state.auto ? "Paused" : idle() ? "Live (every minute while idle)" : pace() > 1 ? "Live (slowed to save today's allowance)" : "Live";
  if (state.allError && !state.all.at) setStatus("down", `Couldn't load: ${state.allError}`);
  else if (failed.length) setStatus("partial", `${mode} · ${failed.length} ${failed.length === 1 ? "source" : "sources"} down (${failed.join(", ")}) · updated ${fmt.since(at)}`);
  else setStatus(state.auto ? "live" : "paused", `${mode} · updated ${fmt.since(at)}`);
}

function render() {
  document.querySelectorAll("#ranges button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.range === state.range)));
  document.getElementById("who").textContent = state.all?.admin ? `Signed in as ${state.all.admin}` : "";
  if (DEMO) document.getElementById("demo").replaceChildren(h("div", { class: "demo-banner" }, "Demo data: made-up numbers to preview the layout (remove ?demo from the address for the real ones)."));
  for (const f of [renderTiles, renderMap, renderRequests, renderActions, renderClients, renderDesktop, renderAppStore, renderStored, renderCloudflare, renderGallery, renderAppErrors, renderWorkerErrors, renderRuns, renderBugs, renderHealth]) {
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
auto.addEventListener("change", () => {
  state.auto = auto.checked;
  localStorage.setItem("admin.auto", state.auto ? "1" : "0");
  if (state.auto) { loadLive(); loadAll(); } else restartCountdown();
  updateStatus();
});
document.getElementById("refresh").addEventListener("click", () => (state.view === "data" ? data.refresh() : state.view === "feedback" ? feedback.refresh() : (loadAll(), loadLive(), loadGithub())));

// ---- Dashboard, Data and Feedback tabs ----
const data = dataTab({ getJson, post: postJson, demo });
const feedback = feedbackTab({ getJson, post: postJson, demo });
function showView(view) {
  const was = state.view;
  state.view = view;
  const hash = view === "dashboard" ? "" : `#${view}`;
  if (location.hash !== hash) history.replaceState(null, "", hash || location.pathname + location.search);
  document.querySelectorAll("#views button").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.view === view)));
  document.getElementById("dashboard").hidden = view !== "dashboard";
  document.querySelector("main > .note").hidden = view !== "dashboard";
  document.getElementById("dataview").hidden = view !== "data";
  document.getElementById("feedbackview").hidden = view !== "feedback";
  document.getElementById("ranges").hidden = view !== "dashboard";
  if (view === "data") data.show();
  else if (view === "feedback") feedback.show();
  else if (was !== view) {
    // The charts were drawn (or skipped) while hidden: draw them at their size, and catch up if it's been a while.
    render();
    if (Date.now() - (state.allAt ?? 0) > EVERY.all) loadAll();
    loadLive();
  }
}
document.querySelectorAll("#views button").forEach(b => b.addEventListener("click", () => showView(b.dataset.view)));
addEventListener("hashchange", () => showView(viewOfHash()));
const every = (ms, idleMs, fn) => {
  let last = Date.now();
  setInterval(() => {
    if (!state.auto || state.signedOut || document.visibilityState !== "visible" || state.view !== "dashboard") return;
    if (Date.now() - last < (idle() ? idleMs : ms) * pace() - 1000) return;
    last = Date.now();
    fn();
  }, ms);
};
every(EVERY.all, IDLE.all, loadAll);
every(EVERY.live, IDLE.live, loadLive);
every(EVERY.github, EVERY.github, loadGithub);
for (const type of ["pointermove", "pointerdown", "keydown", "wheel", "focus"]) {
  addEventListener(type, () => {
    const wasIdle = idle();
    lastActive = Date.now();
    if (wasIdle && state.auto && !state.signedOut) { loadLive(); loadAll(); }
  }, { passive: true });
}
setInterval(checkVersion, EVERY.version);
// Back to the tab: catch up at once rather than at the next tick. Leaving it with a new version waiting: reload then.
document.addEventListener("visibilitychange", () => {
  if (document.visibilityState === "hidden") { if (updateReady) location.reload(); return; }
  if (!state.auto || state.signedOut) return;
  loadLive();
  if (Date.now() - (state.allAt ?? 0) > EVERY.all) loadAll();
});
let resizeTimer;
addEventListener("resize", () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(render, 150); });
setInterval(updateStatus, 1_000);

render();
showView(state.view);
await Promise.all([loadAll(), loadLive(), loadGithub(), checkVersion()]);
state.ready = true;
