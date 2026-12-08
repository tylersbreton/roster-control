-- Riot match history (app 1.17): every game a player of the app looks up through POST /v1/riot/matches, fetched from
-- Riot's MATCH-V5 once and kept, so a game two players share is fetched once, and so there's a pool of games to work
-- from later (overall champion stats) if needed. Trimmed when stored (src/riot.js trimMatch) from Riot's ~80 KB to the
-- fields the app uses: each player's PUUID and Riot ID as of that game, champion, role, result, KDA, items, runes and
-- spells. Nothing here records who asked for a game.
CREATE TABLE riot_matches (
  id TEXT PRIMARY KEY,            -- Riot's match id, e.g. "NA1_5694404007"
  platform TEXT NOT NULL,         -- "na1", "euw1", ...
  queue INTEGER NOT NULL,         -- 420 solo/duo, 440 flex, 400 normal draft, 450 ARAM, ...
  patch TEXT NOT NULL,            -- "16.23"
  started_at INTEGER NOT NULL,    -- epoch milliseconds
  data TEXT NOT NULL,             -- the trimmed match, JSON
  fetched_at INTEGER NOT NULL     -- epoch milliseconds
);
CREATE INDEX riot_matches_queue_patch ON riot_matches (queue, patch);
