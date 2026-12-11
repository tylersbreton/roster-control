-- The admin dashboard's own use of Cloudflare's free daily allowances (admin/lib/budget.mjs), so it can stop itself
-- well short of them: Analytics Engine queries, D1 rows read and written, and its own requests. One row per UTC day
-- (Cloudflare's free limits reset at 00:00 UTC) and meter. Counts only.
CREATE TABLE admin_usage (
  day   TEXT    NOT NULL,   -- YYYY-MM-DD, UTC
  meter TEXT    NOT NULL,   -- "ae.queries", "d1.rows_read", "d1.rows_written", "requests"
  used  INTEGER NOT NULL,
  PRIMARY KEY (day, meter)
) WITHOUT ROWID;

-- The dashboard's slowest-changing, costliest answers (what the database holds), kept between its servers so a
-- restart doesn't count everything again. The same counts the dashboard shows: no rows from other tables.
CREATE TABLE admin_cache (
  key  TEXT    PRIMARY KEY,
  at   INTEGER NOT NULL,    -- ms since 1970 when it was worked out
  body TEXT    NOT NULL,    -- JSON
  cost TEXT    NOT NULL     -- JSON: what working it out used, by meter
) WITHOUT ROWID;
