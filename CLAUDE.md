# Notes for Claude

## Release downloads graph

When asked about downloads (how many people downloaded or updated the app on Windows, Mac, iPhone or iPad, a downloads
graph or chart):

1. Run `node tools/downloads.mjs` from the repository root (Node 24). It prints a summary and a per-release table, and
   writes the chart page to `artifacts/downloads/index.html`.
   - It combines the nightly snapshots (`https://roster-control-meta.tyler-breton.workers.dev/v1/downloads`, recorded by
     the "Record release downloads" step of `.github/workflows/meta-stats.yml` into the `release_downloads` table) with
     GitHub's live counts for today. `--offline` uses only the recorded days.
   - If the Worker has no history yet (404 or an empty list), the page still shows today's live totals.
   - The iPhone and iPad numbers (the App Store section) come from the same Worker response (`appStore`), recorded each
     morning by `.github/workflows/app-store-downloads.yml` on the Mac's runner from Apple's daily sales report. For the
     newest days straight from Apple, or the tips bought, run `bash tools/mac-ios.sh sales [days]`.
2. The published page **loads the numbers live** each time it's opened (Worker + GitHub's releases API, every 10 minutes
   while open, and a Refresh button), with the numbers from when it was written built in as a fallback. So the owner's
   page at https://claude.ai/artifact/LQqE9HFnquAcwa2uVWuV4K stays current on its own: put the printed summary in the
   reply and give that link. Republish `artifacts/downloads/index.html` to that URL (read it first, then publish with
   `url`) only when the page's code in `tools/downloads.mjs` changed.

What the numbers mean:
- Automated downloads are backed out per release (see `computeDownloads` in `tools/downloads.mjs`):
  - **A crawler** fetches every file of each release once, usually within hours. Its count is the `RELEASES` file's
    (the app never reads it; Velopack reads `releases.win.json`), and that many come off the release's zip and packages.
  - **Our release job** downloads the previous release's full package to build the delta: one per release that has a
    newer one.
- **Zip downloads**: `RosterControl-win-Portable.zip` minus the crawler: new installs at most (the owner's own are in).
- **Installed copies updating**: the `-full.nupkg` and `-delta.nupkg` packages (Velopack), counted as copies, not
  files: a copy several releases behind downloads a package for each release it passes, so one restart counts several
  times. The number is the most any single release got, so at least that many copies have updated. The owner's own
  installed copy is in it, and nothing in the counts tells it apart.
- **Mac** (from 1.17.0): its own section, the same numbers from the Mac's files (`RosterControl-osx-Portable.zip`, the
  `-osx-` packages, the crawler counted by `RELEASES-osx`); recorded as `mac_*` kinds, so they never add to Windows.
- `releases.win.json` (not charted) is read on every update check, from several releases at once, so it can't be turned
  into a number of people.
- The counts are all-time totals per file with no dates. The history starts the first night the step ran, and each day
  is that night's snapshot; per-release history needs the Worker's `releaseDays` (deployed with the change that added
  it), otherwise the page shows today only.
- **App Store** (iPhone and iPad): each day's own count, final once recorded, Pacific-time days. The newest is yesterday
  at best: Apple publishes a day the next morning, and there's no count for today. *First downloads* are new Apple
  accounts, *redownloads* the same account again (another device, or after deleting the app), *updates* installed
  copies updating. Tips and money stay out of the Worker and the public workflow log; `mac-ios.sh sales` shows tips.
  TestFlight installs aren't included.

## UI tests

Run them with `node tools/ui-tests.mjs` (under a minute): it builds once and runs groups of tests side by side, one
process per logical processor at most, each with its own data folder, balanced by the median of each test's last three
times (`artifacts/ui-test-timings.json`). The processes share the downloaded images through a link: copying them per
process made the virus scanner stall the runs. Words after it pick tests by name (`node tools/ui-tests.mjs Items`);
`--list` shows the groups; it ends by listing images that took over a second to load. A single `dotnet test
tests/RosterControl.UITests` takes about 9 minutes. A test that needs an earlier test's leftovers must be added to
`KEEP_TOGETHER` in the script. Close test windows with `CloseWindow` (it lets go of the shared view model; a closed
window that still follows it slows every later test).
