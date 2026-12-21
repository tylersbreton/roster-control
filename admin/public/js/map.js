// World choropleth (Equal Earth projection) of requests by country, with pulses where requests came from in the last
// five minutes. Country shapes: Natural Earth 1:110m via world-atlas, ids turned into ISO alpha-2 (data/world.json).
// Clicking the United States drills into a map of its states: us-atlas 3.0.1 states-albers-10m (ISC, from the US
// Census Bureau's cartographic boundaries), already projected (Albers USA, Alaska and Hawaii inset) to 975 × 610, ids
// the state names Cloudflare gives as request.cf.region (data/us-states.json, the outline of the nation left out).

import { svg, h, tip, fmt } from "./charts.js";

let world, us;
export async function loadWorld() {
  world ??= fetch("/data/world.json").then(r => r.json()).then(t => decode(t, "countries", g => g.id, true));
  return world;
}
export async function loadUS() {
  us ??= fetch("/data/us-states.json").then(r => r.json()).then(t => decode(t, "states", g => g.properties?.name, false));
  return us;
}

/** TopoJSON → [{id, rings: [[[x, y], …], …]}]; spherical: longitude/latitude that may cross the 180° meridian. */
function decode(topo, object, idOf, spherical) {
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
    if (!spherical || !points.some((p, j) => j > 0 && Math.abs(p[0] - points[j - 1][0]) > 180)) return points;
    return points.map(([lon, lat]) => [Math.min(180, lon < 0 ? lon + 360 : lon), lat]);
  };
  return topo.objects[object].geometries.filter(idOf).map(g => ({
    id: idOf(g),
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

/** Per shape: its features, the projection for a width, and what the map is called. */
const SHAPES = {
  world: {
    load: loadWorld, what: "country", place: "World map",
    frame(width) {
      const height = Math.round(width * (EXTENT_Y / EXTENT_X) * 0.94), s = (width / 2 - 4) / EXTENT_X;
      return { height, project: ([lon, lat]) => { const [x, y] = equalEarth(lon, lat); return [width / 2 + x * s, height / 2 + 14 - y * s]; } };
    },
  },
  us: {
    load: loadUS, what: "state", place: "Map of the United States",
    frame(width) { const s = width / 975; return { height: Math.round(610 * s), project: ([x, y]) => [x * s, y * s] }; },
  },
};

const names = new Intl.DisplayNames(["en"], { type: "region" });
export const countryName = code => {
  if (!code || code === "XX" || code === "T1") return code === "T1" ? "Tor network" : "Unknown";
  try { return names.of(code) ?? code; } catch { return code; }
};

/** Up to six bins on a log scale (sequential, one hue); 0 has no fill step of its own. */
export function bins(max) {
  if (!(max > 0)) return [1];
  const steps = 6, top = Math.log10(max + 1);
  // Small numbers give the same step more than once (up to 1, up to 1…): each only once.
  return [...new Set(Array.from({ length: steps }, (_, i) => Math.max(1, Math.round(10 ** ((top * (i + 1)) / steps) - 1))))];
}
/** Which of the six color steps bin i of n gets: spread over all six, the top bin always the strongest. */
const shade = (i, n) => Math.round(((i + 1) * 6) / n);

const views = new WeakMap();
const hash = s => [...s].reduce((n, c) => (n * 31 + c.charCodeAt(0)) >>> 0, 7);

/**
 * counts: Map(place → n); recent: Map(place → n in the last five minutes); selected: place or null.
 * onSelect(place) when a place is clicked. shape: "world" (places are countries) or "us" (places are state names).
 * nameOf(place) names it in the tooltip; zeroNote, when given, is the tooltip for a place without a count; details(place)
 * adds tooltip rows ({value, label, color}). pulseColor(place) colors its pulse (default the second series color), and
 * pulseNote says what the colors mean in the scale.
 * Draws the map once per container, shape and width, then updates it in place: colors fade to their new step,
 * pulses appear, grow, flash when more requests come in, and fade away. A new shape (drilling in or out) zooms in.
 */
export async function drawMap(container, options) {
  const shape = options.shape ?? "world";
  const features = await SHAPES[shape].load();
  const width = Math.max(300, container.clientWidth || 800);
  let view = views.get(container);
  if (!view || view.width !== width || view.shape !== shape || !container.contains(view.root)) {
    const drill = view && view.shape !== shape;
    view = build(container, features, width, shape);
    if (drill) view.root.classList.add("drill");
    views.set(container, view);
  }
  update(view, { label: "requests", nameOf: countryName, ...options });
}

function build(container, features, width, shape) {
  container.replaceChildren();
  const { height, project } = SHAPES[shape].frame(width);
  const root = svg("svg", { viewBox: `0 0 ${width} ${height}`, role: "img" }, container);
  const view = { width, shape, root, paths: new Map(), centroids: new Map(), pulses: new Map(), options: null };
  const shapes = svg("g", {}, root);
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
    if (best) view.centroids.set(f.id, best);
    const path = svg("path", { class: "country", d, fill: "var(--no-data)", "data-id": f.id }, shapes);
    view.paths.set(f.id, path);
    // The handlers read the latest options, so they stay right as the map updates.
    const select = () => { const o = view.options; o.onSelect?.(f.id === o.selected ? null : f.id); };
    path.addEventListener("pointermove", e => {
      const o = view.options, n = o.counts.get(f.id) ?? 0, now = o.recent.get(f.id);
      tip.show(e, o.nameOf(f.id), [!n && o.zeroNote ? { value: "", label: o.zeroNote } : { value: fmt.int(n), label: o.label },
        ...(n ? o.details?.(f.id) ?? [] : []), ...(now ? [{ value: fmt.int(now), label: "in the last 5 min" }] : [])]);
    });
    path.addEventListener("pointerleave", () => tip.hide());
    path.addEventListener("click", select);
    path.addEventListener("keydown", e => { if (e.key === "Enter") select(); });
  }
  view.pulseLayer = svg("g", { class: "pulses" }, root);
  view.scale = container.appendChild(h("div", { class: "scale" }));
  return view;
}

function update(view, options) {
  view.options = options;
  const { counts, recent, selected, label, pulseColor, pulseNote } = options;
  const { what, place } = SHAPES[view.shape];
  view.root.setAttribute("aria-label", `${place}: ${label} by ${what}`);
  const thresholds = bins(Math.max(0, ...counts.values()));
  const fillOf = n => {
    if (!n) return "var(--no-data)";
    const i = thresholds.findIndex(t => n <= t);
    return `var(--seq-${shade(i < 0 ? thresholds.length - 1 : i, thresholds.length)})`;
  };
  for (const [id, path] of view.paths) {
    const n = counts.get(id) ?? 0;
    path.setAttribute("fill", fillOf(n));
    path.classList.toggle("selected", selected === id);
    path.setAttribute("tabindex", n ? 0 : -1);
  }
  // Pulses: one per country with requests in the last five minutes, sized by how many.
  for (const [code, n] of recent) {
    const c = view.centroids.get(code);
    if (!c || !n) continue;
    const r = Math.min(9, 3 + Math.sqrt(n) * 1.1);
    let p = view.pulses.get(code);
    if (!p) {
      const g = svg("g", { class: "pulse-group", transform: `translate(${c[0].toFixed(1)},${c[1].toFixed(1)})` }, view.pulseLayer);
      const ring = svg("circle", { class: "pulse-ring" }, g);
      ring.style.animationDelay = `${-(hash(code) % 2400)}ms`;
      p = { g, ring, dot: svg("circle", { class: "pulse" }, g), n: 0 };
      view.pulses.set(code, p);
    }
    p.g.classList.remove("leaving");
    const c2 = pulseColor?.(code);
    if (c2) p.g.style.setProperty("--pulse", c2); else p.g.style.removeProperty("--pulse");
    p.ring.setAttribute("r", r.toFixed(1));
    p.dot.setAttribute("r", Math.max(3, r * 0.55).toFixed(1));
    // More requests since the last look (or a country that just lit up): a one-off ripple.
    if (n > p.n) {
      const burst = svg("circle", { class: "burst", r: r.toFixed(1) }, p.g);
      const done = () => burst.remove();
      burst.addEventListener("animationend", done);
      setTimeout(done, 2000);
    }
    p.n = n;
  }
  for (const [code, p] of view.pulses) {
    if (recent.get(code)) continue;
    view.pulses.delete(code);
    p.g.classList.add("leaving");
    setTimeout(() => p.g.remove(), 700);
  }
  view.scale.replaceChildren(...[h("span", { class: "lbl" }, `${label}:`),
    h("span", { class: "sw", style: "background:var(--no-data)" }), h("span", { class: "lbl" }, "0"),
    thresholds.map((t, i) => h("span", { class: "sw", style: `background:var(--seq-${shade(i, thresholds.length)})` })),
    h("span", { class: "lbl" }, `up to ${fmt.compact(thresholds.at(-1))}`),
    recent.size ? h("span", { class: "lbl" }, `· pulsing: active in the last 5 minutes, bigger for more${pulseNote ? `, ${pulseNote}` : ""}`) : null].flat().filter(Boolean));
}
