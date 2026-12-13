#!/usr/bin/env node
// Runs the UI tests (tests/RosterControl.UITests) in several processes at once.
//
// Avalonia's headless platform drives one UI thread per process, so a single `dotnet test` uses one core. This builds
// once, splits the tests (in their run order) into groups of about equal time, using each test's time from the last run
// (artifacts/ui-test-timings.json), and runs every group in its own process with its own data folder.
//
//   node tools/ui-tests.mjs              all tests, one process per logical processor (fewer if they wouldn't help)
//   node tools/ui-tests.mjs --groups 4   4 processes
//   node tools/ui-tests.mjs Items Draft  only tests whose names contain one of these words
//   node tools/ui-tests.mjs --list       show the groups without running them
//
// Tests that rely on an earlier test's leftovers must stay in that test's group: list them in KEEP_TOGETHER.

import { spawn, spawnSync } from "node:child_process";
import { existsSync, lstatSync, mkdirSync, readdirSync, readFileSync, rmSync, symlinkSync, unlinkSync, writeFileSync } from "node:fs";
import { availableParallelism, getPriority, tmpdir } from "node:os";
import { join, resolve } from "node:path";

const repo = resolve(import.meta.dirname, "..");
const project = join(repo, "tests", "RosterControl.UITests");
const source = join(project, "AppScreenTests.cs");
const timingsFile = join(repo, "artifacts", "ui-test-timings.json");
const workRoot = join(tmpdir(), "rostercontrol-uitests-groups");
const sharedImages = join(tmpdir(), "rostercontrol-uitests", "cache", "images");

/** Runs of tests (first to last, in run order) that must not be split across groups. */
const KEEP_TOGETHER = [
  // The hover preview shows the default build that the first one sets.
  ["Default_build_opens_first_and_builds_reorder_by_dragging", "Hovering_a_roster_card_previews_its_default_build"],
];

const args = process.argv.slice(2);
const groupsArg = args.indexOf("--groups");
const wanted = args.filter((a, i) => !a.startsWith("--") && args[i - 1] !== "--groups");
const groupCount = groupsArg >= 0 ? Number(args[groupsArg + 1]) : Math.max(1, availableParallelism());

// The tests in the order NUnit runs them: by [Order], then by name; tests without one last, by name.
function testsInRunOrder() {
  const text = readFileSync(source, "utf8");
  const tests = [];
  const pattern = /\[(?:AvaloniaTest|Test)\b([^\]]*)\][^\n]*?\n?\s*public (?:async Task|void) (\w+)\(/g;
  for (const m of text.matchAll(pattern)) {
    const order = /Order\((\d+)\)/.exec(m[1]);
    tests.push({ name: m[2], order: order ? Number(order[1]) : Infinity });
  }
  // Single-line forms: [AvaloniaTest, Order(54)] public void Name() => …
  for (const m of text.matchAll(/\[(?:AvaloniaTest|Test)\b([^\]]*)\] public void (\w+)\(\)/g)) {
    if (tests.some((t) => t.name === m[2])) continue;
    const order = /Order\((\d+)\)/.exec(m[1]);
    tests.push({ name: m[2], order: order ? Number(order[1]) : Infinity });
  }
  return tests.sort((a, b) => a.order - b.order || (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));
}

/** Splits tests (kept in order) into at most `count` runs of about equal time; KEEP_TOGETHER runs stay whole. */
function split(tests, count, seconds) {
  const blocks = [];
  for (let i = 0; i < tests.length; ) {
    const run = KEEP_TOGETHER.find((r) => r[0] === tests[i].name);
    const last = run ? tests.findIndex((t) => t.name === run[run.length - 1]) : i;
    const block = tests.slice(i, Math.max(i, last) + 1);
    blocks.push({ tests: block, time: block.reduce((s, t) => s + seconds(t.name), 0) });
    i += block.length;
  }
  // The smallest longest-group time that fits in `count` groups (binary search), then fill groups up to it.
  const fill = (limit) => {
    const groups = [[]];
    let time = 0;
    for (const block of blocks) {
      if (time > 0 && time + block.time > limit) {
        groups.push([]);
        time = 0;
      }
      groups[groups.length - 1].push(...block.tests);
      time += block.time;
    }
    return groups;
  };
  let low = Math.max(...blocks.map((b) => b.time));
  let high = blocks.reduce((s, b) => s + b.time, 0);
  while (high - low > 0.5) {
    const mid = (low + high) / 2;
    if (fill(mid).length <= count) high = mid;
    else low = mid;
  }
  const groups = fill(high);
  return groups;
}

function parseTrx(file) {
  if (!existsSync(file)) return [];
  const text = readFileSync(file, "utf8");
  const results = [];
  for (const m of text.matchAll(/<UnitTestResult [^>]*>/g)) {
    const attr = (n) => new RegExp(`${n}="([^"]*)"`).exec(m[0])?.[1];
    const [h, min, s] = (attr("duration") ?? "0:0:0").split(":");
    results.push({ name: attr("testName"), outcome: attr("outcome"), seconds: Number(h) * 3600 + Number(min) * 60 + Number(s) });
  }
  return results;
}

const started = Date.now();
const listOnly = args.includes("--list");
if (!listOnly) {
  console.log("Building…");
  const build = spawnSync("dotnet", ["build", project, "-v", "q", "-nologo", "-clp:ErrorsOnly"], { cwd: repo, stdio: "inherit" });
  if (build.status !== 0) process.exit(build.status ?? 1);
}

let tests = testsInRunOrder();
if (wanted.length > 0) tests = tests.filter((t) => wanted.some((w) => t.name.includes(w)));
if (tests.length === 0) {
  console.error("No tests match.");
  process.exit(1);
}
const timings = existsSync(timingsFile) ? JSON.parse(readFileSync(timingsFile, "utf8")) : {};
// Each test's last three times; its median balances the groups, so one slow run doesn't skew the next.
const recent = (name) => [timings[name] ?? []].flat();
const seconds = (name) => {
  const times = recent(name).toSorted((a, b) => a - b);
  return times.length > 0 ? times[Math.floor(times.length / 2)] : 5;
};
const groups = split(tests, Math.max(1, Math.min(groupCount, tests.length)), seconds);
if (listOnly) {
  groups.forEach((g, i) => console.log(`group ${i + 1} (~${g.reduce((s, t) => s + seconds(t.name), 0).toFixed(0)} s): ${g.map((t) => t.name).join(", ")}\n`));
  console.log(`${tests.length} tests`);
  process.exit(0);
}

// Remove the last run's folders; unlink their links to the shared images first, so they can't be emptied through them.
if (existsSync(workRoot))
  for (const g of readdirSync(workRoot)) {
    const link = join(workRoot, g, "cache", "images");
    if (existsSync(link) && lstatSync(link).isSymbolicLink()) unlinkSync(link);
  }
rmSync(workRoot, { recursive: true, force: true });
mkdirSync(workRoot, { recursive: true });
console.log(`${tests.length} tests in ${groups.length} processes`);

const runs = groups.map((group, i) => {
  const root = join(workRoot, `g${i + 1}`);
  // Every process reads the shared downloaded images through a link: copies would be new files that the virus
  // scanner checks on first use, which stalls many processes at once. (Downloads are written whole, then renamed.)
  if (existsSync(sharedImages)) {
    mkdirSync(join(root, "cache"), { recursive: true });
    symlinkSync(sharedImages, join(root, "cache", "images"), "junction");
  }
  const trx = join(root, "results.trx");
  const filter = group.map((t) => `Name=${t.name}`).join("|");
  const log = [];
  const child = spawn(
    "dotnet",
    ["test", project, "--no-build", "--nologo", "--filter", filter, "--logger", `trx;LogFileName=${trx}`],
    { cwd: repo, env: { ...process.env, ROSTERCONTROL_UITEST_ROOT: root } },
  );
  child.stdout.on("data", (d) => log.push(d.toString()));
  child.stderr.on("data", (d) => log.push(d.toString()));
  return new Promise((done) =>
    child.on("close", (code) => {
      const results = parseTrx(trx);
      const took = results.reduce((s, r) => s + r.seconds, 0);
      console.log(`  group ${i + 1}: ${results.length}/${group.length} tests, ${took.toFixed(0)} s${code === 0 ? "" : " — FAILED"}`);
      done({ group, code, results, log: log.join("") });
    }),
  );
});

const finished = await Promise.all(runs);
const all = finished.flatMap((f) => f.results);
// A run at low priority (`start /low`, beside a game) takes many times longer: its times would unbalance the next runs'
// groups (two of them outweigh the median), so they aren't kept.
if (getPriority() <= 0) {
  for (const r of all) if (r.outcome === "Passed") timings[r.name] = [...recent(r.name), Math.round(r.seconds * 10) / 10].slice(-3);
  mkdirSync(join(repo, "artifacts"), { recursive: true });
  writeFileSync(timingsFile, JSON.stringify(timings, null, 1) + "\n");
}

const failed = all.filter((r) => r.outcome === "Failed");
const missing = finished.flatMap((f) => f.group.filter((t) => !f.results.some((r) => r.name === t.name)).map((t) => t.name));
const passed = all.filter((r) => r.outcome === "Passed").length;
const elapsed = ((Date.now() - started) / 1000).toFixed(0);
for (const f of finished.filter((f) => f.code !== 0)) {
  const lines = f.log.split(/\r?\n/).filter((l) => /Failed |Error Message|Expected|But was|at RosterControl|Stack overflow|aborted|crash/i.test(l));
  console.log(`\n── group with ${f.group[0].name} … ${f.group[f.group.length - 1].name}\n` + lines.slice(0, 40).join("\n"));
}
const slow = groups.flatMap((_, i) => {
  const file = join(workRoot, `g${i + 1}`, "slow-images.log");
  return existsSync(file) ? readFileSync(file, "utf8").trim().split(/\r?\n/).map((l) => `  group ${i + 1} ${l}`) : [];
});
if (slow.length > 0) console.log(`\nImages slow to load (${slow.length} waits over a second):\n${slow.slice(0, 10).join("\n")}`);
console.log(`\n${passed} passed, ${failed.length} failed${missing.length ? `, ${missing.length} didn't run (${missing.join(", ")})` : ""} in ${elapsed} s`);
for (const r of failed) console.log(`  FAILED ${r.name}`);
process.exit(failed.length > 0 || missing.length > 0 || finished.some((f) => f.code !== 0) ? 1 : 0);
