-- Share codes (app 1.13): a roster or backup handed from one device to another with a short code instead of a file.
-- The app encrypts the data with a key derived from the code before uploading it, and identifies it by a hash of the
-- code, so this table only ever holds data it can't read. Each row lives 30 minutes and is deleted by the first claim.
CREATE TABLE shares (
  id TEXT PRIMARY KEY,          -- SHA-256 of the code (hex); the code itself never reaches the server
  data TEXT NOT NULL,           -- the encrypted data, base64
  created_at INTEGER NOT NULL,  -- epoch milliseconds
  expires_at INTEGER NOT NULL
);
CREATE INDEX shares_expires ON shares (expires_at);

-- Requests per IP (hashed) per time window, to limit uploads and code guessing.
CREATE TABLE share_limits (
  bucket TEXT NOT NULL,         -- "create:<ip hash>" or "claim:<ip hash>"
  window_start INTEGER NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (bucket, window_start)
);
