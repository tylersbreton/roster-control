# Admin dashboard

A private page that shows how Roster Control is used: downloads by platform, where requests come from (country and
state/region, on a live world map), what people do (request kinds), app versions and platforms, how much is stored,
Cloudflare's own numbers, and the errors reported by the apps, the Worker and the GitHub Actions. It lives at
**https://roster-control-admin.pages.dev**, a Cloudflare Pages site behind Cloudflare Access: only the emails in the
`ADMIN_EMAILS` secret can open it, by entering a one-time code Cloudflare emails them.

Everything is read when the page is opened and refreshed while it stays open (the last hour and the map every 10
seconds, the overview every minute, GitHub every 5 minutes, and the Refresh button), so it never needs reloading. Charts
move from the numbers they showed to the new ones, headline numbers count up with the change since the last refresh
beside them, and the map's pulses grow, ripple when more requests come in and fade when a country goes quiet. The ring
around the status dot fills until the next refresh. A new version of the dashboard is picked up on its own (straight
away if the tab is in the background, otherwise with a Reload button), and so is an ended Access session (a Sign in
again button). The App Store numbers come from Apple's daily report, so they say which day they're from.

## Where the numbers come from

| What | Source | How fresh |
|---|---|---|
| Requests, actions, countries and regions, app versions and platforms | The Worker counts every request into Workers Analytics Engine (`roster_control_usage`), read with its SQL API | Live (seconds) |
| Worker requests, errors, CPU time; D1 reads, writes, size | Cloudflare's GraphQL analytics | Live (a minute or two) |
| Stored data: games, timelines, regions, shares, feedback, meta stats days, download snapshots | D1 (`roster-control-meta`), counted | Live |
| The Data tab's lists | D1, a page at a time when asked | Live |
| App error reports, Worker errors | D1 (`app_errors`, `worker_errors` and their per-day tables) | Live |
| Windows downloads and updates | GitHub's releases API (from your browser), with the nightly snapshots from the Worker | Live |
| iPhone and iPad downloads | Apple's daily sales report, recorded each morning | "As of" the newest day Apple published |
| Action runs, bug reports from the app | GitHub's API (from your browser) | Live |

### Staying within Cloudflare's free allowances

On the free plan Cloudflare never bills: when a daily allowance runs out it refuses requests until 00:00 UTC, which
would stop the app too, since the Worker and the dashboard share them. So the dashboard keeps to a small, capped share of
each (`lib/budget.mjs`), counted as it goes and added up across Cloudflare's servers in D1 (`admin_usage`):

| Allowance (free, a day) | The dashboard's cap |
|---|---|
| Analytics Engine queries (10,000) | 7,000 (nothing else reads them) |
| D1 rows read (5,000,000, shared with the app) | 1,000,000 |
| D1 rows written (100,000, shared with the app) | 10,000 |
| Workers requests (100,000, shared with the app) | 15,000 of its own API requests |

- **Paced through the day.** A quarter of each cap can be used at once, the rest only as the UTC day goes on, so an
  afternoon with the page open can't use up the evening's share.
- **Answers are reused.** The live part for 10 seconds, request counts and Cloudflare's analytics for a minute, error
  reports for 5 minutes, downloads for 15 and the database counts for an hour (kept in D1, `admin_cache`, so a new
  server doesn't count everything again). Each is kept up to 10 times longer as the day's share runs down, and the page
  refreshes less often then too.
- **Nothing runs past the share.** A refresh that would go over what may be used by then isn't run: the card keeps its
  last numbers and says "As of …: held". D1 reports the rows each query reads and writes, so the counts are D1's own.
- **Cheap queries.** The database counts read each table once (the games in one pass), and the live part is one query.
- The Health card shows the whole account's use of each allowance today (app and dashboard, from Cloudflare's
  analytics, a few minutes behind) and the dashboard's own against its caps.

If Workers Paid is ever turned on, the caps are far below what it includes, so the dashboard still costs nothing.

### What is (and isn't) kept

- **No personal data.** Each request is counted with its kind (e.g. `riot.matches`), the country and state/region
  Cloudflare puts on it, the app's platform and version (from its User-Agent), the status, whether the cache answered
  it, and how long it took. No IP, no city, no Riot ID, no account, nothing that tells one person from another.
  Analytics Engine keeps the counts for 90 days.
- **Small regions are folded.** A region with fewer than 5 requests in the chosen range shows as the country's
  "Other", so a lone user in a small region can't be picked out.
- **The apps don't track anything.** There is no analytics library and no usage event from the apps; the counts are of
  requests the Worker already answers (meta stats, Riot lookups, share codes...).
- **App error reports are opt-in.** When the app hits an error it asks whether to send a report (or the person chose
  *Always send* / *Never* in Settings). A report has the error type, the message and the stack's method names, with
  folder paths, emails and Riot IDs removed before it leaves the device and again in the Worker; the app version,
  platform and OS. The same error is grouped under one fingerprint and counted per day; days older than 180 are
  deleted.
- **Feedback emails** stay in D1 as before; the Dashboard shows only how many there are, and the Data tab lists them
  (to remove one when someone asks).

## The Data tab

**Data** in the top bar (or `#data` at the end of the address) lists what the Worker's database holds, to find and
remove it: synced copies, share codes, feedback emails, app error reports, Worker errors, Riot games and shared builds
(`lib/manage.mjs`).

- **Finding.** 50 rows a page, newest first (or oldest, largest, most reported...), with a search: an id's start for
  synced copies and share codes, an email or issue number, an error's type or message, a match id or a player's
  `Name#TAG` (which reads every stored game, so it costs more of the day's reads), a build's name, champion or nickname.
  Games can also be narrowed to a region. Encrypted data (synced copies, share codes) shows only its size and dates.
- **Removing.** One row (its Remove button), the rows picked with their boxes, everything matching the search, everything
  older than a number of days, or all of a kind. One row asks once; more than one asks you to type how many, and the
  server removes them only if that's still how many there are (otherwise it says how many there are now). A removal
  that would write more rows than the dashboard may use today is refused, with the advice to remove fewer at a time.
- **What goes with it.** A game's timeline, an error kind's daily counts, a build's reports. The players removed at
  their request (`riot_removed`) aren't listed: removing one would put their Riot ID back into games stored later.
- **The log.** Every removal (and every build deleted from the Reported builds list) is written to `admin_log`: when,
  which admin, what kind, how the rows were picked and how many. Never the rows themselves (no ids, emails or search
  words). The tab shows the last 100.
- **Cleanup rules.** "Remove <kind> older than <days> days" (shared builds can be limited to the ones taken down).
  Four suggested rules come switched off: games older than 2 years, app and Worker error kinds unseen for 90 days,
  builds taken down 90 days ago. Each shows what its next run would remove. The Worker runs the switched-on ones each
  night at 09:00 UTC (`cloud/src/alerts.js`), oldest rows first, writing at most 20,000 rows a night together (what's
  left goes on later nights); each run is logged as "cleanup rule" and summed up in the morning digest.
- Removing a synced copy stops that sync on every device: each finds it gone and turns sync off. Removing a share code
  makes its code stop working; a game is fetched from Riot again the next time someone looks it up.

## The Feedback tab

**Feedback** in the top bar (or `#feedback`) lists what people sent with the app's Send feedback form: the GitHub
issues labelled "from app", open ones first, then closed, the 100 changed most recently (`lib/feedback.mjs`).

- **Reading one.** What the person wrote, the details the app added (diagnostics, the recent log) folded away, every
  comment (yours marked: those are the ones the app shows the sender), and the email they left, if any, with an
  Email button. The email comes from the Worker's database and never goes into the issue.
- **Answering.** Reply, reply and close (as done or not planned), close without a reply, or reopen. A reply is a public
  comment on the issue, posted as you with the `FEEDBACK_GITHUB_TOKEN` (the token the Worker files the issues with; the
  workflow gives the dashboard a copy). The sender's app shows it, the state, and the "fixed in 1.x.y" label the next
  release adds to issues closed as done. Anything done here makes the Worker forget its kept answer for the issue, so
  the app sees it at its next check (at most once a day on its own, or right away with Check now).
- **Saved replies.** Text you reuse ("Thanks, fixed in the next version"): pick one to put it in the reply box, save the
  box's text as one, or delete one. They're kept in the Worker's database (`admin_replies`), so every browser has them.

## One-time setup

You need four things in Cloudflare and three repository secrets. The workflow does the rest.

1. **Turn on Zero Trust** (free for up to 50 users): Cloudflare dashboard → *Zero Trust*. Pick a team name (it becomes
   `<team>.cloudflareaccess.com`, the login page's address) and the *Free* plan. A payment method may be asked for even
   on Free; nothing is charged.
2. **Create the admin token**: *My Profile* → *API Tokens* → *Create Token* → *Create Custom Token*. Name it
   "Roster Control admin dashboard". Permissions (all *Account*):
   - *Cloudflare Pages*: Edit
   - *Access: Apps and Policies*: Edit
   - *Access: Organizations, Identity Providers, and Groups*: Edit
   - *D1*: Read (to attach the database to the site)

   Account resources: your account only. Set an expiry if you like, and a reminder to renew it.
3. **Create the analytics token** the same way: one permission, *Account* → *Account Analytics*: Read. The dashboard
   keeps this one (as a Pages secret) to read Cloudflare's numbers; it can't change anything.
4. **Add the repository secrets** (GitHub → Settings → Secrets and variables → Actions):
   - `CLOUDFLARE_ADMIN_TOKEN`: the token from step 2
   - `CLOUDFLARE_ANALYTICS_TOKEN`: the token from step 3
   - `ADMIN_EMAILS`: the admins' emails, comma-separated (yours first)

   `CLOUDFLARE_ACCOUNT_ID`, `CLOUDFLARE_API_TOKEN` and `FEEDBACK_GITHUB_TOKEN` (the Feedback tab answers with it) are
   already there for the Worker.
5. **Run it**: Actions → *Admin dashboard* → *Run workflow* (it also runs by itself when `admin/` or the Worker's code
   changes on main). It tests, sets up Access, creates the Pages project, deploys, and then checks that the dashboard's
   data can't be fetched without signing in.

Then open https://roster-control-admin.pages.dev, enter your email, and type the code Cloudflare sends.

## Adding or removing an admin

Change `ADMIN_EMAILS` and run the *Admin dashboard* workflow. Someone removed keeps a session for up to 24 hours; to
cut them off at once: Zero Trust → *Access* → *Applications* → "Roster Control admin" → *Revoke existing tokens*.

## Alerts

The Worker checks every 10 minutes (`cloud/src/alerts.js`, a cron trigger in `cloud/wrangler.toml`) and posts to a
Discord channel through a webhook (the `ALERTS_DISCORD_WEBHOOK` repository secret, copied into the Worker on deploy):

- **Right away**, then at most once an hour per kind (what happens in that hour comes with the next one): a kind of
  app error not seen before or 10+ app reports within an hour; 5+ Worker errors within 10 minutes; 75% of a free daily
  allowance used (Workers requests, D1 rows read or written, the whole account), once a day per allowance. The
  allowance check reads Cloudflare's analytics with the dashboard's read-only token (`CLOUDFLARE_ANALYTICS_TOKEN`).
- **Each morning at 14:00 UTC**, a digest: the build gallery's new reports, and what the cleanup rules removed.
- The first run with the webhook posts "Alerts are on". **Send a test alert** on the Data tab asks the Worker for one
  (sent within 10 minutes: the webhook is the Worker's secret, not the dashboard's).
- Alerts carry error kinds and counts (messages are scrubbed when reported), allowance numbers and reported builds'
  names (public in the gallery): nothing about a person. Every alert is kept in `alert_log` (90 days) and listed on the
  Data tab, sent or not.

## How it's protected

- **Cloudflare Access** stands in front of the whole site, previews included: nobody reaches it without a code sent to
  an allowed email.
- **The site checks too.** Every request must carry Access's signed token, which the site verifies itself (signature
  against the team's keys, the application's AUD tag, the issuer and expiry). If Access isn't set up or the token
  doesn't check out, it answers 403: it fails closed.
- **No outside code.** The charts and map are drawn by the page's own scripts (no CDN), under a strict Content Security
  Policy, and nothing is cached.
- **Changes only when asked.** The site reads the app's data; it changes it only when the admin acts (keeping, taking
  down or deleting a reported build, a removal on the Data tab, or a cleanup rule they switched on), from the
  dashboard's own page (a POST from another origin is refused), and every removal is logged (`admin_log`). Its own
  tables are `admin_usage`, `admin_cache`, `admin_log`, `cleanup_rules` and the alerts' `alert_state` and `alert_log`. The analytics token can only read.

## Working on it locally

```sh
cd admin
echo ADMIN_DEV=1 > .dev.vars      # skips Access on localhost only; .dev.vars is ignored by git
npx wrangler pages dev public --d1 DB=roster-control-meta
```

Without the analytics token and a local copy of the database, those cards show their error and the rest still works.
To see the page with made-up numbers (and a banner saying so), open it with `?demo`, e.g.
`http://localhost:8788/?demo`.

Tests: `node --test admin/test/admin.test.mjs`.
