-- The iOS app's daily App Store units, from Apple's Sales and Trends summary report (tools/AppStoreSales.cs on the Mac,
-- every morning: .github/workflows/app-store-downloads.yml). Unlike release_downloads, each row is that day's own count,
-- not an all-time total. kind: install (first-time downloads), redownload (the same Apple account again, any device),
-- update. A day Apple reports no sales for is stored as zeros, so a recorded day is a finished day. (1.15.1)
CREATE TABLE app_store_downloads (
  day TEXT NOT NULL,
  kind TEXT NOT NULL,
  units INTEGER NOT NULL,
  updated_at TEXT NOT NULL,
  PRIMARY KEY (day, kind)
);
