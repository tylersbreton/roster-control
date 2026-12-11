// World choropleth (Equal Earth projection) of requests by country, with pulses where requests came from in the last
// five minutes. Country shapes: Natural Earth 1:110m via world-atlas, ids turned into ISO alpha-2 (data/world.json).

import { svg, h, tip, fmt } from "./charts.js";

let world;
export async function loadWorld() {
  world ??= fetch("/data/world.json").then(r => r.json()).then(decode);
  return world;
}

/** TopoJSON → [{id, rings: [[[lon, lat], …], …]}]. */
function decode(topo) {
  const { scale = [1, 1], translate = [0, 0] } = topo.transform ?? {};
  const arcs = topo.arcs.map(arc => {
    let x = 0, y = 0;
    return arc.map(([dx, dy]) => { x += dx; y += dy; return [x * scale[0] + translate[0], y * scale[1] + translate[1]]; });
  });
  const ring = indexes => {
    const points = indexes.flatMap((i, k) => {
      const a = i < 0 ? [...arcs[~i]].reverse() : arcs[i];
      return k === 0 ? a : a.slice(1);
    });
    // A ring across the 180° meridian (Fiji, eastern Russia): move its western half east, then keep it on the map's
    // edge, so it doesn't draw a line across the whole world.
    if (!points.some((p, j) => j > 0 && Math.abs(p[0] - points[j - 1][0]) > 180)) return points;
    return points.map(([lon, lat]) => [Math.min(180, lon < 0 ? lon + 360 : lon), lat]);
  };
  return topo.objects.countries.geometries.filter(g => g.id).map(g => ({
    id: g.id,
    rings: g.type === "Polygon" ? g.arcs.map(ring) : g.arcs.flatMap(poly => poly.map(ring)),
  }));
}

/** Equal Earth (Šavrič, Patterson & Jenny 2018), unit scale. */
function equalEarth(lon, lat) {
  const A1 = 1.340264, A2 = -0.081106, A3 = 0.000893, A4 = 0.003796, M = Math.sqrt(3) / 2;
  const l = (lon * Math.PI) / 180, p = (lat * Math.PI) / 180;
  const t = Math.asin(M * Math.sin(p)), t2 = t * t, t6 = t2 * t2 * t2;
  return [(l * Math.cos(t)) / (M * (A1 + 3 * A2 * t2 + t6 * (7 * A3 + 9 * A4 * t2))), t * (A1 + A2 * t2 + t6 * (A3 + A4 * t2))];
}
const EXTENT_X = equalEarth(180, 0)[0], EXTENT_Y = equalEarth(0, 90)[1];

const names = new Intl.DisplayNames(["en"], { type: "region" });
export const countryName = code => {
  if (!code || code === "XX" || code === "T1") return code === "T1" ? "Tor network" : "Unknown";
  try { return names.of(code) ?? code; } catch { return code; }
};

/** Six bins on a log scale (sequential, one hue); 0 has no fill step of its own. */
export function bins(max) {
  if (!(max > 0)) return [1];
  const steps = 6, top = Math.log10(max + 1);
  return Array.from({ length: steps }, (_, i) => Math.max(1, Math.round(10 ** ((top * (i + 1)) / steps) - 1)));
}

/**
 * counts: Map(country → n); recent: Map(country → n in the last five minutes); selected: country or null.
 * onSelect(country) when a country is clicked.
 */
export async function drawMap(container, { counts, recent, selected, onSelect, label = "requests" }) {
  const features = await loadWorld();
  container.replaceChildren();
  const width = Math.max(300, container.clientWidth || 800);
  const height = Math.round(width * (EXTENT_Y / EXTENT_X) * 0.94);
  const s = (width / 2 - 4) / EXTENT_X;
  const project = ([lon, lat]) => { const [x, y] = equalEarth(lon, lat); return [width / 2 + x * s, height / 2 + 14 - y * s]; };
  const root = svg("svg", { viewBox: `0 0 ${width} ${height}`, role: "img", "aria-label": `World map of ${label} by country` }, container);
  const max = Math.max(0, ...counts.values());
  const thresholds = bins(max);
  const fillOf = n => {
    if (!n) return "var(--no-data)";
    const i = thresholds.findIndex(t => n <= t);
    return `var(--seq-${(i < 0 ? thresholds.length - 1 : i) + 1})`;
  };
  const centroids = new Map();
  for (const f of features) {
    let best = null, bestArea = 0;
    const d = f.rings.map(r => {
      const pts = r.map(project);
      let area = 0, cx = 0, cy = 0;
      for (let i = 0; i < pts.length - 1; i++) {
        const [x0, y0] = pts[i], [x1, y1] = pts[i + 1], c = x0 * y1 - x1 * y0;
        area += c; cx += (x0 + x1) * c; cy += (y0 + y1) * c;
      }
      if (Math.abs(area) > bestArea) { bestArea = Math.abs(area); best = [cx / (3 * area), cy / (3 * area)]; }
      return "M" + pts.map(([x, y]) => `${x.toFixed(1)},${y.toFixed(1)}`).join("L") + "Z";
    }).join("");
    if (best) centroids.set(f.id, best);
    const n = counts.get(f.id) ?? 0;
    const path = svg("path", { class: `country${selected === f.id ? " selected" : ""}`, d, fill: fillOf(n), tabindex: n ? 0 : -1 }, root);
    const show = e => tip.show(e, countryName(f.id), [{ value: fmt.int(n), label }, ...(recent.get(f.id) ? [{ value: fmt.int(recent.get(f.id)), label: "in the last 5 min" }] : [])]);
    path.addEventListener("pointermove", show);
    path.addEventListener("pointerleave", () => tip.hide());
    path.addEventListener("click", () => onSelect?.(f.id === selected ? null : f.id));
    path.addEventListener("keydown", e => { if (e.key === "Enter") onSelect?.(f.id === selected ? null : f.id); });
  }
  for (const [code, n] of recent) {
    const c = centroids.get(code);
    if (!c || !n) continue;
    svg("circle", { class: "pulse-ring", cx: c[0], cy: c[1], r: 4 }, root);
    svg("circle", { class: "pulse", cx: c[0], cy: c[1], r: 4 }, root);
  }
  const scale = h("div", { class: "scale" }, h("span", { class: "lbl" }, `${label}:`),
    h("span", { class: "sw", style: "background:var(--no-data)" }), h("span", { class: "lbl" }, "0"),
    thresholds.map((t, i) => h("span", { class: "sw", style: `background:var(--seq-${i + 1})` })),
    h("span", { class: "lbl" }, `up to ${fmt.compact(thresholds.at(-1))}`),
    recent.size ? h("span", { class: "lbl" }, "· pulsing: active in the last 5 minutes") : null);
  container.append(scale);
}
