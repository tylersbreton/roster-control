// Release downloads over time: the nightly snapshots (Worker /v1/downloads) plus GitHub's live counts for today.
// Prints a summary and writes a self-contained chart page (light and dark, hover for each day's numbers).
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

import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fetchReleases, toDownloadRows } from "../cloud/collect/downloads.mjs";
import { newYorkDay } from "../cloud/collect/collect.mjs";

const WORKER_URL = "https://roster-control-meta.tyler-breton.workers.dev";
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) =>
  (v.startsWith("--") ? [...a, [v.slice(2), all[i + 1]?.startsWith("--") ? true : all[i + 1] ?? true]] : a), []));
const out = resolve(typeof args.out === "string" ? args.out : "artifacts/downloads/index.html");

const empty = () => ({ install: 0, update_full: 0, update_delta: 0, other: 0, total: 0 });

// Recorded days (none yet if the Worker hasn't been deployed with /v1/downloads, or nothing was recorded).
let days = [], releases = [];
try {
  const r = await fetch(`${WORKER_URL}/v1/downloads`);
  if (r.ok) ({ days, releases } = await r.json());
  else console.warn(`The Worker answered ${r.status} for /v1/downloads; showing live counts only.`);
} catch (e) {
  console.warn(`Couldn't reach the Worker (${e.message}); showing live counts only.`);
}

// Today, live from GitHub (replaces a recorded today, which can be hours old). The release dates also tell how many
// full packages our release job had downloaded by each day.
let published = null;
if (!args.offline) {
  const today = newYorkDay(new Date());
  const github = await fetchReleases();
  published = github.filter(r => !r.draft && r.published_at && (r.assets ?? []).some(a => /-full\.nupkg$/i.test(a.name)))
    .map(r => newYorkDay(new Date(r.published_at)));
  const rows = toDownloadRows(github, today);
  const live = { day: today, ...empty(), live: true };
  const byTag = new Map();
  for (const row of rows) {
    live[row.kind] += row.downloads;
    live.total += row.downloads;
    const t = byTag.get(row.tag) ?? { tag: row.tag, ...empty() };
    t[row.kind] += row.downloads;
    t.total += row.downloads;
    byTag.set(row.tag, t);
  }
  days = [...days.filter(d => d.day !== today), live];
  releases = [...byTag.values()];
}
if (days.length === 0) {
  // Not process.exit(): on Windows it can abort while a connection is still closing.
  console.error("No download data: the Worker has no history yet and --offline skipped GitHub.");
  process.exitCode = 1;
} else {

const version = tag => tag.replace(/^v/, "").split(".").map(Number);
releases.sort((a, b) => { const x = version(a.tag), y = version(b.tag); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return y[i] - x[i]; return 0; });
// Our release job's full-package downloads by <day>: one for each release published by then except the newest.
const ciDownloads = day => published ? Math.max(0, published.filter(p => p <= day).length - 1) : 0;
const series = days.map(d => ({ day: d.day, installs: d.install, updates: Math.max(0, d.update_full + d.update_delta - ciDownloads(d.day)), live: !!d.live }));
const newestTag = releases[0]?.tag;
for (const r of releases) r.updates = Math.max(0, r.update_full + r.update_delta - (r.tag !== newestTag && r.update_full > 0 ? 1 : 0));
const last = series.at(-1);
const weekAgo = [...series].reverse().find(d => d.day <= shift(last.day, -7));
function shift(day, n) { const d = new Date(day + "T12:00:00Z"); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); }

// ── Summary (for the terminal or a chat reply) ──
console.log(`Release downloads as of ${last.day}${last.live ? " (live)" : ""}: ${last.installs} zip downloads (new installs at most), ${last.updates} updates (full + delta packages, without our release job's own).`);
if (!published) console.log("(--offline: the history's updates still include our release job's downloads; the table doesn't.)");
if (weekAgo) console.log(`Last 7 days: +${last.installs - weekAgo.installs} zip downloads, +${last.updates - weekAgo.updates} updates.`);
console.log(`History: ${series.length} day${series.length === 1 ? "" : "s"} (${series[0].day} → ${last.day}).`);
console.log("\n| Release | Zip downloads | Updates | Total |\n|---|---|---|---|");
for (const r of releases) console.log(`| ${r.tag} | ${r.install} | ${r.updates} | ${r.install + r.updates} |`);

// ── Chart page ──
const data = JSON.stringify({ series, releases: releases.map(r => ({ tag: r.tag, installs: r.install, updates: r.updates })) });
const html = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Release Downloads</title>
<style>
  :root { --surface: #ffffff; --page: #f6f6f4; --text: #191919; --muted: #666666; --grid: #e6e6e6; --axis: #c8c8c8;
          --s1: #257de0; --s2: #f47230; --border: #e2e2e2; }
  @media (prefers-color-scheme: dark) {
    :root:not([data-theme="light"]) { --surface: #191919; --page: #111111; --text: #efefef; --muted: #9c9c9c; --grid: #2c2c2c;
          --axis: #474747; --s1: #338ced; --s2: #e76624; --border: #2e2e2e; }
  }
  :root[data-theme="dark"] { --surface: #191919; --page: #111111; --text: #efefef; --muted: #9c9c9c; --grid: #2c2c2c;
          --axis: #474747; --s1: #338ced; --s2: #e76624; --border: #2e2e2e; }
  * { box-sizing: border-box; }
  body { margin: 0; background: var(--page); color: var(--text); font: 14px/1.45 system-ui, -apple-system, "Segoe UI", sans-serif; }
  main { max-width: 960px; margin: 0 auto; padding: 24px 16px 40px; }
  h1 { font-size: 20px; margin: 0 0 4px; }
  .sub { color: var(--muted); margin: 0 0 20px; }
  .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 16px; }
  .tile, .card { background: var(--surface); border: 1px solid var(--border); border-radius: 10px; }
  .tile { padding: 14px 16px; }
  .tile .label { color: var(--muted); font-size: 12.5px; display: flex; align-items: center; gap: 6px; }
  .tile .value { font-size: 28px; font-weight: 650; font-variant-numeric: tabular-nums; }
  .tile .delta { color: var(--muted); font-size: 12.5px; font-variant-numeric: tabular-nums; }
  .swatch { width: 10px; height: 10px; border-radius: 2px; display: inline-block; }
  .card { padding: 16px; margin-bottom: 16px; }
  .card h2 { font-size: 14px; margin: 0 0 2px; }
  .legend { display: flex; gap: 16px; color: var(--muted); font-size: 12.5px; margin: 6px 0 4px; }
  .legend span { display: inline-flex; align-items: center; gap: 6px; }
  .chart { position: relative; }
  svg { display: block; width: 100%; height: auto; overflow: visible; }
  .tip { position: absolute; pointer-events: none; background: var(--surface); border: 1px solid var(--border); border-radius: 8px;
         padding: 8px 10px; font-size: 12.5px; box-shadow: 0 4px 14px rgba(0,0,0,.18); white-space: nowrap; display: none; }
  .tip b { display: block; margin-bottom: 4px; }
  .tip div { display: flex; align-items: center; gap: 6px; font-variant-numeric: tabular-nums; }
  table { width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }
  th, td { text-align: right; padding: 7px 8px; border-bottom: 1px solid var(--border); }
  th:first-child, td:first-child { text-align: left; }
  th { color: var(--muted); font-weight: 600; font-size: 12.5px; }
  .note { color: var(--muted); font-size: 12.5px; margin-top: 8px; }
</style>
</head>
<body>
<main>
  <h1>Release downloads</h1>
  <p class="sub" id="sub"></p>
  <div class="tiles" id="tiles"></div>
  <section class="card">
    <h2>All-time downloads by day</h2>
    <div class="legend"><span><i class="swatch" style="background:var(--s1)"></i>Zip downloads (new installs at most)</span><span><i class="swatch" style="background:var(--s2)"></i>Updates (installed copies updating)</span></div>
    <div class="chart" id="chart"><div class="tip" id="tip"></div></div>
    <p class="note">GitHub keeps only all-time totals, so each day is a snapshot from the nightly job; the last point is live when marked. Zip downloads include your own and crawlers that fetch every new release once, so they're new installs at most. Updates leave out our release job's own download of each previous release's full package.</p>
  </section>
  <section class="card">
    <h2>By release</h2>
    <table><thead><tr><th>Release</th><th>Zip downloads</th><th>Updates</th><th>Total</th></tr></thead><tbody id="rows"></tbody></table>
  </section>
</main>
<script type="module">
const { series, releases } = ${data};
const last = series[series.length - 1];
const fmt = n => n.toLocaleString();
const dayLabel = d => new Date(d + "T12:00:00Z").toLocaleDateString(undefined, { month: "short", day: "numeric", timeZone: "UTC" });
document.getElementById("sub").textContent = "As of " + dayLabel(last.day) + (last.live ? " (live from GitHub)" : "") + " · " + series.length + " day" + (series.length === 1 ? "" : "s") + " of history";
const shift = (day, n) => { const d = new Date(day + "T12:00:00Z"); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const week = [...series].reverse().find(d => d.day <= shift(last.day, -7));
const tile = (label, color, value, delta) => '<div class="tile"><div class="label">' + (color ? '<i class="swatch" style="background:' + color + '"></i>' : "") + label +
  '</div><div class="value">' + fmt(value) + '</div><div class="delta">' + delta + "</div></div>";
const since = (now, then) => then ? "+" + fmt(now - then) + " in the last 7 days" : "7-day change once there's a week of history";
document.getElementById("tiles").innerHTML =
  tile("Zip downloads", "var(--s1)", last.installs, since(last.installs, week && week.installs)) +
  tile("Updates", "var(--s2)", last.updates, since(last.updates, week && week.updates)) +
  tile("Releases", "", releases.length, "newest " + (releases[0] ? releases[0].tag : "—"));
document.getElementById("rows").innerHTML = releases.map(r =>
  "<tr><td>" + r.tag + "</td><td>" + fmt(r.installs) + "</td><td>" + fmt(r.updates) + "</td><td>" + fmt(r.installs + r.updates) + "</td></tr>").join("");

// Line chart: two series on one axis, crosshair and tooltip on hover.
const W = 900, H = 300, L = 44, R = 64, T = 12, B = 28;
const max = Math.max(1, ...series.map(d => Math.max(d.installs, d.updates)));
const step = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000].find(s => max / s <= 5) || Math.ceil(max / 5);
const top = Math.ceil(max / step) * step;
const n = series.length;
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
svg += '<line id="cross" y1="' + T + '" y2="' + (H - B) + '" stroke="var(--axis)" visibility="hidden"/>';
svg += '<rect id="hit" x="' + L + '" y="' + T + '" width="' + (W - L - R) + '" height="' + (H - T - B) + '" fill="transparent"/></svg>';
const chart = document.getElementById("chart");
chart.insertAdjacentHTML("afterbegin", svg);
const tip = document.getElementById("tip"), cross = chart.querySelector("#cross"), hit = chart.querySelector("#hit");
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
  tip.style.left = Math.min(left + 12, box.width - tip.offsetWidth) + "px";
  tip.style.top = "8px";
});
hit.addEventListener("pointerleave", () => { tip.style.display = "none"; cross.setAttribute("visibility", "hidden"); });
</script>
</body>
</html>
`;
mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, html);
console.log(`\nChart: ${out}`);
}
