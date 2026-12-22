// Download model for the desktop app (Windows, or the Mac with platform "mac"), shared by tools/downloads.mjs (the downloads chart) and the admin dashboard (admin/).
// Self-contained (no imports): tools/downloads.mjs also embeds this function's source text in its page.

/**
 * The model, from the raw inputs: the Worker's recorded release files by day (releaseDays) and GitHub's releases (null
 * when offline). Self-contained (no imports): the page runs this same function, from its source text, on the live numbers.
 *
 * What's backed out, per release:
 * - The crawler: something fetches every file of every release once, usually within hours. Its count is the RELEASES
 *   file's (the app never reads that file), and that many come off the release's zip, full and delta package.
 * - Our release job: it downloads the newest release's full package to build the next delta, so a release with a newer
 *   one after it has one full-package download that's ours.
 * - Double counting of updates: an installed copy downloads one package for every release it moves through (a copy on
 *   1.14.0 updating to 1.16.0 fetches three deltas), so packages are copies, not people, per release. "Copies" is the
 *   most any single release got: at least that many installed copies have updated.
 * Left in: the owner's own downloads and installed copy, which nothing in the counts tells apart from anyone else's.
 *
 * platform "mac" reads the Mac files instead (Velopack channel osx: RosterControl-osx-Portable.zip, -osx-full/delta
 * packages, the crawler counted by RELEASES-osx; the Worker's mac_* columns), from the first release that has them.
 */
export function computeDownloads(releaseDays, github, now, platform = "win") {
  const mac = platform === "mac", col = mac ? "mac_" : "";
  const ofPlatform = name => /(^|-)osx(-|$)/i.test(name) === mac;
  const newYorkDay = date => new Intl.DateTimeFormat("en-CA", { timeZone: "America/New_York", year: "numeric", month: "2-digit", day: "2-digit" }).format(date);
  const version = tag => tag.replace(/^v/, "").split(".").map(Number);
  const newer = (a, b) => { const x = version(a), y = version(b); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] > y[i]; return false; };
  const byDay = new Map();
  for (const r of releaseDays ?? []) {
    const row = { tag: r.tag, install: r[col + "install"] ?? 0, full: r[col + "update_full"] ?? 0, delta: r[col + "update_delta"] ?? 0, crawler: r[col + "crawler"] ?? 0, live: false };
    if (mac && row.install + row.full + row.delta + row.crawler === 0) continue; // a release without Mac files
    if (!byDay.has(r.day)) byDay.set(r.day, []);
    byDay.get(r.day).push(row);
  }
  if (github) {
    // Today, live from GitHub (replaces a recorded today, which can be hours old).
    const count = (r, test) => (r.assets ?? []).filter(a => ofPlatform(a.name) && test(a.name)).reduce((n, a) => n + (a.download_count ?? 0), 0);
    const today = github.filter(r => !r.draft && (!mac || (r.assets ?? []).some(a => ofPlatform(a.name)))).map(r => ({
      tag: r.tag_name, live: true,
      install: count(r, n => /portable\.zip$/i.test(n)), full: count(r, n => /-full\.nupkg$/i.test(n)),
      delta: count(r, n => /-delta\.nupkg$/i.test(n)), crawler: count(r, n => n === (mac ? "RELEASES-osx" : "RELEASES")),
    }));
    if (today.length > 0 || !mac) byDay.set(newYorkDay(now), today);
  }
  const real = rows => rows.map(r => {
    const ours = rows.some(o => newer(o.tag, r.tag)) ? 1 : 0; // a newer release: our job fetched this full package
    return {
      tag: r.tag, live: r.live,
      installs: Math.max(0, r.install - r.crawler),
      copies: Math.max(0, r.full - r.crawler - ours) + Math.max(0, r.delta - (r.delta > 0 ? r.crawler : 0)),
    };
  });
  const series = [...byDay.keys()].sort().map(day => {
    const rows = real(byDay.get(day));
    return { day, installs: rows.reduce((n, r) => n + r.installs, 0), copies: Math.max(0, ...rows.map(r => r.copies)), live: rows.some(r => r.live) };
  });
  const lastDay = series.at(-1)?.day;
  const releases = lastDay ? real(byDay.get(lastDay)).sort((a, b) => newer(a.tag, b.tag) ? -1 : newer(b.tag, a.tag) ? 1 : 0) : [];
  return { series, releases };
}
