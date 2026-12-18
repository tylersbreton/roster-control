-- Champion changes per patch, worked out from the game files by tools/patch-changes.cs (the patch-changes workflow):
-- one row per champion whose numbers changed, and one per patch saying it was worked out (even with no changes).
CREATE TABLE patch_changes (
  patch    TEXT NOT NULL,   -- "16.24"
  champion TEXT NOT NULL,   -- Data Dragon id
  body     TEXT NOT NULL,   -- JSON: { champion, overall, lines: [...] } (src/RosterControl.Integrations/PatchChangesJson.cs)
  PRIMARY KEY (patch, champion)
) WITHOUT ROWID;

CREATE TABLE patch_runs (
  patch      TEXT    PRIMARY KEY,
  previous   TEXT    NOT NULL,   -- the patch it was compared with
  version    TEXT    NOT NULL,   -- the Data Dragon version it was worked out for ("16.24.1"): a newer one is worked out again
  written_at TEXT    NOT NULL,
  champions  INTEGER NOT NULL
) WITHOUT ROWID;
