-- Download counts of the app's GitHub release files, recorded nightly (GitHub only keeps each file's all-time total, so
-- the history starts the first night this runs). kind: install (the portable zip, downloaded by hand), update_full or
-- update_delta (installed copies updating themselves, Velopack), other. (Release workflow 1.12)
CREATE TABLE release_downloads (
  day TEXT NOT NULL,
  tag TEXT NOT NULL,
  asset TEXT NOT NULL,
  kind TEXT NOT NULL,
  downloads INTEGER NOT NULL,
  updated_at TEXT NOT NULL,
  PRIMARY KEY (day, tag, asset)
);
