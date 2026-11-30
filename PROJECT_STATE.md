# ClipDrop 4.2 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release finishes Wave 4 edge-case hardening
and release-artifact sync on top of 4.1 Preview and retains the per-user
application identity, saved panels, library, and appearance overrides. Current
data schema: 15.

- **Atomic Snapshot & Default Promotion Rollback:** `SettingsTransferSection.CommitImportedPackage`
  and `AppearanceActions.Import` now roll back `_settings` atomically when
  `Paste & set default` hits the 20-preset limit without an `IsDefault` slot
  (plus matching `"Paste & set default appearance"` prompt dialog metadata).
- **Keyboard & Focus Parity:** `Alt+1`–`Alt+4` (`D1`–`D4`) switches Library
  filter tabs directly from `SearchBox` while preserving the active query;
  `SettingsWindow` normalizes IME/system shortcut keys and returns focus from
  `Find settings` results to the search box on `Escape`; `DownloadsWindow`
  row/window menus surface `Ctrl+A`, `Shift+Enter`, and `Ctrl+Shift+C`
  shortcut hints; Chrome `popup.mjs` avoids hijacking `Enter` on focused row
  action buttons and ignores `/` inside `contentEditable` or `<select>` targets.
- **Docs & Release:** `README.md`, `README.ru.md`, `CHANGELOG.md`,
  `docs/HISTORY.md`, `docs/HISTORY.ru.md`, and `docs/RELEASE.md` synced to 4.2
  Preview (`4.2.0` from `4.1.0` per `docs/VERSIONING.md`), with `v4.1` and
  `v4.2` release artifacts synced to `D:\YandexDisk\GitHub\ClipDrop`.
