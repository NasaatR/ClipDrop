# ClipDrop 4.1 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release completes Wave 4 (Cross-Tool Deep
Craft, Power Workflows, Snapshot Defaults Promotion, Diagnostic Export, and
Release Artifact Sync) on top of 4.0 Preview (Wave 3) and retains the per-user
application identity, saved panels, library, and appearance overrides. Current
data schema: 15.

- **Power-User Workflows & Russian-Layout Parity:** Added `Ctrl+K` (keep),
  `Ctrl+P` (pin), `Ctrl+Shift+N` (save as panel), `Ctrl+Shift+F` + contextual
  `To Figma` button, `Alt+1`–`Alt+4` filter tabs, `24×24` inline `×` search
  clear, and filtered `matched / total` counts in `MainWindow`; added `Ctrl+A`,
  `Ctrl+Shift+C`, and `Shift+Enter` parity in `DownloadsWindow`; bound `/` /
  `Ctrl+F` / `Ctrl+C` via layout-independent `KeyboardEvent.code` plus `Home` /
  `End` navigation in Chrome `popup.mjs`.
- **Snapshot Promotion, Style Merge & Diagnostics:** Added `Paste & set default`
  and optional saved-style merging (`SettingsBundle.MergeSavedStyles`) in
  `SettingsTransferSection`, cleared stale inline validation banners in
  `ColorFieldControl.SyncInlineHex`, fixed `Diagnostics.Sanitize` regex
  swallowing adjacent `[URL]` tokens, enriched `Diagnostics.Report` with
  non-PII runtime state, and added `Export diagnostics…` + busy-clipboard dialog
  fallback in `SettingsWindow`.
- **Docs & Release:** `README.md`, `README.ru.md`, `CHANGELOG.md`,
  `docs/HISTORY.md`, `docs/HISTORY.ru.md`, and `docs/RELEASE.md` synced to 4.1
  Preview (`4.1.0` from `4.0.0` per `docs/VERSIONING.md`).
