# Notes for Claude

## Release downloads graph

When asked about downloads (how many people downloaded or updated the app on Windows, iPhone or iPad, a downloads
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
- **Zip downloads**: `RosterControl-win-Portable.zip`. These are new installs *at most*: every release has had about one
  download each, which looks like the owner trying it or a crawler that fetches every new release file once. The daily
  history shows when they happen: on release day every time suggests a bot.
- **Updates**: the `-full.nupkg` and `-delta.nupkg` packages, installed copies updating themselves (Velopack). The script
  subtracts our own release job's download: it fetches the previous release's full package once to build the delta.
- `releases.win.json` (counted as "other", not charted) is read on every update check, from several releases at once, so
  it can't be turned into a number of people.
- The counts are all-time totals per file with no dates. They include repeat downloads, the owner's own and bots, so
  treat them as rough. The history starts the first night the step ran, and each day is that night's snapshot.
- **App Store** (iPhone and iPad): each day's own count, final once recorded, Pacific-time days. The newest is yesterday
  at best: Apple publishes a day the next morning, and there's no count for today. *First downloads* are new Apple
  accounts, *redownloads* the same account again (another device, or after deleting the app), *updates* installed
  copies updating. Tips and money stay out of the Worker and the public workflow log; `mac-ios.sh sales` shows tips.
  TestFlight installs aren't included.
