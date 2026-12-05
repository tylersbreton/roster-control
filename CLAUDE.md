# Notes for Claude

## Release downloads graph

When asked about release downloads (how many people downloaded or updated the app, a downloads graph or chart):

1. Run `node tools/downloads.mjs` from the repository root (Node 24). It prints a summary and a per-release table, and
   writes the chart page to `artifacts/downloads/index.html`.
   - It combines the nightly snapshots (`https://roster-control-meta.tyler-breton.workers.dev/v1/downloads`, recorded by
     the "Record release downloads" step of `.github/workflows/meta-stats.yml` into the `release_downloads` table) with
     GitHub's live counts for today. `--offline` uses only the recorded days.
   - If the Worker has no history yet (404 or an empty list), the page still shows today's live totals.
2. Publish `artifacts/downloads/index.html` as an Artifact, updating the earlier one if this conversation has it, and
   give the link. Put the printed summary in the reply.

What the numbers mean:
- **Installs**: downloads of `RosterControl-win-Portable.zip`, someone downloading the app by hand.
- **Updates**: the `-full.nupkg` and `-delta.nupkg` packages, installed copies updating themselves (Velopack).
- The counts are all-time totals per file with no dates. They include repeat downloads, the owner's own and bots, so
  treat them as rough. The history starts the first night the step ran, and each day is that night's snapshot.
- iOS downloads aren't here: TestFlight and App Store figures are in App Store Connect.
