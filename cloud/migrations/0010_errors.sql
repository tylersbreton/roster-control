-- Errors for the admin dashboard (admin/). See src/errors.js.
--
-- app_errors: error reports the apps send when their user agrees, grouped by kind (a fingerprint of the exception type
-- and its first frames). Paths, email addresses and Riot IDs are taken out; nothing records who sent a report.
CREATE TABLE app_errors (
  fingerprint TEXT PRIMARY KEY,   -- 20 hex characters of a SHA-256 of the type and frames
  type TEXT NOT NULL,             -- "System.NullReferenceException"
  message TEXT NOT NULL,          -- the newest report's message
  frames TEXT NOT NULL,           -- the frames the fingerprint is made of, one a line
  stack TEXT NOT NULL,            -- the newest report's stack
  context TEXT NOT NULL,          -- where in the app (a page name), newest
  os TEXT NOT NULL,               -- "Windows 10.0.26100", newest
  first_seen INTEGER NOT NULL,    -- epoch milliseconds
  last_seen INTEGER NOT NULL,
  count INTEGER NOT NULL,
  last_version TEXT NOT NULL,
  last_platform TEXT NOT NULL
);

-- Reports a day per kind, app version and platform (kept 180 days).
CREATE TABLE app_error_days (
  day TEXT NOT NULL,              -- YYYY-MM-DD (UTC)
  fingerprint TEXT NOT NULL,
  version TEXT NOT NULL,
  platform TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (day, fingerprint, version, platform)
);

-- The Worker's own unexpected errors (a request that threw), grouped the same way.
CREATE TABLE worker_errors (
  fingerprint TEXT PRIMARY KEY,
  kind TEXT NOT NULL,             -- what was asked ("riot.matches"…; src/usage.js kindOf)
  message TEXT NOT NULL,
  stack TEXT NOT NULL,
  first_seen INTEGER NOT NULL,
  last_seen INTEGER NOT NULL,
  count INTEGER NOT NULL
);

CREATE TABLE worker_error_days (
  day TEXT NOT NULL,
  fingerprint TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (day, fingerprint)
);
