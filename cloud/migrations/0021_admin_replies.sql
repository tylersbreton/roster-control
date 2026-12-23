-- Saved replies for the admin dashboard's Feedback tab (admin/lib/feedback.mjs): text the owner reuses when answering
-- feedback sent from the app. Nothing here comes from the app or is sent to it.
CREATE TABLE IF NOT EXISTS admin_replies (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  name TEXT NOT NULL,
  text TEXT NOT NULL,
  updated_at INTEGER NOT NULL
);
