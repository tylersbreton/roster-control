-- Patch review's item, rune and summoner spell changes: the newest live patch against the one before, in each app
-- language (tools/patch-changes.cs), served by GET /v1/patch-items?patch=16.24&lang=ko_kr.
CREATE TABLE patch_item_parts (
  patch  TEXT    NOT NULL,   -- "16.24"
  locale TEXT    NOT NULL,   -- Community Dragon's language folder: "default" (English), "ko_kr", …
  part   INTEGER NOT NULL,   -- 0, 1, …: the document is the parts joined in order
  body   TEXT    NOT NULL,   -- the next-patch format (src/RosterControl.Integrations/NextPatchJson.cs)
  PRIMARY KEY (patch, locale, part)
) WITHOUT ROWID;
