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

/** Clean axis ticks from 0 to at least max. */
export function niceTicks(max, count = 4) {
  if (!(max > 0)) return [0, 1];
  const raw = max / count;
  const mag = 10 ** Math.floor(Math.log10(raw));
  const step = [1, 2, 2.5, 5, 10].map(m => m * mag).find(s => s >= raw) ?? 10 * mag;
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

export function legend(items) {
  return h("ul", { class: "legend" }, items.map(i => h("li", {}, h("span", { class: `key${i.line ? " line" : ""}`, style: `background:${color(i.color)}` }), i.label)));
}

/**
 * Values over time. series: [{label, color, values[]}] aligned with x (Dates). stacked: areas stacked (else lines).
 * Hover: a crosshair snaps to the nearest time; the tooltip lists every series there.
 */
export function timeChart(container, { x, series, stacked = true, height = 220, xFormat = fmt.day, yFormat = fmt.compact, total = stacked }) {
  container.replaceChildren();
  const width = Math.max(260, container.clientWidth || 600);
  const m = { l: 44, r: 12, t: 10, b: 24 };
  const pw = width - m.l - m.r, ph = height - m.t - m.b;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img", "aria-label": series.map(s => s.label).join(", ") }, container);
  if (x.length === 0) {
    container.append(h("div", { class: "empty" }, "No data in this range yet."));
    return;
  }
  const sums = x.map((_, i) => series.reduce((n, s) => n + (s.values[i] ?? 0), 0));
  const top = stacked ? Math.max(...sums) : Math.max(0, ...series.flatMap(s => s.values));
  const ticks = niceTicks(top);
  const yMax = ticks.at(-1);
  const t0 = +x[0], t1 = +x.at(-1);
  const sx = t => m.l + (t1 === t0 ? pw / 2 : ((+t - t0) / (t1 - t0)) * pw);
  const sy = v => m.t + ph - (v / yMax) * ph;
  const grid = svg("g", { class: "grid" }, root);
  for (const v of ticks) {
    svg("line", { x1: m.l, x2: width - m.r, y1: sy(v), y2: sy(v) }, grid);
    svg("text", { x: m.l - 6, y: sy(v) + 4, "text-anchor": "end" }, root).textContent = yFormat(v);
  }
  svg("line", { class: "baseline", x1: m.l, x2: width - m.r, y1: sy(0), y2: sy(0) }, root);
  axisLabels(root, x.length, Math.max(2, Math.floor(pw / 120)), i => sx(x[i]), i => xFormat(x[i]), height - 6, m.l, width - m.r);
  const base = x.map(() => 0);
  for (const s of series) {
    const lo = [...base], hi = s.values.map((v, i) => (stacked ? base[i] : 0) + (v ?? 0));
    const line = x.map((t, i) => `${i ? "L" : "M"}${sx(t).toFixed(1)},${sy(hi[i]).toFixed(1)}`).join("");
    if (stacked || series.length === 1) {
      const back = x.map((t, i) => `L${sx(x[x.length - 1 - i]).toFixed(1)},${sy(stacked ? lo[x.length - 1 - i] : 0).toFixed(1)}`).join("");
      svg("path", { d: line + back + "Z", fill: color(s.color), "fill-opacity": stacked ? 0.22 : 0.1, stroke: "none" }, root);
    }
    svg("path", { d: line, fill: "none", stroke: color(s.color), "stroke-width": 2, "stroke-linejoin": "round", "stroke-linecap": "round" }, root);
    if (stacked) hi.forEach((v, i) => (base[i] = v));
  }
  const cross = svg("line", { class: "crosshair", y1: m.t, y2: m.t + ph, visibility: "hidden" }, root);
  const hit = svg("rect", { class: "hit", x: m.l, y: m.t, width: pw, height: ph, tabindex: 0 }, root);
  const at = i => {
    cross.setAttribute("x1", sx(x[i])); cross.setAttribute("x2", sx(x[i])); cross.setAttribute("visibility", "visible");
    const rows = [...series].reverse().map(s => ({ color: color(s.color), value: yFormat(s.values[i] ?? 0), label: s.label }));
    if (total && series.length > 1) rows.unshift({ value: yFormat(sums[i]), label: "total" });
    return rows;
  };
  const nearest = event => {
    const box = root.getBoundingClientRect();
    const t = t0 + ((event.clientX - box.left - m.l) / pw) * (t1 - t0);
    let best = 0;
    x.forEach((d, i) => { if (Math.abs(+d - t) < Math.abs(+x[best] - t)) best = i; });
    return best;
  };
  hit.addEventListener("pointermove", e => { const i = nearest(e); tip.show(e, xFormat(x[i]), at(i)); });
  hit.addEventListener("pointerleave", () => { cross.setAttribute("visibility", "hidden"); tip.hide(); });
  let focusIndex = x.length - 1;
  hit.addEventListener("keydown", e => {
    if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
    focusIndex = Math.max(0, Math.min(x.length - 1, focusIndex + (e.key === "ArrowLeft" ? -1 : 1)));
    const box = root.getBoundingClientRect();
    tip.show({ clientX: box.left + sx(x[focusIndex]), clientY: box.top + m.t }, xFormat(x[focusIndex]), at(focusIndex));
  });
  hit.addEventListener("blur", () => { cross.setAttribute("visibility", "hidden"); tip.hide(); });
  if (series.length > 1) container.append(legend(series.map(s => ({ label: s.label, color: s.color, line: !stacked }))));
}

/** Stacked columns (≤ 24 px, 2 px gaps, 4 px rounded tops). x: labels; series: [{label, color, values[]}]. */
export function columns(container, { x, series, height = 200, xFormat = v => v, yFormat = fmt.compact }) {
  container.replaceChildren();
  const width = Math.max(260, container.clientWidth || 600);
  const m = { l: 40, r: 8, t: 10, b: 24 };
  const pw = width - m.l - m.r, ph = height - m.t - m.b;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img", "aria-label": series.map(s => s.label).join(", ") }, container);
  if (x.length === 0) {
    container.append(h("div", { class: "empty" }, "Nothing yet."));
    return;
  }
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
  x.forEach((label, i) => {
    const cx = m.l + band * i + (band - bw) / 2;
    const g = svg("g", { class: "mark" }, root);
    let acc = 0;
    const visible = series.map((s, k) => ({ s, k, v: s.values[i] ?? 0 })).filter(p => p.v > 0);
    visible.forEach((p, j) => {
      const y0 = sy(acc), y1 = sy(acc + p.v);
      acc += p.v;
      const isTop = j === visible.length - 1;
      const gap = j > 0 ? 2 : 0;
      const hgt = Math.max(0, y0 - y1 - gap);
      if (hgt <= 0) return;
      const r = isTop ? Math.min(4, hgt, bw / 2) : 0;
      const top = y1, bottom = y1 + hgt;
      svg("path", { d: `M${cx},${bottom}V${top + r}Q${cx},${top} ${cx + r},${top}H${cx + bw - r}Q${cx + bw},${top} ${cx + bw},${top + r}V${bottom}Z`, fill: color(p.s.color) }, g);
    });
    const hit = svg("rect", { class: "hit", x: m.l + band * i, y: m.t, width: band, height: ph, tabindex: -1 }, g);
    const rows = () => [...series].reverse().map(s => ({ color: color(s.color), value: yFormat(s.values[i] ?? 0), label: s.label }));
    hit.addEventListener("pointermove", e => { g.classList.add("hover"); tip.show(e, xFormat(label), series.length > 1 ? [{ value: yFormat(sums[i]), label: "total" }, ...rows()] : rows()); });
    hit.addEventListener("pointerleave", () => { g.classList.remove("hover"); tip.hide(); });
  });
  svg("line", { class: "baseline", x1: m.l, x2: width - m.r, y1: sy(0), y2: sy(0) }, root);
  if (series.length > 1) container.append(legend(series.map(s => ({ label: s.label, color: s.color }))));
}

/** Ranked horizontal bars, one color (one series), value at the tip. items: [{label, value, detail}]. */
export function bars(container, items, { colorVar = "--s1", format = fmt.compact, limit = 12, onClick } = {}) {
  container.replaceChildren();
  if (items.length === 0) {
    container.append(h("div", { class: "empty" }, "Nothing yet."));
    return;
  }
  const shown = items.slice(0, limit);
  const width = Math.max(240, container.clientWidth || 400);
  const labelW = Math.min(170, Math.round(width * 0.36));
  const valueW = 64;
  const row = 26, barH = 12;
  const height = shown.length * row + 4;
  const max = Math.max(...shown.map(i => i.value)) || 1;
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, role: "img" }, container);
  shown.forEach((item, i) => {
    const y = i * row + 4;
    const g = svg("g", { class: "mark" }, root);
    const text = svg("text", { x: labelW - 8, y: y + barH - 1, "text-anchor": "end" }, g);
    text.textContent = item.label.length > 26 ? item.label.slice(0, 25) + "…" : item.label;
    const w = Math.max(item.value > 0 ? 3 : 0, ((width - labelW - valueW) * item.value) / max);
    const r = Math.min(4, w / 2);
    if (w > 0) svg("path", { d: `M${labelW},${y}H${labelW + w - r}Q${labelW + w},${y} ${labelW + w},${y + r}V${y + barH - r}Q${labelW + w},${y + barH} ${labelW + w - r},${y + barH}H${labelW}Z`, fill: color(item.color ?? colorVar) }, g);
    svg("text", { x: labelW + w + 6, y: y + barH - 1 }, g).textContent = format(item.value);
    const hit = svg("rect", { class: "hit", x: 0, y: y - 6, width, height: row }, g);
    hit.addEventListener("pointermove", e => tip.show(e, item.label, [{ value: format(item.value), label: item.detail ?? "" }]));
    hit.addEventListener("pointerleave", () => tip.hide());
    if (onClick) { hit.style.cursor = "pointer"; hit.addEventListener("click", () => onClick(item)); }
  });
  if (items.length > limit) container.append(h("div", { class: "sub" }, `and ${items.length - limit} more (see the table)`));
}

/** A 12-or-more point sparkline: the run in the de-emphasis ink, the last point in the accent. */
export function sparkline(values, { width = 140, height = 30, colorVar = "--s1" } = {}) {
  const root = svg("svg", { width, height, viewBox: `0 0 ${width} ${height}`, "aria-hidden": "true" });
  if (values.length < 2) return root;
  const max = Math.max(...values) || 1;
  const sx = i => 2 + (i / (values.length - 1)) * (width - 6);
  const sy = v => height - 3 - (v / max) * (height - 6);
  svg("path", { d: values.map((v, i) => `${i ? "L" : "M"}${sx(i).toFixed(1)},${sy(v).toFixed(1)}`).join(""), fill: "none", stroke: "var(--ink-3)", "stroke-width": 1.5, "stroke-linejoin": "round" }, root);
  svg("circle", { cx: sx(values.length - 1), cy: sy(values.at(-1)), r: 3, fill: color(colorVar), stroke: "var(--surface)", "stroke-width": 2 }, root);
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
