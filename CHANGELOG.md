# Changelog

What's new in each version of Roster Control. The app shows this after an update (also under Settings → About).

## 1.22.0

- **Your games** — add your Riot ID and region in *Settings → Riot account* (no password or Riot login) and the new **Match history** page lists your recent ranked solo/duo, ranked flex, normal draft and ARAM games: the result, your champion, KDA, CS, items, runes and lane opponent, with the full scoreboard a click away. A summary shows your record, average KDA and most-played champions, and you can filter by queue, role and champion. Games refresh when the app starts, when you open *Match history* (a bar over the list shows new games being fetched), when you press *Refresh*, and on Windows a few minutes after a game ends if League client integration is on.
- **Your own record everywhere** — a champion's page shows your Summoner's Rift and ARAM games apart, roster cards show how many games you've played each champion in that role, and Matchups, Counter Picks and Draft show your record against the enemies. Rosters suggests champions you play or have high mastery on that aren't in the roster yet. ARAM games never count toward your Summoner's Rift stats.
- **Game timelines and your early game** — each game's timeline (fetched once, in the background after your games refresh) shows your CS, gold and XP against your lane opponent at 10 and 15 minutes, who hit level 6 first, your gold and CS leads minute by minute, your deaths before 14 minutes and who was in on them (your lane opponent, a jungle gank, a roam, a tower), your early kills and assists, the game's firsts (first blood, dragon, Rift Herald, Void Grubs, tower), your skill order and your items in the order you bought them. Insights adds an *Early game* section that averages it over your games: your leads at 10 and 15, how often you're ahead at 15, the level 6 race, early deaths by cause, first blood, and each champion's lane.
- **Support games** — when you played support, a game's timeline swaps CS for what a support does: the support quest against the enemy support's, your bottom lane's gold (you and your ADC) against theirs, vision score, wards placed and destroyed, control wards, healing and shielding on allies and allies saved, a chart of wards placed against the enemy support, your roams before 14 minutes and what came of them, deaths caught out alone in the river or their jungle, and the wards placed before each dragon, Rift Herald, Void Grubs and Baron. Insights adds a *Support* section: vision, control wards, kill participation, healing and shielding, the support quest, your bottom lane's gold at 15, roams, deaths caught out, dragon setup, and the ADCs you win with.
- **ARAM games** — an ARAM game's timeline shows your share of your team's damage, damage taken, healing and shielding and crowd control, each ranked among the ten, and the job that made you (carry, frontline, enchanter or playmaker); both teams' classes, frontline and physical/magic damage; every teamfight with its score and your part in it; towers and inhibitors falling, marked on the gold chart; when you finished your first two legendary items against everyone else; time dead, snowball hits and poro explosions. Insights with the ARAM filter adds an *ARAM* section: your damage share and deaths over time, teamfights won, your first item against the rest, the win rate by your team's frontline and damage, and the champions you win most and least on.
- **Jungle games** — when you played jungle, a game's timeline swaps lane CS for jungle CS against the enemy jungler (at 4 minutes for your first clear, at 10 and 15, and minute by minute), with your ganks before 14 minutes lane by lane and how each went (a takedown, a trade, a death or nothing), the enemy jungler's ganks, camps taken on their side, scuttle crabs, buffs and epic monsters stolen, and every dragon, Void Grubs, Rift Herald and Baron with who took it and whether you were in on it, near or away. Insights adds a *Jungle* section: your jungle CS at 4 and 10 against theirs, ganks a game and how often they pay off, ganks by lane, both junglers' ganks, your team's share of each epic monster and your part in it, camps on their side, scuttles, buffs stolen and epic monsters taken right as they spawn.
- **Where you died** — each game has a map of where you died, coloured early, mid and late game, with a switch to show your kills and assists instead. Insights shows the same map over all the games its filters show (Summoner's Rift, or the Howling Abyss with the ARAM filter), to spot the places you keep dying. Riot records where kills happen, so every death is placed exactly.
- **Rank** — a new page in *My history* shows your current rank and charts your LP over time. Riot only gives your current rank, so the history starts when you connect your account; promotions and demotions also show up in Notifications. An LP change made of several games played while the app wasn't running says so (“+48 LP · over 3 games”). Each of those games gets an estimated share from your typical gains and losses, marked with *, so the chart and Match history still show LP game by game. Your typical gains and losses are the middle of your own one-game changes; doubled wins and free losses are left out. A change that doesn't fit them is flagged with what can cause it (autofill protection, a teammate leaving, a dodge, decay), because Riot doesn't say which games were protected. Dropping a tier (Riot then places you at 25, 50 or 75 LP), decay and a new season are labelled as such.
- **Backups keep your history** — with a Riot account linked, backups (files, the daily ones and backup share codes) also carry it with its LP history and goals. Riot only gives your current rank, so the history couldn't be fetched again on a new PC or the iPhone. Restoring a backup replaces them on the device.
- **Stream overlays** — on Windows with a Riot account linked, *Stream overlays* gives you live overlays for OBS, as many as you like, each with its own link to add to OBS as a Browser Source (the page has the steps), so each can go wherever you want it on the stream. Pick from a **win/loss counter** (from when you press *Reset to 0-0*, with an optional label such as “Today”, the queues you pick, remakes never counted, and your current win or loss streak if you like), a **rank badge** with Riot's own rank emblem, your name or stream name and the stats you choose (season record, today's LP change, KDA, CS a minute, top champions), your **last game** (champion and skin, result, KDA, CS, LP and length, popping up when a game ends), a **goal** with its progress bar, a **streak** that shows while you've won or lost a few in a row, and a **randomizer** that spins a reel and lands on each pick you roll in Random pick (a team's five one after another). A **carousel** takes turns showing several of them in one spot, each slide with its own look, and skips one with nothing to show. They update by themselves, the moment a game ends when League client integration is on. Style each freely (bar, card or large, colors, font, size), and allow OBS on a second PC on your network for two-PC streaming setups. Each can stay on screen, pop up now and then, or only when it changes, coming and going with transitions you pick: fade, slides, zoom, pop, flip, blur or wipe, one at random when you pick several. While you're in a game they can also show the champion you're playing, as its icon or your skin's splash art (with League client integration on).
- **Notifications** — the bell in the title bar keeps post-game summaries (“Victory as Ahri, 8/2/10, your 4th win against Zed. 3 wins in a row.”), rank changes, a new patch, an app update and Riot refreshes that failed, on your device. After time away, the newest games get a summary each and the rest one line. Click one to open it.
- **Roster suggestions** — after new games, Notifications may suggest a change your games point to: moving a roster champion up or down a priority (from their last games in that role), adding a champion you play and win with in a role to that role's group, or a matchup note for an opponent you keep beating or losing to. *Apply* makes the change, *Dismiss* hides it, and each is suggested only once. In the bottom lane, your record against either enemy laner counts.
- **The sidebar in groups** — *Prepare* (Rosters, Counter Picks, Draft, Random pick), *My history* (Match history, Rank) and *Library* (Champions, Items, Runes, Champion stats); the More menu on iPhone follows the same groups.
- **Insights** — a new page in *My history*: your form (win rate over your last 20 games, and games a week), your champions (record, KDA, CS a minute), when you play (by weekday, time of day and game of a sitting), and your roles and lane opponents, each chart with a one-line takeaway. A Played with list shows the players on your team in two or more games and your record together; click one for those games.
- **Goals** — set a rank to reach (with the games to go at your recent win rate), a stat or a win rate over your last games (for one champion, role or queue if you like), or a playing habit (at most so many games a day, or stop after so many losses). Progress and a chart on the Rank page, a summary on Insights, and a nudge when a habit slips.
- **Calendar and your own builds** — Match history shows a calendar of the days you played, green for winning days and red for losing ones; click a day for its games. A champion's Builds tab lists what you actually built in your games, with your record, and *Save as build* keeps one.
- **Gold on hand** — each game's timeline adds a chart of the gold you had on hand through the game: it drops at each trip to the shop, with what you bought along the top, your kills, assists and deaths on the line, epic monsters and towers along the bottom, and your lane opponent's line beside yours. Deaths and trips to the shop where you held enough for the next item you bought are ringed in gold and counted, and Insights → Roles adds them up over your games. Riot gives gold on hand once a minute, so the line between those figures is an estimate.
- **Nemesis and duo partners** — Insights → Matchups adds the enemy champions in any role you lose to most, with how they beat you (how often they killed you, their share of their team's damage, their KDA and role), and your record with each champion beside you in your partner role: your supports when you play ADC, your junglers when you play mid or top.
- **Played with and against** — Played with now shows each teammate's role, KDA and share of their team's damage in your games together, and a new Played against list shows the players you met on the other team in two or more games, with your record against them; click one to see those games.
- **Where your gold comes from, CS efficiency and time on the map** — each game's timeline adds where your gold came from (minions and camps, kills and shutdowns, objectives, gold over time and the rest) beside your lane opponent's, how much of one lane's minions you took in each phase of the game (your side's camps for junglers; supports aren't counted), and a heat map of where you spent the game with your time in each part of the map beside your lane opponent's. Insights → Roles adds each over your games: your gold in an average game, CS efficiency by phase with its trend over your last 20 games, and the heat map by phase and for wins or losses (red-side games turned around). Kills, shutdowns and objectives are Riot's figures; minions, camps and gold over time are worked out from the game's gold values, and the heat map is from where you were at each minute mark.
- **Your champions, with ranges** — Insights charts each champion's win rate, KDA or gold lead at 15 against the games you've played on it, with the range it would likely land in over many more games, so a few lucky wins can be told from a real edge. A champion's page shows your record with the same range.
- **Discord game results** — *My history → Discord integration* posts each finished game to a Discord channel: paste the channel's webhook link, pick the queues (ranked to start) and what a post shows, and each game goes out as a card with your champion, the result, KDA and LP, and if you like your Riot ID, role, queue, CS, game length, rank and the game's best stat. Posts go straight from your device while the app is open there, only for games that end after you switch it on, each once. The link stays on that device; a test post shows what your channel will see. Each post is the same picture as *Save as image* in Match history, with the rank and best stat in a line under it; a plain text card is there if you prefer.
- **Players' ranks** — open a game in *Match history* and each player's current rank shows under their name (Solo/Duo, or Flex in Flex games), yours too, with a note that it's their rank now, not in that game. Click a name for quick details: both ranked queues with this season's record and Riot's tags (win streak, veteran, new to the league, inactive), your games with them on your team and against you, and *Copy Riot ID*.
- **Counter plan with your games** — with a Riot account, each answer on the *Counter plan* shows your lane record with it against that enemy, and *From your games* suggests the champions you've beaten them with in that role.
- **Privacy** — your games come from Riot through Roster Control's server, which keeps each game it fetches (the players' Riot IDs, champions and results) so it's fetched only once, and never records who asked. Removing the account in Settings deletes the games saved on your device. The website now has Terms of Service, and the privacy policy covers Riot IDs. A player can ask to have their Riot ID taken out of the server's games: it's replaced with “Removed by user”.
- Champions whose wider splash art Riot doesn't publish, like Fiddlesticks, now show their regular splash on the champion page and in Random pick instead of an empty space.

## 1.21.0

- **Counter plan** — a new page for the champions you answer each enemy with: pick a role, open any champion and add your answers, first choice first, each with a note and OP.GG's win rate for the pair. Suggestions from OP.GG help fill one in (your roster's champions for the role first). In *Draft*, your plan shows when your lane opponent locks in and its picks are marked; *Edit plan* opens it. The plan is in your backups and syncs between your devices.

## 1.20.0

- **Tear items and what they become** — Archangel's Staff, Manamune, Winter's Approach and Whispering Circlet now show the item they transform into (Seraph's Embrace, Muramana, Fimbulwinter, Diadem of Songs) with its full description when you point at them, since it can't be bought. The ability calculator, the power curve, *Compare* and a build's *Stats* tab count the Tear's mana as it stacks and then the upgraded item, from an estimate of about 6 levels after the Tear (bought at your first back unless the build has it). Change it per build under the power curve. Whispering Circlet is also offered as a next item now.
- **A readable light theme** — on the light theme, colours for wins and losses, roles, proficiency and abilities darken until they're easy to read (and brighten again when you switch back), and your accent colour now runs through the whole app, while *Main* keeps its gold.
- **Choose your tabs** — on iPhone and the Duo, *Settings → Tabs* picks the four pages on the tab bar; the rest stay under *More*.
- **Smaller touches** — a selected role filter takes the role's colour, a roster card's priority tag moves to its own line instead of being cut off, rows that scroll sideways fade at the edges, and hints say *tap* on touch screens.

## 1.19.1

- **Sync fixes** — joining sync on a device that already has data now offers *Replace this device's data* next to *Join and merge*, and merging makes rosters with the same name one roster (a new phone's first roster no longer stays beside the synced one as a second *My roster*). A device that syncs no longer syncs again every few seconds (the *Saved* sign kept flashing), and on the folded iPhone Duo the *More* menu scrolls when its rows don't fit.

## 1.19.0

- **Gallery picks for your rosters** — each Monday, the most-copied new builds in the build gallery for champions in your rosters (for the role of their roster group) show at the top of the *Build gallery* page, with a notice when there are any. They're picked on your device from the week's new builds, so your rosters aren't sent anywhere. Hide them until next week with ×, or turn them off in *Settings*.

## 1.18.0

- **Build gallery** — share your builds and copy other people's. Publish a build from its menu on a champion's *Builds* tab (right-click it, or press and hold on a touchscreen) with a short description and, if you like, a nickname; your notes stay private. Browse the gallery from the top of the *Builds* tab or the new *Build gallery* page: most copied or newest, by role, from this patch and the two before (or older too). *Copy to my builds* saves one as your own. Change a published build and update it, or take it down, from the same menu. Anyone can report a build, and reports are reviewed. Builds you copy follow their author: when they update one, its card says what changed and *Update* brings it in; if you changed your copy too, keep yours and add the update as a separate build.
- **Sync between devices** — keep your rosters, builds, matchups, notes and tier lists the same on your PC, Mac, iPhone, iPad and Android. Turn it on in *Settings → Sync between devices*, then choose *Add a device* and enter the code (or scan the QR code) on the other one; no account needed. Changes sync by themselves a few seconds after you make them, item by item, so editing different things on two devices keeps both. Your data is encrypted on your device before it's sent, and the server can't read it. *Stop syncing* turns it off on one device; *Stop everywhere* also deletes the synced copy. Settings lists your devices: rename them, or remove one you don't use anymore — it stops syncing and keeps its data, and your other devices switch to a new key by themselves. When a device joins, the others say so.
- **Replies to your feedback** — feedback you send now shows under *Settings → Your feedback*: whether it's open, done or fixed (and in which version), and the developer's replies, with a notice when something changes. The app checks once a day. Feedback sent with earlier versions can still be followed on GitHub.

## 1.17.0

- **Roster Control on the Mac** — a Mac version for Apple Silicon (M1 and later), signed and notarized by Apple: download *RosterControl-osx-Portable.zip* from the GitHub release or the website, open it and drag *Roster Control* to Applications. It has everything the Windows app has except League client integration (that comes later), with ⌘ shortcuts, a menu bar, ⇧⌘Space for quick look from any app, and your data in your Mac account's Library. It updates itself like the Windows app. To bring your rosters over, use *Send with a code* or a backup file.
- **Ten more languages** — German, Italian, Polish, Czech, Hungarian, Romanian, Greek, Russian, Turkish and Vietnamese: the app, What's new and the website. Roster Control follows your system's language, or pick one in *Settings → Display → Language*.
- **Error reports, only if you agree** — when something goes wrong, the app offers to send a report so it can be fixed (and after a crash, the next time it opens). A report has the error, where in the app it happened, the app version and the kind of device; folders, email addresses and Riot IDs are taken out, and nothing says who sent it. Choose *Ask each time*, *Always send* or *Never send* in *Settings → Error reports*.
- **Items: sort and filter by any stat** — a table with a column per stat (pick the columns, click a header to sort), sorting by any stat with the amount on each tile, an optional minimum on each stat filter (say, at least 80 AP), *Per 1,000 gold* to find the cheapest sources of a stat, filters for what passives do (on-hit, shield, heal, slow, Spellblade, Grievous Wounds…), the stats passives grant in their own columns (kept out of the item's stats), and *Changed this patch* for what Riot changed since the last patch.
- **Item set stats by level, and two builds compared** — a build's new *Stats* tab adds up the blocks you check (the core block to start): the base stats (health, mana, attack damage, armor, magic resist, attack speed, move speed) at every level from 1 to 18 with the champion's own, or the items alone, and everything else — ability power, haste, penetration, what passives can grant — as one added-up list of benefits with the items that give them, plus every passive and active. On *Compare*, two builds show + and − for each base stat at each level and for each benefit, the gold difference, and their passives and actives as a diff. Phones show one level at a time with a slider.
- **Arena and event items stay out of the way** — items sold only in Arena, ARAM events and other special modes no longer show up on the *Items* page or in a build's item shop (a few were even listed as Summoner's Rift items). Turn on *Special-mode items* to see them.
- **Tier lists** — a new *Tier lists* page: make as many as you like (one for each role, or just for fun), drag champions into S, A, B, C and D, rename, recolour, add or remove tiers, and save or share the list as an image. Tier lists are in your backups.
- **Meta charts** — a champion's *Meta* tab charts the win, pick or ban rate over the last days, *Champion stats* shows the champions that rose and fell most this patch (by win or pick rate, with a small trend line each; click one for its *Meta* tab), and *Counter Picks* shows each option's win rate against the enemies you entered as a bar, with the details per enemy when you point at it. On a touchscreen, tap a chart for a value and drag along it.
- **What each patch changed, yours first** — *Patch review* now lists every champion whose numbers changed in the newest patch, worked out from the game files: base stats, cooldowns, costs and ability numbers, before → after, each tagged as a buff, a nerf or adjusted. Your rostered champions come first, with OP.GG's win, pick and ban rates on the last patch against the new one; a drop of 1.5 points or more is flagged, with *Find alternatives* for the role. The banner counts your changed champions, and a changed champion's page shows a *Buffed / Nerfed in patch …* pill.
- **Patch review: items, runes and summoner spells too** — *Patch review* now also lists the items, runes and summoner spells the newest patch changed, A to Z, with the same cards as *Next patch*: numbers before → after with buff/nerf tags, and the text with removed words struck and new ones highlighted. Chips at the top pick what's listed.
- **Next patch, before it goes live** — a new *Next patch* page shows what the test server (PBE) changes against live, from the game files: every changed champion A–Z (base stats, cooldowns, costs and ability numbers, tagged buff, nerf or adjusted), new and removed items with their stats and gold as numbers and their text with removed words struck and new ones highlighted, runes and summoner spells, and your saved builds that use something changed. Each change says when a test build last changed it, and what went back to live. A dot on *Next patch* means a new test build changed something since you last looked.
- **Lane matchup: your lane opponent at a glance** — a new *Lane matchup* page: pick your lane opponent to see their abilities (cooldown at every rank, cost and range; tap one for its full text) and base stats at any level, with their growth per level. Add your champion to see the two side by side, the higher stat coloured, plus each ultimate's ranks at 6, 11 and 16 and your matchup notes. Open it from the menu, search, or any matchup on a champion's *Matchups* tab. The quick look's *Enemy* tab now shows the same overview, and works without picking your champion first. Each base stat you compare has a bar that grows from the middle towards whoever is ahead, further the bigger the lead.
- **Smaller things** — searching *Items* also finds words in an item's text, search boxes wait until you pause typing, and on phones and small windows the whole page scrolls with its search row staying on top.

## 1.16.0

- **Draft follows the League client (Windows)** — turn on *Settings → League client integration* (it's off until you do; the app asks once) and the Draft page fills itself in from your champ select: picks, bans, your team's roles, the champions your teammates are hovering (faded), and pick order, role and champion swaps. When a champ select starts, the Draft page asks whether to follow it; on other pages a notice offers to open it. Click a teammate to see the best picks for their role from every champion, and yourself to go back to your pool. Only Summoner's Rift drafts count (ranked, normal draft, Clash); ARAM and other modes are left alone. It only reads: Roster Control never clicks or changes anything in the client, and nothing leaves your PC.

## 1.15.1

- **Roster Control on iPhone and iPad** — the app is now on the App Store, free (iOS 15 or later). To bring your roster over, send it with a share code (*Share…* in the roster menu) and scan its QR code with your iPhone's camera, or send all your data with *Settings → Backup → Send with a code…*. On iPhone and iPad, the tips in *Settings → Support development* are now available.

## 1.15.0

- **Tips on iPhone and iPad** — *Settings → Support development* now offers a small, medium or large tip through the App Store. Tips unlock nothing: everything stays free. On Windows it still opens GitHub Sponsors.

## 1.14.1

- **Phones and tablets** — text that ran off the right edge of the screen now wraps (the Draft's damage warning, the Meta tab's games and change, the OP.GG note in Counter Picks and the sponsor line in Settings), and a roster card's priority is shortened instead of running under its win rate. Removing a ban or an enemy no longer hides the champion behind a large × button, the Meta chart's dates no longer overlap in Chinese, Japanese and Korean, and opening a champion on its Meta tab scrolls the tabs to it.
- **Languages** — a new roster's role groups (Top, Jungle and so on) are named in the app's language, and the Draft's *expected* and *overall* labels are translated.

## 1.14.0

- **Languages** — Roster Control now speaks English (US and UK), Spanish (Spain and Latin America), Brazilian Portuguese, French, Korean, Simplified and Traditional Chinese, and Japanese. It starts in your device's language (English if it isn't one of these); change it in *Settings → Display → Language*. Champion, item, rune and ability names and descriptions come in the same language from Riot's own translations, and searching by English names and nicknames still works.
- **Send feedback** — *Send feedback…* at the bottom of Settings reports a bug or suggests an idea. It becomes an issue on the project's GitHub page that you can follow, with the app version and device attached. You can add the app's recent log (your name and folders are removed) and an email address for a reply, which is kept private and never shown on GitHub.

## 1.13.0

- **Share with a code** — *Share…* in the roster menu now has **Get a code**: a code like `K7QM-4XPA` (and a QR code) that a friend, or you on another computer, enters with *Enter a share code…* in the roster menu to add the roster. A code works once, for 30 minutes. What it carries is encrypted on your computer with the code as the key, so the server never sees the code or anything it can read. Sharing a file still works as before.
- **Move everything to another device** — *Settings → Backup → Send with a code…* sends all your data the same way. Entering the code on the other device asks before replacing its data, and saves a safety backup first.

## 1.12.2

- **Add champions to a group** — clicking a champion that's already in the group takes it out again, so you can fix a misclick in the picker. Champions already in the group are highlighted.
- A roster card's right-click menu shows a check next to its current priority.

## 1.12.1

- The change under the Meta tab's win rate shows hundredths of a point, like the chart: a rise of 0.03 points no longer reads "No change".

## 1.12.0

- **Narrow windows** — the window can now be made as small as 420 × 520, to sit beside the game or in a corner of the screen. Pages rearrange to fit: below 1100 pixels wide the sidebar becomes a row of icons, and below 600 the tabs move to the bottom, columns stack and side panels open from the bottom of the window.
- **Meta tab chart zooms in** — win rates usually move by tenths of a point, so the chart now scales to how much they changed and the movement is visible. A win rate that hasn't moved keeps the wider scale with the 50% line.
- **Change over the whole chart** — the change under the win rate is now since the earliest day shown (up to 30 days), not since yesterday. It reads "No change" when it rounds to zero, and drops are red (they were shown in green).
- The chart's first date no longer overlaps the bottom percentage.
- **Random pick** rolls from every champion when none of your groups has champions yet, and switches back once you add some.

## 1.11.0

- **Draft** — a new page for champ select (Ctrl+9, or the sidebar). Choose your side, your place in the pick order and the role group you're playing, then click the bans and picks in as they happen: each goes into the next slot in ranked order (bans, then B1, R1, R2, B2…), or drag onto any slot. At every step your champions for that role are ranked:
  - **Blind**, before your lane opponent is picked: by expected win rate against everyone who could still play your lane, weighted by how often OP.GG sees each picked (banned and picked champions drop out), with a penalty for the share of them that counter it. The likely counters are listed on each pick.
  - **Into your lane opponent** once picked: your matchup note decides, else OP.GG's head-to-head win rate. Enemy picks get their most likely role automatically; click a role icon to set it.
  - Your stars and priority break near ties, your notes against the other enemies count a little, and up to 3 champions outside your pool show when they'd do better.
  - During bans it suggests bans for your pool, and it warns when your team is all physical or all magic damage.
  - Click a suggestion to lock it in.

## 1.10.0

- **Counter Picks use OP.GG's win rates** — for matchups you haven't noted, OP.GG's Emerald+ win rate decides: 52% or more counts as good, 48% or less as weak (your own notes always win). Each pick shows its average win rate against the enemies, and with "Include champions outside this roster" OP.GG suggests up to 10 more champions who beat them. Suggested bans count OP.GG's matchups too, against champions commonly played in each role.
- **Win rates on your roster** — every card in a group with a role shows the champion's OP.GG win rate in that role; click it for the Meta tab. *Win rates* in the toolbar hides them. Each role group's ⋯ menu can **sort by win rate**.
- **Pool check** — *Check pool…* in a role group's ⋯ menu lists the champions commonly played in that role that none of your Mains and Secondaries beat, most picked first, each with your closest answer and the champions that beat it. Click one to open its Meta tab.
- **Sort by win, pick or ban rate** — the Champions library sorts by OP.GG's win, pick or ban rate (in the role you filter by, or each champion's main role), and Champion stats has Win rate, Pick rate and Ban rate columns (also in its CSV export).
- The Meta tab warns when the newest stats are more than two days old, and the nightly collection keeps itself switched on when the repository is quiet.

## 1.9.1

- **More roles on the Meta tab** — OP.GG only publishes stats for a champion's main roles, so some champions' roles added up to well under 100% (Brand: support 58% + mid 15%). Their other roles now appear too, marked "estimate": the win rate and every matchup come from the champion's games against the opponents OP.GG lists for that role. A line under the roles says how much of the champion's games OP.GG doesn't publish stats for.
- **Re-download** on the Meta tab deletes the saved stats and downloads them again; *Settings → Game data* shows their size and has **Clear OP.GG stats**.
- Stats saved by 1.9.0 are downloaded again once, so the estimated roles show straight away.

## 1.9.0

- **Meta tab** — every champion has a new Meta tab with OP.GG's Emerald+ ranked numbers: the win rate in each role over the last 30 days, and the champion's win rate against every lane opponent OP.GG has data for (about 45 per role), split into strong against and countered by. Sort by win rate or by games, find an opponent, and click one to chart that matchup over the days next to the overall win rate.
- The numbers are collected every night at midnight Eastern and each day is downloaded once, so the chart gains a point every day. Data from OP.GG; "Open on OP.GG" links to the champion's page there.

## 1.8.0

- **Team roll** — Random pick can roll a whole team: one champion for each role, never the same one twice. Roll every role from all the champions who usually play it, or roll with friends: add their shared roster files (they aren't imported) and each player is dealt a random role and gets a champion from their own group for it. Roll any one seat again and keep the rest.
- **Share a roll** — copy a pick or a team as an image to paste in Discord, or save it as a PNG.
- **Enemy tab in quick look** — pick your lane opponent to see their cooldowns at any level (choose the ability they max first), their ability ranges next to yours, their health, armor, magic resist, range and move speed next to yours, and your matchup notes against them. Quick look remembers the opponent for each champion.
- **Export to CSV** — the Champion stats and Items pages save the table as shown, and the roster menu saves every roster's champions or every matchup, as spreadsheets for Excel or Google Sheets.
- **Online randomizer** — the website now has a League of Legends champion randomizer that runs in your browser (tylersbreton.github.io/roster-control/randomizer): a random champion or team, by role and class, from the champions you own.

## 1.7.0

- **Random pick** — can't decide? Tick one or more groups (from any of your rosters), or pick from every champion in the game, and roll. A reel of portraits spins and slows down before landing on the pick, shown with its splash art, the groups it's in and its chance. Optionally favour your Mains and higher stars. Open the champion or its quick look from there; your last 12 picks stay below. Ctrl+8, the sidebar, or Ctrl+K. Press R to roll again.

## 1.6.0

- **Best next item** — under the calculator, pick any number (Q damage, an ability's cooldown, Electrocute's damage, health, effective health…) and see the finished items that add the most to it at your level, with the gain per 1,000 gold. Click one to see every stat and ability number it changes.
- **Swap an item** — the ⇄ button under a counted item lists the items that could replace it, ranked the same way, with what you gain and lose.
- **Power curve** — a chart of any number from level 1 to 18 as your build's items are finished. Set the level you usually finish each item; the curve and its item markers follow. Compare shows both sides' curves on one chart.
- **Build warnings** — the build editor flags likely mistakes: two pairs of boots, items whose unique passives don't stack (e.g. two Lifeline items), more than six core items, no boots, items from another map, Smite or a jungle or support item in the wrong role, an unfinished rune page and gaps in the skill order. Ignore any of them per build.
- **Runes page** — every rune and stat shard by path and slot, with its formulas from the game files and the builds of yours that use it. Ctrl+6, the sidebar, or search a rune with Ctrl+K.
- **Champion stats page** — every champion's base stats at any level, sortable by any column (range, health, attack speed…), with the top tenth highlighted and your roster marked. Ctrl+7.
- **Fix:** attack damage now grows with level in the calculator. Data Dragon has reported 0 AD per level for every champion since patch 16.22, so the growth now comes from the game files (or Meraki for the stats page).

## 1.5.0

- **Ability calculator** on the Abilities tab: pick a build and a level (1–18), tick the items to count, and see your stats (health, AD, AP, armor, attack speed, ability haste…) and every ability's actual numbers, e.g. Q: 317 damage at rank 5. Ranks follow the build's skill order, cooldowns include your ability haste, and the build's stat shards are counted.
- **Keystone numbers** — Electrocute, Arcane Comet, Aery, Grasp, Fleet Footwork and other runes with formulas in the game files show their damage, shields and heals at your level and stats. Runes without published formulas (e.g. Conqueror) say so.
- **Items page** — every shop item with gold efficiency (stats valued by the cheapest basic item, e.g. Long Sword for AD), filters by stat, tier and map, and the builds of yours that use each item. Ctrl+5, the sidebar, or search an item name with Ctrl+K.
- **Copy as League item set** — from a build (or quick look), paste it in the League client's item set import so your build shows in the in-game shop.
- **Share a roster as a file** — the roster menu saves a .rcroster file with its groups and champions, and optionally ratings and builds (notes are never included). *Import roster from file* shows what's inside, then adds it as a new roster or merges it into the current one; builds are added next to yours, never replacing them.
- **Light theme and accent colour** — Settings → Display: Dark, Light or Match Windows, and six accent presets or any colour you like.
- Internal tidy-up of the largest screens' code, for faster work on future features.

## 1.4.0

- **Quick look** — a small always-on-top window with one champion's build: runes, items, summoner spells and skill order, with a switcher for your builds. Open it from anywhere with **Ctrl+Shift+Space** (change it in Settings → Quick look), from a champion's page, a roster card's right-click menu or Ctrl+K.
- **Abilities tab** on each champion: cooldown, cost and range, plus damage, shields and heals per rank with their ratios (e.g. 35/60/85/110/135 (+50% AP)), taken from this patch's game files. Hover an ability in the skill order to see the same numbers.
- **Build totals** — the core block shows its combined stats (AD, AP, ability haste, health…) next to its gold cost; the card preview, Compare and quick look show them too.

## 1.3.0

- **Several rosters** — keep separate rosters for Solo/Duo, Flex, Clash or ARAM. Click the roster name on the Rosters page to switch, create (one group per role, empty, or a copy of the current one), rename or delete. Builds, matchups and notes are shared by every roster.
- **Select several champions** — Ctrl+click or Shift+click roster cards (Ctrl+A selects all), then move, copy, rate, prioritise or remove them together. Dragging a selected card moves the whole selection; Esc clears it.
- **Sort the champion pool** — A–Z, newest first, or by class (also on the Champions page).
- **"Not in roster" filter** on the Champions page, to find champions you haven't placed in any group of the current roster.
- **Save your roster as an image** — a PNG of the whole board to share in Discord.
- **Hover a roster card** to preview the build that opens first for that role: runes, core items and summoner spells.
- **Patch review** — when items in your builds change or are removed (or runes no longer exist), a banner on Rosters lists the affected builds with what changed. Open each one, or mark it reviewed.
- **Smoother drag scrolling** — dragging near or past the edge of the board or a column scrolls it, faster the further you go, even outside the window.
- **Compare two champions** side by side: builds, runes, items, spells, skill order, roster placements, matchups and how they fare against each other. Open it from a champion's page or Ctrl+K.
- **Pick up where you left off** — optionally reopen the last page and champion at startup (Settings → Display; the app starts on Rosters by default).
- **What's new** — this summary after each update.
- **Copy diagnostic info** and **Open logs folder** in Settings, for bug reports.
- **"Saved ✓"** briefly in the title bar after each change.
- **Reduce motion** option in Settings → Display: no animations or background glow.
- Your data is upgraded automatically, and a copy of the previous database is kept in data\backups before each upgrade.

## 1.2.0

- **Share builds** — copy a build as a short code and paste it anywhere; friends add it with Paste build code.
- **Default build per role** (★) — opens first when you open the champion from that role's group.
- **Drag builds** in the build list to reorder them.
- **Formatted notes** — bullets, checkboxes you can tick without editing, and **bold**, in champion, build and matchup notes.
- **Ctrl+K searches your notes** and jumps to them.
- The window reopens where you left it, even after unplugging a monitor.
- The mouse pointer is hidden while dragging; the dragged icon sits under it.

## 1.1.0

- **Quick search (Ctrl+K)** for champions, pages and actions, plus many keyboard shortcuts (see Settings).
- **Undo** for deleted builds, groups, item blocks, placements and matchups (also Ctrl+Z).
- Step through a group with previous / next on the champion page.
- Right-click menus to add, move and copy champions; compact cards; copy a build to another champion.
- Filters, tabs and zoom are remembered; Enter in a search box opens the first result.
- Opens instantly from the cached patch; zoom 80–150 %; friendlier network errors.
- Support development through GitHub Sponsors.

## 1.0.0

- First release: rosters by role with drag and drop, proficiency and priority per placement, rune pages and item sets like the client, summoner spells and skill order, matchups per role, counter picks and suggested bans, notes and tags, backups and automatic updates.
