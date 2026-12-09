-- Riot match history, part 3: keep everything Riot sends.
--
-- raw: Riot's whole MATCH-V5 response (or timeline), gzipped and base64-encoded, beside the trimmed copy the app reads
-- (data). Fields the app doesn't use yet can then be added to the trimmed copy later (src/riot.js trimMatch) without
-- asking Riot for any game again. A player removed at their request (riot_removed) is taken out of raw as well.
-- Games stored before this (trimmed copy only, format 1) are fetched again the next time anyone asks for them.
ALTER TABLE riot_matches ADD COLUMN raw TEXT;
ALTER TABLE riot_timelines ADD COLUMN raw TEXT;
