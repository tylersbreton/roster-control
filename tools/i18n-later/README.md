# Translations waiting to be used

The ten languages added in December 2026 (de-DE, it-IT, pl-PL, cs-CZ, hu-HU, ro-RO, el-GR, ru-RU, tr-TR, vi-VN) were also
translated for text that isn't on this branch yet. Nothing here is read by the build or the i18n scripts.

- `<code>/riot-NN.json`: app texts that only exist on riot-match-history (`{"entries": {...}}`, keyed by English). After
  merging main into riot-match-history, move them into `tools/i18n/<code>/` (as `keyed-app-riot-NN.json`) and run
  `node tools/i18n-merge.mjs`.
- `<code>/site-riot.json`: website texts only on riot-match-history; add its `segments` to `tools/site/<code>.json` there.
- `<code>/changelog-riot-1.17.0.md`: riot-match-history's 1.17.0 What's new section (English: `changelog-riot-1.17.0-en.md`).
- `<code>/pending-main.md` / `pending-riot.md`: the release-note bullets held for 1.17.0 (English: `pending-*-en.md`), in
  the same order, for `src/RosterControl.UI/Strings/Changelog/<code>.md` when 1.17.0 is released.
