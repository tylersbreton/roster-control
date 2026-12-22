-- Cleanup rules (src/manage.js): "remove <kind> older than <days> days", run nightly by the Worker (src/alerts.js) when
-- the admin switches one on from the dashboard's Data tab. Each removal goes into admin_log as "cleanup rule".
CREATE TABLE cleanup_rules (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  kind         TEXT    NOT NULL,             -- a kind of src/manage.js KINDS: "games", "appErrors", "gallery"...
  days         INTEGER NOT NULL,             -- older than this many days (by the kind's own date: played, last seen...)
  only_hidden  INTEGER NOT NULL DEFAULT 0,   -- 1: only shared builds taken down
  enabled      INTEGER NOT NULL DEFAULT 0,
  created_at   INTEGER NOT NULL,             -- ms since 1970
  last_run     INTEGER,
  last_removed INTEGER,
  last_error   TEXT
);

-- Suggested rules, off until the admin switches them on.
INSERT INTO cleanup_rules (kind, days, only_hidden, enabled, created_at) VALUES
  ('games', 730, 0, 0, 1797984000000),
  ('appErrors', 90, 0, 0, 1797984000000),
  ('workerErrors', 90, 0, 0, 1797984000000),
  ('gallery', 90, 1, 0, 1797984000000);

-- The alerts' memory between runs (src/alerts.js): error totals a few runs back, when each kind of alert was last sent
-- and what waited for its hour to pass. Counts and texts only.
CREATE TABLE alert_state (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
) WITHOUT ROWID;

-- Alerts the Worker sent to the admin's Discord channel (or would have, before it was set up), for the dashboard.
CREATE TABLE alert_log (
  id    INTEGER PRIMARY KEY AUTOINCREMENT,
  at    INTEGER NOT NULL,   -- ms since 1970
  kind  TEXT    NOT NULL,   -- "errors.app", "errors.worker", "allowance", "digest", "hello"
  text  TEXT    NOT NULL,
  sent  INTEGER NOT NULL    -- 1: Discord took it; 0: no webhook set, or Discord refused
);
CREATE INDEX alert_log_at ON alert_log (at);
