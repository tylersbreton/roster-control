# Admin dashboard

A private page that shows how Roster Control is used: downloads by platform, where requests come from (country and
state/region, on a live world map), what people do (request kinds), app versions and platforms, how much is stored,
Cloudflare's own numbers, and the errors reported by the apps, the Worker and the GitHub Actions. It lives at
**https://roster-control-admin.pages.dev**, a Cloudflare Pages site behind Cloudflare Access: only the emails in the
`ADMIN_EMAILS` secret can open it, by entering a one-time code Cloudflare emails them.

Everything is read when the page is opened and refreshed while it stays open (the overview every 2 minutes, the last
hour and the map every 30 seconds, GitHub every 10 minutes, and the Refresh button). The App Store numbers come from
Apple's daily report, so they say which day they're from.

## Where the numbers come from

| What | Source | How fresh |
|---|---|---|
| Requests, actions, countries and regions, app versions and platforms | The Worker counts every request into Workers Analytics Engine (`roster_control_usage`), read with its SQL API | Live (seconds) |
| Worker requests, errors, CPU time; D1 reads, writes, size | Cloudflare's GraphQL analytics | Live (a minute or two) |
| Stored data: games, timelines, regions, shares, feedback, meta stats days, download snapshots | D1 (`roster-control-meta`), counted | Live |
| App error reports, Worker errors | D1 (`app_errors`, `worker_errors` and their per-day tables) | Live |
| Windows downloads and updates | GitHub's releases API (from your browser), with the nightly snapshots from the Worker | Live |
| iPhone and iPad downloads | Apple's daily sales report, recorded each morning | "As of" the newest day Apple published |
| Action runs, bug reports from the app | GitHub's API (from your browser) | Live |

Workers Analytics Engine writes one data point per request and the dashboard reads it with SQL queries: about 400 an
hour while the page is open and visible (it pauses when the tab is hidden or auto-refresh is off). Both count toward the
account's Analytics Engine limits (see Cloudflare's Workers pricing page for the plan's daily allowance).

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
- **Feedback emails** stay in D1 as before; the dashboard shows only how many there are.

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

   `CLOUDFLARE_ACCOUNT_ID` and `CLOUDFLARE_API_TOKEN` are already there for the Worker.
5. **Run it**: Actions → *Admin dashboard* → *Run workflow* (it also runs by itself when `admin/` or the Worker's code
   changes on main). It tests, sets up Access, creates the Pages project, deploys, and then checks that the dashboard's
   data can't be fetched without signing in.

Then open https://roster-control-admin.pages.dev, enter your email, and type the code Cloudflare sends.

## Adding or removing an admin

Change `ADMIN_EMAILS` and run the *Admin dashboard* workflow. Someone removed keeps a session for up to 24 hours; to
cut them off at once: Zero Trust → *Access* → *Applications* → "Roster Control admin" → *Revoke existing tokens*.

## How it's protected

- **Cloudflare Access** stands in front of the whole site, previews included: nobody reaches it without a code sent to
  an allowed email.
- **The site checks too.** Every request must carry Access's signed token, which the site verifies itself (signature
  against the team's keys, the application's AUD tag, the issuer and expiry). If Access isn't set up or the token
  doesn't check out, it answers 403: it fails closed.
- **No outside code.** The charts and map are drawn by the page's own scripts (no CDN), under a strict Content Security
  Policy, and nothing is cached.
- **Read only.** The site only reads: the D1 queries are `SELECT`s and the analytics token can only read.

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
