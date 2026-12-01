-- Roles OP.GG publishes no stats for (too few games), filled in from the lane matchup guide: games and win rate are
-- the champion's record against the opponents listed for that role; pick/ban/role share stay NULL. (1.9.1)
ALTER TABLE champion_stats ADD COLUMN estimated INTEGER NOT NULL DEFAULT 0;
