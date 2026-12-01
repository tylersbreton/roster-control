-- OP.GG ranked stats, one row per champion and role per day (New York date). A second run on the same day updates
-- that day's rows (primary keys + upserts), it never adds another day.

CREATE TABLE champion_stats (
  day        TEXT    NOT NULL,             -- YYYY-MM-DD, America/New_York
  tier       TEXT    NOT NULL,             -- OP.GG rank filter, e.g. emerald_plus
  champion   TEXT    NOT NULL,             -- Data Dragon id, e.g. MonkeyKing
  position   TEXT    NOT NULL,             -- TOP, JUNGLE, MIDDLE, BOTTOM, SUPPORT
  patch      TEXT,                         -- e.g. 16.23 (OP.GG's numbers are for the patch so far)
  games      INTEGER NOT NULL,
  win_rate   REAL    NOT NULL,             -- 0..1
  pick_rate  REAL,
  ban_rate   REAL,
  role_rate  REAL,                         -- share of the champion's games played in this role
  kda        REAL,
  op_tier    INTEGER,                      -- OP.GG tier, 1 (OP) to 5 (weak)
  op_rank    INTEGER,                      -- rank within the role
  updated_at TEXT    NOT NULL,             -- ISO time of the run that wrote the row
  PRIMARY KEY (day, tier, champion, position)
) WITHOUT ROWID;

-- The champion's lane record against every opponent OP.GG has data for (wins are the champion's own wins against the
-- opponent). About 45 opponents per champion and role, ~12,000 rows a day. WITHOUT ROWID: one write per row.
CREATE TABLE matchups (
  day        TEXT    NOT NULL,
  tier       TEXT    NOT NULL,
  champion   TEXT    NOT NULL,
  position   TEXT    NOT NULL,
  opponent   TEXT    NOT NULL,
  games      INTEGER NOT NULL,
  wins       INTEGER NOT NULL,
  updated_at TEXT    NOT NULL,
  PRIMARY KEY (day, tier, champion, position, opponent)
) WITHOUT ROWID;
