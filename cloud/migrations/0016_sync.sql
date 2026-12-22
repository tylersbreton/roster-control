-- Sync between a person's devices (src/sync.js): one encrypted copy per space, replaced whole. The server can't read
-- it (encrypted on the device with keys it never sees); the id and the token are hashes of the devices' shared secret,
-- and only the token's hash is kept. A space nobody has synced for 180 days is deleted.
CREATE TABLE sync_spaces (
  id         TEXT    PRIMARY KEY,          -- 32 hex characters
  token_hash TEXT    NOT NULL,             -- SHA-256 (hex) of the devices' token
  version    INTEGER NOT NULL,             -- +1 on every change; a device replaces only the version it merged with
  data       TEXT    NOT NULL,             -- the encrypted copy (base64)
  size       INTEGER NOT NULL,             -- length of data, for the admin dashboard's storage numbers
  created_at INTEGER NOT NULL,             -- ms since 1970
  updated_at INTEGER NOT NULL,
  seen_at    INTEGER NOT NULL              -- last time a device synced (updated at most daily on reads)
);
CREATE INDEX sync_seen ON sync_spaces (seen_at);
