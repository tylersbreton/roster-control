-- The next-patch preview: the test server (PBE) against live, worked out by tools/next-patch.cs (the next-patch
-- workflow) every few hours. One JSON document per language, in parts (D1 statements are limited to 100 KB), and one
-- row saying which builds it was worked out for. Each run replaces everything.
CREATE TABLE next_patch_parts (
  locale TEXT    NOT NULL,   -- Community Dragon's language folder: "default" (English), "ko_kr", …
  part   INTEGER NOT NULL,   -- 0, 1, …: the document is the parts joined in order
  body   TEXT    NOT NULL,   -- (src/RosterControl.Integrations/NextPatchJson.cs)
  PRIMARY KEY (locale, part)
) WITHOUT ROWID;

CREATE TABLE next_patch_run (
  id         INTEGER PRIMARY KEY CHECK (id = 1),
  patch      TEXT    NOT NULL,   -- the test server's patch ("17.1")
  live       TEXT    NOT NULL,   -- the live patch it was compared with ("16.24")
  build      TEXT    NOT NULL,   -- the test server's game build: a newer one is worked out again
  live_build TEXT    NOT NULL,   -- live's game build
  written_at TEXT    NOT NULL,
  changed_at TEXT    NOT NULL,   -- when the preview's content last changed
  entries    INTEGER NOT NULL
);
