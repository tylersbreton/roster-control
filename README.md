# Roster Control: League of Legends roster manager

A free app for Windows, Mac, iPhone and iPad for managing your League of Legends champion pool: drag champions into roster groups, rate
how good you are on each one, save rune pages, item sets, summoner spells and skill orders, record matchups, and get
counter-pick suggestions from your own notes. It also has a **League of Legends randomizer** that rolls a random
champion or a whole team from your roster groups, your friends' rosters or every champion in the game.

**Try the randomizer in your browser:** [League of Legends champion randomizer](https://tylersbreton.github.io/roster-control/randomizer/)

**Website:** [tylersbreton.github.io/roster-control](https://tylersbreton.github.io/roster-control/)

**Mac:** [download for Apple Silicon](https://github.com/tylersbreton/roster-control/releases/latest/download/RosterControl-osx-Portable.zip) (signed and notarized by Apple)

**iPhone and iPad:** [Roster Control on the App Store](https://apps.apple.com/app/id6843056327)

**Uses only public data**: Riot's Data Dragon, Community Dragon and Meraki Analytics, plus OP.GG's daily ranked
stats for the Meta tab, served by the project's own read-only server (see [cloud/](cloud/README.md)). There's nothing
to log into, and it **never changes or automates** the League client or the game. One optional, off-by-default
exception on Windows: *League client integration* lets the Draft page **read** your champ select from the client on
your PC (nothing leaves your PC). Also optional: add your **Riot ID** (no password or Riot login) to see your own games
from Riot's API, fetched through the same server (see [Your games](#features) below).

**In your language:** English (US and UK), Español (España and Latinoamérica), Português (Brasil), Français, Deutsch,
Italiano, Polski, Čeština, Magyar, Română, Ελληνικά, Русский, Türkçe, 한국어, 简体中文, 繁體中文, 日本語 and Tiếng Việt.
Champion, item, rune and ability text comes in the same language from Riot's own translations. The website is
translated too.

## Download

### Windows

1. Get **RosterControl-win-Portable.zip** from the [latest release](https://github.com/tylersbreton/roster-control/releases/latest).
2. Unzip it anywhere you like (e.g. `Documents\Roster Control`) and run **Roster Control.exe**.

Windows 10/11 x64, no install or admin rights needed. Windows SmartScreen may warn about an unsigned app the first
time: *More info → Run anyway*. The first start downloads game data and images (internet needed once).

**Updates are automatic.** Roster Control checks GitHub for a new release at startup and every 4 hours, downloads it in
the background and shows **Restart to update** in the title bar when it's ready (also under *Settings → App updates*).
It never restarts on its own, and your data is untouched by updates.

### Mac

1. Get **[RosterControl-osx-Portable.zip](https://github.com/tylersbreton/roster-control/releases/latest/download/RosterControl-osx-Portable.zip)** from the [latest release](https://github.com/tylersbreton/roster-control/releases/latest).
2. Open it and drag **Roster Control** to your **Applications** folder, then open it from there.

A Mac with Apple Silicon (M1 or later) and macOS 14 or later. It's signed and notarized by Apple, so macOS only asks
once whether to open an app downloaded from the internet. It updates itself like the Windows app (**Restart to update**
in the title bar), and keeps your data in your Mac account's Library (`~/Library/Application Support/RosterControl`).
Everything the Windows app does is there except League client integration, which comes later. Shortcuts use ⌘ instead
of Ctrl (see [Keyboard shortcuts](#keyboard-shortcuts)), and it has a menu bar. To bring your rosters over from
another device, use *Send with a code* or a backup file.

![Roster Control on a Mac](docs/images/mac/rosters.webp)

### iPhone and iPad

<a href="https://apps.apple.com/app/id6843056327"><img src="docs/images/app-store/badge-en.svg" alt="Download on the App Store" height="48"></a>

Free on the [App Store](https://apps.apple.com/app/id6843056327) for iPhone and iPad (iOS 15 or later), with every page
of the Windows app laid out for touch: a tab bar on iPhone, a sidebar on iPad. The App Store keeps it updated. To bring
your roster over, send it from the Windows app with a share code (*Share…* in the roster menu) and scan its QR code with
your iPhone's camera, or send a whole backup the same way. Available everywhere except mainland China.

| Rosters | Champion and builds | Draft helper | Random pick |
|---|---|---|---|
| ![Roster groups on iPhone](docs/images/app-store/en/iphone-1-rosters.webp) | ![A champion's builds on iPhone](docs/images/app-store/en/iphone-2-champion.webp) | ![The draft helper on iPhone](docs/images/app-store/en/iphone-3-draft.webp) | ![Random pick on iPhone](docs/images/app-store/en/iphone-6-random.webp) |

![Roster Control on iPad: a champion's rune page with the sidebar](docs/images/app-store/en/ipad-2-champion.webp)

### Windows screenshots

![Rosters](docs/images/01b-rosters-1920x1080.png)

| Ability calculator | Items and gold efficiency |
|---|---|
| ![](docs/images/37-ability-calculator.png) | ![](docs/images/38-items.png) |

| Items as a table, sorted by any stat | Tier lists |
|---|---|
| ![](docs/images/38b-items-table.png) | ![](docs/images/66-tier-lists.png) |

| Item set stats by level | Two builds compared, stat by stat |
|---|---|
| ![](docs/images/88-build-stats.png) | ![](docs/images/89-compare-item-stats.png) |

| Lane matchup: two champions side by side | Next patch: what the test server changes |
|---|---|
| ![](docs/images/71b-matchup-compare.png) | ![](docs/images/91-next-patch.png) |

| Counter plan: your answers to each enemy, per role | Draft: your plan when your lane opponent locks in |
|---|---|
| ![](docs/images/72-counter-plan.png) | ![](docs/images/72b-draft-plan.png) |

| Patch review: what the patch changed, yours first | Champion stats: who rose and fell this patch (sample stats) |
|---|---|
| ![](docs/images/17a-patch-review-champions.png) | ![](docs/images/46b-champion-stats-movers.png) |

| Best next item and swaps | Power curve |
|---|---|
| ![](docs/images/41-item-choices.png) | ![](docs/images/42-power-curve.png) |

| Runes | Champion stats |
|---|---|
| ![](docs/images/45-runes.png) | ![](docs/images/46-champion-stats.png) |

| Build warnings | Compare with power curves |
|---|---|
| ![](docs/images/44-build-warnings.png) | ![](docs/images/43-compare-curve.png) |

| Random pick | Team roll |
|---|---|
| ![](docs/images/47-random-pick.png) | ![](docs/images/48-team-roll.png) |

| Compare | Quick look: your lane opponent |
|---|---|
| ![](docs/images/15-compare.png) | ![](docs/images/49-quick-look-enemy.png) |

| Meta tab: OP.GG win rate over 30 days and every lane matchup (sample history) |
|---|
| ![](docs/images/51-champion-meta.png) |

| Draft: your best pick at each step of champ select (sample stats) | Draft following the League client: picks for a teammate (Windows) |
|---|---|
| ![](docs/images/54-draft.png) | ![](docs/images/54-draft-league-client.png) |

| Match history: your own games from your Riot ID, each with its scoreboard and timeline | Your record on a champion: the Rift and ARAM apart, and against each opponent |
|---|---|
| ![](docs/images/62-games.png) | ![](docs/images/60-champion-your-games.png) |

| Notifications: post-game summaries, rank changes and app notices | Rank: your LP over time |
|---|---|
| ![](docs/images/63-notifications.png) | ![](docs/images/64-rank.png) |

| Insights: form, champions, when you play, roles and matchups | A champion's Builds tab: what you actually built, saved in one click |
|---|---|
| ![](docs/images/65-insights.png) | ![](docs/images/66-builds-from-your-games.png) |

| Pool check: who your role group has no answer to (sample stats) | Counter picks filled in with OP.GG win rates |
|---|---|
| ![](docs/images/53-pool-check.png) | ![](docs/images/52-counter-picks-opgg.png) |

| Counter picks: win rate against your enemies as bars (sample stats) | A tier list shared as an image |
|---|---|
| ![](docs/images/52b-counter-picks-chart.png) | ![](docs/images/66b-tier-list-image.png) |

| Rune page | Item set |
|---|---|
| ![](docs/images/03-champion-runes.png) | ![](docs/images/04-champion-items.png) |

| Spells & skill order | Counter picks & suggested bans |
|---|---|
| ![](docs/images/05-champion-spells-skills.png) | ![](docs/images/08-counter-picks.png) |

| Notes with checklists | Quick look (always on top) |
|---|---|
| ![](docs/images/07b-notes-formatted.png) | ![](docs/images/35-quick-look.png) |

| Matchups per role | Item build path |
|---|---|
| ![](docs/images/06b-matchups-role-top.png) | ![](docs/images/04c-item-tooltip-build-path.png) |

| Light theme | Light theme: a champion |
|---|---|
| ![](docs/images/40-light-rosters.png) | ![](docs/images/40-light-champion.png) |

| Sharing a roster with a code | Adding a shared roster |
|---|---|
| ![](docs/images/55-share-code.png) | ![](docs/images/39-import-roster.png) |

| Build gallery: builds people chose to share | Sync between devices: your devices, end-to-end encrypted |
|---|---|
| ![](docs/images/94-build-gallery.png) | ![](docs/images/97b-sync-devices.png) |

| In Korean | In Japanese: the Meta tab |
|---|---|
| ![](docs/images/lang-ko-KR-rosters.png) | ![](docs/images/lang-ja-JP-champion.png) |

## League of Legends randomizer

Can't decide what to play, or want a challenge? **Random pick** (Ctrl+8) is a random champion picker built into the
app:

- **Roll from your own pool or from every champion.** Tick one or more roster groups (Top, Jungle, your ARAM roster…)
  to roll only champions you've placed there, or switch to *All champions* to roll from the whole champion list.
- **Equal chances or weighted.** Every champion is equally likely by default; tick *Favour my Mains and higher stars*
  to make your best champions come up more often.
- **A spinning reel** of portraits slows down and lands on the pick, shown with its splash art, the groups it's in
  and its chance. Turn animations off with *Reduce motion*.
- **Straight to the build.** Open the champion page or quick look from the result, with the default build for that
  group's role. Press **R** to roll again; your last 12 picks stay below.
- **Roll a team.** Switch to *Team* for one champion per role, never the same one twice: from every champion who
  usually plays each role, or **with friends** — add their shared roster files and each player is dealt a random role
  and gets a champion from their own group for it (or any champion for that role if they have none). Roll any seat
  again and keep the rest.
- **Share it.** *Copy image* puts the pick or the team on the clipboard as a picture for Discord; the download button
  saves it as a PNG.

No download needed to try it: the [online LoL randomizer](https://tylersbreton.github.io/roster-control/randomizer/)
rolls a random champion or team in your browser, filtered by role, class and the champions you own.

![League of Legends randomizer: Random pick rolling a champion](docs/images/47-random-pick.png)

![League of Legends randomizer: a random team, one champion per role](docs/images/48-team-roll.png)

## Features

- **Rosters** — groups shown as columns (one per role by default: Top, Jungle, Middle, Bottom, Support). Drag champions
  from the pool into a group; drag cards to reorder or to move them to another group (hold **Ctrl** to copy); drag a
  card back onto the pool to remove it. Or right-click: *Add to …* on a pool champion, *Move to / Copy to* on a card.
  Add, rename, recolour, re-role, sort, reorder and delete groups. A **Compact** toggle fits more cards per column.
- **Win rates on the board** — cards in a group with a role show the champion's OP.GG Emerald+ win rate in that role
  (click it for the Meta tab; *Win rates* in the toolbar hides them), and a role group's ⋯ menu can sort it by win rate.
- **Pool check** — *Check pool…* in a role group's ⋯ menu lists the champions commonly played in that role that none
  of your Mains and Secondaries beat (by your matchup notes, else OP.GG's win rates), most picked first, each with your
  closest answer and who beats it.
- **Several rosters** — separate rosters for Solo/Duo, Flex, Clash or ARAM: click the roster name to switch, create
  (one group per role, empty, or a copy), rename or delete. Builds, matchups and notes are shared by every roster.
- **Multi-select** — Ctrl+click / Shift+click cards (Ctrl+A for all), then move, copy, rate, prioritise or remove them
  together from the selection bar; dragging a selected card moves the whole selection.
- **Pool sorting** — A–Z, newest first or by class; **Hide rostered** shows only champions not yet in a group.
- **Save as image** — the whole roster board as a PNG to share.
- **Share a roster** — *Share…* in the roster menu: groups and champions, optionally proficiency/priority and the builds
  of those champions (notes are never included), as a **share code** or a `.rcroster` file. *Get a code* shows a code
  like `K7QM-4XPA` and a QR code; on the other computer or phone, *Enter a share code…* (or scan the QR code with an
  iPhone's camera) adds it. A code works **once, for 30 minutes**, and what it carries is encrypted on your device with
  the code as the key: the server never sees the code or anything it can read. *Import roster from file…* opens a
  file. Either way it's previewed, then added as a new roster or merged into the current one (groups matched by name or
  role; imported builds are added next to yours and identical ones skipped, nothing is replaced).
- **Move everything to another device** — *Settings → Backup → Send with a code…* sends a full backup the same way;
  entering the code on the other device asks before replacing its data (a safety backup is saved first).
- **Card preview** — hover a roster card to see the build that opens first for that group's role (runes, core items,
  spells).
- **Edge scrolling** — while dragging, the board and columns scroll near and past their edges, faster the further out.
- **Proficiency & priority per placement** — 1–5 stars and Main / Secondary / Pocket / Learning, separately for each
  group (great Pantheon support, weak Pantheon top). Hover a card and press **1–5** to rate it (0 clears); click the
  priority label to change it.
- **Quick look** — a small always-on-top window with one champion's build (runes, items, spells, skill order) and a
  switcher for your builds, for a glance during champ select. Open it from anywhere with **Ctrl+Shift+Space**
  (changeable or off in *Settings → Quick look*), from a champion's page, a roster card's right-click menu or Ctrl+K.
  You pick the champion yourself; nothing is read from the League client. Its **Enemy** tab shows your lane
  opponent's cooldowns at a level you choose (ranks follow a typical skill order for the ability they max first), their
  ability ranges and base stats next to yours, and your matchup notes against them.
- **Meta** — a tab on each champion with OP.GG's Emerald+ ranked numbers for each role it's played in: the win rate
  (or the pick or ban rate)
  over the last 30 days (with games played and the change since the earliest day shown; the chart zooms in on changes
  of tenths of a point), and the champion's win rate against
  **every lane opponent** OP.GG has data for, split into *strong against* and *countered by*, sorted by win rate or
  games, with a search box. Click an opponent to chart that head-to-head win rate over the days next to the overall
  one. OP.GG only publishes stats for a champion's main roles; for champions whose main roles leave over 5% of their
  games unaccounted for (Brand: support 58% + mid 15%), the other roles are shown too, marked **estimate**: their win
  rate and matchups come from the champion's games against the opponents OP.GG lists for that role. The numbers are
  collected every night at midnight Eastern; each day is downloaded once and kept for 45 days (**Re-download** on the
  tab, or *Settings → Clear OP.GG stats*, fetches them again); the tab warns if the newest day is more than two days
  old. Data from OP.GG, with a link to the champion's page there.
- **Abilities** — a tab on each champion with cooldown, cost and range (Data Dragon) and damage, shields and heals per
  rank with their ratios, read from the current patch's game files (Community Dragon). Hovering an ability in the
  skill order shows the same numbers.
- **Ability calculator** — on the Abilities tab, pick a build and a level and tick the items to count: your stats at
  that level (base stats grow along the game's per-level curve; item stats and stat shards added, adaptive force
  resolved) and each ability's actual numbers for the rank the build's skill order reaches, with cooldowns after
  ability haste. The build's keystone and runes with formulas in the game files (Electrocute, Comet, Aery, Grasp,
  Fleet Footwork…) are calculated too; ones without (e.g. Conqueror) say so. Item passives aren't counted, and damage
  is before the target's resistances.
- **Best next item and swaps** — under the calculator, pick a number to rank by (an ability's damage or cooldown, a
  keystone's damage, health, effective health against physical or magic damage, auto-attack DPS…) and see the finished
  items that add the most to it at your level, with the gain per 1,000 gold. The ⇄ button under a counted item ranks
  the items that could replace it instead. Click any item to see every stat and ability number it changes.
- **Power curve** — any of those numbers from level 1 to 18 as a chart: base stats grow, ranks follow the skill order
  and each item counts from the level you finish it (a starting guess spreads the core items over levels 6–17; adjust
  each with ‹ ›, saved per build). On **Compare**, both builds' curves share one chart (stats for two champions, ability
  numbers too for two builds of one champion).
  **Tear items** (Archangel's Staff, Manamune, Winter's Approach, Whispering Circlet) count their stacked mana as it
  grows and then the item they become (Seraph's Embrace, Muramana, Fimbulwinter, Diadem of Songs): an estimate of about
  6 levels after the Tear, shown under the item on the curve's timeline and changeable per build. Their tooltips show
  the upgraded item's full description, since it can't be bought.
- **Build warnings** — the build editor flags likely mistakes: two pairs of boots, items whose unique passives don't
  stack (two Lifeline or Spellblade items), duplicate legendaries, more than six core items, no boots, items from
  another map, Smite / jungle companion / support item in the wrong role, an unfinished rune page and gaps in the skill
  order. Each can be ignored for that build (and shown again).
- **Items** — every shop item with **gold efficiency** (stats valued by the cheapest basic item that gives only that
  stat, from the current patch), filters by stat, tier and map, sorting, and the **builds of yours that use each
  item** (click one to open it). Search item names with Ctrl+K too.
  **Sort and filter by any stat**: a table with a column per stat (pick the columns, click a header to sort), the amount
  on each tile, an optional minimum per stat (at least 80 AP), *Per 1,000 gold* for the cheapest sources of a stat,
  filters for what passives do (on-hit, shield, heal, slow, Spellblade, Grievous Wounds…) and *Changed this patch*.
  Items sold only in Arena, ARAM events and other special modes stay hidden unless you turn on *Special-mode items*.
- **Builds** — any number per champion (e.g. *Standard*, *vs AP*), each with:
  - a **Stats** tab: the blocks you check added up, as base stats at every level from 1 to 18 (with the champion's
    own, or the items alone) and one list of everything else the items give, with every passive and active. *Compare*
    shows two builds' differences stat by stat, level by level, and the gold between them.
  - a **rune page** laid out like the client: path icons, keystones, grayscale unselected runes, coloured selection rings,
    the client's rune-tree artwork, stat shards and full descriptions on hover. Selection rules match the client
    (two secondary runes from different rows; a third replaces the oldest).
  - an **item set** like the client's editor: named blocks, drag items in from a shop grouped by tier (Starter, Boots,
    Basic, Epic, Legendary…), stat filters, Summoner's Rift / ARAM toggle, search with nicknames (`ie`, `bork`, `dcap`),
    gold totals and full item tooltips with the **build path** (recipe tree with component costs, combine cost) and
    what each item **builds into**. Items removed in a later patch are flagged in red. The **core** block also shows
    its combined stats (AD, AP, ability haste, health…), added up from the items' descriptions.
  - **summoner spells** (D/F slots) and an 18-level **skill order** grid with the champion's ability icons, rank limits,
    a "max order" summary and one-click fill (R at 6/11/16).
  - notes and a role tag.
  - **copy to another champion** (runes, items, spells and notes; the skill order is champion-specific).
  - **share codes** — *Copy share code* puts a short `RC1:…` code on the clipboard to paste in Discord or anywhere;
    a friend copies it (the whole message is fine) and clicks *Paste build code* on the Builds tab or in Ctrl+K.
  - **copy as League item set** — puts the build's items on the clipboard in the League client's item set format;
    import it in the client (Collection → Items → item sets) and the build shows in the in-game shop. Clipboard only:
    nothing talks to the client.
  - a **default build per role** (★): opening the champion from that role's group selects it first.
  - drag builds in the list to **reorder** them.
- **Lane matchup** — pick your lane opponent to see their abilities (cooldown at every rank, cost and range) and base
  stats at any level with their growth; add your champion to see the two side by side, with a bar on each stat growing
  towards whoever is ahead, each ultimate at 6, 11 and 16, and your matchup notes. The quick look's *Enemy* tab shows the
  same overview.
- **Counter plan** — when they play a champion, the champions you answer with: for each role, every champion is
  listed A–Z; open one to add your answers, first choice first, each with a note and OP.GG's win rate for the pair
  (reorder, remove with Undo, or open the two in *Lane matchup*). Suggestions from OP.GG (100+ games, winning records
  only, your roster's champions for the role first) add with one click. *Planned only* hides the rest. In *Draft*, your
  plan for the lane opponent shows above the suggestions (banned or taken answers faded), its picks are tagged
  *Plan #1*, and *Edit plan* opens the page on that enemy. Separate from matchup notes; in backups and sync.
- **Matchups** — *Good against* / *Weak against* lists per champion with a note per matchup (drag champions in, flip,
  reorder). A matchup applies to **all roles or one role** (Pantheon vs Darius can differ top vs support); a
  role-specific matchup overrides the all-roles one for that role. Matchups recorded on the other champion are shown
  too ("noted from the other side").
- **Counter Picks** — pick up to five enemies; each roster placement (all groups or one) is ranked by the matchups that
  apply to its group's role, including inverse ones, with proficiency and priority as tie-breakers. Matchups you
  haven't noted use OP.GG's Emerald+ win rate in that role (52% or more is good, 48% or less is weak; your notes always
  win), and *Include champions outside this roster* adds OP.GG's 10 best other picks against the enemies.
- **Suggested bans** — the champions that counter the most of your champions in scope, by your notes and OP.GG's win
  rates against champions commonly played in each role (Mains weigh most; champions you have answers to rank lower),
  with the reasons and notes on hover.
- **Draft** — champ select in draft order (Ctrl+9): choose your side, pick number and role group, then click the bans
  and picks in as they happen. Before your lane opponent is picked, your champions are ranked by expected OP.GG win rate
  against everyone who could still play your lane (weighted by pick rate, banned and picked champions removed) less a
  penalty for likely counters; once it's picked, by your note or the head-to-head win rate. Enemy roles are guessed
  (click to set), stars and priority break near ties, up to 3 better picks from outside your pool are shown, bans are
  suggested for your pool, and it warns when your team is all physical or all magic damage.
- **League client sync (Windows, off by default)** — turn on *Settings → League client integration* (the first launch
  asks) and the Draft page follows your champ select by itself: picks, bans, your team's roles from the client,
  teammates' hovered champions (faded), and pick order, role and champion swaps. When a champ select starts, the Draft
  page asks whether to follow it (other pages show a notice with *Open Draft*). Click a teammate for the best picks for
  their role from every champion; click yourself to go back to your pool (or every champion, if you have no group for
  the role the client gave you). Only Summoner's Rift drafts count (ranked, normal draft, Clash, tournament draft);
  ARAM, arcade modes and Arena are ignored. It only **reads** the client's champ select on 127.0.0.1 (the same local API
  the client uses), never clicks, hovers or locks in anything, and sends nothing anywhere. Turning the setting off stops
  it completely: nothing looks for the client or connects to it. The code is in
  `src/RosterControl.LeagueClient`, which only the Windows app includes.
- **Your games (Riot ID, optional)** — add your Riot ID and region in *Settings → Riot account* (no password or Riot
  login) and **Match history** (under *My history* in the sidebar) lists your recent ranked solo/duo, ranked flex,
  normal draft and ARAM games: result, champion, KDA, CS, items, runes and lane opponent, a summary (record, average
  KDA, most played) and filters by queue, role and champion. Click a game for its full scoreboard and its **timeline**,
  fetched only then (and kept): your CS and gold against your lane opponent at 10 and 15 minutes, your gold lead minute
  by minute, your skill order and your items in the order you bought them. The rest of the app uses them too: a champion's
  page shows your Summoner's Rift and ARAM games apart (ARAM never counts toward Rift stats) and your mastery, roster
  cards show your games on each champion in that role, Matchups, Counter Picks and Draft show your record against the
  enemies, and Rosters suggests champions you play or have high mastery on that aren't in the roster. Games refresh at
  start, with *Refresh*, and (Windows, with League client integration on) a few minutes after a game ends. The newest
  50 games per queue come first; later refreshes fetch everything since, in pages. The app never holds the Riot API
  key: it asks the project's server (`/v1/riot/*` in [cloud/](cloud/README.md#riot-match-history)), which stores each
  game once for every player who was in it and never records who asked. Games are also kept on your device
  (`cache/riot/`), and *Remove* in Settings deletes them.
- **Rank** — the other *My history* page: your current Solo/Duo or Flex rank and season record, and your LP charted over
  time with every change listed. Riot only gives the current rank, so the app saves it each time it checks (on the
  device); the history starts when you connect. Each change says how many ranked games it covers (from the season's
  wins and losses): games played while the app wasn't running show up as one change, "+48 LP · over 3 games". Each of
  those games gets an estimated share (your typical gain and loss, adjusted to add up to the change), shown in italics
  with * under the change, as a dashed stretch on the chart, and on the game in Match history; a game the app checked
  right after shows its exact LP.
- **Notifications** — the bell in the title bar keeps, on your device, a post-game summary for each new game (*Victory as
  Ahri, 8/2/10, your 4th win against Zed. 3 wins in a row.*: the fact is the most interesting of a streak, the first win
  against that opponent in a while, a personal best on the champion or the record against them), promotions and
  demotions, a new patch, an app update ready, and Riot refreshes that failed. After time away, games from the last 24
  hours get a summary each and older ones one line. Click one to open its game, Rank, or the update.
- **Insights** — the third *My history* page, a chart and a one-line takeaway each: your form (win rate over your last
  20 games, games a week), your champions (record, KDA, CS a minute), when you play (weekday, time of day, game of a
  sitting) and your roles and lane opponents (click one for your matchup notes). Pick Summoner's Rift, a queue or ARAM.
  Anything with fewer than 3 games is drawn faded and never quoted. Narrow it to one role with the role chips.
  **Played with** lists the players on your team in two or more of the games, with your record together (Riot doesn't
  say who queued with you, so repeat matches count too); click one for those games in Match history.
- **Goals** — on the Rank page: a rank to reach (optionally by a date, with the games to go at your recent win rate), a
  stat (CS or vision a minute, KDA, deaths, kill participation, damage share) or a win rate over your last N games
  (optionally one champion, role or queue), or a playing habit (at most N games a day, or stop after N losses in a
  row). Each shows its progress and a chart; a broken habit gets one notification a day. Kept on the device.
- **Calendar** — the top of Match history: a square a day, green for winning days and red for losing ones, stronger
  for more games; click a day to list its games.
- **Your builds from your games** — a champion's Builds tab lists the builds you actually played (finished items,
  keystone and secondary tree) with your record; *Save as build* turns one into a build with its full rune page,
  items and spells.
- **Sidebar groups** — *Prepare* (Rosters, Counter Picks, Draft, Random pick), *My history* (Match history, Rank: every
  page about your own games goes here) and *Library* (Champions, Items, Runes, Champion stats). The More menu on iPhone
  uses the same groups.
- **Champions library** — every champion with roster/build/matchup badges; filter by role, class, your tags; sort A–Z,
  newest, by class, or by OP.GG's win, pick or ban rate (in the role you filter by, else each champion's main role).
- **Runes** — every rune and stat shard by path and slot, with its description, its formulas from the game files
  (e.g. *70–240 by level (+5% AP) (+10% bonus AD)*) and the builds of yours that use it (Ctrl+6, or search a rune in Ctrl+K).
- **Champion stats** — every champion's base stats at a level you pick (1–18): health, mana, AD, attack speed, armor,
  magic resist, move speed, range and growth per level, and OP.GG's win, pick and ban rates (in the role you filter by,
  else the champion's main role). Sort by any column; the top tenth of each column is green and your roster's champions
  are marked; filter by role, class, melee/ranged or your roster (Ctrl+7). *Movers* shows the champions that rose and
  fell most this patch by win or pick rate, each with a small trend line.
- **Random pick** — tick one or more groups (from any roster) or pick from every champion, then roll: a reel of
  portraits spins and lands on a champion, shown with its splash art, the groups it's in and its chance. Equal chances,
  or favour your Mains and higher stars. Or roll a **team**, one champion per role, from every champion or with
  friends' shared rosters. Copy or save the result as an image. Open the champion or its quick look from the result
  (Ctrl+8; R rolls again).
- **Tier lists** — as many as you like (one per role, or for fun): drag champions into S, A, B, C and D, rename and
  recolour tiers, add or remove them, and save or share the list as an image. A champion's page shows its tier.
- **Export to CSV** — *Export CSV* on the Champion stats and Items pages saves the table as shown (filters, sort,
  level); the roster menu exports every roster's placements or every matchup. UTF-8 files that open in Excel and
  Google Sheets.
- **Patch review** — builds whose items changed or were removed (or whose runes no longer exist) since they were saved
  are listed after a patch, with a banner on Rosters; open each one or mark it reviewed (with Undo). It also lists
  what the newest patch changed, from the game files: every champion's base stats, cooldowns, costs and ability numbers
  before → after, tagged buff, nerf or adjusted (your rostered champions first, with OP.GG's rates before and after),
  and the items, runes and summoner spells, with removed words struck and new ones highlighted.
- **Next patch** — what the test server (PBE) changes against live, the same way: champions A–Z, items, runes, spells,
  and your builds that use something changed. A dot on *Next patch* means a new test build changed something.
- **Compare** — two champions (or two builds of one) side by side: runes, items, spells, skill order, roster
  placements, matchups and a head-to-head from your notes. From a champion's page or Ctrl+K.
- **Notes & tags** per champion. Champion, build and matchup notes support light formatting: `- bullets`,
  `[ ] checkboxes` (tick them without editing) and `**bold**`; Enter continues a list and **Ctrl+B** toggles bold.
- **Full screen** — F11 or the ⤢ caption button; leave with **Esc**, **F11** or *Exit full screen* in the title bar
  (or hover the top edge for the window's own controls).
- **Narrow windows** — the window goes down to 420 × 520, to sit beside the game. Below 1100 pixels wide the sidebar
  becomes a row of icons; below 600 the tabs move to the bottom, columns stack and side panels open from the bottom.
- **Build gallery** — publish a build from its menu on a champion's *Builds* tab (short description, optional
  nickname; your notes stay private), browse everyone's by champion, role and patch (most copied or newest), and
  *Copy to my builds*. Copies follow their author: when they update a build, its card says what changed and *Update*
  brings it in (or keeps yours and adds the update as a new build). Builds can be reported for review.
  Each Monday, *New for your rosters* at the top of the gallery shows the week's most-copied new builds for
  champions in your rosters (picked on your device, so your rosters aren't sent); hide it with × or in *Settings*.
- **Sync between devices** — rosters, builds, matchups, notes and tier lists stay the same on your PC, Mac, iPhone,
  iPad and Android. *Settings → Sync between devices*, then *Add a device* with a one-time code or QR; no account.
  A device that already has data joins with *Join and merge* (rosters with the same name become one) or *Replace*.
  Changes sync item by item a few seconds after you make them, encrypted on the device so the server can't read
  them. Settings lists your devices to rename or remove (the others switch to a new key by themselves).
- **Backup** — export/import all data as JSON; an automatic backup is written daily (last 10 kept).
- **Quick search** — **Ctrl+K** (or the search box in the title bar) finds champions (with the groups they're in),
  pages and actions; recently opened champions come first. From three letters it also searches the text of your
  champion, build and matchup notes and jumps to the note.
- **Undo** — deleting a build, group, item block, placement or matchup shows an *Undo* toast (also **Ctrl+Z**).
- **Step through a list** — a champion opened from a group, the pool or the library shows *‹ 2 / 5 ›* in its header;
  **Ctrl+←/→** moves to the previous / next champion.
- **Remembers where you were** — filters, searches, the last champion tab, editor tab, matchup role, shop filters and
  window zoom are kept between sessions, as are the window's size, position, maximised state and the sidebar. If the
  monitor it was on is gone, the window opens centred on the main screen. **Enter** in a search box opens or adds the
  first result.
- **Zoom** — 80–150 % (**Ctrl+=**, **Ctrl+-**, **Ctrl+0** or *Settings → Display*).
- **Pick up where you left off** — optionally reopen the last page and champion at startup (*Settings → Display*;
  off by default, so the app starts on Rosters).
- **What's new** after each update (from [CHANGELOG.md](CHANGELOG.md), translated in
  [src/RosterControl.UI/Strings/Changelog](src/RosterControl.UI/Strings/Changelog); also under *Settings → About*).
- **Languages** — the app starts in your device's language when it's one of the twenty above (else US English);
  *Settings → Display → Language* changes it. Champion, item, rune and ability names and descriptions switch with it
  (Riot's Data Dragon and Community Dragon in that language), while searching by English names and nicknames keeps
  working. On iPhone and iPad, iOS's own *Settings → Roster Control → Language* works too.
- **Saved ✓** in the title bar after each change; **Reduce motion** in *Settings → Display* (no animations or glow).
- **Light or dark** — *Settings → Display*: Dark (default), Light or Match Windows, and an accent colour (six presets
  or any colour). The rune page keeps the client's dark art in both.
- **Troubleshooting** — *Copy diagnostic info* (Windows user name hidden) and *Open logs folder* in Settings.
- **Send feedback** — *Send feedback…* in Settings reports a bug or suggests an idea: it becomes an issue on this
  repository (labelled *from app*), with the app version, device and language. Optionally it attaches the app's recent
  log (home folder and user name removed) and an email address for a reply, which is kept private on the server and
  never shown on GitHub (see [cloud/README.md](cloud/README.md#feedback)). *Your feedback* below it shows each
  report's status (open, done, fixed in which version) and the developer's replies, checked once a day.
- **Error reports, only if you agree** — when something goes wrong, the app offers to send a report (the error, where
  it happened, the app version and the kind of device; folders, email addresses and Riot IDs taken out, nothing about
  who sent it). *Ask each time*, *Always send* or *Never send* in *Settings → Error reports*.
- **Tips (iPhone and iPad)** — *Support development* in Settings offers a $2.99, $4.99 or $9.99 tip through the App
  Store (Apple's rules don't allow other ways of paying in the app; Windows links to GitHub Sponsors). Tips unlock
  nothing. They're defined in [store/ios/tips.json](store/ios/tips.json) and created by `tools/mac-ios.sh listing`.
- **Privacy** — no accounts, ads, analytics or tracking: your rosters, builds and notes stay on your device unless
  you turn on sync, and then they're encrypted first. The
  [privacy policy](https://tylersbreton.github.io/roster-control/privacy/) lists what the app downloads and what Riot
  ID lookups, Send feedback, share codes, sync and the build gallery send; see also the
  [Terms of Service](https://tylersbreton.github.io/roster-control/terms/).

### Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+K / Ctrl+P | Quick search |
| Ctrl+1 … Ctrl+9 | Rosters · Champions · Counter Picks · Settings · Items · Runes · Champion stats · Random pick · Draft |
| Alt+← | Back |
| Ctrl+Z | Undo the last removal |
| Ctrl+= / Ctrl+- / Ctrl+0 | Zoom in / out / reset |
| F11, Esc | Full screen, leave full screen |
| Ctrl+N | New group (Rosters) or new build (champion page) |
| 1–5, 0, Delete | Rate, clear or remove the hovered roster card |
| Ctrl+Tab | Next tab on a champion page |
| Ctrl+← / Ctrl+→ | Previous / next champion in the list it was opened from |
| Ctrl+B, Enter, Esc (in notes) | Bold, continue a list, finish editing |
| Ctrl+click, Shift+click, Ctrl+A | Select roster cards (then 0–5 rates, Delete removes, Esc clears) |
| Ctrl+Shift+Space (from any app) | Show or hide quick look (changeable in Settings) |

**On a Mac**, ⌘ takes Ctrl's place (⌘K, ⌘1 … ⌘9, ⌘Z, ⌘click…), except ⌃Tab for the next tab. Back is ⌘[, full
screen ⌃⌘F, hold ⌥ while dropping to copy, and quick look from any app is ⇧⌘Space. The menu bar has the same commands,
with *Settings…* on ⌘,.

## Data storage

Everything is local to each copy of the app, in the `data` folder **of the folder you unzipped** (next to
`Roster Control.exe`). Updates replace only the app files in `current\`, never `data\`:

| Path | Content |
|---|---|
| `data\roster.db` | SQLite database (groups, placements, builds, matchups, notes, preferences; your notifications and LP history are preferences) |
| `data\backups\` | Automatic daily backups, safety backups taken before an import, and `before-upgrade-*.db` copies of the database taken before an update changes its format (last 5 kept) |
| `data\cache\` | Downloaded game data and images, and your games from Riot in `riot\` (safe to delete; re-downloaded). *Settings* shows its size and can clear the images. |
| `data\logs\` | Daily rolling logs (10 days) |

If the application folder isn't writable (e.g. under Program Files), `%LOCALAPPDATA%\RosterControl` is used instead.
On a Mac the data folder is `~/Library/Application Support/RosterControl` (an app inside a signed bundle must not
change it, and updates replace the whole app). `RosterControl.exe --data <folder>` stores data elsewhere. Copy the `data` folder (with the app closed) to move your
rosters, or use **Settings → Export**.

### Updates and your data

Updates never touch `data\`. When a new version changes the database format, it upgrades your existing data in place
on first start (nothing is re-entered or lost) and first saves the previous database as
`data\backups\before-upgrade-<date>.db`. To go back to an older version, close the app and copy that file over
`data\roster.db`. Backups exported by any version can be imported by any later version, and an older copy of the app
warns if it opens data written by a newer one.

Every release is tested against databases and backups from each earlier release (`tests/RosterControl.Tests/UpgradeTests.cs`);
a new database migration fails the tests until it's added there.

### Caching and patches

Everything that can be cached is, but champions are occasionally added and items change most patches, so:

| Data | Policy |
|---|---|
| Patch list (`versions.json`) | The app opens instantly from the newest cached patch, then checks online in the background (8 s timeout) and every 2 hours while running (every 10 minutes after an offline start). The first run downloads everything. A new patch shows an **Update** button in the title bar — it's never applied mid-edit. |
| Champions, items, runes, spells (per patch) | Immutable per patch → cached forever; a new patch is a new download. The newest 3 patches are kept, older ones pruned. |
| Portraits, item and spell icons | URLs include the patch → cached per patch, pruned with it. |
| Splash art, rune/shard/role icons (unversioned) | Re-validated after 7 days with ETag / If-Modified-Since (304 = keep); the cached copy is shown meanwhile. |
| Stat shards (Community Dragon) | Re-downloaded whenever the patch changes, otherwise daily. |
| Champion positions and AD growth (Meraki) | Weekly, or sooner when a champion is missing (a new release; retried every 12 h until Meraki has it). AD per level is used where Data Dragon reports 0 (every champion since 16.22); the calculator uses the champion's game file instead. |
| Ability numbers (Community Dragon game files) | Downloaded per champion when first shown, cached per patch; Community Dragon's patch is re-checked every 6 hours, so numbers update once it has the new patch. |
| Rune numbers (Community Dragon `perks.cdtb.bin.json`) | Downloaded once per patch when the calculator first needs them, cached like ability numbers. |
| OP.GG stats (Meta tab) | Collected nightly into the project's Cloudflare database. The app checks the list of days at most hourly, downloads only days it doesn't have (up to the last 30) or that were collected again, and keeps them in `data\cache\meta` for 45 days. Offline, the saved days are shown. *Re-download* (Meta tab) or *Clear OP.GG stats* (Settings) deletes them. |

New champions get a **NEW** badge. Builds saved on an older patch say so in the build list, and the item editor marks
items whose cost, stats or recipe changed since (and items removed from the game). Editing a build saves it on the
current patch, which marks it as reviewed.

## Development

Prerequisites: .NET SDK 10.0.100+, Windows. (Python 3 only to regenerate icons.)

```powershell
dotnet build RosterControl.sln
dotnet run --project src/RosterControl.Desktop                 # data goes to src\RosterControl.Desktop\bin\...\data
dotnet test tests/RosterControl.Tests                          # rules, parsers, repository, backup (offline)
node tools/ui-tests.mjs                                       # headless UI + screenshots, several processes at once (under a minute)
dotnet test tests/RosterControl.UITests                        # the same in one process (needs internet on first run)
dotnet tool restore; dotnet ef migrations add <Name> --project src/RosterControl.Data --startup-project src/RosterControl.Data
python tools/generate_lucide_icons.py                          # regenerate src/RosterControl.UI/Styles/Icons.axaml
dotnet run --project tools/RosterControl.DevTools -- icon src/RosterControl.Desktop/Assets src/RosterControl.UI/Assets
```

```text
src/
  RosterControl.Core/          models, game-data models, rules (rune pages, skill order, item shop, counter picks)
  RosterControl.Integrations/  Data Dragon / Community Dragon / Meraki client, disk cache, image cache, parser
  RosterControl.Data/          EF Core + SQLite (migrations), repository, preferences, backups
  RosterControl.UI/            shared Avalonia app: App, MainView, pages, view models, drag & drop, styles; phone and tablet layouts
  RosterControl.Desktop/       Windows and Mac app (exe "RosterControl"): main window, quick look, global shortcut, Velopack updates; Mac menu bar
  RosterControl.LeagueClient/  Windows only: reads champ select from the running League client for the Draft page (read only)
  RosterControl.iOS/           iPhone and iPad app (App Store; builds on a Mac, not in RosterControl.sln: tools/mac-ios.sh)
tests/  RosterControl.Tests · RosterControl.UITests (Avalonia headless)
tools/  publish.ps1 · update-readme-screenshots.ps1 · update-website-roles.ps1 · generate_lucide_icons.py · RosterControl.DevTools (icon)
        mac-ios.sh · ios-testflight.sh · AppleSigning.cs (iOS builds on the Mac) · AppStoreListing.cs (App Store page)
        mac-app.sh · mac-pack.sh (the Mac app: try it on the Mac, build it signed and notarized; Developer ID steps)
        SiteAppStoreImages.cs (the website's iPhone and iPad screenshots)
        downloads.mjs (downloads chart: GitHub releases and the App Store) · AppStoreSales.cs (App Store downloads per day)
store/  ios/<locale>/ the App Store text in every language, and review_notes.txt
cloud/  nightly OP.GG collector, Cloudflare Worker and D1 schema for the Meta tab (setup: cloud/README.md;
        tests: cd cloud; node --test test/cloud.test.mjs)
```

## Releasing

Every release also updates this page:

1. Bump `<Version>` in [Directory.Build.props](Directory.Build.props) and add the version's section at the top of
   [CHANGELOG.md](CHANGELOG.md) (the app's *What's new* reads it).
2. Describe new features here in **Features** (and shortcuts, caching or data notes where they change).
3. Refresh the screenshots: `.\tools\update-readme-screenshots.ps1` runs the headless UI tests, which capture every
   screen, and copies the ones listed in [tools/readme-screenshots.txt](tools/readme-screenshots.txt) to `docs\images`.
   Add new screens to that list and to the gallery above. It also refreshes the website randomizer's role data
   (`docs/randomizer/roles.json`, from Meraki Analytics) with `.\tools\update-website-roles.ps1`.
   Keep the website ([docs/index.html](docs/index.html) and [docs/randomizer](docs/randomizer/index.html)) in step with
   new features.
4. Translate (the tests fail until each part is done):
   - **New app texts**: `node tools/i18n-extract.mjs --todo` writes the texts any language is missing as a numbered
     list, `tools/i18n/lists/<date>.json`; add each language's translations, in the same order, as
     `tools/i18n/<code>/<date>.json`: `{"list": "<date>", "items": ["translation", …]}` (`null` to skip one;
     plurals as `{"one": …, "other": …}`). Skip es-ES and zh-TW, which the derive script writes. Then
     `PYTHONUTF8=1 python tools/i18n-derive.py` (Spain Spanish from Latin American, Traditional from Simplified
     Chinese) and `node tools/i18n-merge.mjs`.
   - **What's new**: the version's CHANGELOG section in each
     [Strings/Changelog/<code>.md](src/RosterControl.UI/Strings/Changelog) (every language by hand except es-ES and
     zh-TW, which the derive script writes), with the same bullets. Russian, Polish, Czech and Romanian plurals need
     their "few"/"many" forms too (`PluralRules.cs`; a unit test lists any that are missing).
   - **Website**: after editing an English page, `node tools/site-i18n.mjs --missing` lists the texts to add to
     `tools/site/<code>.json`; `node tools/site-i18n.mjs` then writes every language's copy (docs/ko/, docs/ja/…), the
     language switcher, hreflang links and sitemap.
5. Commit, push, then tag.

Releases are built by GitHub Actions ([release.yml](.github/workflows/release.yml)) when a version tag is pushed:

```powershell
git tag v1.0.1
git push origin v1.0.1
```

The workflow runs the unit tests, publishes a self-contained win-x64 build, packs it with
[Velopack](https://velopack.io) (portable zip + full and delta update packages) and creates the GitHub release with
generated notes. Running copies pick it up automatically. At the same time it builds the iPhone and iPad app on a
self-hosted runner on the Mac (label `roster-ios`, which holds the signing keys) and uploads it to TestFlight; the
Windows release doesn't wait for it. A release with nothing for iPhone and iPad (1.16, the League client sync) puts
`[windows only]` in the tagged commit's message, which skips the iOS build; the App Store version then goes straight to the
next one. Once the Windows release is up, the same Mac runner builds the Mac app (`tools/mac-pack.sh`: Apple Silicon,
signed with the Developer ID certificate and notarized by Apple) and adds its zip and update packages to the release
(Velopack channel `osx`); the repository variable `MAC_RELEASE` (`true`) turns that job on. *Run workflow* on the
Actions tab makes a TestFlight-only build of any branch. Every push and pull request also builds and runs the unit
tests ([ci.yml](.github/workflows/ci.yml)).

The App Store page (text, screenshots, category, age rating, price, countries and the build to review) comes from
[store/ios](store/ios): `$env:ROSTER_APP_STORE_SHOTS=1; dotnet test tests/RosterControl.UITests --filter
Name=App_Store_screenshots` draws the screenshots in every language into `artifacts/app-store`, then
`tools/mac-ios.sh listing` uploads it all from the Mac (`--dry-run` shows what would change). Submitting for review
stays a click in App Store Connect, as do the App Privacy answers, which match
[PrivacyInfo.xcprivacy](src/RosterControl.iOS/Resources/PrivacyInfo.xcprivacy). Versions are set to release by hand:
after approval, *Release This Version* in App Store Connect puts it on the store.

The iPhone and iPad screenshots on the website and in this README are smaller copies of the App Store ones:
`dotnet run tools/SiteAppStoreImages.cs` writes them to [docs/images/app-store](docs/images/app-store) in every
website language, after the App Store screenshots are drawn.

`.\tools\publish.ps1 -Version 1.0.0` still produces a plain (non-updating) portable build locally in `artifacts\publish`.

## Support

Roster Control is free and always will be. If it's useful to you, you can support development through
[GitHub Sponsors](https://github.com/sponsors/tylersbreton) (or the ❤ **Sponsor** button at the top of the repository).

## Legal

Roster Control isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone
officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are
trademarks or registered trademarks of Riot Games, Inc.

Roster Control is [MIT licensed](LICENSE). Third-party components: Avalonia (MIT), SkiaSharp (MIT),
CommunityToolkit.Mvvm (MIT), Velopack (MIT), EF Core / Microsoft.Extensions (MIT), Serilog (Apache-2.0),
Lucide icons (ISC), Inter (OFL 1.1).
