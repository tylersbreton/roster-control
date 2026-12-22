-- The build gallery (src/gallery.js): builds people chose to publish, anonymous unless they typed a nickname. No
-- account and nothing about the device: "owner" is a hash of a secret only the publishing device knows (it updates or
-- takes the build down with it).
CREATE TABLE gallery_builds (
  id          TEXT    PRIMARY KEY,          -- 10 characters, made here
  owner       TEXT    NOT NULL,             -- SHA-256 (hex) of the publishing device's secret
  champion    TEXT    NOT NULL,             -- Data Dragon id ("Ahri")
  role        TEXT,                         -- Top, Jungle, Middle, Bottom, Support; NULL = any role
  patch       TEXT    NOT NULL,             -- "16.24"
  name        TEXT    NOT NULL,
  description TEXT    NOT NULL DEFAULT '',
  nickname    TEXT    NOT NULL DEFAULT '',
  build       TEXT    NOT NULL,             -- JSON: runes, items, spells, skill order
  copies      INTEGER NOT NULL DEFAULT 0,   -- times copied (a count, nothing about who)
  reports     INTEGER NOT NULL DEFAULT 0,   -- reports so far
  reviewed    INTEGER NOT NULL DEFAULT 0,   -- reports the admin has looked at (reports > reviewed: waiting for review)
  hidden      INTEGER NOT NULL DEFAULT 0,   -- 1: taken down from the admin dashboard
  created_at  INTEGER NOT NULL,             -- ms since 1970
  updated_at  INTEGER NOT NULL
);
CREATE INDEX gallery_champion ON gallery_builds (champion, hidden, patch);
CREATE INDEX gallery_updated ON gallery_builds (hidden, updated_at);

-- Why a build was reported (a reason from a short list), for the admin dashboard. Deleted with the build.
CREATE TABLE gallery_reports (
  build_id   TEXT    NOT NULL,
  reason     TEXT    NOT NULL,             -- text, spam, broken, other
  created_at INTEGER NOT NULL
);
CREATE INDEX gallery_reports_build ON gallery_reports (build_id);
