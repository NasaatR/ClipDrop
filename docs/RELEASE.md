# ClipDrop 3.8 Preview

Close ClipDrop and run ClipDrop_v3.8_windows-x64_setup.exe over the current
installation. Clips, panels, settings and custom icon overrides carry forward.

## Highlights in 3.8 Preview

- **Strict R=G=B Neutral Monochrome & DWM Window Chrome:** Pure achromatic
  Graphite (`#111111`) and Paper (`#F5F5F5`) themes, WCAG >= 3:1 interactive
  control borders (`ControlStroke`), theme-matched Windows 11 DWM title bars on
  Settings/Preview/Dialogs, and themed modal dialogs replacing legacy white
  Win32 MessageBox prompts.
- **Control Semantics & Precision Controls:** Replaced 2–4 option dropdowns with
  accessible segmented radio controls across Settings, Displays, and Backup
  diff rows; kept dropdowns for dynamic/long lists; distinguished multi-select
  square checkboxes from instant toggle switches; added inline HEX editing on
  color rows; guarded double-click slider resets against pending input focus;
  extended valid numeric entry beyond everyday slider rail sweet spots.
- **Copy / Paste & Default Promotion:** Added `Paste settings` (with full
  `ClipDrop.SettingsDefaults` decode/apply preserving local folders and display
  coordinates), `Reset all settings…`, `Paste & set default` in Appearance, and
  `modified` / `custom` search filtering in `Find settings (Ctrl+F)`.
- **Upgraded Chrome Companion (MV3):** Pure R=G=B light/dark popup with a
  `role="switch"` sharing toggle, live connection badge, recent synced files
  list with middle-truncated names and 1-click path copy, segmented auto-sync
  interval (`1m / 5m / 15m / Manual`), max-entries slider + exact numeric input
  with double-click reset, and JSON snapshot copy/paste/default controls.
