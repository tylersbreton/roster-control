-- Riot match history, part 2 (app 1.17).
--
-- riot_removed: players who asked to have their Riot ID taken out of the stored games (docs/privacy/). Their games are
-- kept, because the other nine players in each one didn't ask, but their Riot ID and PUUID are replaced in every stored
-- game (src/riot.js redact), and in any game stored later. Only a SHA-256 hash of the PUUID is kept here, to recognise
-- their games; nothing else about them.
CREATE TABLE riot_removed (
  puuid_hash TEXT PRIMARY KEY,    -- hex SHA-256 of the PUUID
  removed_at INTEGER NOT NULL     -- epoch milliseconds
);

-- riot_timelines: a game's MATCH-V5 timeline, fetched only when someone opens that game's scoreboard in the app, and
-- kept like the games themselves so it's fetched from Riot once. Trimmed (src/riot.js trimTimeline) to each player's
-- gold, CS, XP and level a minute, item purchases, skill level-ups, kills and objectives; players are numbered 0-9 in
-- the game's order, with no PUUIDs or names.
CREATE TABLE riot_timelines (
  id TEXT PRIMARY KEY,            -- Riot's match id
  data TEXT NOT NULL,             -- the trimmed timeline, JSON
  fetched_at INTEGER NOT NULL     -- epoch milliseconds
);
