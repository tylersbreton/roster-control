-- Removing a device from sync (src/sync.js): the devices move to a new space with a new secret, and the old space keeps
-- only a sealed note for the remaining devices. It's locked so the removed device, which still has the old token,
-- can't overwrite or delete the note; it expires like any space nobody reads.
ALTER TABLE sync_spaces ADD COLUMN locked INTEGER NOT NULL DEFAULT 0;
