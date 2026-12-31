# Meta stats (OP.GG → Cloudflare D1 → app)

Every night at midnight New York time a GitHub Action collects OP.GG's Emerald+ ranked numbers for every champion and
role (win rate, games, pick/ban rate, and the champion's win rate against **every lane opponent** OP.GG has data for)
and writes them to a Cloudflare D1 database.
A small Cloudflare Worker serves them read-only; the app's **Meta** tab on each champion reads it and keeps every day on
disk, so each day is downloaded once.

```
OP.GG MCP server ──(nightly GitHub Action, collect/)──► D1 database ◄──(read-only Worker, src/)── Roster Control
```

| Path | What it is |
|---|---|
| `collect/` | The collector: OP.GG MCP client and parser, SQL upserts keyed by the New York date. Per champion and role it calls `lol_get_champion_analysis` (Emerald+ stats) and `lol_get_lane_matchup_guide` (the full list of opponents; ~45 each) |
| `migrations/` | D1 schema (applied by the workflow) |
| `collect/downloads.mjs` | Release downloads: each GitHub release file's all-time download count, a snapshot a night (table `release_downloads`) |
| `src/worker.js` | The API: `GET /v1/days`, `GET /v1/day/YYYY-MM-DD`, `GET /v1/downloads` (read-only), share codes (`src/share.js`) and Riot match history (`src/riot.js`) |
| `src/share.js` | Share codes: `POST /v1/share` and `POST /v1/share/claim` (tables `shares`, `share_limits`) |
| `src/feedback.js` | The app's feedback form: `POST /v1/feedback` files a GitHub issue (table `feedback_contacts`); `POST /v1/feedback/status` for the sender's device (tables `feedback_follow`, `feedback_status`) |
| `test/` | `node --test test/cloud.test.mjs` (Node 24): parser, collector, SQL against SQLite, Worker |
| `../.github/workflows/meta-stats.yml` | Nightly + manual collection, Worker deploy, migrations |

Running the workflow again on the same day **updates** that day's rows (primary key `day + tier + champion + role`);
it never adds a second copy of a day. The app notices the newer `updatedAt` and downloads that day again.

## One-time setup

You need a free Cloudflare account and two GitHub secrets. Nothing secret goes in the repository or in the app.

1. **Create a Cloudflare account** at <https://dash.cloudflare.com/sign-up>. The free plan covers this: Workers Free
   (100,000 requests a day) and D1 free (5 GB, 5 million rows read and 100,000 written a day). Each run writes about
   14,000 rows (258 champion roles and ~13,500 matchups), so a few manual re-runs on the same day still fit. D1 keeps
   400 days (about 0.5 GB); the app only reads the last 30.
2. **Pick your workers.dev subdomain.** In the dashboard open **Compute (Workers) → Workers & Pages** once; Cloudflare
   asks you to choose a subdomain (e.g. `yourname`). The Worker will live at
   `https://roster-control-meta.yourname.workers.dev`.
3. **Copy your Account ID.** It's on the Workers & Pages overview (right-hand side) or under the account's name on the
   dashboard home page (**⋯ → Copy account ID**).
4. **Create an API token** for the workflow: profile icon → **My Profile → API Tokens → Create Token**.
   - Use the **Edit Cloudflare Workers** template.
   - Add one more permission: **Account → D1 → Edit**.
   - **Account Resources:** *Include → your account*. **Zone Resources:** *All zones from an account → your account*
     (the template asks for it; the Worker doesn't use a zone).
   - Optionally set an expiry date (you'll have to replace the secret when it expires).
   - **Continue to summary → Create Token**, and copy the token. Cloudflare shows it only once.
5. **Add the two secrets to GitHub:** the repository → **Settings → Secrets and variables → Actions → New repository
   secret**:
   - `CLOUDFLARE_API_TOKEN`: the token from step 4
   - `CLOUDFLARE_ACCOUNT_ID`: the ID from step 3
6. **Run it:** **Actions → Meta stats → Run workflow**. The first run creates the `roster-control-meta` D1 database,
   creates the tables, deploys the Worker and collects today's numbers (about a minute). The **Deploy the Worker**
   step prints the Worker's address.
7. **Point the app at it:** put that address in `MetaStatsClient.DefaultBaseUrl`
   (`src/RosterControl.Integrations/MetaStatsClient.cs`). The address is public and read-only, so it's safe to commit.
   To try another Worker without rebuilding, set the `ROSTERCONTROL_META_URL` environment variable.

From then on it runs every night by itself.

## Keeping the token safe

- **The token lives only in GitHub's encrypted Actions secrets.** GitHub hides it in logs and doesn't give it to
  workflows started from forks' pull requests. The workflow also only runs in `tylersbreton/roster-control`.
- **App users never need it.** The app only reads from the Worker, which has no write endpoints and needs no key. There's
  no connection string to hand out.
- **Never paste the token** into code, issues, chat or a commit. If it leaks, open **My Profile → API Tokens**, choose
  **Roll** (or delete it), and update the `CLOUDFLARE_API_TOKEN` secret.
- **Working on it from your own computer:** run `npx wrangler login`. It signs in through the browser, so no token is
  stored in the project. For example `npx wrangler d1 execute roster-control-meta --remote --command "SELECT day, COUNT(*) FROM champion_stats GROUP BY day"`.
  (Put the database's ID in `wrangler.toml` locally if wrangler asks for it; the workflow fills it in on its own and
  it isn't a secret.)
- **Another maintainer** should get their own Cloudflare login (Cloudflare → Manage Account → Members) and their own
  token, not a copy of yours.

## Things to know

- **GitHub cron is in UTC**, so the workflow has two schedules (04:07 and 05:07 UTC) and runs only the one that is
  00:07 in New York that day. They're off the hour because GitHub delays or drops scheduled runs most at the top of the
  hour (the first night's midnight run never started). Two more at 03:07 Eastern are a backup: they collect only if
  the Worker doesn't have that day yet. GitHub can start scheduled runs 10–60 minutes late.
- **GitHub pauses schedules** in a public repository after 60 days without any commits. The workflow's `keepalive` job
  enables the workflow through the API on every scheduled run, which counts as activity without a commit. If it's ever
  paused anyway, GitHub emails you; re-enable it on the Actions tab. The app's Meta tab says so when the newest day is
  more than two days old.
- **OP.GG's numbers are for the current patch so far**, so a day's point is OP.GG's running total on that day.
- **Matchups are every opponent with enough games** (OP.GG's own cut-off, a few hundred games). They come from the lane
  matchup guide, which has no rank filter but uses OP.GG's default, Emerald+, the same as the stats. When the guide has
  no list for an off-role, the collector keeps the analysis' 3 strong and 3 weak matchups for it. The app credits OP.GG
  and links to its page.
- **Estimated roles.** OP.GG publishes stats only for roles with enough games (roughly 12,000 games or 8% of the
  champion's games), so some champions' role shares add up to well under 100%. For champions under 95%, the collector
  asks the guide about their other roles (about 260 extra calls a night). A list that isn't a copy of a published role's
  list and covers at least 1,000 games is stored with `estimated = 1`: games and win rate are the champion's record
  against the listed opponents, and pick/ban rate and role share stay empty. The Worker serves them as
  `estimatedStats`, apart from `stats`, so 1.9.0 apps ignore them.
  OP.GG's MCP server is free and keyless; whether republishing its numbers is allowed is up to OP.GG's terms.
- **Testing locally:** `npx wrangler@4.160.1 d1 migrations apply roster-control-meta --local`, then
  `node collect/collect.mjs --out stats.sql --limit 10`, then
  `npx wrangler@4.160.1 d1 execute roster-control-meta --local --file stats.sql`, then
  `npx wrangler@4.160.1 dev --local`. Then start the app with `ROSTERCONTROL_META_URL=http://127.0.0.1:8787`.

## Release downloads

The same nightly run records how often each file of the app's GitHub releases has been downloaded
(`collect/downloads.mjs`). GitHub keeps only all-time totals, so these daily snapshots are the history; it starts the
first night the step ran. `GET /v1/downloads` serves the totals by day and kind (install, update_full, update_delta,
other), the newest counts per release, and each release's files by day (`releaseDays`, with the RELEASES file's
downloads as `crawler`). `node tools/downloads.mjs` (from the repository root) charts them, after backing out the crawler,
the release job's own download and repeat update packages.

The iOS app's App Store downloads come from Apple's daily Sales and Trends report, which only App Store Connect has:
`.github/workflows/app-store-downloads.yml` runs every morning (09:17 New York time in winter, 10:17 in summer, after
Apple publishes the day before). Its first job runs `tools/AppStoreSales.cs` on the Mac's self-hosted runner, which
holds the read-only Sales key (no Apple secrets on GitHub); the second writes the days with `collect/app-store.mjs`
(table `app_store_downloads`: each day's own first downloads, redownloads and updates; a day with no sales is stored as
zeros). Each run fetches the last 7 days again, so days missed while the Mac was off are filled in. They're served as
`appStore` in `GET /v1/downloads`. Tips and money are never stored or logged (the workflow log is public);
`tools/mac-ios.sh sales` prints the tips bought per day.

## Patch changes

The app's Patch review lists the champions whose numbers changed in the newest patch. Working that out takes every
champion's game files on both patches (about 340 downloads), so it's done once here instead of on every device:
`.github/workflows/patch-changes.yml` runs `tools/patch-changes.cs` every three hours. It compares the patch Community
Dragon's `latest` holds with the one before (base stats from Data Dragon; ability numbers, cooldowns and costs from
Community Dragon's per-patch `.bin.json` files, read with the app's own `AbilityCalculations`), and writes one row per
changed champion to `patch_changes` and one to `patch_runs` (with the Data Dragon version, so a mid-patch fix is worked
out again). It does nothing while Data Dragon or Community Dragon hasn't caught up, or when the Worker already has the
newest version. `GET /v1/patch-changes?patch=16.24` serves a patch (no `patch`: the newest worked out). Run it by hand
with `dotnet run tools/patch-changes.cs -- --json changes.json` (no `--sql`: nothing is stored), or from the Actions tab
with "force" to work a patch out again.

## Next patch

The app's *Next patch* page previews the test server (PBE) against live: champions (base stats, ability numbers,
cooldowns, costs), items (stats, gold, text), runes and summoner spells (cooldown, text), in every app language.
`.github/workflows/next-patch.yml` runs `tools/next-patch.cs` every three hours. Each run first reads both game builds'
version from Community Dragon's `pbe/` and `latest/` (two tiny files) and stops when the Worker already has that pair.
Otherwise it compares the game files (base stats from each champion's character record, since Data Dragon has no test
server; numbers read with the app's own `AbilityCalculations`) and the `items`, `perks` and `summoner-spells` lists in
each language. The game files are kept between runs with `actions/cache` and asked for with their ETag, so a new test
build only downloads what changed. Each line keeps its history across test builds (when it last changed, what it was,
lines that went back to live), carried over from the Worker's current preview. The SQL replaces `next_patch_parts` (each
language's JSON in parts under D1's 100 KB statement limit) and `next_patch_run`. `GET /v1/next-patch?lang=ko_kr` joins
the parts (English when that language isn't written yet; `X-Next-Patch-Locale` says which) with an `ETag`, and answers
`If-None-Match` with an empty 304. Run it by hand with `dotnet run tools/next-patch.cs -- --json out --cache files`.

## Riot match history

The app's Settings → *Riot account* (1.17) shows players their own record per champion. The app holds no Riot key: it
asks `src/riot.js`, which asks Riot's API with the Worker secret `RIOT_API_KEY`.

| Route (all `POST`, JSON body) | Riot API | Stored? |
|---|---|---|
| `/v1/riot/account {platform, name, tag}` | ACCOUNT-V1 by Riot ID → PUUID | No |
| `/v1/riot/match-ids {platform, puuid, queues, count, startTime?}` | MATCH-V5 ids per queue (420, 440, 400, 450) | No |
| `/v1/riot/matches {platform, ids, self?}` (up to 10) | MATCH-V5 match, only for ids not in D1 | Yes: `riot_matches` |
| `/v1/riot/profile {platform, puuid}` | LEAGUE-V4 + CHAMPION-MASTERY-V4 by PUUID | No (the app keeps its own LP history) |
| `/v1/riot/ranks {platform, puuids}` (up to 10) | LEAGUE-V4 by PUUID, each player's ranks now: an opened game's scoreboard | No |
| `/v1/riot/timeline {platform, id}` | MATCH-V5 timeline, only if not in D1; asked for the player's games in the background and when a game is opened | Yes: `riot_timelines` |

- **The game store.** Every game fetched is trimmed (`trimMatch`: from ~80 KB to ~5 KB: each player's PUUID and Riot ID
  as of that game, champion, role, result, KDA, items, runes, spells) and kept in `riot_matches` (migration 0007), so a
  game is fetched from Riot once however many players of the app were in it, and there's a pool of games for overall
  stats later. Finished games never change, so rows never expire.
- **Riot's whole answer is kept too** (migration 0009): each game's and timeline's full response, gzipped and
  base64-encoded in `raw`, beside the trimmed copy in `data` (format 2: each player's `stats` and each team's
  `objectives`; format 3: support and vision figures in `stats`; format 4: ARAM's snowball hits and poro explosions; format 5: jungle figures, camps on each
  side, jungle CS at 10, buffs and objectives stolen, scuttles, epic monsters).
  New fields are added to the trimmed copy later from `raw`, without asking Riot again: an older row (format 2 on) is
  trimmed again when asked for. Rows from before (no `raw`, format
  1) are fetched again the next time they're asked for. Parsing and gzipping is CPU work, so
  `matches` takes 10 ids a request; at a larger scale the Workers paid plan (more CPU time a request) may be needed.
- **Timelines.** The app asks for its player's Summoner's Rift and ARAM games' timelines in the background after a refresh (one at
  a time, 1.5 s apart) and when a game is opened; each is kept like the games (`trimTimeline`, migration 0008): each
  player's gold, CS, XP and level a minute, item purchases, skill level-ups, kills, objectives, (version 2) reaching
  levels 6, 11 and 16, and (version 3) each player's map position a minute, where kills happened, wards placed and
  destroyed and the support quest item's upgrades, and (version 4) jungle CS a minute and who took each epic monster
  and where, with players numbered 0-9 in the game's order and no PUUIDs or names. A row kept in an older
  version is trimmed again from its `raw` copy when asked for, without asking Riot.
- **Removing a player** (the privacy policy's promise): `.\tools\riot-remove.ps1 "Name#TAG" na1` (or `-Puuid`) calls
  `POST /v1/admin/riot/remove` with the `RIOT_ADMIN_TOKEN` secret. Their Riot ID and PUUID are replaced in every stored
  game (`removed: true`, shown as "Removed by user"), and `riot_removed` (a SHA-256 of the PUUID) does the same for games
  stored later. The games stay: the other nine players didn't ask. The asking app sends `self` (its own PUUID) with
  `matches`, so a removed player's own app still finds them, in that reply only. The script's first run makes the
  token: kept on the PC (DPAPI), set as the repository secret, and copied into the Worker by `riot-key.yml`.
- **Who asked is never stored.** Riot IDs, PUUIDs and match ids travel in POST bodies (not URLs, which request logs
  keep); accounts, match lists, rank and mastery go straight through.
- **Limits.** 120 requests per IP per 10 minutes (hashed, in `share_limits`). When Riot answers 429, the games not
  fetched yet come back as `pending` with Riot's `retryAfter`, and the app waits and asks again.
- **The key.** `.\tools\riot-key.ps1` asks for it (hidden), sets the `RIOT_API_KEY` secret, runs `riot-key.yml` (which
  copies it into the Worker and checks it) and waits for the result. By hand: `gh secret set RIOT_API_KEY`, then
  `gh workflow run riot-key.yml`. A development key expires every 24 hours; without a working key the routes answer 503 and the app says Riot
  lookups aren't available.
- **Testing locally:** put `RIOT_API_KEY=RGAPI-…` in `cloud/.dev.vars` (ignored by git), apply the migrations with
  `--local` and run `wrangler dev --local` as above.

## Share codes

The app's *Share with a code* (a roster, or a whole backup for moving to another device) goes through
`src/share.js`. The app makes an 8-character code, encrypts the data with keys derived from it (AES-CBC with an
HMAC-SHA256 tag) and uploads it under a SHA-256 hash of the code: `POST /v1/share {id, data}`. The other device sends the
same hash to `POST /v1/share/claim {id}`, which deletes the row as it returns it, so a code works once. Rows expire
after 30 minutes (expired ones are deleted on the next request). Uploads (20 an hour) and claims (30 per 10 minutes) are
limited per IP, counted under a hash of the IP in `share_limits`. The Worker never sees a code or anything it can read.

## Feedback

The app's *Send feedback* form posts to `POST /v1/feedback` (`src/feedback.js`), which files an issue on this repository
labelled `bug`, `enhancement` or `feedback` (by the kind chosen) and `from app`. You decide whether to work on it or
close it. People don't need a GitHub account. The issue has the description, the app version, OS, device and language,
and the last lines of the app's log if they ticked that box. `@mentions` are defused so a report can't ping anyone.
Reports are limited to 5 an hour per IP.

An email, if someone leaves one, is **not** in the issue: it's kept in D1 (`feedback_contacts`), and the issue says one
was left. Look it up with `FEEDBACK_ADMIN_KEY=... node tools/feedback-contact.mjs <issue number>`.

Setup (two repository secrets; the workflow copies them into the Worker on its next run):
1. **FEEDBACK_GITHUB_TOKEN**: GitHub → Settings → Developer settings → Fine-grained tokens → Generate new token.
   Repository access: *Only select repositories* → roster-control. Permissions: *Issues: Read and write* (nothing else).
   Choose an expiry and set a reminder to renew it.
2. **FEEDBACK_ADMIN_KEY**: any long random string (keep a copy for `tools/feedback-contact.mjs`).

Without the token the form says feedback isn't set up yet.

**Replies in the app.** Each report filed from 1.18 on comes back with a random token that only the sending device keeps
(D1 has a hash of it in `feedback_follow`). Once a day the app posts its issues and tokens to `POST /v1/feedback/status`
(20 at most) and gets each issue's state, the `fixed in 1.x.y` label and **your own comments only** (GitHub's
`author_association` OWNER; other people's comments aren't passed on). Answers are cached in `feedback_status` for 3 hours,
and the checks are limited to 12 an hour per IP. The release workflow's `fixed-labels` job adds `fixed in <version>` to
every issue closed as completed since the previous release tag. So to answer someone: comment on the issue; to tell them
it's fixed, close it as completed and the next release labels it.


## Alerts and cleanup rules

A cron trigger runs `scheduled()` every 10 minutes (`src/alerts.js`): alerts to the admin's Discord channel (new app
errors, a failing Worker, the free daily allowances at 75%, a morning digest of gallery reports and cleanups) and, at
09:00 UTC, the cleanup rules switched on in the admin dashboard (`src/manage.js`, shared with the dashboard's Data tab).
See the [admin README](../admin/README.md#alerts).

Setup: the **ALERTS_DISCORD_WEBHOOK** repository secret (a Discord channel's webhook URL: Server Settings →
Integrations → Webhooks). The workflow also copies the dashboard's read-only `CLOUDFLARE_ANALYTICS_TOKEN`, the account
id and the database's id into the Worker for the allowance check. Without the webhook, alerts are only kept in
`alert_log` for the dashboard.


## Usage counts

Every request the Worker answers is counted in Workers Analytics Engine (`USAGE` binding, dataset
`roster_control_usage`, `src/usage.js`) for the [admin dashboard](../admin/README.md): its kind (`meta.days`,
`riot.matches`, `share.claim`...), the country and state/region Cloudflare puts on the request, the app's platform and
version from its User-Agent (`RosterControl/<version> (<Platform>; <os>)`; apps up to 1.16 send `RosterControl/1.0` and
count as "1.16 or older"), the status, whether the cache answered, and how long it took. No IP, city or identifier.
Analytics Engine keeps it for 90 days. Counting never fails a request.

## Error reports

- **From the apps** (opt-in): `POST /v1/errors {version, platform, os, type, message, stack, where}` (`src/errors.js`).
  The Worker scrubs folder paths, emails and Riot IDs again, groups the report under a fingerprint of the type and the
  stack's method names (`app_errors`), and counts it per day, version and platform (`app_error_days`, kept 180 days).
  Limited to 20 an hour per IP (hashed). Answers 202.
- **From the Worker itself**: an exception in a request is logged to `worker_errors` / `worker_error_days` by kind, and
  the request answers 503.

Both show on the admin dashboard; nothing is filed on GitHub.
