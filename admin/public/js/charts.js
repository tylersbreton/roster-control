// Small SVG charts for the dashboard: stacked area/line over time, stacked columns, ranked bars, sparklines; a shared
// tooltip and a table twin for every chart. Text always goes in with textContent (data never becomes markup).

const NS = "http://www.w3.org/2000/svg";

export function svg(tag, attrs = {}, parent) {
  const node = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) if (v !== undefined && v !== null) node.setAttribute(k, String(v));
  parent?.appendChild(node);
  return node;
}

/** HTML element: h("div", {class: "x"}, "text", child…). Strings become text nodes. */
export function h(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props ?? {})) {
    if (v === undefined || v === null || v === false) continue;
    if (k === "class") node.className = v;
    else if (k === "style") node.style.cssText = v;
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else node.setAttribute(k, v === true ? "" : String(v));
  }
  for (const c of children.flat()) if (c !== null && c !== undefined && c !== false) node.append(c instanceof Node ? c : document.createTextNode(String(c)));
  return node;
}

const intFormat = new Intl.NumberFormat("en-US");
const compactFormat = new Intl.NumberFormat("en-US", { notation: "compact", maximumFractionDigits: 1 });
export const fmt = {
  int: n => intFormat.format(Math.round(n ?? 0)),
  compact: n => (Math.abs(n) < 10_000 ? intFormat.format(Math.round(n)) : compactFormat.format(n)),
  pct: (n, digits = 0) => (Number.isFinite(n) ? `${(n * 100).toFixed(digits)}%` : "–"),
  ms: n => (Number.isFinite(n) ? `${Math.round(n)} ms` : "–"),
  bytes: n => {
    if (!Number.isFinite(n)) return "–";
    const units = ["B", "KB", "MB", "GB"];
    let i = 0;
    while (n >= 1024 && i < units.length - 1) { n /= 1024; i++; }
    return `${n.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
  },
  day: d => new Date(d).toLocaleDateString("en-US", { month: "short", day: "numeric", timeZone: "UTC" }),
  dayTime: d => new Date(d).toLocaleString("en-US", { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }),
  time: d => new Date(d).toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" }),
  /** "4 s ago" (for the page's own refreshes). */
  since: d => {
    const s = Math.max(0, (Date.now() - new Date(d).getTime()) / 1000);
    return s < 3 ? "just now" : s < 60 ? `${Math.floor(s)} s ago` : s < 3600 ? `${Math.floor(s / 60)} min ago` : fmt.time(d);
  },
  ago: d => {
    const s = Math.max(0, (Date.now() - new Date(d).getTime()) / 1000);
    if (s < 60) return "just now";
    if (s < 3600) return `${Math.floor(s / 60)} min ago`;
    if (s < 86400) return `${Math.floor(s / 3600)} h ago`;
    return `${Math.floor(s / 86400)} d ago`;
  },
};

// ---- Tooltip ----
let tipNode;
export const tip = {
  show(event, title, rows) {
    tipNode ??= document.body.appendChild(h("div", { class: "tip", role: "tooltip" }));
    tipNode.replaceChildren(h("div", { class: "t" }, title), ...rows.map(r =>
      h("div", { class: "row" }, r.color ? h("span", { class: "k", style: `background:${r.color}` }) : null, h("b", {}, r.value), h("span", {}, r.label ?? ""))));
    tipNode.classList.add("show");
    const x = event.clientX + 14, y = event.clientY + 14;
    const { width, height } = tipNode.getBoundingClientRect();
    tipNode.style.left = `${Math.min(x, innerWidth - width - 8)}px`;
    tipNode.style.top = `${y + height > innerHeight - 8 ? event.clientY - height - 10 : y}px`;
  },
  hide() { tipNode?.classList.remove("show"); },
};

/** Clean axis ticks from 0 to at least max. Everything charted here is a count, so steps are whole numbers. */
export function niceTicks(max, count = 4) {
  if (!(max > 0)) return [0, 1];
  const raw = max / count;
  const mag = 10 ** Math.floor(Math.log10(raw));
  const step = Math.max(1, [1, 2, 2.5, 5, 10].map(m => m * mag).find(s => s >= raw) ?? 10 * mag);
  const ticks = [];
  for (let v = 0; v <= max + step * 0.999; v += step) ticks.push(Math.round(v * 1e6) / 1e6);
  return ticks.length > 1 ? ticks : [0, step];
}

/** Evenly spaced x-axis labels that never overlap or run off the edges: each is measured and skipped if it would. */
function axisLabels(root, n, want, xOf, textOf, y, left, right) {
  const count = Math.min(n, want);
  const picks = count < 2 ? [n - 1] : [...new Set(Array.from({ length: count }, (_, k) => Math.round((k / (count - 1)) * (n - 1))))];
  let lastEnd = -Infinity;
  const placed = [];
  // The last label first, so it always shows; then the rest from the left while they fit.
  for (const i of [picks.at(-1), ...picks.slice(0, -1)]) {
    const t = svg("text", { x: 0, y, "text-anchor": "start" }, root);
    t.textContent = textOf(i);
    const w = t.getComputedTextLength?.() || t.textContent.length * 6;
    const x0 = Math.max(left, Math.min(right - w, xOf(i) - w / 2));
    const clash = placed.some(p => x0 < p.x1 + 12 && x0 + w > p.x0 - 12);
    if (clash) { t.remove(); continue; }
    t.setAttribute("x", x0.toFixed(1));
    placed.push({ x0, x1: x0 + w });
    lastEnd = Math.max(lastEnd, x0 + w);
  }
}
const color = v => (v.startsWith("--") ? `var(${v})` : v);

// ---- Motion ----
// Every chart that's given a key remembers what it last showed, so a refresh moves the marks from there to the new
// numbers (lines and areas reshape, columns and bars grow or shrink, points slide along as time moves on) instead of
// redrawing from scratch. Marks seen for the first time rise from the baseline. Reduced motion: no tweens.
const reduced = matchMedia("(prefers-reduced-motion: reduce)");
export const motionOn = () => !reduced.matches;
const memory = new Map();
const remember = key => {
  if (!key) return null;
  if (!memory.has(key)) memory.set(key, {});
  return memory.get(key);
};
const lerp = (a, b, t) => a + (b - a) * t;
const ease = t => 1 - (1 - t) ** 3;
const TWEEN_MS = 750;
let gradientId = 0;

/** Runs step(t) for t from 0 to 1 over ms (eased), once a frame; straight to 1 with reduced motion or once node is gone. */
export function animate(node, ms, step) {
  if (!motionOn() || ms <= 0) return step(1);
  const start = performance.now();
  step(0);
  const frame = now => {
    const p = Math.min(1, (now - start) / ms);
    if (!node.isConnected) return step(1);
    step(ease(p));
    if (p < 1) requestAnimationFrame(frame);
  };
  requestAnimationFrame(frame);
}

/**
 * Sets node's text to value, counting from what it showed last time (by key; from 0 the first time). Returns the change
 * since last time, or null the first time.
 */
export function countUp(node, key, value, format = fmt.int) {
  const mem = remember(key);
  const from = mem?.value;
  if (mem) mem.value = value;
  if (from === undefined || from === value) {
    node.textContent = format(value);
    if (from === undefined && value) animate(node, 900, t => (node.textContent = format(lerp(0, value, t))));
    return from === undefined ? null : 0;
  }
  animate(node, 900, t => (node.textContent = format(lerp(from, value, t))));
  return value - from;
}

const keyOf = v => (v instanceof Date ? String(+v) : String(v));

export function legend(items) {
  return h("ul", { class: "legend" }, items.map(i => h("li", {}, h("span", { class: `key${i.line ? " line" : ""}`, style: `background:${color(i.color)}` }), i.label)));
}

/** A pulsing dot for the newest point: where the data is still coming in. */
function liveEdge(root) {
  const g = svg("g", { class: "live-edge" }, root);
  svg("circle", { class: "ring", r: 4 }, g);
  svg("circle", { class: "dot", r: 3.5 }, g);
  return g;
}

/**
 * Values over time. series: [{label, color, values[]}] aligned with x (Dates). stacked: areas stacked (else lines).
 * Hover: a crosshair snaps to the nearest time, with a dot on each series; the tooltip lists every series there.
 * key: remembers the chart between refreshes (see Motion). live: a pulsing dot on the newest point.
 */
export function timeChart(container, { x, series, stacked = true, height = 220, xFormat = fmt.day, yFormat = fmt.compact, total = stacked, key, live = false }) {
  container.replaceChildren();
  const width = Math.max(260, container.clientWidth || 600);
  const m = { l: 44, r: 12, t: 10, b: 24 };
  const pw = width - m.l - m.r, ph = height - m.t - m.b;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img", "aria-label": series.map(s => s.label).join(", ") }, container);
  if (x.length === 0) {
    container.append(h("div", { class: "empty" }, "No data in this range yet."));
    return;
  }
  const mem = remember(key);
  const sums = x.map((_, i) => series.reduce((n, s) => n + (s.values[i] ?? 0), 0));
  const top = stacked ? Math.max(...sums) : Math.max(0, ...series.flatMap(s => s.values));
  const ticks = niceTicks(top);
  const yMax = ticks.at(-1);
  const t0 = +x[0], t1 = +x.at(-1);
  const sx = t => m.l + (t1 === t0 ? pw / 2 : ((+t - t0) / (t1 - t0)) * pw);
  const sy = v => m.t + ph - (v / yMax) * ph;
  const defs = svg("defs", {}, root);
  const grid = svg("g", { class: "grid" }, root);
  for (const v of ticks) {
    svg("line", { x1: m.l, x2: width - m.r, y1: sy(v), y2: sy(v) }, grid);
    svg("text", { x: m.l - 6, y: sy(v) + 4, "text-anchor": "end" }, root).textContent = yFormat(v);
  }
  svg("line", { class: "baseline", x1: m.l, x2: width - m.r, y1: sy(0), y2: sy(0) }, root);
  axisLabels(root, x.length, Math.max(2, Math.floor(pw / 120)), i => sx(x[i]), i => xFormat(x[i]), height - 6, m.l, width - m.r);

  // Final geometry per point, and where each point starts: where it was last time, or on the baseline.
  const prev = mem?.points ?? new Map();
  const shown = new Map();
  const y0 = sy(0);
  const base = x.map(() => 0);
  const layers = series.map(s => {
    const lo = [...base], hi = s.values.map((v, i) => (stacked ? base[i] : 0) + (v ?? 0));
    if (stacked) hi.forEach((v, i) => (base[i] = v));
    const points = x.map((t, i) => ({ k: `${s.label}|${keyOf(t)}`, x: sx(t), hi: sy(hi[i]), lo: sy(stacked ? lo[i] : 0) }));
    const from = points.map(p => prev.get(p.k) ?? { x: p.x, hi: y0, lo: y0 });
    let area = null;
    if (stacked || series.length === 1) {
      const id = `fade${++gradientId}`;
      const grad = svg("linearGradient", { id, x1: 0, x2: 0, y1: 0, y2: 1 }, defs);
      svg("stop", { offset: 0, "stop-color": color(s.color), "stop-opacity": stacked ? 0.42 : 0.3 }, grad);
      svg("stop", { offset: 1, "stop-color": color(s.color), "stop-opacity": stacked ? 0.14 : 0.02 }, grad);
      area = svg("path", { fill: `url(#${id})`, stroke: "none" }, root);
    }
    const line = svg("path", { fill: "none", stroke: color(s.color), "stroke-width": 2, "stroke-linejoin": "round", "stroke-linecap": "round" }, root);
    return { s, points, from, area, line };
  });
  // One time so far: a line needs two, so each series gets a dot there instead.
  const lone = x.length === 1 ? layers.map(L => svg("circle", { class: "hover-dot", r: 4, fill: color(L.s.color) }, root)) : [];
  const edge = live ? liveEdge(root) : null;
  animate(root, mem?.points ? TWEEN_MS : TWEEN_MS + 250, t => {
    for (const L of layers) {
      const cur = L.points.map((p, i) => ({ x: lerp(L.from[i].x, p.x, t), hi: lerp(L.from[i].hi, p.hi, t), lo: lerp(L.from[i].lo, p.lo, t) }));
      const d = cur.map((c, i) => `${i ? "L" : "M"}${c.x.toFixed(1)},${c.hi.toFixed(1)}`).join("");
      L.line.setAttribute("d", d);
      if (L.area) L.area.setAttribute("d", d + cur.map((_, i) => { const c = cur[cur.length - 1 - i]; return `L${c.x.toFixed(1)},${c.lo.toFixed(1)}`; }).join("") + "Z");
      L.points.forEach((p, i) => shown.set(p.k, cur[i]));
    }
    lone.forEach((dot, k) => { const c = shown.get(layers[k].points[0].k); dot.setAttribute("cx", c.x.toFixed(1)); dot.setAttribute("cy", c.hi.toFixed(1)); });
    if (edge) {
      const c = shown.get(layers.at(-1).points.at(-1).k);
      edge.setAttribute("transform", `translate(${c.x.toFixed(1)},${c.hi.toFixed(1)})`);
    }
    if (mem) mem.points = shown;
  });

  const cross = svg("line", { class: "crosshair", y1: m.t, y2: m.t + ph, visibility: "hidden" }, root);
  const dots = layers.map(L => svg("circle", { class: "hover-dot", r: 4, fill: color(L.s.color), visibility: "hidden" }, root));
  const hit = svg("rect", { class: "hit", x: m.l, y: m.t, width: pw, height: ph, tabindex: 0 }, root);
  const at = i => {
    cross.setAttribute("x1", sx(x[i])); cross.setAttribute("x2", sx(x[i])); cross.setAttribute("visibility", "visible");
    layers.forEach((L, k) => { dots[k].setAttribute("cx", L.points[i].x); dots[k].setAttribute("cy", L.points[i].hi); dots[k].setAttribute("visibility", "visible"); });
    const rows = [...series].reverse().map(s => ({ color: color(s.color), value: yFormat(s.values[i] ?? 0), label: s.label }));
    if (total && series.length > 1) rows.unshift({ value: yFormat(sums[i]), label: "total" });
    return rows;
  };
  const hide = () => { cross.setAttribute("visibility", "hidden"); dots.forEach(d => d.setAttribute("visibility", "hidden")); tip.hide(); if (mem) mem.hover = null; };
  const nearest = clientX => {
    const box = root.getBoundingClientRect();
    const t = t0 + ((clientX - box.left - m.l) / pw) * (t1 - t0);
    let best = 0;
    x.forEach((d, i) => { if (Math.abs(+d - t) < Math.abs(+x[best] - t)) best = i; });
    return best;
  };
  const show = (e, i) => { tip.show(e, xFormat(x[i]), at(i)); if (mem) mem.hover = { clientX: e.clientX, clientY: e.clientY }; };
  hit.addEventListener("pointermove", e => show(e, nearest(e.clientX)));
  hit.addEventListener("pointerleave", hide);
  let focusIndex = x.length - 1;
  hit.addEventListener("keydown", e => {
    if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
    focusIndex = Math.max(0, Math.min(x.length - 1, focusIndex + (e.key === "ArrowLeft" ? -1 : 1)));
    const box = root.getBoundingClientRect();
    tip.show({ clientX: box.left + sx(x[focusIndex]), clientY: box.top + m.t }, xFormat(x[focusIndex]), at(focusIndex));
  });
  hit.addEventListener("blur", hide);
  // Still hovering when the refresh came in: keep the crosshair and the tooltip, with the new numbers.
  if (mem?.hover) show(mem.hover, nearest(mem.hover.clientX));
  if (series.length > 1) container.append(legend(series.map(s => ({ label: s.label, color: s.color, line: !stacked }))));
}

/**
 * Stacked columns (≤ 24 px, 2 px gaps, 4 px rounded tops). x: labels or Dates; series: [{label, color, values[]}].
 * key: remembers the columns between refreshes, so they grow, shrink and slide along. live: the newest column glows.
 */
export function columns(container, { x, series, height = 200, xFormat = v => v, yFormat = fmt.compact, key, live = false }) {
  container.replaceChildren();
  const width = Math.max(260, container.clientWidth || 600);
  const m = { l: 40, r: 8, t: 10, b: 24 };
  const pw = width - m.l - m.r, ph = height - m.t - m.b;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img", "aria-label": series.map(s => s.label).join(", ") }, container);
  if (x.length === 0) {
    container.append(h("div", { class: "empty" }, "Nothing yet."));
    return;
  }
  const mem = remember(key);
  const sums = x.map((_, i) => series.reduce((n, s) => n + (s.values[i] ?? 0), 0));
  const ticks = niceTicks(Math.max(...sums));
  const yMax = ticks.at(-1);
  const sy = v => m.t + ph - (v / yMax) * ph;
  const band = pw / x.length;
  const bw = Math.max(2, Math.min(24, band - 2));
  const grid = svg("g", { class: "grid" }, root);
  for (const v of ticks) {
    svg("line", { x1: m.l, x2: width - m.r, y1: sy(v), y2: sy(v) }, grid);
    svg("text", { x: m.l - 6, y: sy(v) + 4, "text-anchor": "end" }, root).textContent = yFormat(v);
  }
  axisLabels(root, x.length, Math.max(2, Math.floor(pw / 90)), i => m.l + band * (i + 0.5), i => xFormat(x[i]), height - 6, m.l, width - m.r);
  const prev = mem?.segments ?? new Map();
  const shown = new Map();
  const y0 = sy(0);
  const segments = [];
  const groups = x.map((label, i) => {
    const cx = m.l + band * i + (band - bw) / 2;
    const g = svg("g", { class: `mark${live && i === x.length - 1 ? " live" : ""}` }, root);
    let acc = 0;
    const visible = series.map((s, k) => ({ s, k, v: s.values[i] ?? 0 })).filter(p => p.v > 0);
    visible.forEach((p, j) => {
      const y1 = sy(acc + p.v), bottom = sy(acc) - (j > 0 ? 2 : 0);
      acc += p.v;
      if (bottom - y1 <= 0) return;
      const k = `${keyOf(label)}|${p.s.label}`;
      const to = { cx, top: y1, bottom };
      segments.push({ k, to, from: prev.get(k) ?? { cx, top: y0, bottom: y0 }, isTop: j === visible.length - 1, path: svg("path", { fill: color(p.s.color) }, g) });
    });
    const hit = svg("rect", { class: "hit", x: m.l + band * i, y: m.t, width: band, height: ph, tabindex: -1 }, g);
    const rows = () => [...series].reverse().map(s => ({ color: color(s.color), value: yFormat(s.values[i] ?? 0), label: s.label }));
    const show = e => {
      g.classList.add("hover");
      tip.show(e, xFormat(label), series.length > 1 ? [{ value: yFormat(sums[i]), label: "total" }, ...rows()] : rows());
      if (mem) mem.hover = { k: keyOf(label), clientX: e.clientX, clientY: e.clientY };
    };
    hit.addEventListener("pointermove", show);
    hit.addEventListener("pointerleave", () => { g.classList.remove("hover"); tip.hide(); if (mem) mem.hover = null; });
    return { label, show };
  });
  animate(root, mem?.segments ? TWEEN_MS : TWEEN_MS + 250, t => {
    for (const s of segments) {
      const cx = lerp(s.from.cx, s.to.cx, t), top = lerp(s.from.top, s.to.top, t), bottom = lerp(s.from.bottom, s.to.bottom, t);
      const r = s.isTop ? Math.max(0, Math.min(4, bottom - top, bw / 2)) : 0;
      s.path.setAttribute("d", `M${cx},${bottom}V${top + r}Q${cx},${top} ${cx + r},${top}H${cx + bw - r}Q${cx + bw},${top} ${cx + bw},${top + r}V${bottom}Z`);
      shown.set(s.k, { cx, top, bottom });
    }
    if (mem) mem.segments = shown;
  });
  svg("line", { class: "baseline", x1: m.l, x2: width - m.r, y1: sy(0), y2: sy(0) }, root);
  if (mem?.hover) groups.find(g => keyOf(g.label) === mem.hover.k)?.show(mem.hover);
  if (series.length > 1) container.append(legend(series.map(s => ({ label: s.label, color: s.color }))));
}

/**
 * Ranked horizontal bars, one color (one series), value at the tip. items: [{label, value, detail}].
 * key: remembers the bars between refreshes, so they grow, shrink and change places.
 */
export function bars(container, items, { colorVar = "--s1", format = fmt.compact, limit = 12, onClick, key } = {}) {
  container.replaceChildren();
  if (items.length === 0) {
    container.append(h("div", { class: "empty" }, "Nothing yet."));
    return;
  }
  const mem = remember(key);
  const shown = items.slice(0, limit);
  const width = Math.max(240, container.clientWidth || 400);
  const labelW = Math.min(170, Math.round(width * 0.36));
  const valueW = 64;
  const row = 26, barH = 12;
  const height = shown.length * row + 4;
  const max = Math.max(...shown.map(i => i.value)) || 1;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img" }, container);
  const prev = mem?.bars ?? new Map();
  const now = new Map();
  const marks = shown.map((item, i) => {
    const y = i * row + 4;
    const g = svg("g", { class: "mark" }, root);
    const text = svg("text", { x: labelW - 8, y: barH - 1, "text-anchor": "end" }, g);
    text.textContent = item.label.length > 26 ? item.label.slice(0, 25) + "…" : item.label;
    const w = Math.max(item.value > 0 ? 3 : 0, ((width - labelW - valueW) * item.value) / max);
    const bar = svg("path", { fill: color(item.color ?? colorVar) }, g);
    const value = svg("text", { y: barH - 1 }, g);
    const hit = svg("rect", { class: "hit", x: 0, y: -6, width, height: row }, g);
    hit.addEventListener("pointermove", e => tip.show(e, item.label, [{ value: format(item.value), label: item.detail ?? "" }]));
    hit.addEventListener("pointerleave", () => tip.hide());
    if (onClick) { hit.style.cursor = "pointer"; hit.addEventListener("click", () => onClick(item)); }
    const from = prev.get(item.label) ?? { y, w: 0, v: 0, fresh: true };
    return { item, g, bar, value, to: { y, w, v: item.value }, from };
  });
  animate(root, mem?.bars ? TWEEN_MS : TWEEN_MS + 250, t => {
    for (const b of marks) {
      // A bar that's new this time grows where it lands; one that was there moves to its new place.
      const y = b.from.fresh ? b.to.y : lerp(b.from.y, b.to.y, t), w = lerp(b.from.w, b.to.w, t), v = lerp(b.from.v, b.to.v, t);
      b.g.setAttribute("transform", `translate(0,${y.toFixed(1)})`);
      const r = Math.min(4, w / 2);
      b.bar.setAttribute("d", w > 0 ? `M${labelW},0H${labelW + w - r}Q${labelW + w},0 ${labelW + w},${r}V${barH - r}Q${labelW + w},${barH} ${labelW + w - r},${barH}H${labelW}Z` : "");
      b.value.setAttribute("x", (labelW + w + 6).toFixed(1));
      b.value.textContent = format(t === 1 ? b.to.v : v);
      now.set(b.item.label, { y, w, v });
    }
    if (mem) mem.bars = now;
  });
  if (items.length > limit) container.append(h("div", { class: "sub" }, `and ${items.length - limit} more (see the table)`));
}

/** A 12-or-more point sparkline: the run in the de-emphasis ink, the last point in the accent (pulsing if live). */
export function sparkline(values, { width = 140, height = 30, colorVar = "--s1", key, live = false } = {}) {
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, "aria-hidden": "true" });
  if (values.length < 2) return root;
  const mem = remember(key);
  const max = Math.max(...values) || 1;
  const sx = i => 2 + (i / (values.length - 1)) * (width - 6);
  const sy = v => height - 3 - (v / max) * (height - 6);
  const to = values.map((v, i) => [sx(i), sy(v)]);
  // Lined up from the newest point back, so a run that moved on by one slides rather than jumps.
  const prev = mem?.points;
  const from = to.map(([x, y], i) => prev?.[prev.length - values.length + i] ?? [x, height - 3]);
  const line = svg("path", { fill: "none", stroke: "var(--ink-3)", "stroke-width": 1.5, "stroke-linejoin": "round" }, root);
  const edge = live ? liveEdge(root) : svg("circle", { r: 3, fill: color(colorVar), stroke: "var(--surface)", "stroke-width": 2 }, root);
  if (live) edge.style.setProperty("--edge", color(colorVar));
  animate(root, TWEEN_MS + 250, t => {
    const cur = to.map(([x, y], i) => [lerp(from[i][0], x, t), lerp(from[i][1], y, t)]);
    line.setAttribute("d", cur.map(([x, y], i) => `${i ? "L" : "M"}${x.toFixed(1)},${y.toFixed(1)}`).join(""));
    const [ex, ey] = cur.at(-1);
    if (live) edge.setAttribute("transform", `translate(${ex.toFixed(1)},${ey.toFixed(1)})`);
    else { edge.setAttribute("cx", ex); edge.setAttribute("cy", ey); }
    if (mem) mem.points = cur;
  });
  return root;
}

/** columns: [{label, num?, value(row) → string|Node}] */
export function table(columns, rows, { onRow, selected } = {}) {
  return h("div", { class: "scroll" }, h("table", { class: "data" },
    h("thead", {}, h("tr", {}, columns.map(c => h("th", { class: c.num ? "num" : "" }, c.label)))),
    h("tbody", {}, rows.map(r => {
      const tr = h("tr", { class: [onRow ? "clickable" : "", selected?.(r) ? "selected" : ""].join(" ").trim() }, columns.map(c => h("td", { class: c.num ? "num" : "" }, c.value(r))));
      if (onRow) tr.addEventListener("click", () => onRow(r));
      return tr;
    }))));
}
