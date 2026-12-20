// Screenshots of the live dashboard at 16:9, iPad landscape and iPad portrait, through Edge's (or Chrome's) DevTools
// protocol, so the page has its real size from the start (headless --screenshot only resizes it as it captures).
// node tools/dashboard-shots.mjs <dashboard url> <out dir> [pages, comma separated]
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, writeFileSync, rmSync } from "node:fs";
import { join } from "node:path";
import { tmpdir } from "node:os";

const [url, out, pagesArg] = process.argv.slice(2);
if (!url || !out) { console.error("usage: node tools/dashboard-shots.mjs <url> <out dir> [pages]"); process.exit(2); }
const pages = (pagesArg || "session,form,champions,lane,rank,goals").split(",");
const shapes = [["wide", 1920, 1080], ["ipad", 1180, 820], ["ipad-portrait", 820, 1180]];
const browser = [
  "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
  "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
  "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
].find(existsSync);
if (!browser) { console.error("no Edge or Chrome"); process.exit(1); }

const port = 9400 + Math.floor(Math.random() * 400);
const profile = join(tmpdir(), "rc-dashboard-shots-" + port);
const proc = spawn(browser, ["--headless=new", "--disable-gpu", "--hide-scrollbars", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`,
  "--no-first-run", "about:blank"], { stdio: "ignore" });
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

try {
  let target = null;
  for (let i = 0; i < 50 && !target; i++) {
    await sleep(200);
    try { target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === "page"); } catch { /* not up yet */ }
  }
  if (!target) throw new Error("the browser didn't start");
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });
  let id = 0; const waiting = new Map();
  ws.onmessage = (m) => { const msg = JSON.parse(m.data); if (msg.id && waiting.has(msg.id)) { waiting.get(msg.id)(msg); waiting.delete(msg.id); } };
  const send = (method, params = {}) => new Promise((res) => { const n = ++id; waiting.set(n, res); ws.send(JSON.stringify({ id: n, method, params })); });

  mkdirSync(out, { recursive: true });
  for (const [shape, width, height] of shapes) {
    await send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
    for (const page of pages) {
      await send("Page.navigate", { url: "about:blank" });
      await sleep(150);
      await send("Page.navigate", { url: `${url}#page=${page}&pause` });
      await sleep(2500);
      const shot = await send("Page.captureScreenshot", { format: "png" });
      writeFileSync(join(out, `${shape}-${page}.png`), Buffer.from(shot.result.data, "base64"));
    }
  }
  ws.close();
  console.log(`${shapes.length * pages.length} screenshots in ${out}`);
} finally {
  proc.kill();
  await sleep(500);
  try { rmSync(profile, { recursive: true, force: true }); } catch { /* still closing */ }
}
