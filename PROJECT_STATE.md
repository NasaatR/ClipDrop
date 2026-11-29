# ClipDrop 3.8 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release builds on 3.7 Preview and retains
the per-user application identity, saved panels, library, and appearance
overrides. Current data schema: 15.

- **Monochrome & Chrome:** Pure `R=G=B` Graphite (`#111111`) and Paper
  (`#F5F5F5`), WCAG >= 3:1 `ControlStroke` borders, Windows 11 DWM dark/light
  title bars, and themed modal dialogs (`ThemedDialog`).
- **Control Semantics & Settings UX:** Segmented controls for 2–4 mutually
  exclusive choices across Settings/Displays/Backup diffs, square checkboxes for
  multi-select/filters, inline HEX editing on color rows, focus-safe
  double-click slider reset, extended numeric bounds, `modified` search
  filtering, `Paste settings` (`ClipDrop.SettingsDefaults`), `Reset all
  settings…`, and `Paste & set default`.
- **Chrome MV3 Companion:** Pure monochrome popup with `role="switch"`, status
  badge, recent synced files peek with middle-truncated names and path copy,
  segmented auto-sync interval (`1m / 5m / 15m / Manual`), slider + numeric
  max-entries with double-click reset, and snapshot copy/paste/defaults.
- **Docs:** Refactored `README.md` / `README.ru.md` and archived detailed notes
  in `docs/HISTORY.md` / `docs/HISTORY.ru.md`.

Verification commands are in `AGENTS.md` and `README.md`.
Next: push `main`, verify Windows GitHub Actions CI (`windows-2022`) green,
and sync release artifacts to `D:\YandexDisk\GitHub\ClipDrop`.
