-- Following feedback from the app (feedback.js): each report sent from 1.18 on gets a random token that only the
-- sending device keeps; the Worker stores a one-way hash of it, so only that device can ask for the issue's status and
-- the developer's replies. The status is cached for a few hours so GitHub is asked at most that often per issue.
CREATE TABLE feedback_follow (
  issue INTEGER PRIMARY KEY,
  token_hash TEXT NOT NULL,
  created_at INTEGER NOT NULL
);

CREATE TABLE feedback_status (
  issue INTEGER PRIMARY KEY,
  json TEXT NOT NULL,
  fetched_at INTEGER NOT NULL
);
