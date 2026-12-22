-- What the admin dashboard's Data tab removed (admin/lib/manage.mjs): when, by which admin, what kind of data, how it
-- was picked and how many rows. Never the removed data itself (no ids, emails or search words).
CREATE TABLE admin_log (
  id     INTEGER PRIMARY KEY AUTOINCREMENT,
  at     INTEGER NOT NULL,   -- ms since 1970
  admin  TEXT    NOT NULL,   -- the signed-in admin's email (from Access)
  kind   TEXT    NOT NULL,   -- "sync", "shares", "feedback", "appErrors", "workerErrors", "games", "gallery"
  scope  TEXT    NOT NULL,   -- "picked", "matching", "older than 90 days", "all"
  count  INTEGER NOT NULL
);
CREATE INDEX admin_log_at ON admin_log (at);
