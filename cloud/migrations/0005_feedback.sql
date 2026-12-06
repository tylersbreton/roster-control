-- Feedback from the app (1.14): each one becomes a GitHub issue. An email, when the sender leaves one, is kept here
-- only, never in the public issue; the owner reads it with tools/feedback-contact.mjs (an admin key protects it).
CREATE TABLE feedback_contacts (
  issue INTEGER PRIMARY KEY,    -- the GitHub issue number
  email TEXT NOT NULL,
  created_at INTEGER NOT NULL   -- epoch milliseconds
);
