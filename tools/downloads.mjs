// Downloads over time: the Windows app's GitHub release files (the nightly snapshots from Worker /v1/downloads plus
// GitHub's live counts for today) and the iOS app's App Store downloads per day (Worker /v1/downloads → appStore, from
// Apple's daily report, recorded each morning by .github/workflows/app-store-downloads.yml).
// Prints a summary and writes a chart page (light and dark, hover for each day's numbers) that loads the numbers LIVE
// each time it's opened (Worker + GitHub, both allow cross-origin requests), so a published copy stays current without
// republishing. The numbers at the time the page was written are built in, shown first and kept if loading fails.
//
//   node tools/downloads.mjs [--out artifacts/downloads/index.html] [--offline]
//
// --offline skips the live GitHub counts (only the recorded days). History starts the first night the meta-stats
// workflow recorded downloads; GitHub itself keeps only all-time totals.
//
// What the counts can and can't say:
// - Zip downloads are new installs at most: they include the owner's own downloads and crawlers that fetch every new
//   release file once.
// - Updates leave out our own release job's downloads: to build the small delta update, it downloads the previous
//   release's full package once, so every release but the newest has one full-package download that's ours.
// - App Store days are each day's own count (not running totals), final once recorded; the newest is yesterday at best
//   (Apple publishes a day the next morning). First downloads are new Apple accounts; redownloads are the same account
//   again (a new device, or after deleting the app).

import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fetchReleases } from "../cloud/collect/downloads.mjs";

const WORKER_URL = "https://roster-control-meta.tyler-breton.workers.dev";
const REPO = "tylersbreton/roster-control";
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) =>
  (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]?.startsWith("--") ? true : all[i + 1] ?? true]] : a), []));
const out = resolve(typeof args.out === "string" ? args.out : "artifacts/downloads/index.html");

/**
 * The model, from the raw inputs: the Worker's recorded days and GitHub's releases (null when offline). Self-contained
 * (no imports): the page runs this same function, from its source text, on the live numbers.
 */
function computeDownloads(recordedDays, github, now) {
  const newYorkDay = date => new Intl.DateTimeFormat("en-CA", { timeZone: "America/New_York", year: "numeric", month: "2-digit", day: "2-digit" }).format(date);
  const kindOf = name => /portable\.zip$/i.test(name) ? "install" : /-full\.nupkg$/i.test(name) ? "update_full" : /-delta\.nupkg$/i.test(name) ? "update_delta" : "other";
  const empty = () => ({ install: 0, update_full: 0, update_delta: 0, other: 0, total: 0 });
  let days = recordedDays.slice();
  let releases = [];
  let published = null;
  if (github) {
    // Today, live from GitHub (replaces a recorded today, which can be hours old). Release dates also tell how many full
    // packages our release job had downloaded by each day.
    const today = newYorkDay(now);
    const shipped = github.filter(r => !r.draft);
    published = shipped.filter(r => r.published_at && (r.assets ?? []).some(a => /-full\.nupkg$/i.test(a.name))).map(r => newYorkDay(new Date(r.published_at)));
    const live = { day: today, ...empty(), live: true };
    const byTag = new Map();
    for (const r of shipped)
      for (const a of r.assets ?? []) {
        const kind = kindOf(a.name), n = a.download_count ?? 0;
        live[kind] += n;
        live.total += n;
        const t = byTag.get(r.tag_name) ?? { tag: r.tag_name, ...empty() };
        t[kind] += n;
        t.total += n;
        byTag.set(r.tag_name, t);
      }
    days = [...days.filter(d => d.day !== today), live];
    releases = [...byTag.values()];
  }
  const version = tag => tag.replace(/^v/, "").split(".").map(Number);
  releases.sort((a, b) => { const x = version(a.tag), y = version(b.tag); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return y[i] - x[i]; return 0; });
  // Our release job's full-package downloads by <day>: one for each release published by then except the newest.
  const ciDownloads = day => published ? Math.max(0, published.filter(p => p <= day).length - 1) : 0;
  const series = days.map(d => ({ day: d.day, installs: d.install, updates: Math.max(0, d.update_full + d.update_delta - ciDownloads(d.day)), live: !!d.live }));
  const newestTag = releases[0]?.tag;
  return {
    series,
    releases: releases.map(r => ({ tag: r.tag, installs: r.install, updates: Math.max(0, r.update_full + r.update_delta - (r.tag !== newestTag && r.update_full > 0 ? 1 : 0)) })),
    ciAdjusted: published !== null,
  };
}

// Recorded days (none yet if the Worker hasn't been deployed with /v1/downloads, or nothing was recorded).
let recorded = [], appStore = [];
try {
  const r = await fetch(`${WORKER_URL}/v1/downloads`);
  if (r.ok) ({ days: recorded, appStore: { days: appStore } = { days: [] } } = await r.json());
  else console.warn(`The Worker answered ${r.status} for /v1/downloads; showing live counts only.`);
} catch (e) {
  console.warn(`Couldn't reach the Worker (${e.message}); showing live counts only.`);
}
const github = args.offline ? null : (await fetchReleases()).map(r => ({
  tag_name: r.tag_name, draft: r.draft, published_at: r.published_at,
  assets: (r.assets ?? []).map(a => ({ name: a.name, download_count: a.download_count })),
}));
const now = new Date();
const { series, releases, ciAdjusted } = computeDownloads(recorded, github, now);

const appStoreSummary = days => {
  const sum = (list, k) => list.reduce((n, d) => n + d[k], 0);
  const lastDay = days.at(-1)?.day;
  const week = lastDay ? days.filter(d => d.day > shiftDay(lastDay, -7)) : [];
  return { days: days.length, first: days[0]?.day, last: lastDay, install: sum(days, "install"), redownload: sum(days, "redownload"), update: sum(days, "update"),
    weekInstall: sum(week, "install"), weekUpdate: sum(week, "update") };
};
function shiftDay(day, n) { const d = new Date(day + "T12:00:00Z"); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); }

if (series.length === 0) {
  // Not process.exit(): on Windows it can abort while a connection is still closing.
  console.error("No download data: the Worker has no history yet and --offline skipped GitHub.");
  process.exitCode = 1;
} else {

const shift = (day, n) => { const d = new Date(day + "T12:00:00Z"); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const last = series.at(-1);
const weekAgo = [...series].reverse().find(d => d.day <= shift(last.day, -7));

// ── Summary (for the terminal or a chat reply) ──
console.log(`Release downloads as of ${last.day}${last.live ? " (live)" : ""}: ${last.installs} zip downloads (new installs at most), ${last.updates} updates (full + delta packages, without our release job's own).`);
if (!ciAdjusted) console.log("(--offline: the history's updates still include our release job's downloads.)");
if (weekAgo) console.log(`Last 7 days: +${last.installs - weekAgo.installs} zip downloads, +${last.updates - weekAgo.updates} updates.`);
console.log(`History: ${series.length} day${series.length === 1 ? "" : "s"} (${series[0].day} → ${last.day}).`);
console.log("\n| Release | Zip downloads | Updates | Total |\n|---|---|---|---|");
for (const r of releases) console.log(`| ${r.tag} | ${r.installs} | ${r.updates} | ${r.installs + r.updates} |`);
const ios = appStoreSummary(appStore);
console.log(ios.days === 0
  ? "\niPhone and iPad (App Store): no days recorded yet (the morning job adds each day once Apple publishes it)."
  : `\niPhone and iPad (App Store), ${ios.first} → ${ios.last} (${ios.days} day${ios.days === 1 ? "" : "s"}): ${ios.install} first downloads, ${ios.redownload} redownloads, ${ios.update} updates; last 7 days: +${ios.weekInstall} first downloads, +${ios.weekUpdate} updates.`);
if (ios.days > 0) {
  console.log("\n| Day | First downloads | Redownloads | Updates |\n|---|---|---|---|");
  for (const d of appStore.slice(-14).reverse()) console.log(`| ${d.day} | ${d.install} | ${d.redownload} | ${d.update} |`);
}

// ── Chart page: built-in snapshot, then live ──
const snapshot = JSON.stringify({ recorded, github, appStore, at: now.toISOString() }).replaceAll("<", "\\u003c");
const html = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Release Downloads</title>
<style>
  :root { --surface: #ffffff; --page: #f6f6f4; --text: #191919; --muted: #666666; --grid: #e6e6e6; --axis: #c8c8c8;
          --s1: #257de0; --s2: #f47230; --border: #e2e2e2; --good: #2f8f4e; --warn: #b4690e; }
  @media (prefers-color-scheme: dark) {
    :root:not([data-theme="light"]) { --surface: #191919; --page: #111111; --text: #efefef; --muted: #9c9c9c; --grid: #2c2c2c;
          --axis: #474747; --s1: #338ced; --s2: #e76624; --border: #2e2e2e; --good: #5cc27f; --warn: #e3a24a; }
  }
  :root[data-theme="dark"] { --surface: #191919; --page: #111111; --text: #efefef; --muted: #9c9c9c; --grid: #2c2c2c;
          --axis: #474747; --s1: #338ced; --s2: #e76624; --border: #2e2e2e; --good: #5cc27f; --warn: #e3a24a; }
  * { box-sizing: border-box; }
  body { margin: 0; background: var(--page); color: var(--text); font: 14px/1.45 system-ui, -apple-system, "Segoe UI", sans-serif; }
  main { max-width: 960px; margin: 0 auto; padding: 24px 16px 40px; }
  header { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin-bottom: 20px; }
  h1 { font-size: 20px; margin: 0 0 4px; }
  .sub { color: var(--muted); margin: 0; }
  .status { display: inline-flex; align-items: center; gap: 8px; font-size: 12.5px; color: var(--muted); }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--muted); }
  .status.live .dot { background: var(--good); }
  .status.stale .dot { background: var(--warn); }
  button { font: inherit; font-size: 12.5px; color: var(--text); background: var(--surface); border: 1px solid var(--border); border-radius: 8px; padding: 5px 10px; cursor: pointer; }
  button:disabled { opacity: .6; cursor: default; }
  .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 16px; }
  .tile, .card { background: var(--surface); border: 1px solid var(--border); border-radius: 10px; }
  .tile { padding: 14px 16px; }
  .tile .label { color: var(--muted); font-size: 12.5px; display: flex; align-items: center; gap: 6px; }
  .tile .value { font-size: 28px; font-weight: 650; font-variant-numeric: tabular-nums; }
  .tile .delta { color: var(--muted); font-size: 12.5px; font-variant-numeric: tabular-nums; }
  .swatch { width: 10px; height: 10px; border-radius: 2px; display: inline-block; }
  .card { padding: 16px; margin-bottom: 16px; }
  .card h2 { font-size: 14px; margin: 0 0 2px; }
  .legend { display: flex; gap: 16px; flex-wrap: wrap; color: var(--muted); font-size: 12.5px; margin: 6px 0 4px; }
  .legend span { display: inline-flex; align-items: center; gap: 6px; }
  .chart { position: relative; }
  svg { display: block; width: 100%; height: auto; overflow: visible; }
  .tip { position: absolute; pointer-events: none; background: var(--surface); border: 1px solid var(--border); border-radius: 8px;
         padding: 8px 10px; font-size: 12.5px; box-shadow: 0 4px 14px rgba(0,0,0,.18); white-space: nowrap; display: none; }
  .tip b { display: block; margin-bottom: 4px; }
  .tip div { display: flex; align-items: center; gap: 6px; font-variant-numeric: tabular-nums; }
  .tablewrap { overflow-x: auto; }
  table { width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }
  th, td { text-align: right; padding: 7px 8px; border-bottom: 1px solid var(--border); }
  th:first-child, td:first-child { text-align: left; }
  th { color: var(--muted); font-weight: 600; font-size: 12.5px; }
  .note { color: var(--muted); font-size: 12.5px; margin-top: 8px; }
  h2.section { font-size: 15px; margin: 28px 0 12px; }
  .empty { color: var(--muted); padding: 24px 0; text-align: center; }
</style>
</head>
<body>
<main>
  <header>
    <div>
      <h1>Downloads</h1>
      <p class="sub" id="sub"></p>
    </div>
    <div class="status" id="status"><i class="dot"></i><span id="statusText">Loading live numbers…</span><button id="refresh" type="button">Refresh</button></div>
  </header>
  <h2 class="section">Windows (GitHub releases)</h2>
  <div class="tiles" id="tiles"></div>
  <section class="card">
    <h2>All-time downloads by day</h2>
    <div class="legend"><span><i class="swatch" style="background:var(--s1)"></i>Zip downloads (new installs at most)</span><span><i class="swatch" style="background:var(--s2)"></i>Updates (installed copies updating)</span></div>
    <div class="chart" id="chart"><div class="tip" id="tip"></div></div>
    <p class="note">GitHub keeps only all-time totals, so each day is a snapshot from the nightly job and the last point is live. Zip downloads include your own and crawlers that fetch every new release once, so they're new installs at most. Updates leave out our release job's own download of each previous release's full package.</p>
  </section>
  <h2 class="section">iPhone and iPad (App Store)</h2>
  <div class="tiles" id="iosTiles"></div>
  <section class="card">
    <h2>Downloads per day</h2>
    <div class="legend"><span><i class="swatch" style="background:var(--s1)"></i>First downloads</span><span><i class="swatch" style="background:var(--s2)"></i>Updates</span></div>
    <div class="chart" id="iosChart"><div class="tip" id="iosTip"></div></div>
    <p class="note">From Apple's daily sales report, added each morning once Apple publishes the day before, so the newest day is yesterday at best. Each bar is that day's own count. First downloads are new Apple accounts; redownloads (in the tooltip) are the same account again, on a new device or after deleting the app. Pacific-time days, as Apple reports them.</p>
  </section>
  <section class="card">
    <h2>Windows, by release</h2>
    <div class="tablewrap"><table><thead><tr><th>Release</th><th>Zip downloads</th><th>Updates</th><th>Total</th></tr></thead><tbody id="rows"></tbody></table></div>
  </section>
</main>
<script type="module">
const WORKER_URL = ${JSON.stringify(WORKER_URL)};
const REPO = ${JSON.stringify(REPO)};
const snapshot = ${snapshot};
${computeDownloads.toString()}

const fmt = n => n.toLocaleString();
const esc = s => String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
const dayLabel = d => new Date(d + "T12:00:00Z").toLocaleDateString(undefined, { month: "short", day: "numeric", timeZone: "UTC" });
const timeLabel = d => d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" });
const shift = (day, n) => { const d = new Date(day + "T12:00:00Z"); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };

function render({ series, releases }) {
  if (series.length === 0) return;
  const last = series[series.length - 1];
  document.getElementById("sub").textContent = "As of " + dayLabel(last.day) + " · " + series.length + " day" + (series.length === 1 ? "" : "s") + " of history";
  const week = [...series].reverse().find(d => d.day <= shift(last.day, -7));
  const tile = (label, color, value, delta) => '<div class="tile"><div class="label">' + (color ? '<i class="swatch" style="background:' + color + '"></i>' : "") + label +
    '</div><div class="value">' + fmt(value) + '</div><div class="delta">' + delta + "</div></div>";
  const since = (now, then) => then !== undefined ? "+" + fmt(now - then) + " in the last 7 days" : "7-day change once there's a week of history";
  document.getElementById("tiles").innerHTML =
    tile("Zip downloads", "var(--s1)", last.installs, since(last.installs, week?.installs)) +
    tile("Updates", "var(--s2)", last.updates, since(last.updates, week?.updates)) +
    tile("Releases", "", releases.length, "newest " + (releases[0] ? esc(releases[0].tag) : "—"));
  document.getElementById("rows").innerHTML = releases.map(r =>
    "<tr><td>" + esc(r.tag) + "</td><td>" + fmt(r.installs) + "</td><td>" + fmt(r.updates) + "</td><td>" + fmt(r.installs + r.updates) + "</td></tr>").join("");
  drawChart(series);
}

// Line chart: two series on one axis, crosshair and tooltip on hover.
function drawChart(series) {
  const chart = document.getElementById("chart");
  chart.querySelector("svg")?.remove();
  const W = 900, H = 300, L = 44, R = 64, T = 12, B = 28;
  const max = Math.max(1, ...series.map(d => Math.max(d.installs, d.updates)));
  const step = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000].find(s => max / s <= 5) || Math.ceil(max / 5);
  const top = Math.ceil(max / step) * step;
  const n = series.length, last = series[n - 1];
  const x = i => n === 1 ? L + (W - L - R) / 2 : L + i * (W - L - R) / (n - 1);
  const y = v => T + (H - T - B) * (1 - v / top);
  let svg = '<svg viewBox="0 0 ' + W + " " + H + '" role="img" aria-label="Zip downloads and updates over time">';
  for (let v = 0; v <= top; v += step)
    svg += '<line x1="' + L + '" x2="' + (W - R) + '" y1="' + y(v) + '" y2="' + y(v) + '" stroke="var(' + (v === 0 ? "--axis" : "--grid") + ')"/>' +
           '<text x="' + (L - 8) + '" y="' + (y(v) + 4) + '" text-anchor="end" font-size="11" fill="var(--muted)">' + fmt(v) + "</text>";
  const every = Math.max(1, Math.ceil(n / 7));
  series.forEach((d, i) => { if (i % every === 0 || i === n - 1) svg += '<text x="' + x(i) + '" y="' + (H - 8) + '" text-anchor="' + (n === 1 ? "middle" : i === 0 ? "start" : i === n - 1 ? "end" : "middle") + '" font-size="11" fill="var(--muted)">' + dayLabel(d.day) + "</text>"; });
  for (const [key, color] of [["installs", "var(--s1)"], ["updates", "var(--s2)"]]) {
    if (n > 1) svg += '<polyline fill="none" stroke="' + color + '" stroke-width="2" stroke-linejoin="round" stroke-linecap="round" points="' + series.map((d, i) => x(i) + "," + y(d[key])).join(" ") + '"/>';
    svg += '<circle cx="' + x(n - 1) + '" cy="' + y(last[key]) + '" r="4" fill="' + color + '" stroke="var(--surface)" stroke-width="2"/>';
    svg += '<text x="' + (x(n - 1) + 8) + '" y="' + (y(last[key]) + 4) + '" font-size="11.5" fill="var(--text)">' + fmt(last[key]) + "</text>";
  }
  svg += '<line class="cross" y1="' + T + '" y2="' + (H - B) + '" stroke="var(--axis)" visibility="hidden"/>';
  svg += '<rect class="hit" x="' + L + '" y="' + T + '" width="' + (W - L - R) + '" height="' + (H - T - B) + '" fill="transparent"/></svg>';
  chart.insertAdjacentHTML("afterbegin", svg);
  const tip = document.getElementById("tip"), cross = chart.querySelector(".cross"), hit = chart.querySelector(".hit");
  hit.addEventListener("pointermove", e => {
    const box = chart.querySelector("svg").getBoundingClientRect();
    const px = (e.clientX - box.left) * W / box.width;
    const i = n === 1 ? 0 : Math.max(0, Math.min(n - 1, Math.round((px - L) / ((W - L - R) / (n - 1)))));
    const d = series[i];
    cross.setAttribute("x1", x(i)); cross.setAttribute("x2", x(i)); cross.setAttribute("visibility", "visible");
    tip.innerHTML = "<b>" + dayLabel(d.day) + (d.live ? " (live)" : "") + '</b><div><i class="swatch" style="background:var(--s1)"></i>Zip downloads ' + fmt(d.installs) +
      '</div><div><i class="swatch" style="background:var(--s2)"></i>Updates ' + fmt(d.updates) + "</div>";
    tip.style.display = "block";
    const left = x(i) * box.width / W;
    tip.style.left = Math.max(0, Math.min(left + 12, box.width - tip.offsetWidth)) + "px";
    tip.style.top = "8px";
  });
  hit.addEventListener("pointerleave", () => { tip.style.display = "none"; cross.setAttribute("visibility", "hidden"); });
}

// App Store: daily counts, so columns (first downloads and updates side by side), tooltip per day.
function renderAppStore(days) {
  const sum = (list, k) => list.reduce((n, d) => n + d[k], 0);
  const last = days[days.length - 1];
  const week = last ? days.filter(d => d.day > shift(last.day, -7)) : [];
  const tile = (label, color, value, delta) => '<div class="tile"><div class="label">' + (color ? '<i class="swatch" style="background:' + color + '"></i>' : "") + label +
    '</div><div class="value">' + fmt(value) + '</div><div class="delta">' + delta + "</div></div>";
  document.getElementById("iosTiles").innerHTML =
    tile("First downloads", "var(--s1)", sum(days, "install"), last ? "+" + fmt(sum(week, "install")) + " in the last 7 days" : "none recorded yet") +
    tile("Updates", "var(--s2)", sum(days, "update"), last ? "+" + fmt(sum(week, "update")) + " in the last 7 days" : "none recorded yet") +
    tile("Redownloads", "", sum(days, "redownload"), last ? "through " + dayLabel(last.day) : "—");
  const chart = document.getElementById("iosChart");
  chart.querySelector("svg, .empty")?.remove();
  if (!last) {
    chart.insertAdjacentHTML("afterbegin", '<div class="empty">No days yet: each morning adds the day before, once Apple publishes it.</div>');
    return;
  }
  const W = 900, H = 240, L = 44, R = 16, T = 12, B = 28;
  const max = Math.max(1, ...days.map(d => Math.max(d.install, d.update)));
  const step = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000].find(s => max / s <= 4) || Math.ceil(max / 4);
  const top = Math.ceil(max / step) * step;
  const n = days.length, slot = (W - L - R) / n;
  const bar = Math.max(2, Math.min(18, (slot - 6) / 2));
  const cx = i => L + slot * (i + 0.5);
  const y = v => T + (H - T - B) * (1 - Math.max(0, v) / top);
  const column = (x, v, color) => {
    const h = y(0) - y(v);
    if (h <= 0) return "";
    const r = Math.min(4, bar / 2, h);
    return '<path d="M' + x + "," + y(0) + "V" + (y(v) + r) + "Q" + x + "," + y(v) + " " + (x + r) + "," + y(v) + "H" + (x + bar - r) + "Q" + (x + bar) + "," + y(v) + " " + (x + bar) + "," + (y(v) + r) + "V" + y(0) + 'Z" fill="' + color + '"/>';
  };
  let svg = '<svg viewBox="0 0 ' + W + " " + H + '" role="img" aria-label="App Store first downloads and updates per day">';
  for (let v = 0; v <= top; v += step)
    svg += '<line x1="' + L + '" x2="' + (W - R) + '" y1="' + y(v) + '" y2="' + y(v) + '" stroke="var(' + (v === 0 ? "--axis" : "--grid") + ')"/>' +
           '<text x="' + (L - 8) + '" y="' + (y(v) + 4) + '" text-anchor="end" font-size="11" fill="var(--muted)">' + fmt(v) + "</text>";
  const every = Math.max(1, Math.ceil(n / 8));
  days.forEach((d, i) => {
    svg += column(cx(i) - bar - 1, d.install, "var(--s1)") + column(cx(i) + 1, d.update, "var(--s2)");
    if (i % every === 0 || i === n - 1) svg += '<text x="' + cx(i) + '" y="' + (H - 8) + '" text-anchor="middle" font-size="11" fill="var(--muted)">' + dayLabel(d.day) + "</text>";
  });
  svg += '<rect class="band" y="' + T + '" height="' + (H - T - B) + '" width="' + slot + '" fill="var(--grid)" opacity=".5" visibility="hidden"/>';
  svg += '<rect class="hit" x="' + L + '" y="' + T + '" width="' + (W - L - R) + '" height="' + (H - T - B) + '" fill="transparent"/></svg>';
  chart.insertAdjacentHTML("afterbegin", svg);
  const tip = document.getElementById("iosTip"), band = chart.querySelector(".band"), hit = chart.querySelector(".hit");
  chart.querySelector("svg").insertBefore(band, chart.querySelector("svg").querySelector("path") ?? hit);
  hit.addEventListener("pointermove", e => {
    const box = chart.querySelector("svg").getBoundingClientRect();
    const i = Math.max(0, Math.min(n - 1, Math.floor(((e.clientX - box.left) * W / box.width - L) / slot)));
    const d = days[i];
    band.setAttribute("x", L + slot * i); band.setAttribute("visibility", "visible");
    tip.innerHTML = "<b>" + dayLabel(d.day) + '</b><div><i class="swatch" style="background:var(--s1)"></i>First downloads ' + fmt(d.install) +
      '</div><div><i class="swatch"></i>Redownloads ' + fmt(d.redownload) + '</div><div><i class="swatch" style="background:var(--s2)"></i>Updates ' + fmt(d.update) + "</div>";
    tip.style.display = "block";
    tip.style.left = Math.max(0, Math.min(cx(i) * box.width / W + 12, box.width - tip.offsetWidth)) + "px";
    tip.style.top = "8px";
  });
  hit.addEventListener("pointerleave", () => { tip.style.display = "none"; band.setAttribute("visibility", "hidden"); });
}

function setStatus(kind, text) {
  document.getElementById("status").className = "status " + kind;
  document.getElementById("statusText").textContent = text;
}

// Live: the Worker's recorded days and every GitHub release (100 a page). Either can fail on its own.
async function loadLive() {
  const button = document.getElementById("refresh");
  button.disabled = true;
  try {
    const [worker, github] = await Promise.allSettled([
      fetch(WORKER_URL + "/v1/downloads", { cache: "no-store" }).then(r => r.ok ? r.json() : Promise.reject(new Error("Worker " + r.status))),
      (async () => {
        const all = [];
        for (let page = 1; page <= 10; page++) {
          const r = await fetch("https://api.github.com/repos/" + REPO + "/releases?per_page=100&page=" + page, { headers: { Accept: "application/vnd.github+json" } });
          if (!r.ok) throw new Error("GitHub " + r.status);
          const batch = await r.json();
          all.push(...batch);
          if (batch.length < 100) break;
        }
        return all;
      })(),
    ]);
    if (worker.status === "rejected" && github.status === "rejected") throw new Error("both sources failed");
    const recorded = worker.status === "fulfilled" ? worker.value.days : snapshot.recorded;
    const releases = github.status === "fulfilled" ? github.value : snapshot.github;
    render(computeDownloads(recorded, releases, new Date()));
    renderAppStore(worker.status === "fulfilled" ? worker.value.appStore?.days ?? [] : snapshot.appStore);
    const partial = worker.status === "rejected" ? " (history from the snapshot)" : github.status === "rejected" ? " (today's counts from the snapshot)" : "";
    setStatus(partial ? "stale" : "live", "Live · updated " + timeLabel(new Date()) + partial);
  } catch {
    setStatus("stale", "Couldn't load live numbers; showing the snapshot from " + dayLabel(snapshot.at.slice(0, 10)) + " " + timeLabel(new Date(snapshot.at)));
  } finally {
    button.disabled = false;
  }
}

render(computeDownloads(snapshot.recorded, snapshot.github, new Date(snapshot.at)));
renderAppStore(snapshot.appStore);
document.getElementById("refresh").addEventListener("click", loadLive);
loadLive();
setInterval(() => { if (document.visibilityState === "visible") loadLive(); }, 10 * 60 * 1000);
</script>
</body>
</html>
`;
mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, html);
console.log(`\nChart: ${out}`);
}
